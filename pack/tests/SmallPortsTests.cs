using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BelowZeroMods;
using HarmonyLib;

internal static partial class Integration
{
    private static void SmallPortsTests()
    {
        var policy = Rules.Default;
        Check(SmallPorts.CanContinue(policy, policy, 0), "host permits an open locker");
        Check(!SmallPorts.CanContinue(null, null, 0), "waiting for host");
        Check(!SmallPorts.CanContinue(policy, null, 1), "disconnect during transfer");
        Check(!SmallPorts.CanContinue(policy, policy.With(Key.QuickStore, 0), 1), "host pauses a batch");
        Check(!SmallPorts.CanContinue(policy, policy.With(Key.Range, 0), 1), "rule snapshot replaced");
        var off = policy.With(Key.QuickStore, 0);
        Check(!SmallPorts.CanContinue(off, off, 0), "host toggle is off");
        Check(SmallPorts.CanContinue(policy, policy, SmallPorts.Limit - 1), "last allowed move");
        Check(!SmallPorts.CanContinue(policy, policy, SmallPorts.Limit), "batch limit");
        Check(!SmallPorts.CanContinue(policy, policy, -1), "invalid progress");
        Check(SmallPorts.Matches(TechType.Titanium, 1, -1), "matching titanium");
        Check(SmallPorts.Matches(TechType.Quartz, 2, -1), "matching quartz");
        Check(!SmallPorts.Matches(TechType.Quartz, 0, -1), "leave new types alone");
        Check(!SmallPorts.Matches(TechType.Titanium, 3, 0), "protect first quick slot");
        Check(!SmallPorts.Matches(TechType.Titanium, 2, 4), "protect last quick slot");
        foreach (var type in new[] { TechType.None, TechType.Scanner, TechType.Battery, TechType.PowerCell,
            TechType.FirstAidKit, TechType.Knife, TechType.Tank, TechType.FilteredWater, TechType.PrecursorIonCrystal,
            TechType.SeaTruck, (TechType)28501, (TechType)int.MaxValue })
            Check(!SmallPorts.Matches(type, 2, -1), "protect " + (int)type);
        Check(SmallPorts.Fade(-1f) == 0f && SmallPorts.Fade(float.NaN) == 0f, "invalid scanner readings");
        Check(SmallPorts.Fade(0) == 0f && SmallPorts.Fade(15) == 0f, "near blips unmodified");
        Check(SmallPorts.Fade(70f) == 0.5f, "scanner midpoint");
        Check(SmallPorts.Fade(125f) == 1f && SmallPorts.Fade(float.PositiveInfinity) == 1f, "distant cap");
        for (int d = 0; d < 145; ++d)
            Check(SmallPorts.Fade(d) <= SmallPorts.Fade(d+1), "scanner fade monotonicity");
        var tracker = typeof(uGUI_ResourceTracker);
        Check(AccessTools.Method(tracker, "UpdateBlips") != null, "tracker update");
        Check(typeof(IList).IsAssignableFrom(AccessTools.Field(tracker,"blips").FieldType), "tracker icon pool");
        Check(AccessTools.Field(tracker,"nodes").FieldType == typeof(HashSet<ResourceTrackerDatabase.ResourceInfo>),
            "resource set");
        Check(AccessTools.Field(tracker,"showGUI").FieldType == typeof(bool), "HUD visibility");
        var blip = AccessTools.Inner(tracker, "Blip");
        Check(AccessTools.Field(blip, "rect").FieldType == typeof(UnityEngine.RectTransform), "blip visual");
        Check(AccessTools.Field(blip, "text").FieldType == typeof(TMPro.TextMeshProUGUI), "blip label");
        Check(!SmallPorts.UsesMultiplayerTransfer(), "missing MP transfer patch fails closed");
        var native = Assembly.Load("Subnautica.Events");
        var processor = native.GetType("Subnautica.Events.Patches.Events.Storage.ItemToggle", true);
        new Harmony("bz.smallports.fixture").CreateClassProcessor(processor).Patch();
        Check(SmallPorts.UsesMultiplayerTransfer(), "native MP transfer on exact overload");
        const string scannerId = "bz.smallports.scanner";
        new Harmony(scannerId).CreateClassProcessor(typeof(SmallPorts.Scanner)).Patch();
        Check(Harmony.GetPatchInfo(AccessTools.Method(tracker, "UpdateBlips")).Owners.Contains(scannerId),
            "distance blip hook");
    }
}
