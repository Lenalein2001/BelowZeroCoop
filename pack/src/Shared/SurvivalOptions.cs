using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class SurvivalOptions
{
    internal static float Duration(float seconds,Rules rules) =>
        rules==null || !(seconds>0) ? seconds : Math.Max(.9f,seconds*100f/rules[Key.CraftSpeed]);

#if !COOP
    [HarmonyPrefix,HarmonyPatch(typeof(Crafter),"Craft")]
    private static void Speed(Crafter __instance,ref float __1)
    {
        if(__instance is GhostCrafter craft && craft.craftTree==CraftTree.Type.Fabricator)
            __1=Duration(__1,Runtime.Current);
    }
#endif

    internal static bool Blocked(Rules rules,Key key,bool swimming) => swimming && rules?[key]==0;
    internal static float MedkitAmount() => Runtime.Current?[Key.Medkit] ?? 50;

    [HarmonyTranspiler,HarmonyPatch(typeof(Survival),nameof(Survival.Use))]
    private static IEnumerable<CodeInstruction> Medkit(IEnumerable<CodeInstruction> input)
    {
        int found=0;
        foreach(var instruction in input)
        {
            if(instruction.opcode==OpCodes.Ldc_R4 && instruction.operand is float value && value==50f)
            {
                instruction.opcode=OpCodes.Call;
                instruction.operand=AccessTools.Method(typeof(SurvivalOptions),nameof(MedkitAmount));
                ++found;
            }
            yield return instruction;
        }
        if(found!=1) throw new InvalidOperationException("Unexpected first aid kit healing value.");
    }

    private static bool InWater() => Player.main && Player.main.IsUnderwater() && !Player.main.GetVehicle() && !Player.main.IsInside();

    [HarmonyPrefix,HarmonyPatch(typeof(Survival),nameof(Survival.Use))]
    private static bool Use(GameObject __0)
    {
        if(!__0 || !Blocked(Runtime.Current,Key.UnderwaterHealing,InWater()) || CraftData.GetTechType(__0)!=TechType.FirstAidKit)
            return true;
        Notices.Enqueue("Surface before using first aid.");
        return false;
    }

    [HarmonyPrefix,HarmonyPatch(typeof(Survival),nameof(Survival.Eat))]
    private static bool BeforeMeal(GameObject __0,out bool __state)
    {
        __state=false;
        if(!__0) return true;
        if(Blocked(Runtime.Current,Key.UnderwaterEating,InWater()))
        {
            Notices.Enqueue("Surface before eating or drinking.");
            return false;
        }
        __state=Runtime.Current?[Key.HealOnEat]>0 && __0.TryGetComponent<Eatable>(out var meal) &&
            meal.removeOnUse && meal.GetFoodValue()>0 && !meal.IsRotten();
        return true;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(Survival),nameof(Survival.Eat))]
    private static void AfterMeal(bool __result,bool __state)
    {
        if (__state && __result && Player.main && Player.main.IsAlive())
            Player.main.GetComponent<LiveMixin>().AddHealth(Runtime.Current?[Key.HealOnEat] ?? 0);
    }

    [HarmonyPostfix,HarmonyPatch(typeof(Eatable),nameof(Eatable.GetDecayValue))]
    private static void Decay(ref float __result) => __result=GameplayTweaks.Scale(__result,Key.FoodDecay,Runtime.Current);

    [HarmonyPrefix,HarmonyPatch(typeof(LiveMixin),nameof(LiveMixin.TakeDamage))]
    private static void PlayerDamage(LiveMixin __instance,ref float __0)
    {
        if (Runtime.Current?[Key.SuitDamage] is int percent && percent!=100 && Player.main &&
            __instance.gameObject==Player.main.gameObject && __0>0)
            __0*=percent*.01f;
    }

    [HarmonyPrefix,HarmonyPatch(typeof(EnergyMixin),nameof(EnergyMixin.ConsumeEnergy))]
    private static bool Consume(EnergyMixin __instance,ref float __0,ref bool __result)
    {
        var rules=Runtime.Current;
        if(rules==null || __0<=0 || !__instance.TryGetComponent<PlayerTool>(out var tool)) return true;
        bool free=rules[Key.BuilderInside]==0 && tool is BuilderTool && Player.main &&
            Player.main.GetCurrentSub() && Player.main.GetCurrentSub().isBase && Player.main.IsInside();
        if(!free && rules[Key.ToolCost]==100) return true;
        __0*=free ? 0f : rules[Key.ToolCost]*.01f;
        if(__0!=0) return true;
        __result=true;
        return false;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(Survival),nameof(Survival.UpdateStats))]
    private static void Starvation(ref float __result) =>
        __result=GameplayTweaks.Scale(__result,Key.Starvation,Runtime.Current);

    [HarmonyPrefix,HarmonyPriority(Priority.First),HarmonyPatch(typeof(Knife),nameof(Knife.OnToolUseAnim))]
    private static void KnifeStart(Knife __instance,out (float Reach,float Power) __state)
    {
        __state=(__instance.attackDist,__instance.damage);
        var rules=Runtime.Current;
        __instance.attackDist=GameplayTweaks.Scale(__state.Reach,Key.KnifeReach,rules);
        __instance.damage=GameplayTweaks.Scale(__state.Power,Key.KnifeDamage,rules);
    }

    [HarmonyFinalizer,HarmonyPatch(typeof(Knife),nameof(Knife.OnToolUseAnim))]
    private static void KnifeEnd(Knife __instance,(float Reach,float Power) __state)
    {
        __instance.attackDist=__state.Reach;
        __instance.damage=__state.Power;
    }

    [HarmonyPrefix,HarmonyPriority(Priority.First),HarmonyPatch(typeof(Pickupable),nameof(Pickupable.OnHandClick))]
    private static bool Grab(Pickupable __instance)
    {
        if(Runtime.Current?[Key.BareFish]!=0 || !__instance.GetComponent<Creature>() || !__instance.GetComponent<Eatable>() ||
            !__instance.TryGetComponent<LiveMixin>(out var health) || !health.IsAlive() || (Player.main && Player.main.GetVehicle())) return true;
        Notices.Enqueue("Use a tool to catch live fish.");
        return false;
    }

    [HarmonyPrefix,HarmonyPriority(Priority.First),HarmonyPatch(typeof(BreakableResource),nameof(BreakableResource.OnHandClick))]
    private static bool Break()
    {
        if(Runtime.Current?[Key.BareOutcrop]!=0 || (Player.main && Player.main.GetVehicle())) return true;
        Notices.Enqueue("Use a tool to break the outcrop.");
        return false;
    }
}
