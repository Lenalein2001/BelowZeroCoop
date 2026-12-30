using System;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;

namespace BelowZeroMods;

// Indices are also the wire order. Change Wire.Schema for incompatible changes.
internal enum Key { Drive1, Drive2, Drain, Saver, Jet, Stride, Labels, Pickup, Range, Cruise, Fog, Radius, Coordinates, FogTransparency, QuickStore, ScannerBlips,
    AutoSort, SortRange, Bulk, Attach, Ceiling, BuildSpeed, Pistol, PistolPower, PistolRange, Resources, ResourceCap,
    FoodLoss, WaterLoss, HealThreshold, PrawnSpeed, Charging, OxygenCost,
    PistolBlast, LaserPower, CannonCharge, SortDelay, BuildFree, BuildLock, ResourceRolls,
    CraftSpeed, Medkit, KnifeReach, KnifeDamage, ToolCost, FoodDecay, UnderwaterEating, UnderwaterHealing,
    SuitDamage, BareFish, BareOutcrop, HealOnEat, GlideSpeed, SwimSpeed, WalkSpeed, MotorCost, BuilderInside, Starvation,
    Unload, LockerEdits, LockerDisplay, ShowAllFilters, RouteCargo, SortSigns, SorterStart,
    SorterColumns, SorterRows, WallColumns, WallRows, StandingColumns, StandingRows, SteamJoin,
    MapReadout, MapFriends, MapOpacity, IconSize,
    ScannerBoost, NoShiny, InventoryMonitor, Aeyos, UiTweaks, GrappleUpgrade, SwimCharge, LooseBatteries,
    SnapGrid, SnapStep, ColdRate, FlareSteady, MonitorScreens, MonitorTake, MonitorIdle,
    ScanRadius, ScanBonus, ScanLimit, ScanSeconds, ScanFaster, ScanPulse, StorageHints }

internal sealed class Option
{
    internal readonly string Label, Description;
    internal string Limits => Max == 1 ? "" :
        FormattableString.Invariant($"{Min}–{Max}    Default {Default}");
    internal readonly int Min, Max, Default, Step;
    internal Option(string label, string description, int min, int max, int initial, int step = 1)
    {
        Label = label;
        Description = description;
        Min = min;
        Max = max;
        Default = initial;
        Step = step;
    }
    internal bool Accepts(int value) => value >= Min && value <= Max && (value - Min) % Step == 0;
}

