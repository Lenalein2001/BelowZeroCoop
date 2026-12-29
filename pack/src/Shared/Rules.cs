using System;
using System.Globalization;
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
    SorterColumns, SorterRows, WallColumns, WallRows, StandingColumns, StandingRows, SteamJoin }

internal sealed class Option
{
    internal readonly string Label;
    internal readonly int Min, Max, Default, Step;
    internal Option(string label, int min, int max, int initial, int step = 1)
    {
        Label = label;
        Min = min;
        Max = max;
        Default = initial;
        Step = step;
    }
    internal bool Accepts(int value) => value >= Min && value <= Max && (value - Min) % Step == 0;
}

internal sealed class Rules
{
    internal static readonly Option[] Options =
    {
        new("Seatruck acceleration MK1 (%)", 100, 150, 135, 5),
        new("Seatruck acceleration MK2 (%)", 155, 250, 200, 5),
        new("Extra motor power use (%)", 0, 100, 20, 5),
        new("Power saved by regulator (%)", 0, 50, 25, 5),
        new("Prawn jet duration MK2 (%)", 100, 300, 175, 5),
        new("Prawn stride assist (%)", 100, 200, 135, 5),
        new("Open lockers through labels", 0, 1, 1),
        new("Pick up nearby items with P", 0, 1, 1),
        new("Craft from lockers within (m)", 0, 100, 30, 5),
        new("Minimum Seatruck acceleration (%)", 100, 250, 100, 5),
        new("Hide unexplored areas", 0, 1, 1),
        new("Map reveal distance (m)", 0, 200, 100, 10),
        new("Show coordinates and biome", 0, 1, 0),
        new("Fog transparency (%)", 0, 100, 0, 5),
        new("Store matching resources with B", 0, 1, 1),
        new("Fade distant scanner blips", 0, 1, 1),
        new("Enable automatic sorting", 0, 1, 1),
        new("Sorting range (m)", 5, 100, 50, 5),
        new("Maximum crafts per batch", 1, 25, 10),
        new("Attach furnishings to built surfaces", 0, 1, 1),
        new("Mount wall furnishings on ceilings", 0, 1, 1),
        new("Construction speed (%)", 50, 200, 100, 10),
        new("Enable Tech Pistol", 0, 1, 1),
        new("Cannon damage", 1, 300, 150),
        new("Targeting range (m)", 5, 60, 40, 5),
        new("Extra minerals per additional player", 0, 3, 1),
        new("Maximum drops per resource", 1, 8, 4),
        new("Food loss (%)", 0, 300, 50, 5),
        new("Water loss (%)", 0, 300, 50, 5),
        new("Food and water needed to heal", 50, 200, 150, 5),
        new("Minimum Prawn acceleration (%)", 100, 200, 100, 5),
        new("Battery and power cell charging (%)", 25, 400, 100, 25),
        new("Swimming oxygen use (%)", 25, 200, 100, 5),
        new("Cannon blast radius (m)", 0, 15, 5),
        new("Laser pulse damage", 1, 100, 18),
        new("Cannon charge speed (%)", 25, 300, 100, 25),
        new("Seconds between sorting passes", 1, 10, 1),
        new("Allow free furniture placement", 0, 1, 0),
        new("Allow locking a build preview", 0, 1, 1),
        new("Extra mineral rolls in empty slots", 0, 4, 1),
        new("Fabricator speed (%)", 50, 300, 100, 10),
        new("First aid kit healing", 5, 100, 50, 5),
        new("Knife reach (%)", 50, 200, 100, 10),
        new("Knife damage (%)", 25, 300, 100, 25),
        new("Handheld tool power use (%)", 0, 300, 100, 10),
        new("Food spoilage rate (%)", 0, 300, 100, 10),
        new("Eat and drink underwater", 0, 1, 1),
        new("Use first aid kits underwater", 0, 1, 1),
        new("Damage taken by the player (%)", 25, 300, 100, 25),
        new("Catch fish by hand", 0, 1, 1),
        new("Break outcrops by hand", 0, 1, 1),
        new("Health restored by a meal", 0, 25, 0),
        new("Seaglide speed (%)", 50, 200, 150, 5),
        new("Swimming speed (%)", 50, 200, 100, 5),
        new("Walking and running speed (%)", 50, 175, 100, 5),
        new("Seatruck and Prawn engine power use (%)", 10, 250, 100, 5),
        new("Use builder power inside bases", 0, 1, 0),
        new("Starvation and dehydration damage (%)", 0, 300, 100, 5),
        new("Unload docked vehicles", 0, 1, 1),
        new("Allow guests to customize lockers", 0, 1, 0),
        new("Locker display range (m)", 1, 10, 3),
        new("Show undiscovered items in filters", 0, 1, 1),
        new("Sort cargo after unloading", 0, 1, 1),
        new("Include regular lockers with sorting labels", 0, 1, 1),
        new("Unlock sorting lockers from the start", 0, 1, 0),
        new("Sorters and unloaders • columns", 5, 8, 8),
        new("Sorters and unloaders • rows", 6, 10, 10),
        new("Wall receivers • columns", 5, 8, 8),
        new("Wall receivers • rows", 6, 10, 10),
        new("Standing receivers • columns", 5, 8, 8),
        new("Standing receivers • rows", 6, 10, 10),
        new("Allow Steam friends to join", 0, 1, 1)
    };

