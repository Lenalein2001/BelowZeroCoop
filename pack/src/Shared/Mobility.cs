using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class Mobility
{
    // Adjust propulsion for this physics tick only. The original motor applies
    // attached weight, afterburner, power and piloting conditions as usual.
    private struct MotorState
    {
        internal bool Applied;
        internal float Acceleration, Draw;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(SeaTruckMotor), "FixedUpdate")]
    private static void Drive(SeaTruckMotor __instance, out MotorState __state)
    {
        __state = default;
        var rules = Runtime.Current;
        if (rules == null || !__instance.IsPiloted() || !__instance.upgrades) return;
        var equipment = __instance.upgrades.modules;
        if (equipment == null) return;
        var boost = rules.Drive(equipment.GetCount(Modules.Drive1) > 0, equipment.GetCount(Modules.Drive2) > 0);
        bool regulator = equipment.GetCount(Modules.Regulator) > 0;
        if (boost == 1 && !regulator && rules[Key.MotorCost]==100) return;
        __state = new MotorState { Applied = true, Acceleration = __instance.acceleration, Draw = __instance.powerEfficiencyFactor };
        __instance.acceleration *= boost;
        __instance.powerEfficiencyFactor *= rules.Draw(boost, regulator);
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(SeaTruckMotor), "FixedUpdate")]
    private static void Restore(SeaTruckMotor __instance, MotorState __state)
    {
        if (!__state.Applied) return;
        __instance.acceleration = __state.Acceleration;
        __instance.powerEfficiencyFactor = __state.Draw;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Exosuit), "OnUpgradeModuleChange")]
    private static void JetModule(Exosuit __instance, TechType techType, ref bool ___jumpJetsUpgraded)
    {
        if (Runtime.Current != null && (techType == Modules.Jets || techType == TechType.ExosuitJetUpgradeModule))
            ___jumpJetsUpgraded = __instance.modules.GetCount(Modules.Jets) > 0 ||
                __instance.modules.GetCount(TechType.ExosuitJetUpgradeModule) > 0;
    }

    [HarmonyPrefix,HarmonyPatch(typeof(Vehicle),"ConsumeEngineEnergy")]
    private static void PrawnEngine(Vehicle __instance,ref float __0)
    {
        if(__instance is Exosuit) __0=GameplayTweaks.Scale(__0,Key.MotorCost,Runtime.Current);
    }

    internal static float SwimmingLimit(float initial,bool glide,Rules rules) =>
        GameplayTweaks.Scale(initial,glide ? Key.GlideSpeed : Key.SwimSpeed,rules);

    [HarmonyPostfix,HarmonyPatch(typeof(UnderwaterMotor),"AlterMaxSpeed")]
    private static void Swim(UnderwaterMotor __instance,ref float __result)
    {
        if(!Player.main || !__instance.playerController || __instance.playerController.player!=Player.main) return;
        __result=SwimmingLimit(__result,Player.main.motorMode==Player.MotorMode.Seaglide,Runtime.Current);
    }

    // Scale movement input only. Leave jumps, sliding, wind and fall speeds to BZ.
    [HarmonyPrefix,HarmonyPatch(typeof(GroundMotor),"ApplyInputVelocityChange")]
    private static void Walk(GroundMotor __instance,bool ___underWater,out float __state)
    {
        __state=__instance.forwardMaxSpeed;
        if(!___underWater && Player.main && __instance.playerController && __instance.playerController.player==Player.main)
            __instance.forwardMaxSpeed=GameplayTweaks.Scale(__state,Key.WalkSpeed,Runtime.Current);
    }

    [HarmonyFinalizer,HarmonyPatch(typeof(GroundMotor),"ApplyInputVelocityChange")]
    private static void WalkEnd(GroundMotor __instance,float __state) => __instance.forwardMaxSpeed=__state;

    [HarmonyPrefix, HarmonyPatch(typeof(Exosuit), nameof(Exosuit.Update))]
    private static void BeforeJets(float ___thrustPower, out float __state) => __state = ___thrustPower;

    [HarmonyPostfix, HarmonyPatch(typeof(Exosuit), nameof(Exosuit.Update))]
    private static void Jets(Exosuit __instance, float __state, ref float ___thrustPower)
    {
        var rules = Runtime.Current;
        if (rules != null && ___thrustPower < __state && __instance.modules?.GetCount(Modules.Jets) > 0)
            ___thrustPower = rules.JetPower(__state, ___thrustPower);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Exosuit), "OverrideAcceleration")]
    private static void Stride(Exosuit __instance, ref Vector3 __0)
    {
        var rules = Runtime.Current;
        if (rules == null) return;
        int stride = __instance.modules?.GetCount(Modules.Stride) > 0 ? rules[Key.Stride] : 100;
        float multiplier = System.Math.Max(stride,rules[Key.PrawnSpeed]) / 100f;
        __0.x *= multiplier;
        __0.z *= multiplier;
    }
}
