using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Reflection.Emit;
using Bin=Subnautica.Network.Models.Metadata.StorageContainer;
using HarmonyLib;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using UnityEngine;
using ScannerHost = Subnautica.Server.Logic.Furnitures.BaseMapRoom;
using RoomData = Subnautica.Network.Models.Metadata.BaseMapRoom;
using MonkeyData = Subnautica.Network.Models.Creatures.SeaMonkey;
using MonkeyHost = Subnautica.Server.Processors.Creatures.SeaMonkeyProcessor;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class ScannerIntegration
{
    // Stay within the game's hologram and multiplayer HUD radius.
    internal static float Range(int modules,Rules rules) =>
        Math.Min(rules[Key.ScanLimit],rules[Key.ScanRadius]+Math.Max(0,modules)*rules[Key.ScanBonus]);
    internal static float Interval(int modules,Rules rules) =>
        Math.Max(1,rules[Key.ScanSeconds]-Math.Max(0,modules)*rules[Key.ScanFaster]);
    private static Rules Active => VortexPolicy.Available(Key.ScannerBoost) && Runtime.Current is Rules r &&
        r[Key.ScannerBoost]==1?r:null;

    [HarmonyPostfix, HarmonyPatch(typeof(ScannerHost), nameof(ScannerHost.GetMaxDistance))]
    private static void Radius(Bin __0,ref float __result)
    {
        if(Active is not Rules rules)return;
        float metres=Range(__0?.GetCount(TechType.MapRoomUpgradeScanRange)??0,rules);
        __result=metres*metres;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ScannerHost), nameof(ScannerHost.GetScanInterval))]
    private static void Frequency(Bin __0,ref float __result)
    {
        if(Active is Rules rules)__result=Interval(__0?.GetCount(TechType.MapRoomUpgradeScanSpeed)??0,rules);
    }

    // BZ MP compares squared distances for streamed deposits, but compares
    // dropped objects against the unscaled default. Use one radius for both.
    private static float DynamicLimit(float original,ConstructionItem unit)
    {
        if(Active is not Rules rules || unit?.Component is not RoomData room)return original;
        float metres=Range(room.StorageContainer?.GetCount(TechType.MapRoomUpgradeScanRange)??0,rules);
        return metres*metres;
    }

    [HarmonyTranspiler,HarmonyPatch(typeof(ScannerHost),nameof(ScannerHost.FindItem))]
    internal static IEnumerable<CodeInstruction> DynamicRange(IEnumerable<CodeInstruction> instructions)
    {
        var getter=AccessTools.PropertyGetter(typeof(ScannerHost),"DefaultMaxDistance");
        int found=0;
        foreach(var op in instructions)
        {
            yield return op;
            if(!op.Calls(getter))continue;
            ++found;
            yield return new CodeInstruction(OpCodes.Ldarg_1);
            yield return CodeInstruction.Call(typeof(ScannerIntegration),nameof(DynamicLimit));
        }
        if(found!=1)throw new InvalidOperationException("Unexpected BZ MP scanner range check.");
    }

    private sealed class Mode
    {
        internal Rules Settings;
        internal bool Changed(Rules next)
        {
            if(ReferenceEquals(Settings,next))return false;
            var old=Settings;
            Settings=next;
            return old==null || next==null || old[Key.ScanRadius]!=next[Key.ScanRadius] ||
                old[Key.ScanBonus]!=next[Key.ScanBonus] || old[Key.ScanLimit]!=next[Key.ScanLimit] ||
                old[Key.ScanSeconds]!=next[Key.ScanSeconds] || old[Key.ScanFaster]!=next[Key.ScanFaster] ||
                old[Key.ScanPulse]!=next[Key.ScanPulse];
        }
    }
    private static readonly ConditionalWeakTable<RoomData,Mode> HostRooms=new();
    private static readonly ConditionalWeakTable<MapRoomFunctionality,Mode> LocalRooms=new();

    internal static void Refresh(RoomData room,Rules next)
    {
        var mode=HostRooms.GetOrCreateValue(room);
        var previous=mode.Settings;
        if(!mode.Changed(next) || !room.IsScanning())return;
        int n=room.StorageContainer?.GetCount(TechType.MapRoomUpgradeScanRange)??0;
        float NativeOrCustom(Rules r)=>r==null?300+50*n:Range(n,r);
        float before=NativeOrCustom(previous),after=NativeOrCustom(next);
        if(after==before)return;
        if(after<before)room.ResetNodes();
        room.IsChanged=true;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ScannerHost), nameof(ScannerHost.GetBaseMapRooms))]
    private static void RefreshHost(List<KeyValuePair<string, ConstructionItem>> __result)
    {
        var next=Active;
        foreach(var pair in __result)
            if(pair.Value?.Component is RoomData room)Refresh(room,next);
    }

    [HarmonyPrefix,HarmonyPatch(typeof(MapRoomFunctionality),"Update")]
    private static void RefreshDisplay(MapRoomFunctionality __instance,ref bool ___containerIsDirty,ref float ___prevScanInterval)
    {
        if(!LocalRooms.GetOrCreateValue(__instance).Changed(Active))return;
        ___containerIsDirty=true;
        ___prevScanInterval=-1;
    }

    // Apply the host values before the game's original comparisons, refresh
    // callbacks and power use. Leave the vanilla route intact when disabled.
    [HarmonyTranspiler,HarmonyPatch(typeof(MapRoomFunctionality),"UpdateScanRangeAndInterval")]
    internal static IEnumerable<CodeInstruction> Configure(IEnumerable<CodeInstruction> instructions)
    {
        int found=0;
        var radius=AccessTools.Field(typeof(MapRoomFunctionality),"scanRange");
        var interval=AccessTools.Field(typeof(MapRoomFunctionality),"scanInterval");
        foreach(var op in instructions)
        {
            if(op.StoresField(radius) || op.StoresField(interval))
            {
                ++found;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return CodeInstruction.Call(typeof(ScannerIntegration),op.StoresField(radius)?nameof(DisplayRange):nameof(DisplayInterval));
            }
            yield return op;
        }
        if(found!=2)throw new InvalidOperationException("Unexpected scanner room UI.");
    }

    private static float DisplayRange(float current,MapRoomFunctionality room)=>Active is Rules rules?
        Range(room.storageContainer.container.GetCount(TechType.MapRoomUpgradeScanRange),rules):current;
    private static float DisplayInterval(float current,MapRoomFunctionality room)=>Active is Rules rules?
        Interval(room.storageContainer.container.GetCount(TechType.MapRoomUpgradeScanSpeed),rules):current;

    internal static float Pulse(float value)=>Active?[Key.ScanPulse]==0?0:value;

    [HarmonyTranspiler,HarmonyPatch(typeof(MapRoomFunctionality),"UpdateScanning")]
    internal static IEnumerable<CodeInstruction> DrawPulse(IEnumerable<CodeInstruction> instructions)
    {
        var field=AccessTools.Field(typeof(MapRoomFunctionality),"scanIntensity");
        int found=0;
        foreach(var op in instructions)
        {
            yield return op;
            if(!op.LoadsField(field))continue;
            ++found;
            yield return CodeInstruction.Call(typeof(ScannerIntegration),nameof(Pulse));
        }
        if(found!=1)throw new InvalidOperationException("Unexpected scanner hologram.");
    }

    // Let ongoing cinematics finish. The host checks requests independently,
    // including ones sent before a guest received the new rule.
    [HarmonyPrefix, HarmonyPatch(typeof(SeaMonkeyStealShiny), "Evaluate")]
    private static bool Steal(bool ___seaMonkeyCinematicActive, ref float __result) =>
        Evaluate(___seaMonkeyCinematicActive, ref __result);

    [HarmonyPrefix, HarmonyPatch(typeof(SeaMonkeyBringGift), "Evaluate")]
    private static bool Gift(SeaMonkeyBringGift __instance, SeaMonkeyBringGift ___activeSeaMonkeyGiftAction, ref float __result) =>
        Evaluate(ReferenceEquals(__instance, ___activeSeaMonkeyGiftAction), ref __result);

    private static bool Evaluate(bool finishing, ref float score)
    {
        if (finishing || !VortexPolicy.On(Key.NoShiny)) return true;
        score = 0f;
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(MonkeyHost), nameof(MonkeyHost.OnDataReceived))]
    private static bool AllowAction(CreatureProcessArgs packet, ref bool __result)
    {
        if (!VortexPolicy.On(Key.NoShiny) || packet?.Component?.GetComponent<MonkeyData>()?.IsDropHeldItem == true)
            return true;
        __result = false;
        return false;
    }

    private sealed class Caption
    {
        internal TMPro.TextMeshProUGUI Label;
        internal string Original, Rendered;
        internal int Metres = -1;

        internal void Restore()
        {
            if (Label && Label.text == Rendered) Label.text = Original;
            Metres = -1;
        }
    }

    private static readonly ConditionalWeakTable<uGUI_ResourceTracker, List<Caption>> Captions = new();
    private static readonly System.Reflection.FieldInfo Text =
        AccessTools.Field(AccessTools.Inner(typeof(uGUI_ResourceTracker), "Blip"), "text");

    [HarmonyPostfix, HarmonyPatch(typeof(uGUI_ResourceTracker), "UpdateBlips")]
    private static void Distances(uGUI_ResourceTracker __instance, bool ___showGUI, IList ___blips,
        HashSet<ResourceTrackerDatabase.ResourceInfo> ___nodes)
    {
        if (!___showGUI || !VortexPolicy.On(Key.ScannerBlips) || !MainCamera.camera)
        {
            if (Captions.TryGetValue(__instance, out var old))
            {
                foreach (var item in old) item.Restore();
                Captions.Remove(__instance);
            }
            return;
        }
        var pool = Captions.GetOrCreateValue(__instance);
        var eye = MainCamera.camera.transform;
        var origin = eye.position;
        var forward = eye.forward;
        int i = 0;
        foreach (var node in ___nodes)
        {
            var delta = node.position - origin;
            if (Vector3.Dot(delta, forward) <= 0f) continue;
            if (i >= ___blips.Count) break;
            if (i == pool.Count) pool.Add(new Caption { Label = Text.GetValue(___blips[i]) as TMPro.TextMeshProUGUI });
            var caption = pool[i++];
            if (!caption.Label) continue;
            // Native labels are rewritten only when the pooled icon changes type.
            string current = caption.Label.text;
            if (current != caption.Rendered)
            {
                caption.Original = current;
                caption.Metres = -1;
            }
            int metres = Mathf.RoundToInt(delta.magnitude);
            if (caption.Metres == metres) continue;
            caption.Metres = metres;
            caption.Rendered = caption.Original + "  " + metres + " m";
            caption.Label.text = caption.Rendered;
        }
        for (; i < pool.Count; i++)
            if (pool[i].Metres >= 0) pool[i].Restore();
    }

    private sealed class Summary
    {
        internal float Next;
        internal string[] Pages = Array.Empty<string>();
    }

    private static readonly ConditionalWeakTable<Base, Summary> Summaries = new();

    internal static bool Visible(string label) => !LockerCraft.Reserved(label) && !AutoSort.IsInput(label) &&
        (!LockerProfile.Tagged(label) || LockerProfile.View(label)!=null);

    private static bool PublicLocker(StorageContainer locker, Base habitat)
    {
        if (!locker || !locker.isActiveAndEnabled || !locker.container?.tr ||
            locker.GetComponentInParent<Base>() != habitat) return false;
        var build = locker.container.tr.parent?.GetComponent<Constructable>();
        return build && build.constructed && build.techType is TechType.Locker or TechType.SmallLocker &&
            Visible(AutoSort.Label(locker) ?? locker.GetComponentInChildren<TMPro.TextMeshProUGUI>()?.text);
    }

    internal static string[] Pages(Dictionary<TechType, int> totals, Func<TechType, string> name)
    {
        var rows = totals.Where(p => p.Value > 0 && p.Key != TechType.None)
            .OrderBy(p => p.Key).Select(p => name(p.Key) + " ×" + p.Value).ToArray();
        var pages = new List<string>();
        for (int i = 0; i < rows.Length; i += 3)
            pages.Add(string.Join("  •  ", rows, i, Math.Min(3, rows.Length - i)));
        return pages.ToArray();
    }

    [HarmonyPostfix, HarmonyPatch(typeof(StorageContainer), nameof(StorageContainer.OnHandHover))]
    private static void Monitor(StorageContainer __instance, bool ___disableUseability)
    {
        if (!VortexPolicy.On(Key.InventoryMonitor) || !HandReticle.main || ___disableUseability ||
            __instance.storageLabel == LockerCapacity.Title) return;
        var habitat = __instance.GetComponentInParent<Base>();
        if (!habitat || !PublicLocker(__instance, habitat)) return;
        var summary = Summaries.GetOrCreateValue(habitat);
        float now = Time.unscaledTime;
        if (now >= summary.Next)
        {
            summary.Next = now + 1f;
            var totals = new Dictionary<TechType, int>();
            foreach (var locker in habitat.GetComponentsInChildren<StorageContainer>())
            {
                if (!PublicLocker(locker, habitat)) continue;
                foreach (var type in locker.container.GetItemTypes())
                {
                    totals.TryGetValue(type, out int previous);
                    totals[type] = previous + locker.container.GetCount(type);
                }
            }
            summary.Pages = Pages(totals, type => Language.main.Get(type));
        }
        if (summary.Pages.Length == 0) return;
        int page = (int)(now / 3f) % summary.Pages.Length;
        string heading = summary.Pages.Length == 1 ? "Base" : $"Base {page + 1}/{summary.Pages.Length}";
        HandReticle.main.SetText(HandReticle.TextType.HandSubscript, heading + "   " + summary.Pages[page], false);
    }
}
