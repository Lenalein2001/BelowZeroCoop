using System;
using HarmonyLib;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Metadata;
using Metadata=Subnautica.Network.Models.Metadata;
using ClientSign=Subnautica.Client.Synchronizations.Processors.Metadata.SignProcessor;
using Network=Subnautica.API.Features.Network;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class LockerAuthority
{
    internal static bool MayEdit(Rules rules,bool host) =>
        rules?[Key.AutoSort]==1 && (host || rules[Key.LockerEdits]==1);

    internal static bool RoutingSign(string value) =>
        AutoSort.IsInput(value) || value?.StartsWith("+",StringComparison.Ordinal)==true;

    private static bool Nearby(AuthorizationProfile owner,ConstructionItem unit) =>
        owner?.IsAuthorized==true && owner.IsFullConnected && owner.Position!=null &&
        unit!=null && unit.IsConstructed() && !string.IsNullOrEmpty(unit.UniqueId) &&
        !string.IsNullOrEmpty(unit.BaseId) && unit.PlacePosition!=null &&
        unit.PlacePosition.Distance(owner.Position)<=36f;

    internal static bool Request(StorageContainer locker,string value)
    {
        if(!MayEdit(Runtime.Current,Transport.IsHost) || !SmallPorts.LockerOpen(Inventory.main,locker,true)) return false;
        var id=Network.Identifier.GetIdentityId(locker.GetComponentInParent<Constructable>().gameObject,false);
        if(string.IsNullOrEmpty(id)) return false;
        ClientSign.SendDataToServer(id,isSave:true,text:value);
        return true;
    }

    internal static Metadata.Sign Validate(AuthorizationProfile owner,ConstructionItem unit,
        MetadataComponentArgs packet,Rules rules,bool holdsLock)
    {
        if(!holdsLock || !Nearby(owner,unit) || !MayEdit(rules,owner.IsHost) || !Workshop.NativeLocker(unit.TechType) ||
            packet?.UniqueId!=unit.UniqueId || packet.SecretTechType!=TechType.Sign ||
            packet.Component is not Metadata.Sign {IsSave:true,IsOpening:false} request ||
            unit.Component is not Metadata.StorageContainer bin || !LockerCapacity.Expanded(bin)) return null;
        var approved=LockerProfile.Approve(bin.Sign?.Text,request.Text,unit.TechType);
        return approved==null ? null : new Metadata.Sign{Text=approved,IsSave=true,IsBackgroundEnabled=true};
    }

    internal static MetadataComponentArgs Update(string id,Metadata.Sign sign) => new() {
        UniqueId=id,TechType=TechType.Sign,SecretTechType=Workshop.Sorter,Component=sign
    };

    // Run in the same server callback as native deposits. Neither a regular
    // sign save nor a replay can replace a configured locker's role or items.
    [HarmonyPrefix,HarmonyPriority(Priority.First),HarmonyPatch(typeof(StorageProcessor),nameof(StorageProcessor.OnDataReceived))]
    private static bool Receive(AuthorizationProfile profile,MetadataComponentArgs packet,ConstructionItem construction,ref bool __result)
    {
        if(packet?.SecretTechType!=TechType.Sign || packet.Component is not Metadata.Sign {IsSave:true} request)
            return true;
        var bin=construction?.Component as Metadata.StorageContainer;
        bool dedicated=LockerCapacity.Expanded(bin);
        bool configured=LockerProfile.Tagged(request.Text) || dedicated && LockerProfile.Tagged(bin.Sign?.Text);
        bool routing=RoutingSign(request.Text) || RoutingSign(bin?.Sign?.Text);
        // Keep ordinary, unrelated labels on the native path. A legacy
        // routing sign still has to respect the host's edit permissions.
        if(!configured && !dedicated && !routing) return true;
        __result=false;
        if(!Transport.IsHost || !Nearby(profile,construction) || packet.UniqueId!=construction.UniqueId) return false;
        var host=Server.Instance;
        var id=construction.UniqueId;
        bool held=host.Logices.Interact.IsBlockedByPlayer(profile.UniqueId,id);
        if(!configured)
        {
            if(held && MayEdit(Runtime.Current,profile.IsHost) && !request.IsOpening && request.Text?.Length<=34) return true;
            if(held) profile.SendPacket(new MetadataComponentArgs{
                UniqueId=id,TechType=TechType.Sign,Component=bin?.Sign??new Metadata.Sign{Text="",IsSave=true}
            });
            return false;
        }
        if(!dedicated) return false;
        var accepted=Validate(profile,construction,packet,Runtime.Current,held);
        var previous=bin.Sign;
        if(accepted!=null)
        {
            bin.Sign=accepted;
            if(host.Storages.Construction.UpdateMetadata(id,bin))
            {
                Server.SendPacketToAllClient(Update(id,accepted),true);
                __result=true;
                return false;
            }
            bin.Sign=previous;
        }
        if(held && previous!=null) profile.SendPacket(Update(id,previous));
        return false;
    }
}
