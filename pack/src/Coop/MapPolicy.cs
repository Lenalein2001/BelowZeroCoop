using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

internal static class MapPolicy
{
    private static PropertyInfo options, instance;
    private static MethodInfo refresh;
    private static FieldInfo started, fog, radius, coordinates, transparency, opacity, iconSize;
    private static Rules applied;
    private static object rendered;
    private static bool bound;

    internal static void Bind(Assembly library)
    {
        var controller = library.GetType("SubnauticaMap.Controller", true);
        var settings = library.GetType("SubnauticaMap.Settings", true);
        var panel = library.GetType("SubnauticaMap.Options", true);
        options = controller.GetProperty("Settings");
        instance = controller.GetProperty("Instance");
        started = AccessTools.Field(controller, "isStarted");
        refresh = controller.GetMethod("ApplySettings");
        fog = settings.GetField("fogStyle");
        radius = settings.GetField("revealingDistance");
        coordinates = settings.GetField("showCoordinates");
        transparency = settings.GetField("fogTransparency");
        opacity = settings.GetField("mapTransparency");
        iconSize = settings.GetField("iconsScale");
        CoopMap.Bind(controller);
        if (options == null || instance == null || started == null || refresh == null || fog == null ||
            radius == null || coordinates == null || transparency == null || opacity == null || iconSize == null)
            throw new InvalidOperationException("Unsupported map settings.");

        var harmony = new Harmony("lena.bz.map.rules");
        var standby = new HarmonyMethod(typeof(MapPolicy), nameof(AllowLocal));
        // A second menu of unsynchronized controls would change local gameplay
        // and write into the parked solo settings. Use BZ Mods in co-op.
        harmony.Patch(AccessTools.Method(panel, "AddTab"), prefix: standby);
        harmony.Patch(AccessTools.Method(panel, "OnDisable"), prefix: standby);
        harmony.Patch(settings.GetMethod("Save"), prefix: standby);
        harmony.Patch(settings.GetMethod("Load"), postfix: new HarmonyMethod(typeof(MapPolicy), nameof(Loaded)));
        harmony.Patch(refresh, prefix: new HarmonyMethod(typeof(MapPolicy), nameof(BeforeRender)));
        bound = true;
    }

    private static bool AllowLocal() => Runtime.Current == null;
    private static void Loaded(object __instance)
    {
        applied = null;
        Apply(__instance, Runtime.Current);
    }

    private static void BeforeRender()
    {
        if (Runtime.Current != null) Apply(options.GetValue(null), Runtime.Current);
    }

    internal static void Apply(object target, Rules rules)
    {
        if (target == null || rules == null) return;
        fog.SetValue(target, Enum.ToObject(fog.FieldType, rules[Key.Fog] == 1 ? 0 : 1));
        radius.SetValue(target, rules[Key.Radius]);
        coordinates.SetValue(target, rules[Key.Coordinates] == 1);
        transparency.SetValue(target, rules[Key.FogTransparency] / 100f);
        opacity.SetValue(target, rules[Key.MapOpacity] / 100f);
        iconSize.SetValue(target, rules[Key.IconSize] / 100f);
    }

    internal static void Tick()
    {
        if (!bound) return;
        var current = Runtime.Current;
        if (current == null)
        {
            CoopMap.Clear();
            rendered = null;
            applied = null;
            return;
        }
        if (ReferenceEquals(applied, current) && rendered is UnityEngine.Object live && live)
        {
            CoopMap.Tick(live,current);
            return;
        }
        var active = instance.GetValue(null);
        if (!(active is UnityEngine.Object map) || !map || !(bool)started.GetValue(active)) return;
        try { refresh.Invoke(active, null); applied=current; rendered=map; CoopMap.Tick(map,current,true); }
        catch (Exception e) { Debug.LogWarning("[BZ Mods] Map refresh failed. " + e.GetBaseException().Message); }
    }
}