internal sealed class Rules
{
    internal const int BatchLimit = 50;
    internal static readonly Option[] Options =
    {
        new("Seatruck MK1 acceleration (%)", "Sets acceleration with the first Seatruck drive installed.", 100, 300, 135, 5),
        new("Seatruck MK2 acceleration (%)", "The faster drive wins when both Seatruck modules are installed.", 100, 500, 200, 5),
        new("Extra motor power use (%)", "Adds this much power use when a Seatruck drive boosts acceleration.", 0, 500, 20, 5),
        new("Power saved by regulator (%)", "Cuts Seatruck motor power use with a regulator installed.", 0, 95, 25, 5),
        new("Prawn jet duration MK2 (%)", "Affects the MK2 jets. Set 200% to fly twice as long on a full tank.", 25, 1000, 175, 5),
        new("Prawn stride assist (%)", "Boosts horizontal acceleration with the stride module installed.", 100, 500, 135, 5),
        new("Open lockers through labels", "Click a label to open its locker. Hold Left Ctrl to edit the label.", 0, 1, 1),
        new("Pick up nearby items with P", "Press P to collect one loose item within 3 m.", 0, 1, 1),
        new("Craft from lockers within (m)", "Pull ingredients from nearby lockers in this base. Set 0 for backpack only.", 0, 500, 30, 5),
        new("Base Seatruck acceleration (%)", "Applies even without a drive. A faster installed drive takes priority.", 100, 500, 100, 5),
        new("Hide unexplored areas", "Keep unexplored parts of the map covered until someone visits them.", 0, 1, 1),
        new("Map reveal distance (m)", "Uncover the map within this distance as you explore.", 0, 500, 100, 10),
        new("Show cursor details on the map", "Point at the map to see coordinates and the biome under your cursor.", 0, 1, 0),
        new("Fog transparency (%)", "At 0% fog is solid. At 100% you can see through it.", 0, 100, 0, 5),
        new("Store matching items with B", "Press B in a locker to put away matching materials. Press B again to stop.", 0, 1, 1),
        new("Fade distant scanner blips", "Shrink and fade distant scanner markers to clear your view.", 0, 1, 1),
        new("Enable automatic sorting", "Send items from sorters to matching receivers. Press F4 to edit a locker.", 0, 1, 1),
        new("Sorting range (m)", "Limit how far a sorter or dock unloader can reach inside the base.", 5, 500, 50, 5),
        new("Maximum crafts per batch", "Scroll over a recipe to set the batch size. Shift-click for the maximum.", 1, BatchLimit, 10),
        new("Attach furniture to surfaces", "Press T while building to switch surface attachment on or off.", 0, 1, 1),
        new("Mount furniture on ceilings", "Place wall fixtures on the underside of a ceiling.", 0, 1, 1),
        new("Construction speed (%)", "Higher values reduce the time the builder spends on each ingredient.", 10, 1000, 100, 10),
        new("Enable Tech Pistol", "Use Alternate Tool to switch modes. Hold Right Hand to fire or charge.", 0, 1, 1),
        new("Charged cannon damage", "Sets damage on impact at full charge. Release early for a weaker shot.", 1, 1500, 150),
        new("Tech Pistol range (m)", "Limits how far the pistol can hit creatures in any mode.", 1, 150, 40),
        new("Bonus minerals per extra player", "Add this many minerals per extra connected player, up to the drop limit.", 0, 10, 1),
        new("Maximum drops per resource", "Cap total mineral drops from one resource, including the original drop.", 1, 32, 4),
        new("Food loss (%)", "Set 100% for normal hunger or 0% to stop food loss over time.", 0, 1000, 50, 5),
        new("Water loss (%)", "Set 100% for normal thirst or 0% to stop water loss over time.", 0, 1000, 50, 5),
        new("Food and water needed to heal", "Natural healing starts above this combined food and water level.", 0, 200, 150, 5),
        new("Base Prawn acceleration (%)", "Sets horizontal acceleration before any faster stride assist applies.", 100, 500, 100, 5),
        new("Battery and cell charging (%)", "Set 200% to recharge batteries and power cells twice as fast.", 25, 1000, 100, 25),
        new("Swimming oxygen use (%)", "Sets oxygen used per breath. At 0% swimming costs no oxygen.", 0, 500, 100, 5),
        new("Cannon blast radius (m)", "Splash damage falls off with distance. Set 0 for direct hits only.", 0, 30, 5),
        new("Laser damage per tick", "Sets damage each time the held laser hits, up to four times a second.", 1, 500, 18),
        new("Cannon charge speed (%)", "Higher values shorten the time needed to charge a plasma shot.", 25, 500, 100, 25),
        new("Sorting interval (s)", "Wait this long between automatic passes. Longer intervals reduce load.", 1, 120, 1),
        new("Free furniture placement", "Press G to allow overlapping furniture. Check placement before building.", 0, 1, 0),
        new("Lock build previews", "Press F to hold a preview in place. Press F again to release it.", 0, 1, 1),
        new("Extra rolls for empty mineral slots", "Give newly generated empty slots more chances to contain a mineral.", 0, 20, 1),
        new("Fabricator speed (%)", "Higher values finish each recipe faster. Each craft takes at least 0.9 s.", 25, 1000, 100, 5),
        new("First aid kit healing", "Restore this much health per kit, up to your maximum health.", 1, 250, 50),
        new("Knife reach (%)", "Sets how far away the knife can hit a target.", 25, 500, 100, 5),
        new("Knife damage (%)", "Set 200% to deal double damage with each knife strike.", 0, 1000, 100, 25),
        new("Handheld tool power use (%)", "Set 0% to use handheld tools without draining their batteries.", 0, 1000, 100, 10),
        new("Food spoilage rate (%)", "Higher values spoil food faster. Set 0% to keep it fresh.", 0, 1000, 100, 10),
        new("Eat and drink underwater", "When off, surface or go inside before eating or drinking.", 0, 1, 1),
        new("Use first aid kits underwater", "When off, surface or go inside before using a first aid kit.", 0, 1, 1),
        new("Player damage taken (%)", "Scale incoming player damage. At 0% hits cause no health loss.", 0, 1000, 100, 25),
        new("Catch fish by hand", "When off, you need another way to catch fish while swimming.", 0, 1, 1),
        new("Break outcrops by hand", "When off, use a tool or vehicle to break mineral outcrops.", 0, 1, 1),
        new("Health restored by a meal", "Fresh food restores this much extra health. Rotten food gives no bonus.", 0, 100, 0),
        new("Seaglide speed (%)", "Adjust swimming speed while using a Seaglide.", 10, 500, 150, 5),
        new("Swimming speed (%)", "Adjust swimming speed without a Seaglide.", 10, 500, 100, 5),
        new("Walking and running speed (%)", "Adjust forward speed on land and inside your base.", 10, 500, 100, 5),
        new("Vehicle power use (%)", "Set the base engine cost for the Seatruck and Prawn. Set 0% for free power.", 0, 500, 100, 5),
        new("Use builder power inside bases", "When off, the Habitat Builder uses no battery inside a base.", 0, 1, 0),
        new("Hunger and thirst damage (%)", "Scale health loss when food or water runs out.", 0, 1000, 100, 5),
        new("Unload docked vehicles", "Build a dock unloader near a moonpool or Seatruck dock to collect cargo.", 0, 1, 1),
        new("Let guests customize lockers", "Let guests use F4 to change locker names, colors and sorting filters.", 0, 1, 0),
        new("Locker display range (m)", "Show locker details when a player comes within this distance.", 1, 40, 3),
        new("Show undiscovered filters", "Include items you haven’t discovered yet when choosing receiver filters.", 0, 1, 1),
        new("Sort cargo after unloading", "Send unloaded items to receivers. When off, they stay in the unloader.", 0, 1, 1),
        new("Sort with regular locker labels", "Use SORT on an input locker and a leading + on a matching receiver.", 0, 1, 1),
        new("Unlock sorters from the start", "Make sorting lockers available without waiting for the usual unlock.", 0, 1, 0),
        new("Sorters and unloaders • columns", "Sets the width of new sorters and unloaders. Existing storage stays intact.", 5, 8, 8),
        new("Sorters and unloaders • rows", "Sets the height of new sorters and unloaders. Existing storage stays intact.", 6, 10, 10),
        new("Wall receivers • columns", "Sets the width of new wall receivers. Existing storage stays intact.", 5, 8, 8),
        new("Wall receivers • rows", "Sets the height of new wall receivers. Existing storage stays intact.", 6, 10, 10),
        new("Standing receivers • columns", "Sets the width of new standing receivers. Existing storage stays intact.", 5, 8, 8),
        new("Standing receivers • rows", "Sets the height of new standing receivers. Existing storage stays intact.", 6, 10, 10),
        new("Allow Steam friends to join", "Let Steam friends join your world. Turning this off keeps players connected.", 0, 1, 1),
        new("Show position, depth and biome", "Press M to check your coordinates, depth and biome on either map layer.", 0, 1, 1),
        new("Show teammates on the map", "Show markers for other players in your current world.", 0, 1, 1),
        new("Map opacity (%)", "Lower values make it easier to see the world through the map.", 5, 100, 90, 5),
        new("Map icon size (%)", "Scale map markers and teammate labels without changing map zoom.", 25, 300, 110, 5),
        new("Custom scanner room settings", "Override scanner range and timing with the settings below.", 0, 1, 1),
        new("Stop Sea Monkey trades and theft", "Leave your tools alone and stop Sea Monkeys from offering gifts.", 0, 1, 1),
        new("Show locker resource totals", "See stored resource counts while looking at a locker.", 0, 1, 1),
        new("Extra interaction shortcuts", "Hold X for temporary free placement when the host allows it.", 0, 1, 1),
        new("PDA and builder shortcuts", "Enable extra controls for navigating the PDA and building menus.", 0, 1, 1),
        new("Improve the Prawn grappling arm", "Use the upgraded grappling arm for a longer, stronger pull.", 0, 1, 1),
        new("Charge carried tools with fins", "Swim with charge fins to recharge tools carried in your inventory.", 0, 1, 1),
        new("Also charge spare batteries", "Include loose batteries when the fins charge your backpack.", 0, 1, 0),
        new("Snap furniture to a grid", "Middle-click while placing furniture to switch grid snapping on or off.", 0, 1, 1),
        new("Furniture grid spacing (cm)", "Set the distance between snap points when placing furniture in a base.", 5, 200, 25, 5),
        new("Cold gain (%)", "Scale how quickly you get cold. Set 0% to prevent cooling.", 0, 1000, 100, 5),
        new("Keep lit flares steady", "Stop lit flares from flickering without changing their burn time.", 0, 1, 1),
        new("Build Resource Monitors", "Unlock both wall screens with the Modification Station blueprint.", 0, 1, 1),
        new("Take items from monitors", "Select an item on a screen to take one from an accessible locker.", 0, 1, 1),
        new("Screen sleep delay (s)", "Put idle screens to sleep after this delay. Set 0 to keep them on.", 0, 600, 20, 5),
        new("Starting scan range (m)", "Set range before upgrades. The maximum range below still applies.", 50, 500, 400, 50),
        new("Range per module (m)", "Each range module adds this distance, up to the maximum scan range.", 0, 500, 50, 25),
        new("Maximum scan range (m)", "Limit the total radius after adding all scanner range modules.", 50, 500, 500, 50),
        new("Seconds per scan", "Set the time between scans before speed modules are installed.", 1, 300, 10),
        new("Time saved per module (s)", "Each speed module saves this many seconds. Scans take at least 1 s.", 0, 60, 3),
        new("Show the hologram pulse", "Show the moving scan effect on the scanner room hologram.", 0, 1, 1),
        new("Dim items that won’t fit", "Dim inventory items when there’s no room in the open container.", 0, 1, 1)
    };

