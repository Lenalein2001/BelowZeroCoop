using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using BelowZeroMods;
using HarmonyLib;
using Subnautica.Client.Synchronizations.Processors.World;

internal static partial class Integration
{
    // The test runner has no native Unity scene. Substitute just the two
    // Unity native operations. The MP packet reader, weather event, and
    // WeatherManager.SetTargetWeatherEvent all run their real managed code.
    // Mono loads Integration before the runner registers the game assembly resolver.
    private static object unloadedWeather;
    private static bool TestWeatherAlive(UnityEngine.Object value) =>
        !ReferenceEquals(value, null) && !ReferenceEquals(value, unloadedWeather);
    private static WeatherEventDataSet TestWeatherCreate() =>
        (WeatherEventDataSet)FormatterServices.GetUninitializedObject(typeof(WeatherEventDataSet));

    private static IEnumerable<CodeInstruction> WeatherNativeFixture(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var op in instructions)
        {
            if (op.operand is MethodInfo method && op.opcode == OpCodes.Call)
            {
                if (method.DeclaringType == typeof(UnityEngine.Object) && method.Name == "op_Implicit")
                    op.operand = AccessTools.Method(typeof(Integration), nameof(TestWeatherAlive));
                if (method.DeclaringType == typeof(UnityEngine.ScriptableObject) &&
                    method.Name == "CreateInstance" && method.ReturnType == typeof(WeatherEventDataSet))
                    op.operand = AccessTools.Method(typeof(Integration), nameof(TestWeatherCreate));
            }
            yield return op;
        }
    }

    private static void CheckWeatherPackets(MethodInfo ensure, WeatherProcessor processor, WeatherEvent weather)
    {
        var native = new Harmony("belowzero.tests.weather-native");
        var manager = WeatherManager.main;
        try
        {
            native.Patch(ensure, transpiler: new HarmonyMethod(typeof(Integration), nameof(WeatherNativeFixture)));
            var body = PatchProcessor.GetCurrentInstructions(ensure);
            Check(body.Any(op => op.Calls(AccessTools.Method(typeof(Integration), nameof(TestWeatherAlive)))) &&
                body.Any(op => op.Calls(AccessTools.Method(typeof(Integration), nameof(TestWeatherCreate)))),
                "both Unity operations replaced for the headless test");
            WeatherManager.main = (WeatherManager)FormatterServices.GetUninitializedObject(typeof(WeatherManager));
            var active = AccessTools.Field(typeof(WeatherManager), "activeScriptedWeather");
            void Receive(bool profile, WeatherDangerLevel danger, float speed)
            {
                var packet = new Subnautica.Network.Models.Server.WeatherChangedArgs {
                    IsProfile = profile, DangerLevel = danger, WindSpeed = speed
                };
                Check(processor.OnDataReceived(packet) && ReferenceEquals(WeatherManager.main.GetTargetWeather(), weather) &&
                    ReferenceEquals(active.GetValue(WeatherManager.main), profile ? null : weather) &&
                    weather.weatherSet.dangerLevel == danger && weather.parameters.windSpeed == speed,
                    "apply host weather, target type, danger and speed");
            }
            Receive(false, WeatherDangerLevel.Extreme, 9.5f);
            var first = weather.weatherSet;
            Receive(true, WeatherDangerLevel.None, 0f);
            Check(ReferenceEquals(weather.weatherSet, first), "reuse live weather dataset");
            unloadedWeather = first;
            WeatherManager.main = (WeatherManager)FormatterServices.GetUninitializedObject(typeof(WeatherManager));
            Receive(false, WeatherDangerLevel.Mild, 1.5f);
            Check(!ReferenceEquals(weather.weatherSet, first) && first.dangerLevel == WeatherDangerLevel.None,
                "after scene unload, replace invalid dataset and leave old data alone");
        }
        finally
        {
            WeatherManager.main = manager;
            unloadedWeather = null;
            native.Unpatch(ensure, HarmonyPatchType.Transpiler, native.Id);
        }
    }

    // Replay the six bindings observed at final quit. Substitute only
    // native Unity calls. In particular these objects have no scene or GPU.
    private static string cameraName, textureName;
    // Keep Unity types out of the runner's fields until Mono's resolver is installed.
    private static object cameraTarget;
    private static int writes;
    private static bool CameraAlive(UnityEngine.Object value) => !ReferenceEquals(value, null);
    private static string BoundName(UnityEngine.Object value) => value is UnityEngine.Camera ? cameraName : textureName;
    private static UnityEngine.RenderTexture BoundTexture(UnityEngine.Camera camera) => (UnityEngine.RenderTexture)cameraTarget;
    private static void SetBoundTexture(UnityEngine.Camera camera, UnityEngine.RenderTexture value)
    {
        cameraTarget = value;
        writes++;
    }

    private static IEnumerable<CodeInstruction> CameraFixture(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var instruction in instructions)
        {
            if (instruction.operand is MethodInfo method &&
                (method.DeclaringType == typeof(UnityEngine.Camera) || method.DeclaringType == typeof(UnityEngine.Object)))
            {
                var name = method.Name switch
                {
                    "op_Implicit" => nameof(CameraAlive),
                    "get_name" => nameof(BoundName),
                    "get_targetTexture" => nameof(BoundTexture),
                    "set_targetTexture" => nameof(SetBoundTexture),
                    _ => throw new InvalidOperationException(method.Name)
                };
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.Method(typeof(Integration), name);
            }
            yield return instruction;
        }
    }

    private static void CheckCameraBindings(MethodInfo detach, (string, string)[] known)
    {
        var fixture = new Harmony("belowzero.tests.camera-native");
        try
        {
            fixture.Patch(detach, transpiler: new HarmonyMethod(typeof(Integration), nameof(CameraFixture)));
            Check(!PatchProcessor.GetCurrentInstructions(detach).Any(i => i.operand is MethodInfo method &&
                method.DeclaringType.Namespace == "UnityEngine"), "no live scene or GPU is required to clear a binding");
            var camera = (UnityEngine.Camera)FormatterServices.GetUninitializedObject(typeof(UnityEngine.Camera));
            var texture = (UnityEngine.RenderTexture)FormatterServices.GetUninitializedObject(typeof(UnityEngine.RenderTexture));
            writes = 0;
            bool Apply(UnityEngine.Camera c) => (bool)detach.Invoke(null, new object[] { c });
            Check(!Apply(null), "missing camera is safe");
            foreach (var pair in known)
            {
                cameraName = pair.Item1;
                textureName = pair.Item2;
                cameraTarget = texture;
                Check(Apply(camera) && ReferenceEquals(cameraTarget, null) && !Apply(camera),
                    "each game binding clears once even on an inactive prefab");
            }
            cameraTarget = texture;
            textureName = "another mod";
            Check(!Apply(camera) && ReferenceEquals(cameraTarget, texture) && writes == known.Length,
                "leave a third-party replacement target on the same camera alone");
        }
        finally
        {
            cameraTarget = null;
            fixture.Unpatch(detach, HarmonyPatchType.Transpiler, fixture.Id);
        }
    }

    private static void CheckMultiplayerLifecycle(Harmony harmony)
    {
        var known = new[] {
            ("Clip Camera", "ClipCamera"), ("WeatherClipCamera", "WeatherClipCamera"),
            ("rearcamera", "maproomcamtarget"), ("minibasecamera", "controlroomminibase"),
            ("CabinCam", "SeatruckCabinCam"), ("ModuleCam", "SeatruckModuleCam")
        };
        foreach (var pair in known)
            Check(MultiplayerLifecycle.QuitTarget(pair.Item1, pair.Item2) &&
                !MultiplayerLifecycle.QuitTarget(pair.Item1, "OtherTarget") &&
                !MultiplayerLifecycle.QuitTarget("OtherCamera", pair.Item2), "only detach matching game targets");
        var quit = AccessTools.Method(typeof(MultiplayerLifecycle), nameof(MultiplayerLifecycle.DetachQuitTargets));
        var quitBody = PatchProcessor.GetOriginalInstructions(quit);
        var detach = AccessTools.Method(typeof(MultiplayerLifecycle), nameof(MultiplayerLifecycle.DetachCamera));
        var binding = PatchProcessor.GetOriginalInstructions(detach);
        Check(quitBody.Any(i => i.Calls(detach)) &&
            binding.Any(i => i.Calls(AccessTools.PropertySetter(typeof(UnityEngine.Camera), "targetTexture"))) &&
            !quitBody.Concat(binding).Any(i => i.operand is MethodInfo method && (method.Name.StartsWith("Release") ||
                method.Name.StartsWith("Destroy"))), "shutdown disconnects cameras and leaves ownership intact");
        CheckCameraBindings(detach, known);
        var install = PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(Runtime), "Enable"));
        Check(install.Any(i => i.Calls(AccessTools.Method(typeof(UnityEngine.Application), "add_quitting"))) &&
            !install.Any(i => i.Calls(AccessTools.Method(typeof(UnityEngine.Application), "add_wantsToQuit"))) &&
            !PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(Runtime), "OnDestroy"))
                .Any(i => i.Calls(quit)), "scene unload and cancellable quit requests cannot detach targets");
        var ctor = AccessTools.Constructor(typeof(WeatherProcessor));
        var receive = AccessTools.Method(typeof(WeatherProcessor), nameof(WeatherProcessor.OnDataReceived));
        var setCtor = AccessTools.Constructor(typeof(WeatherEventDataSet));
        var setField = AccessTools.Field(typeof(WeatherEvent), nameof(WeatherEvent.weatherSet));
        var ensure = AccessTools.Method(typeof(MultiplayerLifecycle), "EnsureWeatherSet");
        var before = PatchProcessor.GetOriginalInstructions(ctor);
        var after = PatchProcessor.GetCurrentInstructions(ctor);
        int create = before.FindIndex(i => i.opcode == OpCodes.Newobj && Equals(i.operand, setCtor));
        Check(harmony.GetPatchedMethods().Contains(ctor) && create >= 0 &&
            before[create + 1].StoresField(setField) && after[create].opcode == OpCodes.Ldnull &&
            before.Count == after.Count && after.Where((op, i) => op.opcode != before[i].opcode).Count() == 1,
            "only the invalid weather dataset construction is deferred");
        var oldPacket = PatchProcessor.GetOriginalInstructions(receive);
        var newPacket = PatchProcessor.GetCurrentInstructions(receive);
        int read = oldPacket.FindIndex(i => i.LoadsField(setField));
        Check(harmony.GetPatchedMethods().Contains(receive) && read >= 0 && newPacket[read].Calls(ensure) &&
            newPacket.Count == oldPacket.Count && newPacket.Where((op, i) => op.opcode != oldPacket[i].opcode).Count() == 1 &&
            newPacket.Any(i => i.StoresField(AccessTools.Field(typeof(WeatherEventDataSet), "dangerLevel"))) &&
            newPacket.Any(i => i.Calls(AccessTools.Method(typeof(WeatherManager), "SetTargetWeatherEvent"))),
            "keep original validation, host danger and weather target");
        var processor = Activator.CreateInstance(typeof(WeatherProcessor));
        var weather = (WeatherEvent)AccessTools.PropertyGetter(typeof(WeatherProcessor),"WeatherEvent").Invoke(processor,null);
        Check(ReferenceEquals(weather.weatherSet, null) && weather.parameters != null,
            "initializing the BZ MP processor needs no Unity object or world");

        CheckWeatherPackets(ensure, (WeatherProcessor)processor, weather);

        var destroy = AccessTools.Method(typeof(SentrySdkManager), "OnDestroy");
        var field = AccessTools.Field(typeof(SentrySdkManager), "sentrySdk");
        var handler = AccessTools.Field(field.FieldType, "PostProcessEventHandler");
        var post = AccessTools.Method(typeof(SentrySdkManager), "PostProcessEvent");
        var manager = FormatterServices.GetUninitializedObject(typeof(SentrySdkManager));
        // No SDK initialization, reporting, logs or native engine methods run here.
        Check(harmony.GetPatchedMethods().Contains(destroy) && !MultiplayerLifecycle.CanUnsubscribe(null),
            "missing SDK has no subscription to release");
        destroy.Invoke(manager, null);
        var sdk = FormatterServices.GetUninitializedObject(field.FieldType);
        field.SetValue(manager, sdk);
        var callback = Delegate.CreateDelegate(handler.FieldType, manager, post);
        var other = FormatterServices.GetUninitializedObject(typeof(SentrySdkManager));
        var keep = Delegate.CreateDelegate(handler.FieldType, other, post);
        handler.SetValue(sdk, Delegate.Combine(callback, keep));
        Check(MultiplayerLifecycle.CanUnsubscribe(sdk), "managed wrapper still owns callbacks");
        destroy.Invoke(manager, null);
        Check(Equals(handler.GetValue(sdk), keep), "normal teardown removes only this manager's handler");
        destroy.Invoke(manager, null);
        Check(Equals(handler.GetValue(sdk), keep), "repeat teardown preserves other handlers");
    }
}
