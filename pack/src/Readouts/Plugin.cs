using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using Nautilus.Handlers;
using Nautilus.Options.Attributes;
using TMPro;

namespace BelowZeroReadouts;

// An ordinary BZ plugin. No co-op pack, host protocol or MP assembly reference.
[BepInPlugin("lena.bz.readouts", "PDA and vitals", "0.13.0")]
[BepInDependency("com.snmodding.nautilus", "1.0.0.57")]
[BepInProcess("SubnauticaZero.exe")]
public sealed class Plugin : BaseUnityPlugin
{
    internal static Settings Options;
    private void Awake()
    {
        Options = OptionsPanelHandler.RegisterModOptions<Settings>();
        Harmony.CreateAndPatchAll(typeof(Plugin).Assembly, "lena.bz.readouts");
    }
}

[Menu("PDA and vitals")]
public sealed class Settings : Nautilus.Json.ConfigFile
{
    [Toggle("Show the time in the inventory")]
    public bool Clock = true;
    [Toggle("Always show health, food and water numbers")]
    public bool Numbers = false;
}

[HarmonyPatch(typeof(uGUI_InventoryTab),nameof(uGUI_InventoryTab.OnUpdate))]
internal static class InventoryClock
{
    private sealed class Label
    {
        internal string Original, Rendered;
        internal int Minute = -1;
        internal float Width;
    }

    private static readonly ConditionalWeakTable<TextMeshProUGUI,Label> Labels = new();

    internal static string Format(string title,int minute) =>
        title + "   <size=80%>" + (minute / 60).ToString("00",CultureInfo.InvariantCulture) + ":" +
        (minute % 60).ToString("00",CultureInfo.InvariantCulture) + "</size>";

    private static void Postfix(uGUI_InventoryTab __instance,bool __0)
    {
        var label = __instance.inventoryLabel;
        if (!label || !__0) return;
        var state = Labels.GetOrCreateValue(label);
        if (state.Rendered != label.text)
        {
            state.Original = label.text;
            state.Rendered = label.text;
            state.Minute = -1;
        }
        var cycle = DayNightCycle.main;
        if (Plugin.Options?.Clock != true || !cycle || !label.richText)
        {
            if (state.Minute >= 0) label.text = state.Rendered = state.Original;
            state.Minute = -1;
            return;
        }
        var time = DayNightCycle.ToGameDateTime(cycle.timePassedAsFloat);
        int minute = time.Hour * 60 + time.Minute;
        float width = label.rectTransform.rect.width;
        if (width <= 0 || (minute == state.Minute && width == state.Width)) return;
        state.Width = width;
        state.Minute = minute;
        string text = Format(state.Original,minute);
        // Keep a long translated heading intact on narrow layouts.
        state.Rendered = label.GetPreferredValues(text).x <= width ? text : state.Original;
        if (label.text != state.Rendered) label.text = state.Rendered;
    }
}

[HarmonyPatch]
internal static class Vitals
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var type in new[]{typeof(uGUI_HealthBar),typeof(uGUI_FoodBar),typeof(uGUI_WaterBar)})
            yield return AccessTools.Method(type,"LateUpdate");
    }

    internal static bool Always() => Plugin.Options?.Numbers == true;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        // Replace the initial false for showNumbers. Preserve PDA and low-value
        // conditions, the stock readouts, animations and game-mode visibility.
        var body = new List<CodeInstruction>(instructions);
        var replacement = AccessTools.Method(typeof(Vitals),nameof(Always));
        for (int i=1; i<body.Count; ++i)
            if (body[i].opcode == OpCodes.Stfld && body[i].operand is FieldInfo field &&
                field.Name == "showNumbers" && field.FieldType == typeof(bool) && body[i-1].opcode == OpCodes.Ldc_I4_0)
            {
                body[i-1].opcode = OpCodes.Call;
                body[i-1].operand = replacement;
                break;
            }
        return body;
    }
}
