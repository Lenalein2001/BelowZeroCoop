using System;
using HarmonyLib;
using UnityEngine;
#if !COOP
using System.Collections.Generic;
#endif

namespace BelowZeroMods;

[HarmonyPatch]
internal static class AutoSort
{
    private static readonly char[] Padding = { '\u200B', ' ' };

    internal static bool IsInput(string label) =>
        LockerProfile.View(label) is {Active:true,Target:false} ||
        string.Equals(label?.TrimEnd(Padding), "SORT", StringComparison.OrdinalIgnoreCase);

    internal static bool CanRoute(string label,Rules rules,bool dedicated)
    {
        if(!IsInput(label) || rules?[Key.AutoSort]!=1) return false;
        if(!dedicated) return rules[Key.SortSigns]==1 && !LockerProfile.Tagged(label);
        return IsUnloader(label)==0 || rules[Key.RouteCargo]==1;
    }

    internal static bool ReceiverAllowed(string label,Rules rules,bool dedicated) =>
        dedicated || rules?[Key.SortSigns]==1 && !LockerProfile.Tagged(label);

    internal static int IsUnloader(string label) =>
        LockerProfile.View(label) is {Recipe:Workshop.Unloader,Active:true} p ? p.Sources : 0;

    // More than materials may move only after a deliberate deposit into a
    // configured sorter. Vehicle collection and Quick Store remain restricted.
    internal static bool Routable(string label,TechType type) =>
        SmallPorts.Material(type) || LockerProfile.View(label) is {Active:true,Target:false} && SortCatalog.Known(type);

    internal static bool Destination(string label, TechType type, bool seeded) => Rank(label, type, seeded) > 0;

    // Known filters stay strict even after someone puts an unrelated item
    // inside. A custom name opts in to the old sample-based behaviour.
    internal static int Rank(string label, TechType type, bool seeded)
    {
        if (LockerProfile.View(label) is { } config) return config.Rank(type,seeded);
        if (string.IsNullOrEmpty(label) || label[0] != '+' || !SmallPorts.Material(type)) return 0;
        var tag = label.TrimEnd(Padding);
        if (tag.EndsWith("*", StringComparison.Ordinal)) return 0;
        var filter = tag.Substring(1).Trim().Replace(" ", string.Empty);
        if (filter.IndexOf(',') < 0) return Match(filter,type,seeded);
        // A combined filter must explicitly match. An unknown token never
        // makes the whole list fall back to accepting any item already there.
        int best=0;
        if(filter.Length>32) return 0;
        foreach(string token in filter.Split(',')) best=Math.Max(best,Match(token,type,false));
        return best;
    }

    private static int Match(string filter,TechType type,bool seeded)
    {
        if (filter.Equals("All", StringComparison.OrdinalIgnoreCase)) return 1;
        if (filter.Equals("Ore", StringComparison.OrdinalIgnoreCase)) return Metal(type) || Gem(type) ? 3 : 0;
        if (filter.Equals("Metal", StringComparison.OrdinalIgnoreCase)) return Metal(type) ? 3 : 0;
        if (filter.Equals("Gem", StringComparison.OrdinalIgnoreCase)) return Gem(type) ? 3 : 0;
        if (filter.Equals("Parts", StringComparison.OrdinalIgnoreCase)) return Part(type) ? 3 : 0;
        if (filter.Equals("Plants", StringComparison.OrdinalIgnoreCase)) return Plant(type) ? 3 : 0;
        var match = ItemFilter(filter);
        return match == TechType.None ? (seeded ? 2 : 0) : (match == type ? 4 : 0);
    }