    internal static readonly Rules Default = new(Array.ConvertAll(Options, o => o.Default));
    // Keep the wire indices stable while grouping related controls together.
    internal static readonly Key[] MenuOrder={
        Key.Drive1,Key.Drive2,Key.Drain,Key.Saver,Key.Jet,Key.Stride,Key.PrawnSpeed,Key.MotorCost,Key.Cruise,
        Key.Labels,Key.Pickup,Key.ScannerBlips,Key.SteamJoin,Key.Fog,Key.Radius,Key.Coordinates,Key.FogTransparency,
        Key.AutoSort,Key.SortRange,Key.SortDelay,Key.Unload,Key.RouteCargo,Key.LockerEdits,Key.LockerDisplay,
        Key.ShowAllFilters,Key.SortSigns,Key.SorterStart,Key.QuickStore,Key.Range,Key.Bulk,Key.CraftSpeed,
        Key.SorterColumns,Key.SorterRows,Key.WallColumns,Key.WallRows,Key.StandingColumns,Key.StandingRows,
        Key.Attach,Key.Ceiling,Key.BuildFree,Key.BuildLock,Key.BuildSpeed,Key.BuilderInside,
        Key.Pistol,Key.PistolRange,Key.LaserPower,Key.PistolPower,Key.PistolBlast,Key.CannonCharge,
        Key.ResourceRolls,Key.Resources,Key.ResourceCap,
        Key.GlideSpeed,Key.SwimSpeed,Key.WalkSpeed,Key.ToolCost,Key.Charging,Key.KnifeReach,Key.KnifeDamage,
        Key.FoodLoss,Key.WaterLoss,Key.FoodDecay,Key.OxygenCost,Key.Starvation,Key.SuitDamage,Key.HealThreshold,
        Key.Medkit,Key.HealOnEat,Key.UnderwaterEating,Key.UnderwaterHealing,Key.BareFish,Key.BareOutcrop
    };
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
        int percent = mk2 ? this[Key.Drive2] : mk1 ? this[Key.Drive1] : 100;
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
            first == (int)Key.PistolBlast || first == (int)Key.Unload || first == (int)Key.SteamJoin) &&
            Array.LastIndexOf(seen, true) == first - 1)
            for (int i = first; i < seen.Length; ++i)
            {
                values[i] = Options[i].Default;
                seen[i] = true;
            }
        return Array.TrueForAll(seen, x => x) ? Create(values) : null;
    }
}
