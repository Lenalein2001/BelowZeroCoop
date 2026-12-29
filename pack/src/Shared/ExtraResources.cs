using System;
using HarmonyLib;
using UWE;
using Math=System.Math;
#if COOP
using Streamer=Subnautica.API.Features.NetworkUtility.WorldStreamer;
using Subnautica.Network.Models.WorldStreamer;
#endif

namespace BelowZeroMods;

// A roll is restricted to resources already present in this biome and slot.
// Leave the game's first choice, fixed spawns and all creature slots alone.
[HarmonyPatch]
internal static class ExtraResources
{
    internal static bool Mineral(TechType type) => type is TechType.Titanium or TechType.Copper or TechType.Gold or
        TechType.Silver or TechType.Lead or TechType.Quartz or TechType.Lithium or TechType.Salt or TechType.Nickel or
        TechType.Sulphur or TechType.AluminumOxide or TechType.Kyanite or TechType.Magnetite or TechType.UraniniteCrystal or TechType.Diamond;

    internal static bool Resource(TechType type) => Mineral(type) || type is TechType.LimestoneChunk
        or TechType.BreakableGold or TechType.BreakableLead or TechType.BreakableSilver;

    internal static bool Empty(EntitySlot.Filler first,float density,bool creature,Rules rules) =>
        rules!=null && rules[Key.ResourceRolls]>0 && !creature && density>0 && !float.IsInfinity(density) &&
        first.count<=0 && string.IsNullOrEmpty(first.classId);

    // Independent chances for the empty part of the distribution. A mineral
    // may occupy at most one slot. Scans never call the game's fragment picker.
    internal static bool Chance(float probability,float density,int rolls,float random)
    {
        if(!(probability>0) || !(density>0) || rolls<1 || !(random>=0 && random<1)) return false;
        return random < 1-Math.Pow(1-Math.Min(1,probability/density),rolls);
    }

    private static void TryFill(ref EntitySlot.Filler first,LootDistributionData distribution,BiomeType biome,
        float density,int rolls,Func<EntitySlot.Type,bool> allowed)
    {
        if(distribution==null || !distribution.GetBiomeLoot(biome,out var loot) || loot?.prefabs==null) return;
        float weight=0;
        string pick=null;
        foreach(var prefab in loot.prefabs)
        {
            if(prefab==null || !(prefab.probability>0) || string.IsNullOrEmpty(prefab.classId) ||
                !distribution.srcDistribution.ContainsKey(prefab.classId) ||
                !WorldEntityDatabase.TryGetInfo(prefab.classId,out var info) || !Resource(info.techType) || !allowed(info.slotType)) continue;
            weight+=prefab.probability;
            if(pick==null || UnityEngine.Random.value*weight<prefab.probability) pick=prefab.classId;
        }
        if(pick!=null && Chance(weight,density,rolls,UnityEngine.Random.value))
            first=new EntitySlot.Filler { classId=pick,count=1 };
    }

#if COOP
    private static readonly Func<Streamer,LootDistributionData> Loot=AccessTools.MethodDelegate<Func<Streamer,LootDistributionData>>(
        AccessTools.PropertyGetter(typeof(Streamer),"LootDistribution"));
    [HarmonyPostfix,HarmonyPatch(typeof(Streamer),"GetPrefabForSlot")]
    private static void Host(Streamer __instance,ZeroSpawnPoint __0,ref EntitySlot.Filler __result)
    {
        if(!Transport.IsHost || __0==null) return;
        var rules=Runtime.Current;
        if(!Empty(__result,__0.Density,EntitySlotData.IsCreatureSlot(__0.SlotType),rules)) return;
        TryFill(ref __result,Loot(__instance),__0.BiomeType,__0.Density,rules[Key.ResourceRolls],__0.IsTypeAllowed);
    }
#else
    private static readonly AccessTools.FieldRef<CSVEntitySpawner,LootDistributionData> Loot=
        AccessTools.FieldRefAccess<CSVEntitySpawner,LootDistributionData>("lootDistribution");
    [HarmonyPostfix,HarmonyPatch(typeof(CellManager),"GetPrefabForSlot",typeof(IEntitySlot))]
    private static void Solo(CellManager __instance,IEntitySlot __0,ref EntitySlot.Filler __result)
    {
        var rules=Runtime.Current;
        if(__0==null || __instance.spawner is not CSVEntitySpawner native ||
            !Empty(__result,__0.GetDensity(),__0.IsCreatureSlot(),rules)) return;
        TryFill(ref __result,Loot(native),__0.GetBiomeType(),__0.GetDensity(),rules[Key.ResourceRolls],__0.IsTypeAllowed);
    }
#endif
}