    internal static TechType ItemFilter(string filter)
    {
        if (string.IsNullOrEmpty(filter)) return TechType.None;
        switch (filter.ToUpperInvariant())
        {
            case "TI": return TechType.Titanium;
            case "CU": return TechType.Copper;
            case "AU": return TechType.Gold;
            case "AG": return TechType.Silver;
            case "PB": return TechType.Lead;
            case "LI": return TechType.Lithium;
            case "NI": return TechType.Nickel;
            case "QZ": return TechType.Quartz;
            case "GEL": return TechType.Aerogel;
            case "DIAM": return TechType.Diamond;
            case "KY": return TechType.Kyanite;
            case "BENZ": return TechType.Benzene;
            case "U": return TechType.UraniniteCrystal;
            case "PLAS": return TechType.PlasteelIngot;
            case "MAG": return TechType.Magnetite;
            case "S": return TechType.Sulphur;
            case "SI": return TechType.Silicone;
            case "ROOT": return TechType.KelpRootPustule;
            case "FIBER": return TechType.FiberMesh;
            case "TIBAR": return TechType.TitaniumIngot;
            case "PLASTEEL": return TechType.PlasteelIngot;
            case "MAGNET": return TechType.Magnetite;
            case "RUBY": return TechType.AluminumOxide;
            case "SILICON": return TechType.Silicone;
            case "WIRING": return TechType.WiringKit;
            case "ADVKIT": return TechType.AdvancedWiringKit;
            case "EGLASS": return TechType.EnameledGlass;
            case "LUBE": return TechType.Lubricant;
            case "MESH": return TechType.FiberMesh;
            case "POLY": return TechType.Polyaniline;
            case "ARAMID": return TechType.AramidFibers;
            case "PUSTULE": return TechType.KelpRootPustule;
            case "SULFUR": return TechType.Sulphur;
            case "URANIUM": return TechType.UraniniteCrystal;
            case "SCRAP": return TechType.ScrapMetal;
            case "WIRE": return TechType.CopperWire;
            case "CHIP": return TechType.ComputerChip;
            case "FUR": return TechType.SnowStalkerFur;
        }
        return char.IsLetter(filter[0]) && Enum.TryParse(filter, true, out TechType type) ? type : TechType.None;
    }

    internal static bool Metal(TechType type) =>
        type is TechType.Titanium or TechType.Copper or TechType.Gold or TechType.Silver or TechType.Lead or
            TechType.Lithium or TechType.Nickel or TechType.ScrapMetal;

    internal static bool Gem(TechType type) =>
        type is TechType.Quartz or TechType.Diamond or TechType.Magnetite or TechType.Salt or TechType.Kyanite or
            TechType.AluminumOxide or TechType.UraniniteCrystal or TechType.Sulphur;

    internal static bool Plant(TechType type) =>
        type is TechType.KelpRootPustule or TechType.FiberMesh or TechType.Silicone or TechType.Lubricant or TechType.Benzene;

    internal static bool Part(TechType type) =>
        SmallPorts.Material(type) && !Metal(type) && !Gem(type) && !Plant(type) && type != TechType.SnowStalkerFur;

    internal static bool Prefer(int score, float squaredDistance, int current, float nearest, int range) =>
        score > 0 && squaredDistance >= 0f && squaredDistance <= range * range &&
        (score > current || (score == current && squaredDistance < nearest));

    [HarmonyPostfix, HarmonyPatch(typeof(StorageContainer), nameof(StorageContainer.Open))]
    private static void Opened(StorageContainer __instance)
    {
        if (!__instance.GetOpen()) return;
        if (__instance.storageLabel==LockerCapacity.Title) LockerEditor.Select(__instance);
        if (Runtime.Current?[Key.AutoSort] != 1) return;
        var text = Label(__instance);
        if (__instance.storageLabel==LockerCapacity.Title)
        {
            Notices.Enqueue(CanRoute(text,Runtime.Current,true) && Runtime.Current?[Key.QuickStore]==1 ?
                "F4 opens locker settings. Press B to deposit materials." : "Press F4 for locker settings.");
            return;
        }
        if (Runtime.Current?[Key.SortSigns]!=1) return;
        if (IsInput(text)) Notices.Enqueue(Runtime.Current?[Key.QuickStore]==1 ?
            "Press B to unload materials. Close the sorter to route stored items." : "Close the sorter to route stored materials.");
        else if (text?.StartsWith("+", StringComparison.Ordinal) == true)
            Notices.Enqueue("Try +Copper, +Ore, +Parts or +All. End the name with * to keep this locker private.");
    }

    internal static string Label(StorageContainer locker)
    {
        if(locker.TryGetComponent<LockerDisplay>(out var display) && display.Data!=null) return display.Data;
        var sign = locker.GetComponentInChildren<ColoredLabel>(true);
        return sign && sign.signInput ? sign.signInput.text : null;
    }

