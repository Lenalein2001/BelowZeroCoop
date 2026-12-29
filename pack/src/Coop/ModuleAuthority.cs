using System;
using System.Collections.Generic;
using HarmonyLib;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.WorldEntity.DynamicEntityComponents.Shared;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Vehicle;
using Models = Subnautica.Network.Models.WorldEntity.DynamicEntityComponents;

namespace BelowZeroMods;

// Keep the native equipment events, save format and server broadcasts. Validate
// requests before the original processor parses the number and indexes its list.
[HarmonyPatch(typeof(UpgradeConsoleProcessor), nameof(UpgradeConsoleProcessor.OnExecute))]
internal static class ModuleAuthority
{
    private static bool Prefix(AuthorizationProfile profile, NetworkPacket networkPacket)
    {
        if (!(networkPacket is VehicleUpgradeConsoleArgs request) || !profile.IsAuthorized ||
            string.IsNullOrEmpty(request.UniqueId)) return false;
        if (request.IsOpening) return true;
        var server = Server.Instance;
        if (server == null || !server.Logices.Interact.IsBlockedByPlayer(profile.UniqueId, request.UniqueId)) return false;
        var vehicle = server.Storages.World.GetVehicle(request.UniqueId);
        if (vehicle?.Component == null || profile.NetPeer == null) return false;
        if (vehicle.TechType == TechType.Hoverbike) return request.SlotId == "HoverbikeModule1" && Modules.Lookup(request.ModuleType) == null;
        if (vehicle.TechType == TechType.SeaTruck)
            return Validate(vehicle.Component.GetComponent<Models.SeaTruck>()?.Modules, Slots.Truck, request, ModuleTransfer.For(profile.NetPeer));
        if (vehicle.TechType == TechType.Exosuit)
            return Validate(vehicle.Component.GetComponent<Models.Exosuit>()?.Modules, Slots.Suit, request, ModuleTransfer.For(profile.NetPeer));
        return false;
    }

    internal static bool Validate(List<UpgradeConsoleItem> list, string[] slots, VehicleUpgradeConsoleArgs request, ModuleTransfer moves)
    {
        int index = Array.IndexOf(slots, request.SlotId);
        if (list == null || index < 0 || string.IsNullOrEmpty(request.ItemId) || string.IsNullOrEmpty(request.UniqueId)) return false;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        var current = index < list.Count ? list[index] : null;
        if (!request.IsAdding)
        {
            if (current == null || current.ModuleType == TechType.None || current.ItemId != request.ItemId) return false;
            moves.Record(current.ItemId, current.ModuleType, request.UniqueId, now);
            return true;
        }
        if ((current != null && current.ModuleType != TechType.None) ||
            request.ModuleType == TechType.None || !Slots.Allowed(request.SlotId, request.ModuleType)) return false;
        foreach (var item in list)
            if (item != null && (item.ItemId == request.ItemId ||
                (item.ModuleType == request.ModuleType && Modules.Lookup(item.ModuleType) != null))) return false;
        bool transferred = moves.Claim(request, now);
        if (!transferred && (Slots.Extra(request.SlotId) || Modules.Lookup(request.ModuleType) != null)) return false;
        while (list.Count <= index) list.Add(new UpgradeConsoleItem());
        if (list[index] == null) list[index] = new UpgradeConsoleItem();
        return true;
    }
}
