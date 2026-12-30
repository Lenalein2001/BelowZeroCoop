using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Subnautica.API.Enums;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Models.WorldEntity.DynamicEntityComponents.Shared;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Metadata;
using Metadata = Subnautica.Network.Models.Metadata;
using PlayerUpdate = Subnautica.Server.Processors.Player.UpdatedProcessor;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class SortBulkHost
{
    // Observe the client's existing storage processor after the host has
    // accepted a deposit. Never take a locally predicted item as confirmation.
    [HarmonyPostfix,HarmonyPatch(typeof(Subnautica.Client.Synchronizations.Processors.Metadata.StorageProcessor),"OnDataReceived")]
    private static void Received(MetadataComponentArgs packet,bool isSilence,bool __result)
    {
        if(!__result || isSilence || packet?.Component is not Metadata.StorageLocker {IsAdded:true} move ||
            move.WorldPickupItem?.Source!=PickupSourceType.PlayerInventory ||
            !Subnautica.API.Features.ZeroPlayer.IsPlayerMine(packet.GetPacketOwnerId())) return;
        var item=move.WorldPickupItem.Item;
        if(item!=null) SmallPorts.Confirm(item.ItemId,item.TechType);
    }

    // Redirect a normal deposit before BZ MP checks capacity, removes the item
    // from the sender and broadcasts the destination ID. No second transfer.
    [HarmonyPrefix, HarmonyPatch(typeof(StorageProcessor), nameof(StorageProcessor.OnDataReceived))]
    private static void Deposit(AuthorizationProfile profile, MetadataComponentArgs packet, ref ConstructionItem construction)
    {
        var rules = Runtime.Current;
        if (!Transport.IsHost || rules?[Key.AutoSort] != 1 || profile?.IsAuthorized != true || !profile.IsFullConnected ||
            packet?.Component == null || packet.SecretTechType==TechType.Sign ||
            !Input(construction,rules) || packet.UniqueId != construction.UniqueId) return;
        var change = packet.Component.GetComponent<Metadata.StorageLocker>();
        var item = change?.WorldPickupItem?.Item;
        if (change?.IsAdded != true || change.WorldPickupItem?.Source != PickupSourceType.PlayerInventory ||
            item == null || !AutoSort.Routable(((Metadata.StorageContainer)construction.Component).Sign.Text,item.TechType) ||
            string.IsNullOrEmpty(item.ItemId) || change.WorldPickupItem.GetItemId() != item.ItemId ||
            profile.InventoryItems?.Items?.Exists(i => i.ItemId == item.ItemId && i.TechType == item.TechType) != true) return;
        var host = Server.Instance;
        if (!host.Logices.Interact.IsBlockedByPlayer(profile.UniqueId, construction.UniqueId)) return;
        var target = Find(construction, host.Storages.Construction.Storage.Constructions.Values, item, rules[Key.SortRange],
            id => host.Logices.Interact.IsBlocked(id),rules);
        if (target == null) return;
        packet.UniqueId = target.UniqueId;
        packet.TechType = target.TechType;
        construction = target;
    }

    private static bool Input(ConstructionItem unit,Rules rules) =>
        unit != null && Workshop.NativeLocker(unit.TechType) && unit.IsConstructed() &&
        !string.IsNullOrEmpty(unit.UniqueId) && !string.IsNullOrEmpty(unit.BaseId) && unit.PlacePosition != null &&
        unit.Component is Metadata.StorageContainer bin && AutoSort.CanRoute(bin.Sign?.Text,rules,LockerCapacity.Expanded(bin));

    internal static ConstructionItem Find(ConstructionItem source, IEnumerable<ConstructionItem> lockers,
        Metadata.StorageItem item, int range, Func<string, bool> busy,Rules rules=null)
    {
        ConstructionItem best = null;
        int rank = 0;
        float nearest = float.MaxValue;
        foreach (var other in lockers)
        {
            if (other != null && other.UniqueId != source.UniqueId &&
                other.Component is Metadata.StorageContainer existing && existing.Items != null && existing.IsItemExists(item.ItemId))
                return null;
            if (other == null || !Workshop.NativeLocker(other.TechType) || !other.IsConstructed() ||
                string.IsNullOrEmpty(other.UniqueId) || other.UniqueId == source.UniqueId || other.BaseId != source.BaseId ||
                other.PlacePosition == null || !(other.Component is Metadata.StorageContainer bin) || bin.Size == 0 ||
                bin.Items == null || string.IsNullOrEmpty(bin.Sign?.Text)) continue;
            // ZeroVector3.Distance returns squared metres in BZ MP 3.0.5.
            float distance = source.PlacePosition.Distance(other.PlacePosition);
            if (!(distance <= range * range)) continue;
            if(!AutoSort.ReceiverAllowed(bin.Sign.Text,rules??Rules.Default,LockerCapacity.Expanded(bin))) continue;
            int score = AutoSort.Rank(bin.Sign.Text, item.TechType, bin.GetCount(item.TechType) > 0);
            if (!AutoSort.Prefer(score, distance, rank, nearest, range) || busy(other.UniqueId) || !bin.HasRoomFor(item)) continue;
            best = other;
            rank = score;
            nearest = distance;
        }
        return best;
    }

    private sealed class Timer { internal long Next; }
    private static readonly ConditionalWeakTable<Server, Timer> Timers = new();

    // BZ MP stops sending player updates when piloting or playing a cinematic.
    // A reply to the host's own ping runs on the same receive loop as storage
    // requests. Share the existing timer to avoid a second move per interval.
    [HarmonyPostfix, HarmonyPatch(typeof(ServerListener), nameof(ServerListener.OnNetworkLatencyUpdate))]
    private static void Heartbeat(LiteNetLib.NetPeer __0)
    {
        if (Transport.IsHost && HostHeartbeat(Server.Instance, __0) is { } profile)
            Poll(profile, true);
    }

    internal static AuthorizationProfile HostHeartbeat(Server host, LiteNetLib.NetPeer peer)
    {
        if (host == null || peer == null || peer.ConnectionState != LiteNetLib.ConnectionState.Connected ||
            !ReferenceEquals(host.GetNetworkServer(), peer.NetManager) ||
            !host.Players.TryGetValue(peer.ToString(), out var profile) || profile?.IsHost != true ||
            !profile.IsAuthorized || !profile.IsFullConnected || !ReferenceEquals(profile.NetPeer, peer)) return null;
        return profile;
    }

    // Never iterate the server's mutable storages from Unity Update.
    [HarmonyPostfix, HarmonyPatch(typeof(PlayerUpdate), nameof(PlayerUpdate.OnExecute))]
    private static void Poll(AuthorizationProfile profile, bool __result)
    {
        if (!__result || profile?.IsAuthorized != true || !profile.IsFullConnected || !Transport.IsHost) return;
        var rules = Runtime.Current;
        if (rules?[Key.AutoSort] != 1) return;
        var host = Server.Instance;
        var timer = Timers.GetValue(host, _ => new Timer());
        long now = Stopwatch.GetTimestamp();
        if (!Due(ref timer.Next, now, rules[Key.SortDelay])) return;

        try
        {
            foreach (var client in host.Players.Values)
                if (client?.IsFullConnected != true) return;
            if(rules[Key.Unload]==1)
            {
                try { DockUnload.Poll(host,rules); }
                catch(Exception ex) { Notices.Enqueue("Vehicle unloading paused. "+ex.Message); }
            }
            var lockers = host.Storages.Construction.Storage.Constructions.Values;
            foreach (var source in lockers)
            {
                if (!Input(source,rules) || host.Logices.Interact.IsBlocked(source.UniqueId)) continue;
                Sweep(source, lockers, rules[Key.SortRange], id => host.Logices.Interact.IsBlocked(id),
                    host.Logices.Storage, packet => Server.SendPacketToAllClient(packet, true),rules);
            }
        }
        catch (Exception ex) { Notices.Enqueue("Sorting paused. " + ex.Message); }
    }

    internal static bool Due(ref long next, long now, int seconds)
    {
        if (now < next) return false;
        next = now + (long)seconds * Stopwatch.Frequency;
        return true;
    }

    internal static bool Sweep(ConstructionItem source, IEnumerable<ConstructionItem> lockers, int range,
        Func<string, bool> busy, Subnautica.Server.Logic.Storage storage, Action<MetadataComponentArgs> send,Rules rules=null)
    {
        rules??=Rules.Default;
        if (!Input(source,rules) || busy(source.UniqueId) || !(source.Component is Metadata.StorageContainer bin) ||
            bin.Items == null || bin.Size == 0) return false;
        for (int i = 0; i < bin.Items.Count; i++)
        {
            var item = bin.Items[i];
            if (item == null || !AutoSort.Routable(bin.Sign.Text,item.TechType) || string.IsNullOrEmpty(item.ItemId) ||
                bin.Items.FindIndex(q => q?.ItemId == item.ItemId) != i ||
                bin.Items.FindLastIndex(q => q?.ItemId == item.ItemId) != i) continue;
            var target = Find(source, lockers, item, range, busy,rules);
            if (target == null) continue;
            var pickup = WorldPickupItem.Create(item, PickupSourceType.StorageContainer);
            var from = Packet(source, pickup, false);
            var to = Packet(target, pickup, true);
            // The server retains ownership of the serialized item throughout.
            // MP validates the destination before removing the source ID.
            if (!storage.TryPickupItem(pickup, (Metadata.StorageContainer)target.Component, bin)) return false;
            send(from);
            send(to);
            return true;
        }
        return false;
    }

    // Player IDs start at 1. Owner 0 tells all peers to remove the source
    // object without granting it to a player. The ordered add uses the same ID
    // and serialized state. Joiners receive the host's normal locker snapshot.
    internal static MetadataComponentArgs Packet(ConstructionItem locker, WorldPickupItem pickup, bool added) =>
        new MetadataComponentArgs
        {
            UniqueId = locker.UniqueId,
            TechType = locker.TechType,
            Component = new Metadata.StorageLocker { IsAdded = added, WorldPickupItem = pickup }
        };
}