    internal static readonly Rules Default = new(Array.ConvertAll(Options, o => o.Default));
    // Keep the wire indices stable while grouping related controls together.
    internal static readonly (string Title,Key[] Keys)[] Sections={
        ("General", new[]{Key.SteamJoin,Key.Labels,Key.Pickup,Key.ScannerBlips,Key.QuickStore}),
        ("Map", new[]{Key.MapReadout,Key.MapFriends,Key.Coordinates,Key.MapOpacity,Key.IconSize,Key.Fog,Key.Radius,Key.FogTransparency}),
        ("Crafting and resources", new[]{Key.Range,Key.Bulk,Key.CraftSpeed,Key.ResourceRolls,Key.Resources,Key.ResourceCap}),
        ("Sorting and unloading", new[]{Key.AutoSort,Key.SortRange,Key.SortDelay,Key.Unload,Key.RouteCargo,Key.LockerEdits,
            Key.LockerDisplay,Key.ShowAllFilters,Key.SortSigns,Key.SorterStart}),
        ("Locker sizes", new[]{Key.SorterColumns,Key.SorterRows,Key.WallColumns,Key.WallRows,Key.StandingColumns,Key.StandingRows}),
        ("Building", new[]{Key.Attach,Key.Ceiling,Key.BuildFree,Key.BuildLock,Key.BuildSpeed,Key.BuilderInside}),
        ("Vehicles", new[]{Key.Drive1,Key.Drive2,Key.Drain,Key.Saver,Key.Jet,Key.Stride,Key.PrawnSpeed,Key.MotorCost,Key.Cruise}),
        ("Tech Pistol", new[]{Key.Pistol,Key.PistolRange,Key.LaserPower,Key.PistolPower,Key.PistolBlast,Key.CannonCharge}),
        ("Movement and tools", new[]{Key.GlideSpeed,Key.SwimSpeed,Key.WalkSpeed,Key.ToolCost,Key.Charging,Key.KnifeReach,Key.KnifeDamage}),
        ("Survival", new[]{Key.FoodLoss,Key.WaterLoss,Key.FoodDecay,Key.OxygenCost,Key.Starvation,Key.SuitDamage,Key.BareFish,Key.BareOutcrop}),
        ("Health", new[]{Key.HealThreshold,Key.Medkit,Key.HealOnEat,Key.UnderwaterEating,Key.UnderwaterHealing}),
        ("Resource Monitor", new[]{Key.MonitorScreens,Key.MonitorTake,Key.MonitorIdle,Key.InventoryMonitor}),
        ("Scanner room", new[]{Key.ScannerBoost,Key.ScanRadius,Key.ScanBonus,Key.ScanLimit,Key.ScanSeconds,Key.ScanFaster,Key.ScanPulse}),
        ("Vortex tools", new[]{Key.NoShiny,Key.Aeyos,Key.UiTweaks,Key.StorageHints,Key.GrappleUpgrade,Key.SwimCharge,Key.LooseBatteries}),
        ("Vortex building and survival", new[]{Key.SnapGrid,Key.SnapStep,Key.ColdRate,Key.FlareSteady})
    };
    internal static readonly Key[] MenuOrder=Sections.SelectMany(s=>s.Keys).ToArray();
    internal static bool VisibleInSolo(Key key) =>
        !(key>=Key.Range && key<Key.QuickStore) && key!=Key.Resources && key!=Key.ResourceCap &&
        key!=Key.LockerEdits && key!=Key.SteamJoin && key<Key.MapReadout;
    private readonly int[] values;
    internal int this[Key key] => values[(int)key];

