using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using Subnautica.Client.Synchronizations.Processors.World;
using UnityEngine;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class MultiplayerLifecycle
{
    // The game detaches its clip cameras in DetachRenderTargetOnDestroy,
    // but native graphics shutdown can start before that callback runs.
    // Only the observed BZ bindings are ours to disconnect at final exit.
    internal static bool QuitTarget(string camera, string texture) => camera switch
    {
        "Clip Camera" => texture == "ClipCamera",
        "WeatherClipCamera" => texture == "WeatherClipCamera",
        "rearcamera" => texture == "maproomcamtarget",
        "minibasecamera" => texture == "controlroomminibase",
        "CabinCam" => texture == "SeatruckCabinCam",
        "ModuleCam" => texture == "SeatruckModuleCam",
        _ => false
    };

    internal static bool DetachCamera(Camera camera)
    {
        if (!camera) return false;
        var target = camera.targetTexture;
        if (!target || !QuitTarget(camera.name, target.name)) return false;
        // A loaded prefab can retain a target even with no scene and no
        // allocated GPU surface. IsCreated() does not describe that binding.
        camera.targetTexture = null;
        return true;
    }

    internal static void DetachQuitTargets()
    {
        // Application.quitting is non-cancellable. Never release or destroy
        // a game-owned texture. Include the game's inactive camera prefabs.
        int detached = 0;
        try
        {
            foreach (var camera in Resources.FindObjectsOfTypeAll<Camera>())
            {
                try
                {
                    if (DetachCamera(camera)) detached++;
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning("[BZ Mods] Could not detach a camera at shutdown. " + ex.GetType().Name);
                }
            }
            Debug.Log("[BZ Mods] Detached " + detached + " camera targets at shutdown.");
        }
        catch (System.Exception ex)
        {
            // A shutdown observer must not prevent the game's other quit handlers.
            Debug.LogWarning("[BZ Mods] Could not check cameras at shutdown. " + ex.GetType().Name);
        }
    }

    // BZ MP 3.0.5 constructs its static processor table with a managed
    // "new WeatherEventDataSet()". That bypasses Unity's object creation.
    // The table can initialize before entering a world. Defer allocation
    // until the first valid weather packet, on the Unity dispatch thread.
    [HarmonyTranspiler]
    [HarmonyPatch(typeof(WeatherProcessor), MethodType.Constructor)]
    internal static IEnumerable<CodeInstruction> DeferWeatherSet(IEnumerable<CodeInstruction> instructions)
    {
        var ctor = AccessTools.Constructor(typeof(WeatherEventDataSet));
        foreach (var op in instructions)
        {
            if (op.opcode == OpCodes.Newobj && Equals(op.operand, ctor))
            {
                op.opcode = OpCodes.Ldnull;
                op.operand = null;
            }
            yield return op;
        }
    }

    // Only the client processor's read of its own dataset changes. The
    // original method still validates the packet, writes the host's danger
    // level and parameters and applies the same event to WeatherManager.
    [HarmonyTranspiler]
    [HarmonyPatch(typeof(WeatherProcessor), nameof(WeatherProcessor.OnDataReceived))]
    internal static IEnumerable<CodeInstruction> ReadWeatherSet(IEnumerable<CodeInstruction> instructions)
    {
        var set = AccessTools.Field(typeof(WeatherEvent), nameof(WeatherEvent.weatherSet));
        var ensure = AccessTools.Method(typeof(MultiplayerLifecycle), nameof(EnsureWeatherSet));
        foreach (var op in instructions)
        {
            if (op.opcode == OpCodes.Ldfld && Equals(op.operand, set))
            {
                op.opcode = OpCodes.Call;
                op.operand = ensure;
            }
            yield return op;
        }
    }

    private static WeatherEventDataSet EnsureWeatherSet(WeatherEvent weather)
    {
        // The processor outlives the scene. Reuse its dataset while valid,
        // and recreate it if Unity unloaded the previous native object.
        if (!weather.weatherSet)
            weather.weatherSet = ScriptableObject.CreateInstance<WeatherEventDataSet>();
        return weather.weatherSet;
    }

    // This version's OnDestroy only unsubscribes from the SDK. BZ MP can
    // tear down the SDK ahead of its manager. Even a Unity-destroyed wrapper
    // can still own a managed delegate, so only skip an actual CLR null.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(SentrySdkManager), "OnDestroy")]
    internal static bool CanUnsubscribe(object ___sentrySdk) => !ReferenceEquals(___sentrySdk, null);
}
