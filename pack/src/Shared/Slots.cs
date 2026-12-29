using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class Slots
{
    // BZ MP persists modules at indices 0..3, then the two Prawn arms at
    // 4 and 5. Its own get-slot and parse-slot methods agree on 7 and 8.
    internal static readonly string[] Truck = { "SeaTruckModule1", "SeaTruckModule2", "SeaTruckModule3",
        "SeaTruckModule4", "SeaTruckModule5", "SeaTruckModule6" };
    internal static readonly string[] Suit = { "ExosuitModule1", "ExosuitModule2", "ExosuitModule3",
        "ExosuitModule4", "ExosuitArmLeft", "ExosuitArmRight", "ExosuitModule7", "ExosuitModule8" };

    internal static void Register()
    {
        Extend(typeof(SeaTruckUpgrades), "slotIDs", Truck, EquipmentType.SeaTruckModule);
        Extend(typeof(Exosuit), "_slotIDs", Suit, EquipmentType.ExosuitModule);
    }

    private static void Extend(Type type, string field, string[] ids, EquipmentType kind)
    {
        var info = AccessTools.Field(type, field);
        var original = (string[])info.GetValue(null);
        var extra = ids.Skip(ids.Length - 2).ToArray();
        if (extra.All(id => Array.IndexOf(original, id) >= 0)) return;
        if (original.Length != ids.Length - 2 || original.Except(ids).Any() ||
            extra.Any(Equipment.slotMapping.ContainsKey)) throw new InvalidOperationException("Incompatible slots on " + type.Name);
        info.SetValue(null, original.Concat(extra).ToArray());
        foreach (var id in extra) Equipment.slotMapping.Add(id, kind);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(uGUI_Equipment), "Awake")]
    private static void AddWidgets(uGUI_Equipment __instance)
    {
        var originals = __instance.GetComponentsInChildren<uGUI_EquipmentSlot>(true);
        AddPair(originals, Truck);
        AddPair(originals, Suit);
    }

    private static void AddPair(uGUI_EquipmentSlot[] originals, string[] ids)
    {
        for (int row = 0; row < 2; ++row)
        {
            string target = ids[ids.Length - 2 + row];
            if (originals.Any(s => s.slot == target)) continue;
            var left = originals.FirstOrDefault(s => s.slot == ids[2 * row]);
            var right = originals.FirstOrDefault(s => s.slot == ids[2 * row + 1]);
            if (!left || !right || left.transform.parent != right.transform.parent) continue;
            var copy = UnityEngine.Object.Instantiate(left, left.transform.parent, false);
            copy.slot = copy.name = target;
            copy.rectTransform.anchoredPosition = (left.rectTransform.anchoredPosition + right.rectTransform.anchoredPosition) / 2;
        }
    }

    internal static bool Extra(string id) =>
        id == Truck[4] || id == Truck[5] || id == Suit[6] || id == Suit[7];

    internal static bool Allowed(string id, TechType item)
    {
        var slot = Equipment.GetSlotType(id);
        if (!Equipment.IsCompatible(TechData.GetEquipmentType(item), slot)) return false;
        // Passive slots do not need extra numbered hotkeys. The MP storage
        // dimensions use one decimal digit per axis. Keep the four cargo limit.
        return !Extra(id) || (TechData.GetSlotType(item) == QuickSlotType.Passive && item != TechType.VehicleStorageModule);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Equipment), nameof(Equipment.AllowedToAdd), typeof(string), typeof(Pickupable), typeof(bool))]
    private static void Check(Equipment __instance, string __0, Pickupable __1, bool __2, ref bool __result)
    {
        if (!__result || !__1) return;
        var item = __1.GetTechType();
        if (Extra(__0) && (Runtime.Current == null || !Allowed(__0, item)))
        {
            if (__2) ErrorMessage.AddMessage("This slot takes passive upgrades except cargo modules.");
            __result = false;
        }
        string previous = string.Empty;
        if (Modules.Lookup(item) != null && (Runtime.Current == null ||
            (__instance.GetCount(item) > 0 && !__instance.GetItemSlot(__1, ref previous))))
        {
            if (__2) ErrorMessage.AddMessage("That upgrade is already installed.");
            __result = false;
        }
    }
}