    private Rules(int[] validated) => values = validated;

    internal static Rules Create(int[] data)
    {
        if (data == null || data.Length != Options.Length) return null;
        for (int i = 0; i < data.Length; ++i)
            if (!Options[i].Accepts(data[i])) return null;
        return new Rules((int[])data.Clone());
    }

    internal Rules With(Key key, int value)
    {
        if (!Options[(int)key].Accepts(value)) throw new ArgumentOutOfRangeException(nameof(value));
        var copy = (int[])values.Clone();
        copy[(int)key] = value;
        return new Rules(copy);
    }

    internal float Drive(bool mk1, bool mk2)
    {
        int percent = Math.Max(mk1 ? this[Key.Drive1] : 100, mk2 ? this[Key.Drive2] : 100);
#if COOP
        percent = Math.Max(percent, this[Key.Cruise]);
#endif
        return percent / 100f;
    }
    internal float Draw(float drive, bool regulator) =>
        (drive > 1f ? 1f + this[Key.Drain] / 100f : 1f) * (regulator ? 1f - this[Key.Saver] / 100f : 1f)
        * (this[Key.MotorCost]/100f);

    internal float JetPower(float before, float after) =>
        after <= 0f || after >= before ? after : before - (before - after) * 100f / this[Key.Jet];

