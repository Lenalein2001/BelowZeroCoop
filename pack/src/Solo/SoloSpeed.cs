using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace BelowZeroMods;

// Sea Truck Speed Mod BZ 2.2.2 changes drag on Start and charges an additional
// power cost on FixedUpdate. Preserve both unless a craftable drive takes over.
[HarmonyPatch]
internal static class SoloSpeed
{
    internal const string PluginId = "com.mroshaw.seatruckspeedmodbz";
    private sealed class Stock { internal float Drag; }
    private static readonly ConditionalWeakTable<SeaTruckMotor, Stock> Meters = new();
    private static bool enabled;

    internal static void Attach(Harmony harmony, Assembly speedMod)
    {
        var type = speedMod.GetType("DaftAppleGames.SeaTruckSpeedMod_BZ.Patches.SeaTruckMotorPatches+SeaTruckMotorPatch", true);
        harmony.Patch(AccessTools.Method(type, "FixedUpdate_Postfix"),
            prefix: new HarmonyMethod(typeof(SoloSpeed), nameof(OriginalDrain)));
        enabled = true;
    }

    private static bool DriveInstalled(SeaTruckMotor motor)
    {
        var gear = motor.upgrades ? motor.upgrades.modules : null;
        return gear != null && (gear.GetCount(Modules.Drive1) > 0 || gear.GetCount(Modules.Drive2) > 0);
    }

    private static bool OriginalDrain(SeaTruckMotor __0) => !enabled || !DriveInstalled(__0);

    [HarmonyPrefix, HarmonyPatch(typeof(SeaTruckMotor), "Start")]
    private static void Remember(SeaTruckMotor __instance)
    {
        if (enabled) Meters.GetValue(__instance, truck => new Stock { Drag = truck.pilotingDrag });
    }

    [HarmonyPrefix, HarmonyPatch(typeof(SeaTruckMotor), "UpdateDrag")]
    private static void UseStock(SeaTruckMotor __instance, out float? __state)
    {
        __state = null;
        if (!enabled || !Meters.TryGetValue(__instance, out var stock) || !DriveInstalled(__instance)) return;
        __state = __instance.pilotingDrag;
        __instance.pilotingDrag = stock.Drag;
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(SeaTruckMotor), "UpdateDrag")]
    private static void Restore(SeaTruckMotor __instance, float? __state)
    {
        if (__state.HasValue) __instance.pilotingDrag = __state.Value;
    }
}
