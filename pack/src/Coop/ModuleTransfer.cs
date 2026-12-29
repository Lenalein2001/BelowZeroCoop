using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using HarmonyLib;
using LiteNetLib;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Inventory;

namespace BelowZeroMods;

// BZ MP sends removal from inventory (or the old slot) before installation.
// Only admit one matching installation, on that same connection and vehicle.
[HarmonyPatch(typeof(ItemProcessor), nameof(ItemProcessor.OnExecute))]
internal sealed class ModuleTransfer
{
    private static readonly ConditionalWeakTable<NetPeer, ModuleTransfer> Transfers = new();
    private readonly Dictionary<string, (TechType Type, string Vehicle, long At)> recent = new();

    internal static ModuleTransfer For(NetPeer peer) => Transfers.GetValue(peer, _ => new ModuleTransfer());

    private static void Prefix(AuthorizationProfile profile, NetworkPacket networkPacket)
    {
        if (!(networkPacket is InventoryItemArgs change) || profile?.NetPeer == null || !profile.IsAuthorized ||
            profile.InventoryItems?.Items == null) return;
        var id = change.IsAdded ? change.Item?.ItemId : change.ItemId;
        if (string.IsNullOrEmpty(id)) return;
        var changes = For(profile.NetPeer);
        changes.recent.Remove(id);
        if (change.IsAdded || !Server.Instance.Logices.Interact.List.TryGetValue(profile.UniqueId, out var vehicle)) return;
        var item = profile.InventoryItems.Items.Find(i => i?.ItemId == id);
        if (item != null) changes.Record(id, item.TechType, vehicle, Stopwatch.GetTimestamp());
    }

    internal void Record(string id, TechType type, string vehicle, long now)
    {
        if (recent.Count >= 8) recent.Clear();
        recent[id] = (type, vehicle, now);
    }

    internal bool Claim(VehicleUpgradeConsoleArgs request, long now)
    {
        if (!recent.TryGetValue(request.ItemId, out var move) || move.Vehicle != request.UniqueId ||
            move.Type != request.ModuleType || now < move.At || now - move.At > 5 * Stopwatch.Frequency) return false;
        return recent.Remove(request.ItemId);
    }
}
