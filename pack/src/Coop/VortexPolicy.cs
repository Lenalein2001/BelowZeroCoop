using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BelowZeroMods;

// The signed pack contains the implementations. This file is data, never a
// filename to resolve, an assembly to load, a command or a source of settings.
internal static class VortexPolicy
{
    internal const string Path="BelowZeroCoop/Features.txt";
    private const string Header="Below Zero Co-op features v1\n";
    internal static readonly Dictionary<string,Key[]> Features=new(StringComparer.Ordinal)
    {
        ["AeyosQoL"]=new[]{Key.Aeyos},
        ["BetterScannerBlipsBZ"]=new[]{Key.ScannerBlips},
        ["BetterScannerRoom"]=new[]{Key.ScannerBoost,Key.ScanRadius,Key.ScanBonus,Key.ScanLimit,Key.ScanSeconds,Key.ScanFaster,Key.ScanPulse},
        ["NoShinyForYou"]=new[]{Key.NoShiny},
        ["PrawnSuitGrapplingArmUpgrade"]=new[]{Key.GrappleUpgrade},
        ["ResourceMonitor"]=new[]{Key.InventoryMonitor,Key.MonitorScreens,Key.MonitorTake,Key.MonitorIdle},
        ["SnapBuilder"]=new[]{Key.SnapGrid,Key.SnapStep},
        ["SwimChargeInventory"]=new[]{Key.SwimCharge,Key.LooseBatteries},
        ["TweaksAndFixes"]=new[]{Key.ColdRate,Key.FlareSteady,Key.StorageHints},
        ["UITweaks"]=new[]{Key.UiTweaks}
    };

    internal static byte[] Encode(IEnumerable<string> names)
    {
        var items=names.OrderBy(s=>s,StringComparer.Ordinal).ToArray();
        if(items.Length==0 || items.Length>Features.Count || items.Distinct().Count()!=items.Length ||
            items.Any(s=>!Features.ContainsKey(s))) throw new InvalidDataException("Unknown co-op feature list.");
        return Encoding.ASCII.GetBytes(Header+string.Join("\n",items)+"\n");
    }

    internal static string[] Read(ModSet set)
    {
        var file=set?.Files.SingleOrDefault(f=>string.Equals(f.Path,Path,StringComparison.OrdinalIgnoreCase));
        if(file==null)return Array.Empty<string>();
        if(file.Path!=Path || file.Size>1024 || file.Size<=Header.Length)
            throw new InvalidDataException("Check the co-op feature list.");
        string text=Encoding.ASCII.GetString(set.Bytes,file.Start,file.Size);
        var names=text.Substring(Header.Length).Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries);
        if(!Encode(names).SequenceEqual(set.Bytes.Skip(file.Start).Take(file.Size)))
            throw new InvalidDataException("Check the co-op feature list.");
        return names;
    }

#if COOP
    private static volatile HashSet<Key> available=new();
    internal static void Bind(ModSet set)
    {
        available=new HashSet<Key>(Read(set).SelectMany(name=>Features[name]));
    }
    internal static bool Available(Key key) => available.Contains(key);
    internal static bool On(Key key) => Available(key) && Runtime.Current?[key]==1;
#endif
}
