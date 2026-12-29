using System;
using System.Collections.Generic;
using BelowZeroMods;
using Subnautica.Network.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Structures;
using Metadata = Subnautica.Network.Models.Metadata;

internal static partial class Integration
{
    private static void AutoSortTests()
    {
        int Rank(string label, TechType item = TechType.Quartz, bool seed = false) => AutoSort.Rank(label, item, seed);
        Check(AutoSort.IsInput("sOrT\u200B") && !AutoSort.IsInput("SORT*") && !AutoSort.IsInput("+Sort"), "sorter input only");
        Check(Rank("+Quartz") == 4 && Rank("+Quartz", TechType.Gold, true) == 0, "strict item");
        Check(Rank("+Copper Wire", TechType.CopperWire) == 4 && Rank("+Wire", TechType.CopperWire) == 4, "spaced and short names");
        Check(Rank("+Metal", TechType.Copper) == 3 && Rank("+Metal", TechType.Quartz, true) == 0, "metal filter");
        Check(Rank("+Ore") == 3 && Rank("+Ore", TechType.Titanium) == 3, "raw material group");
        Check(Rank("+Gem") == 3 && Rank("+Ruby", TechType.AluminumOxide) == 4, "gem and Ruby filters");
        Check(Rank("+Plants", TechType.Lubricant) == 3 && Rank("+Parts", TechType.Glass) == 3, "plants and parts");
        Check(Rank("+Knife", TechType.Quartz, true) == 0, "named equipment does not accept a mismatched seed");
        Check(Rank("+Shelf", TechType.Quartz, true) == 2 && Rank("+Shelf") == 0, "custom seed");
        Check(Rank("+Ti,Cu", TechType.Copper)==4 && Rank("+Ti,Cu",TechType.Titanium)==4 &&
            Rank("+Ti,Cu",TechType.Quartz,true)==0 && Rank("+Qz,Ti*")==0,"multiple filters and privacy");
        Check(Rank("+Ore,Qz")==4 && Rank("+Bad,Ti",TechType.Quartz,true)==0,"priority within a list");
        Check(LockerFilters.Step("+ore*",false,1)=="+Metal*" && LockerFilters.Step("+Ore",false,-1)=="+All" &&
            LockerFilters.Step("+All",false,1)=="+Ore" && LockerFilters.Step("SORT",true,1)=="SORT","group picker wrap");
        Check(LockerFilters.Step("+Ore",true,1)=="+Ti" && LockerFilters.Step("+Ti",true,-1)=="+Pustule","item picker wrap");
        foreach(var type in (TechType[])Enum.GetValues(typeof(TechType)))
        {
            if(!SmallPorts.Material(type)) continue;
            Check(Array.Exists(LockerFilters.Items,name=>Rank("+"+name,type)==4),"selectable material "+type);
            Check(SmallPorts.Matches(type,0,-1,true) && !SmallPorts.Matches(type,0,1,true),"bulk unload "+type);
        }
        Check(!SmallPorts.Matches(Workshop.Pistol,0,-1,true) && !SmallPorts.Matches(TechType.Battery,0,-1,true),"don't unload gear");
        Check(Rank("+All") == 1 && Rank("+All", TechType.Knife, true) == 0, "safe fallback");
        Check(Rank("+Ore*\u200B", TechType.Quartz, true) == 0 && Rank("+*") == 0, "private output");
        Check(Rank("SORT") == 0 && Rank("Quartz") == 0 && Rank(null) == 0, "ordinary labels");
        Check(AutoSort.Prefer(4, 25, 1, 1, 5) && !AutoSort.Prefer(4, 25.1f, 1, 1, 5), "exact radius");
        Check(!AutoSort.Prefer(1, 1, 3, 25, 5) && !AutoSort.Prefer(4, float.NaN, 0, 9, 5), "strict priority and invalid location");
        Check(Rank("+AdvKit", TechType.AdvancedWiringKit) == 4 && Rank("+TiBar", TechType.TitaniumIngot) == 4,
            "short filters fit limited labels");
        long deadline = 0, second = System.Diagnostics.Stopwatch.Frequency;
        Check(SortBulkHost.Due(ref deadline, 10, 2) && !SortBulkHost.Due(ref deadline, 10 + 2 * second - 1, 2), "delay blocks early movement");
        Check(SortBulkHost.Due(ref deadline, 10 + 2 * second, 2) && !SortBulkHost.Due(ref deadline, 10 + 2 * second, 2),
            "one pass at exact deadline");
        if (Type.GetType("Mono.Runtime") == null) return;

        ConstructionItem Unit(string id, float x, string text)
        {
            var bin = Metadata.StorageContainer.Create(2, 1);
            bin.Sign = new Metadata.Sign { Text = text };
            return new ConstructionItem { UniqueId = id, BaseId = "base", PlacePosition = new ZeroVector3(x, 0, 0),
                ConstructedAmount = 1, TechType = TechType.SmallLocker, Component = bin };
        }

        var source = Unit("sorter", 1, "SORT");
        var explicitBin = Unit("quartz", 6, "+Quartz");
        var ores = Unit("ores", 3, "+Ore");
        var fallback = Unit("fallback", 2, "+All");
        var lockers = new[] { source, ores, fallback, explicitBin };
        var service = new Subnautica.Server.Logic.Storage();
        var events = new List<MetadataComponentArgs>();
        var input = (Metadata.StorageContainer)source.Component;
        var target = (Metadata.StorageContainer)explicitBin.Component;
        var item = new Metadata.StorageItem { ItemId = "serial", TechType = TechType.Quartz, Size = 11, Item = new byte[] { 1, 2, 3 } };
        input.AddItem(new Metadata.StorageItem { ItemId = "gear", TechType = TechType.Knife, Size = 11 });
        input.AddItem(item);
        bool Sort(string busy = null) =>
            SortBulkHost.Sweep(source, lockers, 5, s => s == busy, service, events.Add);
        Check(!Sort(source.UniqueId) && events.Count == 0 && input.Items.Count == 2, "no transfer while editing");
        Check(Sort() && events.Count == 2 && input.Items.Count == 1 && input.Items[0].ItemId == "gear", "skip tools and move one");
        Check(target.Items.Count == 1 && target.Items[0].ItemId == "serial" && target.Items[0].Item[2] == 3, "same bytes and ID");
        Check(!Sort() && events.Count == 2, "no replay");
        for (int n = 0; n < events.Count; n++)
        {
            var packet = NetworkTools.Deserialize<MetadataComponentArgs>(NetworkTools.Serialize(events[n]));
            var locker = packet.Component.GetComponent<Metadata.StorageLocker>();
            Check(packet.UniqueId == (n == 0 ? source : explicitBin).UniqueId && packet.TechType == TechType.SmallLocker &&
                packet.GetPacketOwnerId() == 0 && locker.IsAdded == (n == 1), "native ownerless remove then add");
            Check(locker.WorldPickupItem.GetItemId() == "serial" && locker.WorldPickupItem.Item.Item[2] == 3,
                "same storage payload on both clients");
        }
        var next = new Metadata.StorageItem { ItemId = "new", TechType = TechType.Quartz, Size = 11 };
        input.AddItem(next);
        Check(Sort(explicitBin.UniqueId) && ((Metadata.StorageContainer)ores.Component).IsItemExists(next.ItemId),
            "occupied exact bin falls back to category");
        input.AddItem(item);
        Check(!Sort() && input.IsItemExists(item.ItemId) && target.IsItemExists(item.ItemId), "corrupt duplicate stays untouched");
    }
}
