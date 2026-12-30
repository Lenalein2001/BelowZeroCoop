using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using Subnautica.API.Enums;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Models.WorldEntity.DynamicEntityComponents.Shared;
using Subnautica.Server.Core;
using Metadata=Subnautica.Network.Models.Metadata;
using HostMetadata=Subnautica.Server.Processors.Building.MetadataRequestProcessor;
using ClientMetadata=Subnautica.Client.Synchronizations.Processors.Building.MetadataRequestProcessor;

namespace BelowZeroMods;

// These envelopes use the reliable construction channel. Both ends intercept
// the two monitor types before any vanilla sign or furniture processors run.
// The client only sees type/count pairs. It cannot supply an item or a locker.
[HarmonyPatch]
internal static class MonitorHost
{
    internal enum Result { Ready,Taken,Busy,Full,Changed,ReadOnly,TooFar,Overflow }
    internal const int Limit=1024;
    private static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    private static readonly ConditionalWeakTable<AuthorizationProfile,Session> Sessions=new();
    private static readonly object InventoryGate=new();

    internal sealed class Session
    {
        private string screen, permit;
        private long deadline, next;
        private HashSet<TechType> offered;
        internal bool Due(long now)
        {
            if(now<next)return false;
            next=now+Stopwatch.Frequency/8;
            return true;
        }

        internal string Offer(string id,IEnumerable<TechType> types,long now)
        {
            screen=id;
            offered=new HashSet<TechType>(types);
            deadline=now+Stopwatch.Frequency*6;
            return permit=Guid.NewGuid().ToString("N");
        }
        internal bool Spend(string id,string token,TechType type,long now)
        {
            if(permit==null || id!=screen || token!=permit || now>=deadline || !offered.Contains(type))return false;
            permit=null;
            return true;
        }
    }

    internal static bool Nearby(AuthorizationProfile owner,ConstructionItem screen,float range) =>
        owner?.IsAuthorized==true && owner.IsFullConnected && owner.PlayerId!=0 && owner.Health>0 &&
        !owner.IsFrozen && !owner.IsStoryCinematicModeActive && string.IsNullOrEmpty(owner.VehicleId) &&
        screen!=null && MonitorItems.IsScreen(screen.TechType) && screen.IsConstructed() && !screen.IsBasePiece &&
        !string.IsNullOrEmpty(screen.BaseId) && owner.SubrootId==screen.BaseId && !string.IsNullOrEmpty(screen.UniqueId) &&
        screen.PlacePosition!=null && owner.Position!=null && screen.PlacePosition.Distance(owner.Position)<=range*range;

    internal static bool Visible(ConstructionItem item,string baseId)
    {
        if(item==null || !Workshop.NativeLocker(item.TechType) || item.IsBasePiece || !item.IsConstructed() ||
            string.IsNullOrWhiteSpace(baseId) || item.BaseId!=baseId || string.IsNullOrEmpty(item.UniqueId) ||
            item.Component is not Metadata.StorageContainer box || box.Items==null)return false;
        string label=box.Sign?.Text;
        if(LockerProfile.Tagged(label) && LockerProfile.View(label)==null)return false;
        return !LockerCraft.Reserved(label) && !AutoSort.IsInput(label);
    }

