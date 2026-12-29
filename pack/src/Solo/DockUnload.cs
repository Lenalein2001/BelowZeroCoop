using System.Collections.Generic;
using UnityEngine;

namespace BelowZeroMods;

internal static class DockUnload
{
    internal static void Tick(Rules rules, List<StorageContainer> inputs)
    {
        if (rules?[Key.Unload] != 1 || LockerEditor.Visible || !Inventory.main || Inventory.main.GetUsedStorageCount() != 0 ||
            ItemDragManager.isDragging) return;
        int range = rules[Key.SortRange];
        foreach (var bin in inputs)
        {
            if (!bin || bin.storageLabel != LockerCapacity.Title || !AutoSort.Available(bin) || bin.GetOpen() ||
                bin.container.tr.parent.GetComponent<Constructable>().techType != TechType.SmallLocker) continue;
            int mode = AutoSort.IsUnloader(AutoSort.Label(bin));
            if (mode == 0) continue;
            var habitat = bin.GetComponentInParent<Base>();
            if (!habitat) continue;
            foreach (var bay in habitat.GetComponentsInChildren<VehicleDockingBay>())
            {
                if (!bay.isActiveAndEnabled || bay.GetComponentInParent<Base>() != habitat ||
                    !((bay.transform.position - bin.transform.position).sqrMagnitude <= range * range)) continue;
                var dock = bay.GetDockedObject();
                if (!dock || !dock.isDocked || dock.isInTransition || dock.GetPlayer()) continue;
                if (dock.vehicle is Exosuit suit && (mode & 1) != 0 && Move(suit.storageContainer, bin.container)) break;

                // MoonpoolExpansionManager disconnects the front coupling
                // on docking. GetTruckChain on the cab alone misses the tail.
                var manager = bay.expansionManager;
                if (!manager || !manager.moduleConnection || !manager.moduleConnection.isActiveAndEnabled ||
                    !dock.truckSegment || manager.GetDockedHead() != dock.truckSegment ||
                    !manager.GetDockedTail() || dock.truckSegment.GetPlayer()) continue;
                if (Truck(manager.GetDockedTail(), bin.container, mode)) break;
            }
        }
    }

    private static bool Truck(SeaTruckSegment tail, ItemsContainer target, int mode)
    {
        var chain = new List<SeaTruckSegment>();
        tail.GetTruckChain(chain);
        foreach (var segment in chain)
            if (!segment || segment.GetPlayer() || (segment.motor && segment.motor.IsPiloted())) return false;
        foreach (var segment in chain)
        {
            var type = CraftData.GetTechType(segment.gameObject);
            if ((mode & 1) != 0 && type == TechType.SeaTruckDockingModule)
            {
                var socket = segment.GetComponentInChildren<SeaTruckDockingBay>();
                if (!socket || !socket.dockingPosition) continue;
                var prawn = socket.dockingPosition.GetComponentInChildren<Dockable>();
                if (prawn && prawn.isDocked && !prawn.isInTransition && !prawn.GetPlayer() &&
                    prawn.vehicle is Exosuit suit && Move(suit.storageContainer, target)) return true;
            }
            if ((mode & 2) == 0 || type is not (TechType.SeaTruckStorageModule or TechType.SeaTruckFabricatorModule)) continue;
            foreach (var locker in segment.GetComponentsInChildren<StorageContainer>(true))
                if (locker.GetComponentInParent<SeaTruckSegment>() == segment && Move(locker, target)) return true;
        }
        return false;
    }

    private static bool Move(StorageContainer source, ItemsContainer target)
    {
        if (!source || source.GetOpen() || source.container == null || source.container == target ||
            AutoSort.Label(source)?.TrimEnd(' ', '\u200B').EndsWith("*", System.StringComparison.Ordinal) == true) return false;
        foreach (var entry in source.container)
        {
            if (entry == null || !entry.item || entry.container != source.container || !entry.isEnabled ||
                !SmallPorts.Material(entry.techType) || entry.item.GetTechType() != entry.techType || !entry.CanDrag(false) ||
                target.Contains(entry.item) || !target.HasRoomFor(entry.item) ||
                !((IItemsContainer)target).AllowedToAdd(entry.item, false)) continue;
            // Native AddItem checks removal permission and reuses the same InventoryItem.
            return ((IItemsContainer)target).AddItem(entry);
        }
        return false;
    }
}
