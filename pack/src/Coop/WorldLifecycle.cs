using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Subnautica.API.Extensions;
using Subnautica.API.MonoBehaviours;
using Subnautica.Client.MonoBehaviours.Entity.Components;
using Subnautica.Network.Models.Storage.World.Childrens;
using UnityEngine;
using MultiplayerBuilder = Subnautica.Client.Multiplayer.Constructing.Builder;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class WorldLifecycle
{
    // BZ MP 3.0.5 constructs a private copy with new Material(original).
    // Its cleanup must release just that copy, leaving asset unloads alone.
    [HarmonyTranspiler]
    [HarmonyPatch(typeof(MultiplayerBuilder), nameof(MultiplayerBuilder.Destroy), typeof(string), typeof(bool), typeof(bool))]
    internal static IEnumerable<CodeInstruction> ReleasePreview(IEnumerable<CodeInstruction> instructions)
    {
        var preview = AccessTools.PropertyGetter(typeof(MultiplayerBuilder), nameof(MultiplayerBuilder.GhostStructureMaterial));
        var unload = AccessTools.Method(typeof(Resources), nameof(Resources.UnloadAsset));
        var destroy = AccessTools.Method(typeof(Object), nameof(Object.Destroy), new[] { typeof(Object) });
        bool fromPreview = false;
        foreach (var op in instructions)
        {
            if (fromPreview && op.Calls(unload)) op.operand = destroy;
            fromPreview = op.Calls(preview);
            yield return op;
        }
    }

    // Sleeping cells disable the parent, but their untouched resource nodes
    // are still locally active. BZ MP's ready-to-respawn coroutine would call
    // SetActive(true) synchronously from OnDisable. The parent will wake them.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(SpawnPointComponent), nameof(SpawnPointComponent.StartAutoRespawn))]
    private static bool NeedRespawn(SpawnPointComponent __instance)
    {
        var go = __instance.gameObject;
        return !go.activeSelf || go.activeInHierarchy || !DayNightCycle.main || !__instance.IsRespawnable();
    }

    // The vehicle record can reach EntityVisibility before its scene object
    // exists. The normal visibility pass will retry after the spawn completes.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(EntityVisibility), "ToggleChangeEntityPhysicsState")]
    private static bool PhysicsReady(WorldDynamicEntity __0) =>
        __0.GameObject || !__0.TechType.IsVehicle();

    // BZ MP supplies a target directly and clears the local forecast profile.
    // On exit its simulation block lifts before WeatherManager stops updating.
    // Keep blending the last target, but never ask an empty forecast for an ID.
    [HarmonyPrefix, HarmonyPriority(Priority.Last)]
    [HarmonyPatch(typeof(WeatherManager), "AdvanceSimulation")]
    private static bool Advance(WeatherManager __instance, WeatherEvent ___activeScriptedWeather) =>
        CanAdvance(__instance.weatherTimeline, __instance.GetCurrentWeatherProfile(), ___activeScriptedWeather != null);

    internal static bool CanAdvance(WeatherTimeline timeline, bool hasProfile, bool scripted)
    {
        if (scripted) return true; // the original method returns immediately
        if (timeline == null) return false;
        if (hasProfile) return true; // vanilla can create its next event
        timeline.CullExpiredNodes();
        return timeline.GetHeadNode() != null;
    }

    // LoadConstructions replaces the global root asynchronously. The streamer
    // remains ready during that gap, so LargeWorldEntity.Start can race it.
    // These callbacks run on Unity's main thread. A queued entity belongs to
    // one streamer and must never cross a reload or override a new parent.
    private sealed class Waiting
    {
        internal readonly CellManager Owner;
        internal readonly Dictionary<LargeWorldEntity, Transform> Entities = new();
        internal Waiting(CellManager owner) => Owner = owner;
    }
    private static readonly ConditionalWeakTable<LargeWorldStreamer, Waiting> Pending = new();

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CellManager), "RegisterGlobalEntity")]
    private static bool Register(CellManager __instance, GameObject __0, LargeWorldStreamer ___streamer)
    {
        if (!___streamer || !__0) return false;
        if (___streamer.globalRoot) return true;
        if (ReferenceEquals(___streamer.cellManager, __instance) &&
            __0.TryGetComponent<LargeWorldEntity>(out var entity))
            Pending.GetValue(___streamer, stream => new Waiting(stream.cellManager)).Entities[entity] = entity.transform.parent;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CellManager), nameof(CellManager.UnregisterEntity), typeof(LargeWorldEntity))]
    private static void Cancel(LargeWorldEntity __0, LargeWorldStreamer ___streamer)
    {
        if (__0 && ___streamer && Pending.TryGetValue(___streamer, out var waiting))
            waiting.Entities.Remove(__0);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(LargeWorldStreamer), "OnGlobalRootLoaded")]
    private static void Resume(LargeWorldStreamer __instance)
    {
        if (!__instance.globalRoot || !Pending.TryGetValue(__instance, out var waiting)) return;
        Pending.Remove(__instance);
        var cells = __instance.cellManager;
        if (cells == null || !ReferenceEquals(cells, waiting.Owner)) return;
        foreach (var pair in waiting.Entities)
        {
            var entity = pair.Key;
            if (entity && entity.cellLevel == LargeWorldEntity.CellLevel.Global &&
                ReferenceEquals(entity.transform.parent, pair.Value) && entity.gameObject != __instance.globalRoot)
                cells.RegisterEntity(entity);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(LargeWorldStreamer), nameof(LargeWorldStreamer.Deinitialize))]
    private static void Clear(LargeWorldStreamer __instance) => Pending.Remove(__instance);
}
