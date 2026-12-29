using System;
using System.Collections.Generic;
using Subnautica.API.Enums;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Models.Storage.World.Childrens;
using Subnautica.Network.Models.WorldEntity.DynamicEntityComponents.Shared;
using Subnautica.Server.Core;
using Models = Subnautica.Network.Models.WorldEntity.DynamicEntityComponents;
using Metadata = Subnautica.Network.Models.Metadata;

namespace BelowZeroMods;

internal static class DockUnload
{
    internal static void Poll(Server host, Rules rules)
    {
        if (!Transport.IsHost || rules?[Key.Unload] != 1) return;
        var units = host.Storages.Construction.Storage.Constructions.Values;
        var world = host.Storages.World;
        bool Busy(string id)
        {
            if (string.IsNullOrEmpty(id) || host.Logices.Interact.IsBlocked(id)) return true;
            // MoonpoolProcessor clears the driver's VehicleId but leaves
            // IsUsingByPlayer set on the embedded vehicle until undocking.
            foreach (var player in host.Players.Values)
                if (player.VehicleId == id || player.InteriorId == id) return true;
            return false;
        }
        foreach (var bay in units)
        {
            if (bay?.Component is not Metadata.BaseMoonpool pool ||
                !(host.Logices.World.GetServerTimeAsDouble() - pool.DockingStartTime >= 8)) continue;
            Sweep(bay, units, world.Storage.SeaTruckConnections, world.GetDynamicEntity, rules[Key.SortRange],
                Busy, host.Logices.Storage, packet => Server.SendPacketToAllClient(packet, true));
        }
    }

    // Only the expansion keeps the tail. BZ MP stores each connection as
    // rear ID -> front ID, with the cabin itself removed from DynamicEntities.
    internal static bool Sweep(ConstructionItem bay, IEnumerable<ConstructionItem> units,
        IEnumerable<KeyValuePair<string, string>> links, Func<string, WorldDynamicEntity> lookup,
        int range, Func<string, bool> busy, Subnautica.Server.Logic.Storage storage, Action<NetworkPacket> send)
    {
        if (bay?.Component is not Metadata.BaseMoonpool pool || !bay.IsConstructed() ||
            string.IsNullOrEmpty(bay.BaseId) || string.IsNullOrEmpty(bay.UniqueId) || bay.PlacePosition == null ||
            !pool.IsDocked || pool.IsUndocking || pool.IsDocking || pool.IsCustomizerOpening || busy(bay.UniqueId) ||
            pool.Vehicle == null || string.IsNullOrEmpty(pool.VehicleId) || pool.Vehicle.UniqueId != pool.VehicleId ||
            busy(pool.VehicleId) || lookup(pool.VehicleId) != null) return false;

        bool Move(string id, TechType kind, Metadata.StorageContainer cargo) =>
            Transfer(bay, units, id, kind, cargo, range, busy, storage, send);

        if (bay.TechType == TechType.BaseMoonpool && pool.Vehicle.TechType == TechType.Exosuit &&
            pool.Vehicle.Component is Models.Exosuit suit)
            return Move(pool.VehicleId, TechType.Exosuit, suit.StorageContainer);

        if (bay.TechType != TechType.BaseMoonpoolExpansion || pool.Vehicle.TechType != TechType.SeaTruck ||
            pool.Vehicle.Component is not Models.SeaTruck || string.IsNullOrEmpty(pool.ExpansionManager?.TailId)) return false;

        var rear = new Dictionary<string, string>();
        foreach (var link in links)
        {
            if (string.IsNullOrEmpty(link.Value) || string.IsNullOrEmpty(link.Key)) return false;
            rear[link.Value] = rear.ContainsKey(link.Value) ? null : link.Key;
        }
        // Validate the entire chain before the first mutation. Native storage
        // removal addresses a locker by ID, never by module index or proximity.
        var sources = new List<(string Id, TechType Kind, Metadata.StorageContainer Cargo)>();
        var seen = new HashSet<string> { pool.VehicleId };
        string front = pool.VehicleId;
        while (rear.TryGetValue(front, out var id))
        {
            if (string.IsNullOrEmpty(id) || !seen.Add(id) || busy(id) ||
                (front == pool.VehicleId && id != pool.ExpansionManager.TailId)) return false;
            var module = lookup(id);
            if (module == null || module.UniqueId != id || module.ParentId != front || module.IsUsingByPlayer ||
                module.Component == null) return false;
            front = id;
            if (module.TechType == TechType.SeaTruckDockingModule &&
                module.Component is Models.SeaTruckDockingModule { Vehicle: { TechType: TechType.Exosuit } prawn } &&
                prawn.Component is Models.Exosuit cargo && !string.IsNullOrEmpty(prawn.UniqueId) &&
                lookup(prawn.UniqueId) == null)
            {
                if (!seen.Add(prawn.UniqueId)) return false;
                sources.Add((prawn.UniqueId, TechType.Exosuit, cargo.StorageContainer));
            }

            var bins = module.TechType switch
            {
                TechType.SeaTruckStorageModule => (module.Component as Models.SeaTruckStorageModule)?.Lockers,
                TechType.SeaTruckFabricatorModule => (module.Component as Models.SeaTruckFabricatorModule)?.Lockers,
                _ => null
            };
            if (bins == null) continue;
            foreach (var bin in bins)
            {
                if (bin?.StorageContainer == null) continue;
                if (string.IsNullOrEmpty(bin.UniqueId) || !seen.Add(bin.UniqueId)) return false;
                sources.Add((bin.UniqueId, module.TechType, bin.StorageContainer));
            }
        }
        var serials = new HashSet<string>();
        foreach (var source in sources)
            if (source.Cargo?.Items != null)
                foreach (var item in source.Cargo.Items)
                    if (item != null && !string.IsNullOrEmpty(item.ItemId) && !serials.Add(item.ItemId)) return false;
        foreach (var source in sources)
            if (Move(source.Id, source.Kind, source.Cargo)) return true;
        return false;
    }

