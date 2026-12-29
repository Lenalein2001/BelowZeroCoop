using HarmonyLib;
using Item = Subnautica.Network.Models.Metadata.StorageItem;

namespace BelowZeroMods;

// This pack always uses 1x1 in participating MP worlds. It is intentionally
// not a live toggle, since enlarging held items can overflow a full locker.
[HarmonyPatch]
internal static class CompactStorage
{
    [HarmonyPostfix, HarmonyPatch(typeof(TechData), nameof(TechData.GetItemSize))]
    private static void Size(ref Vector2int __result)
    {
        if (Runtime.Current == null) return;
        var resize = BepCompatibility.ResizeItem;
        if (resize != null) resize(ref __result);
        else __result = new Vector2int(1, 1);
    }

    // Existing saves contain a packed size per item. Ignore old dimensions
    // when evaluating capacity without rewriting every inventory on disk.
    [HarmonyPostfix, HarmonyPatch(typeof(Item), nameof(Item.GetSizeX))]
    private static void Width(ref byte __result) { if (Runtime.Current != null) __result = 1; }

    [HarmonyPostfix, HarmonyPatch(typeof(Item), nameof(Item.GetSizeY))]
    private static void Height(ref byte __result) { if (Runtime.Current != null) __result = 1; }
}