    internal static Dictionary<TechType,int> Totals(IEnumerable<ConstructionItem> world,string baseId)
    {
        var result=new Dictionary<TechType,int>();
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var source in world)
        {
            if(!Visible(source,baseId))continue;
            foreach(var item in ((Metadata.StorageContainer)source.Component).Items)
            {
                if(item==null || (int)item.TechType<=0 || string.IsNullOrWhiteSpace(item.ItemId) || !ids.Add(item.ItemId))continue;
                result.TryGetValue(item.TechType,out int n);
                result[item.TechType]=n+1;
                if(result.Count>Limit)return null;
            }
        }
        return result;
    }

    // Always use the actual opaque BZ MP inventory item. No TechType-based
    // spawning, new IDs, durability changes or client-predicted withdrawals.
    internal static Result Take(AuthorizationProfile owner,ConstructionItem screen,IEnumerable<ConstructionItem> world,
        TechType type, Rules rules,Func<string,bool> busy,Subnautica.Server.Logic.Storage storage,Action<MetadataComponentArgs> send)
    {
        lock(InventoryGate)return Transfer(owner,screen,world,type,rules,busy,storage,send);
    }

    private static Result Transfer(AuthorizationProfile owner,ConstructionItem screen,IEnumerable<ConstructionItem> world,
        TechType type, Rules rules,Func<string,bool> busy,Subnautica.Server.Logic.Storage storage,Action<MetadataComponentArgs> send)
    {
        if(rules?[Key.MonitorScreens]!=1 || rules[Key.MonitorTake]!=1)return Result.ReadOnly;
        if(!Nearby(owner,screen,2.5f))return Result.TooFar;
        if(owner.InventoryItems?.Items==null || (int)type<=0)return Result.Changed;
        bool occupied=false;
        ConstructionItem source=null;
        Metadata.StorageItem selected=null;
        foreach(var item in world)
        {
            if(!Visible(item,screen.BaseId))continue;
            var box=(Metadata.StorageContainer)item.Component;
            var candidate=box.Items.Find(i=>i!=null && i.TechType==type && !string.IsNullOrWhiteSpace(i.ItemId));
            if(candidate==null)continue;
            if(busy(item.UniqueId)){occupied=true;continue;}
            if(source!=null && StringComparer.Ordinal.Compare(source.UniqueId,item.UniqueId)<=0)continue;
            source=item;selected=candidate;
        }
        if(source==null)return occupied?Result.Busy:Result.Changed;
        if(owner.InventoryItems.IsItemExists(selected.ItemId) || selected.GetSizeX()==0 || selected.GetSizeY()==0)return Result.Changed;
        int copies=0;
        foreach(var other in world)
            if(other?.Component is Metadata.StorageContainer box && box.Items!=null)
                foreach(var entry in box.Items)
                    if(entry?.ItemId==selected.ItemId && ++copies>1)return Result.Changed;
        if(copies!=1 || !Visible(source,screen.BaseId) || busy(source.UniqueId))return Result.Changed;
        var bin=(Metadata.StorageContainer)source.Component;
        if(!bin.Items.Contains(selected))return Result.Changed;
        if(!owner.InventoryItems.HasRoomFor(selected))return Result.Full;
        var pickup=WorldPickupItem.Create(selected,PickupSourceType.StorageContainer);
        var debit=SortBulkHost.Packet(source,pickup,false);
        debit.SetPacketOwnerId(owner.PlayerId);
        if(!storage.TryPickupItem(pickup,owner.InventoryItems,bin))return Result.Changed;
        send(debit);
        return Result.Taken;
    }

    internal static MetadataComponentArgs Packet(string id,TechType screen,string text)=>new()
    {
        UniqueId=id,TechType=screen,SecretTechType=screen,Component=new Metadata.Sign{Text=text}
    };

    internal static bool Request(string value,out string token,out TechType type)
    {
        token=null; type=TechType.None;
        if(value=="list")return true;
        if(value==null || value.Length<34 || value.Length>39 || value[32]!='|' ||
           !Guid.TryParseExact(value.Substring(0,32),"N",out _) ||
           !ushort.TryParse(value.Substring(33),NumberStyles.None,Culture,out var id) || id==0)return false;
        token=value.Substring(0,32);type=(TechType)id;
        return true;
    }

    internal static string Encode(string token,Result result,Dictionary<TechType,int> rows)
    {
        var text=new StringBuilder(token).Append('|').Append(((int)result).ToString(Culture));
        foreach(var pair in rows)
            text.Append('|').Append(((int)pair.Key).ToString(Culture)).Append(',').Append(pair.Value.ToString(Culture));
        return text.ToString();
    }

    internal static bool Read(string value,out string token,out Result result,out Dictionary<TechType,int> counts)
    {
        token=null;result=Result.Changed;counts=new Dictionary<TechType,int>();
        if(value==null || value.Length<34 || value.Length>18432)return false;
        var parts=value.Split('|');
        if(parts.Length<2 || parts.Length>Limit+2 || !Guid.TryParseExact(parts[0],"N",out _) ||
           !int.TryParse(parts[1],NumberStyles.None,Culture,out int code) || code>(int)Result.Overflow)return false;
        foreach(string row in parts.Skip(2))
        {
            int at=row.IndexOf(',');
            if(at<=0 || !ushort.TryParse(row.Substring(0,at),NumberStyles.None,Culture,out var t) || t==0 ||
                !int.TryParse(row.Substring(at+1),NumberStyles.None,Culture,out int n) || n<=0 ||
                counts.ContainsKey((TechType)t))return false;
            counts.Add((TechType)t,n);
        }
        token=parts[0];result=(Result)code;
        return true;
    }

    [HarmonyPrefix,HarmonyPriority(Priority.First),HarmonyPatch(typeof(HostMetadata),nameof(HostMetadata.OnExecute))]
    private static bool Receive(AuthorizationProfile profile,NetworkPacket networkPacket,ref bool __result)
    {
        if(networkPacket is not MetadataComponentArgs p ||
            !MonitorItems.IsScreen(p.TechType) && !MonitorItems.IsScreen(p.SecretTechType))return true;
        __result=false;
        if(!Transport.IsHost || !VortexPolicy.On(Key.MonitorScreens) || profile?.IsAuthorized!=true ||
            p.TechType!=p.SecretTechType || string.IsNullOrWhiteSpace(p.UniqueId) || p.UniqueId.Length>128 ||
            p.Component is not Metadata.Sign sign || !Request(sign.Text,out var token,out var type))return false;
        var host=Server.Instance;
        var table=host.Storages.Construction;
        var screen=table.GetConstruction(p.UniqueId);
        if(!Nearby(profile,screen,5) || p.TechType!=screen.TechType)return false;
        var session=Sessions.GetOrCreateValue(profile);
        lock(InventoryGate)
        {
            long now=Stopwatch.GetTimestamp();
            if(!session.Due(now))return false;
            try
            {
                var world=table.Storage.Constructions.Values;
                Result result=Result.Ready;
                if(type!=TechType.None)
                    result=session.Spend(p.UniqueId,token,type,now)?
                        Transfer(profile,screen,world,type,Runtime.Current,id=>host.Logices.Interact.IsBlocked(id),
                            host.Logices.Storage,move=>Server.SendPacketToAllClient(move,true)):Result.Changed;
                var rows=Totals(world,screen.BaseId);
                if(rows==null){rows=new();result=Result.Overflow;}
                var receipt=session.Offer(p.UniqueId,rows.Keys,now);
                profile.SendPacket(Packet(p.UniqueId,p.TechType,Encode(receipt,result,rows)));
                __result=true;
            }
            catch(Exception){Notices.Enqueue("Resource monitor unavailable. Check the locker and try again.");}
        }
        return false;
    }

    [HarmonyPrefix,HarmonyPriority(Priority.First),HarmonyPatch(typeof(ClientMetadata),nameof(ClientMetadata.OnDataReceived))]
    private static bool Reply(NetworkPacket networkPacket,ref bool __result)
    {
        if(networkPacket is not MetadataComponentArgs p || !MonitorItems.IsScreen(p.TechType))return true;
        __result=false;
        if(p.SecretTechType==p.TechType && VortexPolicy.On(Key.MonitorScreens) && p.Component is Metadata.Sign data &&
            Read(data.Text,out var token,out var status,out var counts))
        {
            ResourceScreen.Accept(p.UniqueId,token,status,counts);
            __result=true;
        }
        return false;
    }
}