    private static bool Transfer(ConstructionItem bay, IEnumerable<ConstructionItem> units, string id, TechType kind,
        Metadata.StorageContainer cargo, int range, Func<string, bool> busy, Subnautica.Server.Logic.Storage storage,
        Action<NetworkPacket> send)
    {
        if (cargo?.Items == null || cargo.Size == 0 || busy(id) ||
            cargo.Sign?.Text?.TrimEnd(' ', '\u200B').EndsWith("*", StringComparison.Ordinal) == true) return false;
        int mask = kind == TechType.Exosuit ? 1 : 2;
        var candidates = new List<(ConstructionItem Unit, float Distance)>();
        foreach (var unit in units)
        {
            if (unit?.TechType != TechType.SmallLocker || !unit.IsConstructed() || unit.BaseId != bay.BaseId ||
                string.IsNullOrEmpty(unit.UniqueId) || unit.UniqueId == id || unit.UniqueId == bay.UniqueId ||
                unit.PlacePosition == null || unit.Component is not Metadata.StorageContainer bin || bin.Items == null ||
                !LockerCapacity.Expanded(bin) || (AutoSort.IsUnloader(bin.Sign?.Text) & mask) == 0) continue;
            float distance = bay.PlacePosition.Distance(unit.PlacePosition);
            if (distance <= range * range && !busy(unit.UniqueId)) candidates.Add((unit, distance));
        }
        if (candidates.Count == 0) return false;
        candidates.Sort((left, right) => left.Distance.CompareTo(right.Distance));
        for (int i = 0; i < cargo.Items.Count; i++)
        {
            var item = cargo.Items[i];
            if (item == null || !SmallPorts.Material(item.TechType) || string.IsNullOrWhiteSpace(item.ItemId) ||
                item.GetSizeX() == 0 || item.GetSizeY() == 0 ||
                cargo.Items.FindLastIndex(other => other?.ItemId == item.ItemId) != i ||
                cargo.Items.FindIndex(other => other?.ItemId == item.ItemId) != i) continue;
            var target = candidates.Find(candidate =>
                ((Metadata.StorageContainer)candidate.Unit.Component).HasRoomFor(item)).Unit;
            if (target == null) continue;
            foreach (var unit in units)
                if (unit?.Component is Metadata.StorageContainer existing && existing.Items != null &&
                    existing.IsItemExists(item.ItemId)) return false;
            var pickup = WorldPickupItem.Create(item, PickupSourceType.StorageContainer);
            NetworkPacket debit = kind switch
            {
                TechType.Exosuit => new ExosuitStorageArgs { UniqueId = id, WorldPickupItem = pickup },
                TechType.SeaTruckStorageModule => new SeaTruckStorageModuleArgs { UniqueId = id, WorldPickupItem = pickup },
                TechType.SeaTruckFabricatorModule => new SeaTruckFabricatorModuleArgs { UniqueId = id, WorldPickupItem = pickup },
                _ => null
            };
            var credit = SortBulkHost.Packet(target, pickup, true);
            // ReliableOrdered is per channel. Vehicle packets default to 0
            // and construction to 1, so a credit could otherwise overtake its debit.
            if (debit == null) return false;
            debit.ChannelId = credit.ChannelId;
            debit.ChannelType = credit.ChannelType;
            if (!storage.TryPickupItem(pickup, (Metadata.StorageContainer)target.Component, cargo)) return false;
            // The native vehicle processors use the vehicle ID for Prawn cargo
            // and the individual locker ID for truck cargo. Owner 0 grants no inventory.
            send(debit);
            send(credit);
            return true;
        }
        return false;
    }
}
