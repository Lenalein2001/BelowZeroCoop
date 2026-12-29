using System;
using HarmonyLib;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Building;
using Metadata=Subnautica.Network.Models.Metadata;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class WorkshopHost
{
    internal static bool CanPlace(ConstructionGhostTryPlacingArgs packet,AuthorizationProfile player,Rules rules,bool unlocked)
    {
        if(packet==null || rules?[Key.AutoSort]!=1 || (!unlocked && rules[Key.SorterStart]!=1) || (packet.TechType==Workshop.Unloader && rules[Key.Unload]!=1) || !Workshop.IsLocker(packet.TechType) ||
            !packet.IsCanPlace || packet.IsError || packet.IsBasePiece || packet.BaseGhostComponent!=null ||
            player?.IsAuthorized!=true || !player.IsFullConnected || player.Position==null ||
            string.IsNullOrWhiteSpace(packet.UniqueId) || string.IsNullOrWhiteSpace(packet.SubrootId) ||
            packet.Position==null || packet.Rotation==null) return false;
        var q=packet.Rotation;
        float len=q.X*q.X+q.Y*q.Y+q.Z*q.Z+q.W*q.W;
        return len>=.98f && len<=1.02f && packet.Position.Distance(player.Position)<=81f;
    }

    [HarmonyPrefix,HarmonyPriority(Priority.Last),HarmonyPatch(typeof(GhostTryPlacingProcessor),nameof(GhostTryPlacingProcessor.OnExecute))]
    private static void Gate(AuthorizationProfile profile,NetworkPacket networkPacket)
    {
        if(networkPacket is not ConstructionGhostTryPlacingArgs p || !Workshop.IsLocker(p.TechType)) return;
        if(!Transport.IsHost || !CanPlace(p,profile,Runtime.Current,CraftAuthority.CanBuild(p.TechType)) ||
            Server.Instance.Storages.Construction.GetConstruction(p.UniqueId)!=null) p.IsError=true;
    }

    // Only the recipe travels as a custom tech ID. 3.0.5 selects its actual
    // storage and sign processors by the saved native locker type.
    [HarmonyPrefix,HarmonyPatch(typeof(Subnautica.Server.Storage.Construction),"AddConstructionItem")]
    internal static void Store(ConstructionItem construction)
    {
        if(construction==null || !Workshop.IsLocker(construction.TechType)) return;
        var profile=LockerProfile.Create(construction.TechType,Runtime.Current);
        var container=Metadata.StorageContainer.Create((byte)profile.Columns,(byte)profile.Rows);
        container.Sign=new Metadata.Sign { Text=profile.Encode(), IsSave=true,
            IsBackgroundEnabled=true, ElementsState=null };
        construction.Component=container;
        construction.TechType=Workshop.Lookup(construction.TechType).Model;
    }

    // Incomplete construction can span a save and reload. Re-send the host
    // label when a player finishes the build in that later session.
    [HarmonyPostfix,HarmonyPatch(typeof(CompletedProcessor),nameof(CompletedProcessor.OnExecute))]
    private static void Label(NetworkPacket networkPacket,bool __result)
    {
        if(!__result || !Transport.IsHost || networkPacket is not ConstructionCompletedArgs p ||
            !Workshop.NativeLocker(p.TechType) && !Workshop.IsLocker(p.TechType) || string.IsNullOrEmpty(p.UniqueId)) return;
        var placed=Server.Instance.Storages.Construction.GetConstruction(p.UniqueId);
        if(placed==null || !Workshop.NativeLocker(placed.TechType) || !placed.IsConstructed() ||
            placed.Component is not Metadata.StorageContainer {Sign:{Text: not null} sign} bin ||
            !LockerCapacity.Expanded(bin)) return;
        Server.SendPacketToAllClient(new MetadataComponentArgs {
            UniqueId=p.UniqueId,TechType=TechType.Sign,SecretTechType=Workshop.Sorter,Component=sign
        },true);
    }
}