    internal string Serialize()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < values.Length; ++i)
            sb.Append((Key)i).Append('=').AppendLine(values[i].ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    internal static Rules Parse(string text)
    {
        var values = new int[Options.Length];
        var seen = new bool[Options.Length];
        using var reader = new StringReader(text);
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var pair = line.Split('=');
            if (pair.Length != 2 || !Enum.TryParse(pair[0], out Key key) ||
                key.ToString() != pair[0] || !Enum.IsDefined(typeof(Key), key) || seen[(int)key] ||
                !int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out values[(int)key])) return null;
            seen[(int)key] = true;
        }
        // Migrate only complete prior schemas. Never fill gaps in a partially written file.
        int first = Array.IndexOf(seen, false);
        if ((first == (int)Key.Cruise || first == (int)Key.QuickStore || first == (int)Key.AutoSort ||
            first == (int)Key.PistolBlast || first == (int)Key.Unload || first == (int)Key.SteamJoin || first == (int)Key.MapReadout ||
            first == (int)Key.ScannerBoost || first == (int)Key.MonitorScreens) &&
            Array.LastIndexOf(seen, true) == first - 1)
            for (int i = first; i < seen.Length; ++i)
            {
                values[i] = Options[i].Default;
                seen[i] = true;
            }
        return Array.TrueForAll(seen, x => x) ? Create(values) : null;
    }
}