    internal static void Tick()
    {
#if !COOP
        var policy = Runtime.Current;
        if (policy?[Key.AutoSort] != 1 || !Player.main || !Inventory.main || Time.timeScale <= 0 ||
            Time.realtimeSinceStartup < nextSort) return;
        nextSort = Time.realtimeSinceStartup + policy[Key.SortDelay];
        if(policy[Key.Unload]==1)
        {
            try { DockUnload.Tick(policy,Inputs); }
            catch(Exception ex) { Debug.LogWarning("[BZ Mods] Unloading paused. "+ex.Message); }
        }
        for (int i = Inputs.Count - 1; i >= 0; --i)
        {
            var input = Inputs[i];
            if (!input) { Inputs.RemoveAt(i); continue; }
            if (!Available(input) || input.GetOpen() || !CanRoute(Label(input),policy,input.storageLabel==LockerCapacity.Title)) continue;
            try { Sweep(input, policy[Key.SortRange]); }
            catch (Exception ex) { Debug.LogWarning("[BZ Mods] Sorting paused. " + ex.Message); }
        }
#endif
    }

#if !COOP
    private static readonly List<StorageContainer> Inputs = new();
    private static float nextSort;

    [HarmonyPostfix, HarmonyPatch(typeof(StorageContainer), nameof(StorageContainer.Awake))]
    private static void Track(StorageContainer __instance)
    {
        if (!Inputs.Contains(__instance)) Inputs.Add(__instance);
    }

    internal static bool Available(StorageContainer locker)
    {
        if (!locker || !locker.isActiveAndEnabled || !locker.container?.tr || !locker.container.tr.parent) return false;
        var unit = locker.container.tr.parent.GetComponent<Constructable>();
        return unit && unit.constructed && Workshop.NativeLocker(unit.techType);
    }

    private static ItemsContainer Find(StorageContainer input, StorageContainer[] lockers, Pickupable item, int range)
    {
        int rank = 0;
        float nearest = float.MaxValue;
        ItemsContainer best = null;
        var type = item.GetTechType();
        var habitat = input.GetComponentInParent<Base>();
        foreach (var other in lockers)
        {
            if (other == input || !Available(other) || other.GetOpen() || other.GetComponentInParent<Base>() != habitat) continue;
            float distance = (other.transform.position - input.transform.position).sqrMagnitude;
            var destination=Label(other);
            if(!ReceiverAllowed(destination,Runtime.Current,other.storageLabel==LockerCapacity.Title)) continue;
            int score = Rank(destination, type, other.container.GetCount(type) > 0);
            if (!Prefer(score, distance, rank, nearest, range) || !other.container.HasRoomFor(item) ||
                !((IItemsContainer)other.container).AllowedToAdd(item, false)) continue;
            best = other.container;
            rank = score;
            nearest = distance;
        }
        return best;
    }

    private static void Sweep(StorageContainer input, int range)
    {
        var habitat = input.GetComponentInParent<Base>();
        if (!habitat || input.container.count == 0) return;
        var lockers = habitat.GetComponentsInChildren<StorageContainer>();
        foreach (var entry in input.container)
        {
            if (entry == null || !entry.item || entry.container != input.container || !entry.isEnabled ||
                !Routable(Label(input),entry.techType) || !entry.CanDrag(false)) continue;
            var target = Find(input, lockers, entry.item, range);
            if (target == null) continue;
            // Atomic native add: validates, removes from previous container,
            // then inserts the existing InventoryItem. Never swap or clone.
            ((IItemsContainer)target).AddItem(entry);
            return;
        }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Inventory), nameof(Inventory.AddOrSwap),
        new[] { typeof(InventoryItem), typeof(IItemsContainer) })]
    private static void Deposit(InventoryItem __0, ref IItemsContainer __1)
    {
        var rules = Runtime.Current;
        if (rules?[Key.AutoSort] != 1 || !Inventory.main || __0?.container != Inventory.main.container ||
            !__0.item || !(__1 is ItemsContainer source) ||
            !source.tr || !source.tr.parent) return;
        var input = source.tr.parent.GetComponent<StorageContainer>();
        if (!Available(input) || !input.GetOpen() || !CanRoute(Label(input),rules,input.storageLabel==LockerCapacity.Title) || !Routable(Label(input),__0.techType)) return;
        var habitat = input.GetComponentInParent<Base>();
        if (!habitat) return;
        var target = Find(input, habitat.GetComponentsInChildren<StorageContainer>(), __0.item, rules[Key.SortRange]);
        if (target != null) __1 = target;
    }
#endif
}
