using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class VortexSurvival
{
    internal static float Gain(float amount, Rules rules) =>
        rules!=null && amount>0 ? amount*rules[Key.ColdRate]/100f : amount;

    [HarmonyPrefix,HarmonyPatch(typeof(BodyTemperature),"AddCold")]
    private static void Cold(ref float __0)
    {
        if(VortexPolicy.Available(Key.ColdRate))__0=Gain(__0,Runtime.Current);
    }

    // Leave the native ignition ramp, wind, charge and burn-out behavior alone.
    [HarmonyPostfix,HarmonyPatch(typeof(Flare),"UpdateLight")]
    private static void Steady(Light ___light,float ___originalIntensity,float ___originalrange,float ___flareActivateTime)
    {
        if(!VortexPolicy.On(Key.FlareSteady) || !___light || !DayNightCycle.main ||
            DayNightCycle.main.timePassed-___flareActivateTime<.43d)return;
        ___light.intensity=___originalIntensity*.72f;
        ___light.range=___originalrange*.65f;
    }
}
