using Vector3 = UnityEngine.Vector3;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using LiteNetLib.Utils;
using Subnautica.Network.Extensions;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.WorldEntity.DynamicEntityComponents.Shared;
using Subnautica.Server.Processors.Vehicle;
using BelowZeroMods;
using Models = Subnautica.Network.Models.WorldEntity.DynamicEntityComponents;
using MultiplayerBuilder = Subnautica.Client.Multiplayer.Constructing.Builder;
using UnityObject = UnityEngine.Object;
using Subnautica.Network.Core;

internal static partial class Integration
{
    private static int count;

    private static void Check(bool success, string name)
    {
        if (!success) throw new Exception("FAIL " + name);
        ++count;
    }

    private static int Main(string[] args)
    {
        // Only load the managed libraries the tests reference. No launcher,
        // game entry point, Unity initialization, save games or engine calls.
        var bound = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
        {
            string leaf = new AssemblyName(e.Name).Name + ".dll";
            lock (bound) if (bound.TryGetValue(leaf, out var existing)) return existing;
            foreach (string dir in args.Skip(1))
            {
                string path = Path.Combine(dir, leaf);
                if (!File.Exists(path)) continue;
                lock (bound)
                {
                    if (bound.TryGetValue(leaf, out var known)) return known;
                    if (args[0] == "startup" && leaf == "Assembly-CSharp.dll") return bound[leaf] = OfflineSprites.Load(path);
                    return bound[leaf] = leaf.StartsWith("UnityEngine.", StringComparison.Ordinal)
                        ? EngineStub(path) : (leaf.StartsWith("Assembly-CSharp", StringComparison.Ordinal) ||
                            leaf == "Unity.TextMeshPro.dll" || leaf == "FMODUnity.dll") ?
                            Assembly.Load(File.ReadAllBytes(path)) : Assembly.LoadFrom(path);
                }
            }
            return null;
        };
        try
        {
            Run(args[0]);
            Console.WriteLine($"PASS {args[0]} ({count} checks)");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string mode)
    {
        switch (mode)
        {
            case "settings": Settings(); break;
            case "steam": SteamTests(); break;
            case "updates": LauncherUpdates(); break;
            case "shared": SharedTests(); break;
            case "items": Recipes(); break;
            case "persistence": SaveTests(); break;
            case "slots": Equip(); break;
            case "crafting": Crafting(); break;
            case "hooks": Patch(); break;
            case "transport": Loopback(); break;
            case "cluster": Cluster(0); break;
            case "guest1": Cluster(1); break;
            case "guest2": Cluster(2); break;
            case "solo": Solo(); break;
            case "loader": Loader(); break;
            case "bridge": ManagedBridge(); break;
            case "guestbridge": ManagedBridge(true); break;
            case "nautilus": NautilusTests(); break;
            case "startup": Startup(); break;
            case "ports": SmallPortsTests(); break;
            case "sync": SyncTest("host"); break;
            case "steamsync": SyncTest("steamhost"); break;
            case "vortex": VortexTests(); ScannerIntegrationTests(); LegacyIntegrationTests(); ExtraIntegrationTests(); MonitorTests(); break;
            case "steammismatch": SyncTest("steammismatch"); break;
            case "steamdownload": SyncTest("steamdownload"); break;
            case "steamrestart": SyncTest("steamrestart"); break;
            case "artsync": SyncTest("arthost"); break;
            case "bootstrap": SyncTest("bootstrap"); break;
            case "declinemods":
            case "expiremods":
            case "leaveoffer":
            case "steamdecline": SyncTest(mode); break;
            case "interrupt": SyncTest("interrupt"); break;
            case "damaged": SyncTest("damaged"); break;
            case "download": SyncTest("download"); break;
            case "rejoin": SyncTest("rejoin"); break;
            case "gameplay": GameplayTests(); break;
            case "pistol": TechPistolTests(); break;
            case "sortbulk": SortBulkTests(); break;
            case "workshop": WorkshopTests(); break;
            case "docks": DockUnloadTests(); break;
            case "custom": CustomTests(); break;
            case "model": PistolModelTests(); break;
            case "autosort": AutoSortTests(); break;
            case "survival": SurvivalTests(); break;
            case "managed": ManagedTests(); break;
            case "readouts": ReadoutsProfile(); break;
            case "dependencies": DependencyTests(); break;
            case "plugincluster": Cluster(0,true); break;
            case "pluginguest1": Cluster(1,true); break;
            case "pluginguest2": Cluster(2,true); break;
            default: throw new ArgumentException(mode);
        }
    }

    private static void Settings()
    {
        var baseline = Rules.Default;
        Check(Rules.MenuOrder.OrderBy(t=>(int)t).SequenceEqual((Key[])Enum.GetValues(typeof(Key))) &&
            Rules.Options.Length==Rules.MenuOrder.Length,"all settings have exactly one menu control");
        Check(Rules.Sections.All(s=>s.Keys.Length>0 && s.Keys.Length<=10) && Rules.Sections.Select(s=>s.Title).Distinct().Count()==Rules.Sections.Length,
            "each settings category has a unique name and at most ten controls");
        Check(!Rules.VisibleInSolo(Key.MapReadout) && !Rules.VisibleInSolo(Key.SteamJoin) && Rules.VisibleInSolo(Key.Pistol),
            "only multiplayer shows map and Steam rules");
        var oldThirteen=baseline.With(Key.Fog,0).With(Key.Coordinates,0).Serialize().Split(new[]{"MapReadout="},StringSplitOptions.None)[0];
        var migrated=Rules.Parse(oldThirteen);
        Check(migrated[Key.Fog]==0 && migrated[Key.Coordinates]==0 && migrated[Key.MapReadout]==1 && migrated[Key.MapFriends]==1,
            "preserve map choices while enabling the new position and team overlay");
        Check(Rules.Parse(oldThirteen+"MapFriends=1")==null,"reject a partial map upgrade");
        Check(CoopMap.Location(new Vector3(10,-153,-42),"twistyBridges").Contains("153 m deep") &&
            CoopMap.Name("twistyBridges")=="Twisty Bridges" && CoopMap.Name("glacial_basin")=="Glacial Basin",
            "persistent biome, depth and coordinates");
        Check(CoopMap.Project(new Vector3(10,-153,-42),2,out var loc) && loc.x==5 && loc.y==-21 &&
            !CoopMap.Project(Vector3.zero,0,out _) && !CoopMap.Project(new Vector3(float.NaN,0,1),2,out _),
            "map zoom tracks the native XZ projection and rejects invalid positions");
        var old = baseline.Serialize().Split(new[]{"Cruise="}, StringSplitOptions.None)[0];
        Check(Rules.Parse(old)?.Serialize() == baseline.Serialize(), "0.1.0 config upgrade");
        var oldTwo = baseline.Serialize().Split(new[]{"QuickStore="}, StringSplitOptions.None)[0];
        Check(Rules.Parse(oldTwo)?.Serialize() == baseline.Serialize(), "0.2.0 config upgrade");
        Check(Rules.Parse(oldTwo + "ScannerBlips=0") == null, "partial 0.3.0 file");
        var oldThree=baseline.Serialize().Split(new[]{"AutoSort="},StringSplitOptions.None)[0];
        Check(Rules.Parse(oldThree)?.Serialize()==baseline.Serialize(),"0.3.0 rules upgrade");
        Check(Rules.Parse(oldThree+"AutoSort=1")==null,"incomplete 0.4.0 rules");
        var oldFour=baseline.Serialize().Split(new[]{"PistolBlast="},StringSplitOptions.None)[0];
        Check(Rules.Parse(oldFour)?.Serialize()==baseline.Serialize(),"0.4.0 rules upgrade");
        Check(Rules.Parse(oldFour+"PistolBlast=0")==null,"incomplete 0.5.0 rules");
        var oldFive=baseline.Serialize().Split(new[]{"Unload="},StringSplitOptions.None)[0];
        Check(Rules.Parse(oldFive)?.Serialize()==baseline.Serialize(),"0.5.0 rules upgrade");
        Check(Rules.Parse(oldFive+"Unload=0")==null,"incomplete 0.6.0 rules");
        var oldSeven=baseline.Serialize().Split(new[]{"SteamJoin="},StringSplitOptions.None)[0];
        Check(Rules.Parse(oldSeven)?.Serialize()==baseline.Serialize() && baseline[Key.SteamJoin]==1,"0.7.0 Steam rule upgrade");
        Check(Rules.Parse(oldSeven+"SteamJoin=2")==null,"invalid Steam rule");
        Check(Rules.Parse(old + "Coordinates=1") == null, "partial config");
        Check(baseline.With(Key.Cruise, 165).Drive(true,false) == 1.65f &&
              baseline.With(Key.Cruise, 165).Drive(true,true) == 2, "speed setting and drive do not stack");
        Check(Rules.Parse(baseline.Serialize())?.Serialize() == baseline.Serialize(), "config round trip");
        foreach (var key in (Key[])Enum.GetValues(typeof(Key)))
        {
            var spec = Rules.Options[(int)key];
            Check(!String.IsNullOrWhiteSpace(spec.Description) && spec.Description != spec.Label &&
                spec.Description.Length<=88 && spec.Description.IndexOfAny(new[]{'|','\n','\r'})<0 &&
                (spec.Max == 1 ? spec.Limits == "" :
                    spec.Limits.StartsWith($"{spec.Min}–{spec.Max}",StringComparison.Ordinal) &&
                    spec.Limits.EndsWith($"Default {spec.Default}",StringComparison.Ordinal)), "usable description " + key);
            Check(spec.Accepts(spec.Default) && spec.Min>=0 && spec.Max<=ushort.MaxValue &&
                !spec.Accepts(spec.Min-1) && !spec.Accepts(spec.Max+1), "safe slider limits " + key);
            foreach (var n in new[] { spec.Min, spec.Max })
                Check(Rules.Parse(baseline.With(key,n).Serialize())[key] == n, "setting bounds " + key);
        }
        foreach (var bad in new[] { "", baseline.Serialize() + "Range=5", baseline.Serialize().Replace("Range=30","Range=-1"),
            baseline.Serialize().Replace("Range=30","Range=1"), baseline.Serialize().Replace("Drive2=200","Drive2=2147483648") })
            Check(Rules.Parse(bad) == null, "reject bad config");
        Check(baseline.Drive(true,true) == 2 && baseline.Drive(false,false) == 1, "fastest only");
        Check(Math.Abs(baseline.Draw(2,true)-0.9f) < 0.0001f, "power draw");
        Check(baseline.JetPower(0.3f,0.6f) == 0.6f && Math.Abs(baseline.JetPower(0.5f,0.325f) - 0.4f) < 0.0001f, "jets");
        foreach (var target in new[]{100,175,300})
        {
            var rule = baseline.With(Key.Jet, target);
            float tank = 1;
            int ticks = 0;
            while (tank > 0 && ticks < 3500)
            {
                tank = rule.JetPower(tank, Math.Max(0,tank-0.001f));
                ticks++;
            }
            Check(tank == 0 && Math.Abs(ticks-target*10) <= 3, "jet reaches empty at expected duration");
        }
        Check(baseline.With(Key.Drive1,300).With(Key.Drive2,100).Drive(true,true)==3f,
            "overlapping drive ranges use the stronger module");
        var extremes=new GuestState(Guid.NewGuid());
        for(int edge=0;edge<2;edge++)
        {
            var limit=Rules.Create(Rules.Options.Select(s=>edge==0?s.Min:s.Max).ToArray());
            var snap=Wire.Snapshot(extremes.Nonce,edge+1,limit);
            Check(!extremes.Receive(false,snap,0,snap.Length) && extremes.Receive(true,snap,0,snap.Length) &&
                extremes.Value.Serialize()==limit.Serialize(),"live host range endpoints");
        }
        var state = new GuestState(Guid.NewGuid());
        var first = Wire.Snapshot(state.Nonce, 10, baseline);
        Check(first.Length < 500 && !state.Receive(false, first, 0, first.Length), "guest cannot publish");
        Check(state.Receive(true,first,0,first.Length), "join");
        Check(!state.Receive(true,first,0,first.Length), "replay");
        var next = Wire.Snapshot(state.Nonce, 11, baseline.With(Key.Drive2, 235));
        for (int i = 0; i < next.Length; i++)
            Check(!state.Receive(true,next,0,i), "reject truncated frame " + i);
        for (int i = 0; i < Wire.HelloLength; ++i)
        {
            var bad = (byte[])next.Clone();
            bad[i] ^= 0xff;
            Check(!state.Receive(true,bad,0,bad.Length), "mismatch " + i);
        }
        for (int i = Wire.HelloLength + 8; i < next.Length; i += 2)
        {
            var bad = (byte[])next.Clone();
            bad[i] = bad[i+1] = 255;
            Check(!state.Receive(true,bad,0,bad.Length) && state.Revision == 10, "bad value " + i);
        }
        var padded = new byte[next.Length + 15];
        next.CopyTo(padded, 7);
        Check(state.Receive(true,padded,7,next.Length) && state.Value[Key.Drive2] == 235, "live snapshot");
        Check(!state.Receive(true,first,0,first.Length) && baseline[Key.Drive2] == 200, "stale and local isolation");
        Check(!new GuestState(Guid.NewGuid()).Receive(true,next,0,next.Length), "old session");
        var handshake = NetDataWriter.FromString("3.0.5");
        Check(!Transport.Supports(new NetDataReader(handshake)), "stock client capability mismatch");
        handshake.Put(Wire.Hello(state.Nonce));
        var reader = new NetDataReader(handshake);
        Check(Transport.Supports(reader) && reader.Position == 0 && reader.GetString() == "3.0.5", "original version intact");
        Check(Wire.Challenge(reader.RawData, reader.Position, reader.AvailableBytes) == state.Nonce, "nonce retained");
        var random = new Random(188);
        for (int i = 0; i < 2048; ++i)
        {
            var data = new byte[random.Next(300)];
            random.NextBytes(data);
            Check(!Transport.Supports(new NetDataReader(data)), "malformed hello " + i);
        }
    }

    private static void Recipes()
    {
        Modules.Register();
        Modules.RegisterData();
        AccessTools.Method(typeof(TechData), "Cache").Invoke(null, null);
        var used = new HashSet<TechType>();
        foreach (var m in Modules.All)
        {
            string icon = m.Name;
            Modules.Icon(SpriteManager.Group.Item, ref icon);
            Check(icon == m.Model.AsString() && m.Model != TechType.None, "icon mapping");
            Check(!Enum.IsDefined(typeof(TechType), m.Id) && used.Add(m.Id), "ID");
            Check(m.Id.AsString() == m.Name && m.Id.EncodeKey().DecodeKey() == m.Id, "numeric and display identity");
            Check(TechTypeExtensions.FromString(m.Name.ToLowerInvariant(),out var parsed,true) && parsed == m.Id, "lookup");
            Check(TechData.GetEquipmentType(m.Id) == m.Equipment && TechData.GetSlotType(m.Id) == QuickSlotType.Passive, "equipment");
            Check(TechData.GetCraftAmount(m.Id) == 1 && TechData.GetCraftTime(m.Id, out var time) && time == 5, "output");
            var parts = TechData.GetIngredients(m.Id);
            Check(parts != null && parts.Count == m.Cost.Count && parts.Count >= 3, "paid recipe");
            for (int i = 0; i < parts.Count; ++i)
            {
                var part = parts[i];
                Check(part.amount > 0 && part.techType != m.Id && part.techType == m.Cost[i].techType && part.amount == m.Cost[i].amount &&
                    (Enum.IsDefined(typeof(TechType), part.techType) || used.Contains(part.techType)), "recipe prerequisites " + m.Name);
            }
        }
        foreach (var station in new[] { CraftTree.Type.Fabricator, CraftTree.Type.SeaTruckFabricator, CraftTree.Type.SeamothUpgrades, CraftTree.Type.Workbench })
        {
            var root = CraftTree.GetTree(station).nodes;
            Modules.Populate(station, root);
            Modules.Populate(station, root);
            foreach (var m in Modules.All)
            {
                int matches = 0;
                using var iter = root.Traverse(false);
                while (iter.MoveNext()) if (iter.Current.techType0 == m.Id) ++matches;
                Check(matches == (m.Workbench == (station == CraftTree.Type.Workbench) ? 1 : 0), "tree " + station + "/" + m.Name);
            }
        }
        Check(TechData.GetIngredients(Modules.Drive2).Any(x => x.techType == Modules.Drive1), "drive upgrade requires MK1");
        Check(TechData.GetIngredients(Modules.Jets).Any(x => x.techType == TechType.ExosuitJetUpgradeModule), "jet upgrade requires MK1");
    }

    private static void SaveTests()
    {
        var truck = new Models.SeaTruck();
        var suit = new Models.Exosuit();
        Check(truck.Modules.Count == 4 && suit.Modules.Count == 6, "stock save shape");
        truck.Modules.Add(new UpgradeConsoleItem { ItemId="mk2", ModuleType=Modules.Drive2 });
        truck.Modules.Add(new UpgradeConsoleItem { ItemId="reg", ModuleType=Modules.Regulator });
        suit.Modules[4] = new UpgradeConsoleItem { ItemId="left", ModuleType=TechType.ExosuitDrillArmModule };
        suit.Modules[5] = new UpgradeConsoleItem { ItemId="right", ModuleType=TechType.ExosuitGrapplingArmModule };
        suit.Modules.Add(new UpgradeConsoleItem { ItemId="jets", ModuleType=Modules.Jets });
        suit.Modules.Add(new UpgradeConsoleItem { ItemId="stride", ModuleType=Modules.Stride });
        truck = NetworkTools.Deserialize<Models.SeaTruck>(NetworkTools.Serialize(truck));
        suit = NetworkTools.Deserialize<Models.Exosuit>(NetworkTools.Serialize(suit));
        Check(truck.Modules.Count == 6 && truck.Modules[4].ModuleType == Modules.Drive2 && truck.Modules[5].ItemId == "reg", "saved Seatruck slots");
        Check(suit.Modules.Count == 8 && suit.Modules[6].ModuleType == Modules.Jets && suit.Modules[7].ItemId == "stride", "saved Prawn slots");
        Check(suit.Modules[4].ItemId == "left" && suit.Modules[5].ItemId == "right", "saved arms");
        var model = new ProtobufSerializerPrecompiled();
        foreach (var m in Modules.All)
        {
            using var stream = new MemoryStream();
            var pickup = (Pickupable)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Pickupable));
            pickup.overrideTechType = m.Id;
            pickup.overrideTechUsed = true;
            model.SerializeWithLengthPrefix(stream,pickup,typeof(Pickupable),ProtoBuf.PrefixStyle.Base128,0);
            stream.Position = 0;
            var restored = (Pickupable)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Pickupable));
            model.DeserializeWithLengthPrefix(stream,restored,typeof(Pickupable),ProtoBuf.PrefixStyle.Base128,0);
            Check(restored.overrideTechUsed && restored.overrideTechType == m.Id && stream.Position == stream.Length, "protobuf item ID " + m.Id);
            var packet = new VehicleUpgradeConsoleArgs { UniqueId = "vehicle", IsAdding = true,
                SlotId = m.Equipment == EquipmentType.SeaTruckModule ? Slots.Truck[5] : Slots.Suit[7], ItemId = "123", ModuleType = m.Id };
            var bytes = packet.Serialize();
            Check(!Wire.Reserved(bytes,0,bytes.Length), "native packet not intercepted");
            var decoded = new NetDataReader(bytes).GetPacket() as VehicleUpgradeConsoleArgs;
            Check(decoded != null && decoded.ModuleType == m.Id && decoded.SlotId == packet.SlotId && decoded.ItemId == packet.ItemId, "MP packet");
        }
    }

    private static void Equip()
    {
        Modules.RegisterData();
        Slots.Register();
        Slots.Register();
        var original = AccessTools.Method(typeof(UpgradeConsoleProcessor), "GetSlotNumber");
        var restore = AccessTools.Method(typeof(Subnautica.API.Features.Vehicle), "GetModuleSlotId");
        var server = new UpgradeConsoleProcessor();
        foreach (var slots in new[] { Slots.Truck, Slots.Suit })
        {
            bool suit = slots == Slots.Suit;
            var tech = suit ? TechType.Exosuit : TechType.SeaTruck;
            var field = suit ? AccessTools.Field(typeof(Exosuit), "_slotIDs") : AccessTools.Field(typeof(SeaTruckUpgrades),"slotIDs");
            var actual = (string[])field.GetValue(null);
            Check(actual.Length == slots.Length && actual.Distinct().Count() == actual.Length, "native array");
            for (int i = 0; i < slots.Length; ++i)
            {
                Check((int)original.Invoke(server, new object[]{ slots[i] }) == i, "MP slot number " + slots[i]);
                Check((string)restore.Invoke(null, new object[]{ i, tech }) == slots[i], "MP respawn slot " + slots[i]);
                Check(Array.IndexOf(actual,slots[i]) >= 0 && Equipment.GetSlotType(slots[i]) != EquipmentType.None, "PDA " + slots[i]);
            }
            var list = new List<UpgradeConsoleItem>();
            for (int i = 0; i < slots.Length-2; ++i) list.Add(new UpgradeConsoleItem { ItemId = "existing-" + i });
            var moves = new ModuleTransfer();
            var req = new VehicleUpgradeConsoleArgs { UniqueId = "vehicle", ModuleType = suit ? Modules.Jets : Modules.Drive2, IsAdding = true, ItemId="i" };
            foreach (var id in new [] { null,"","aa", "ExosuitModule5","SeaTruckModule7",suit ? "SeaTruckModule5" : "ExosuitModule7" })
            {
                req.SlotId = id;
                Check(!ModuleAuthority.Validate(list,slots,req,moves) && list.Count == slots.Length-2, "invalid slot " + id);
            }
            req.SlotId = slots.Last();
            Check(!ModuleAuthority.Validate(list, slots, req, moves) && list.Count == slots.Length-2, "missing transfer");
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            moves.Record(req.ItemId, req.ModuleType, "another vehicle", now);
            Check(!moves.Claim(req, now), "changed console");
            moves.Record(req.ItemId, TechType.Titanium, req.UniqueId, now);
            Check(!moves.Claim(req, now), "changed type");
            moves.Record(req.ItemId, req.ModuleType, req.UniqueId, now);
            Check(!moves.Claim(req, now+6*System.Diagnostics.Stopwatch.Frequency), "expired move");
            Check(!ModuleAuthority.Validate(list, slots, req, new ModuleTransfer()), "another player");
            Check(ModuleAuthority.Validate(list,slots,req,moves) && list.Count == slots.Length, "extend old save");
            Check(!moves.Claim(req, now), "no reuse");
            Check((bool)AccessTools.Method(typeof(UpgradeConsoleProcessor),"AddModule").Invoke(server,new object[]{ list,slots.Length-1,req.ModuleType,req.ItemId }), "native equip");
            Check(!ModuleAuthority.Validate(list,slots,req,moves), "occupied");
            req.SlotId = slots[slots.Length-2];
            Check(!ModuleAuthority.Validate(list,slots,req,moves), "no duplicates");
            req.ItemId = "j";
            req.ModuleType = suit ? Modules.Drive1 : Modules.Stride;
            Check(!ModuleAuthority.Validate(list,slots,req,moves), "wrong vehicle");
            req.IsAdding = false;
            req.SlotId = slots.Last();
            Check(!ModuleAuthority.Validate(list,slots,req,moves), "wrong removal id");
            req.ItemId = "i";
            Check(ModuleAuthority.Validate(list, slots, req, moves), "authorized removal");
            Check((bool)AccessTools.Method(typeof(UpgradeConsoleProcessor),"RemoveModule").Invoke(server,new object[]{ list, slots.Length-1 }), "native removal");
            req.SlotId = slots[slots.Length-2];
            req.ModuleType = suit ? Modules.Jets : Modules.Drive2;
            req.IsAdding = true;
            Check(ModuleAuthority.Validate(list,slots,req,moves), "move between slots");
            if (suit) Check(list[4].ItemId == "existing-4" && list[5].ItemId == "existing-5", "arms unchanged");
        }
    }

    private static void Crafting()
    {
        foreach (var m in Modules.All)
        {
            // The desktop CLR rejects 3.0.5's private references to Unity's
            // ItemGroup in the constructor. Use the same deserialized Items
            // collection that GetCount and the native server operate on.
            var bag = (Subnautica.Network.Models.Metadata.StorageContainer)
                System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Subnautica.Network.Models.Metadata.StorageContainer));
            bag.Items = new List<Subnautica.Network.Models.Metadata.StorageItem>();
            var station = m.Workbench ? TechType.Workbench : TechType.Fabricator;
            var other = m.Workbench ? TechType.Fabricator : TechType.Workbench;
            Check(!CraftAuthority.CanMake(m, station, bag, true), "no ingredients");
            Check(!CraftAuthority.CanMake(m, other, bag, false), "wrong station");
            Check(CraftAuthority.CanMake(m, station, bag, false), "creative");
            foreach (var part in m.Cost)
                for (int i = 0; i < part.amount; ++i)
                    bag.AddItem(new Subnautica.Network.Models.Metadata.StorageItem {
                        TechType = part.techType, ItemId = Guid.NewGuid().ToString("N") });
            Check(CraftAuthority.CanMake(m, station, bag, true), "can afford");
            Check(!CraftAuthority.Allowed(m, station, bag, 0), "host not ready");
            Check(!CraftAuthority.Allowed(m, station, bag, CraftAuthority.Flags(true, t => t != m.Unlock)), "locked recipe");
            Check(CraftAuthority.Allowed(m, station, bag, CraftAuthority.Flags(true, t => t == m.Unlock)), "host unlocked recipe");
            Check(CraftAuthority.CanMake(m, TechType.BaseUpgradeConsole, bag, true) != m.Workbench, "console");
            Check(CraftAuthority.CanMake(m, TechType.SeaTruckFabricatorModule, bag, true) != m.Workbench, "truck");
            Check(LockerCraft.Missing(m.Cost, bag.GetCount).Values.All(v => v == 0), "need nothing");
            bag.RemoveItem(bag.Items.Last());
            Check(!CraftAuthority.CanMake(m, station, bag, true), "short by one");
            Check(!CraftAuthority.Allowed(m, station, bag, CraftAuthority.Flags(true, t => true)), "host enforces payment");
            Check(LockerCraft.Missing(m.Cost, bag.GetCount).Values.Sum() == 1, "one locker transfer");
        }
        Check(LockerCraft.Missing(null, _ => 0).Count == 0, "missing recipe");
        Check(LockerCraft.Reserved("Nickel*"), "reserved locker");
        Check(LockerCraft.Reserved("Nickel*\u200B"), "EasyCraft marker");
        Check(!LockerCraft.Reserved(null), "unlabelled locker");
        Check(!LockerCraft.Reserved("A*B"), "ordinary label");
        var repeat = new[] { new Ingredient(TechType.Gold, 1), new Ingredient(TechType.Gold, 2) };
        Check(LockerCraft.Missing(repeat, _ => 1)[TechType.Gold] == 2, "repeated ingredient");
        Check(LockerCraft.Missing(repeat, _ => 4)[TechType.Gold] == 0, "excess");
    }

    private static void Loader()
    {
        Check(CoopPlugin.SupportedBuild, "all BZ MP components 3.0.5");
        var loader = Assembly.Load("Subnautica.Loader").GetType("Subnautica.Loader.Loader",true);
        Check(loader.Assembly.GetName().Version == new Version(3,0,5,0), "3.0.5 loader");
        var plugin = loader.GetMethod("GetPlugin").Invoke(null, new object[] { typeof(Modules).Assembly });
        Check(plugin is CoopPlugin, "real MP discovery");
        Check(((CoopPlugin)plugin).PluginType == Subnautica.API.Enums.SubnauticaPluginType.Client, "local plugin mode");
        string fingerprint = (string)loader.GetMethod("GetChecksum").Invoke(null, new object[] { typeof(Modules).Assembly.Location });
        ((CoopPlugin)plugin).Initialize(fingerprint);
        Check(((CoopPlugin)plugin).IsPluginActive && ((CoopPlugin)plugin).Hash == fingerprint, "3.0.5 plugin initialization");
        Check(((CoopPlugin)plugin).Priority == Subnautica.API.Enums.SubnauticaPluginPriority.Last, "last priority");
        var map = Assembly.Load("SubnauticaMap_BZ");
        Check(map.GetType("SubnauticaMap.Mod",true).GetMethod("NitroxLoad") != null, "portable map entry");
        Check(!map.GetReferencedAssemblies().Any(a => a.Name == "BepInEx" || a.Name == "Nautilus"), "map dependencies");
        var mapPatches = new Harmony("bz.map.tests");
        mapPatches.PatchAll(map);
        Check(mapPatches.GetPatchedMethods().Any(), "map hooks with multiplayer Harmony");
        Console.WriteLine("Bound " + mapPatches.GetPatchedMethods().Count() + " map methods");
    }

    private static void ManagedBridge(bool guest=false)
    {
        var mapDir = Environment.GetCommandLineArgs().Last();
        var plugins = Directory.GetParent(mapDir).FullName;
        var parked = Directory.GetParent(plugins).FullName;
        var game = TestGame;
        if (guest)
        {
            string storage=Directory.GetParent(parked).Parent.Parent.FullName;
            Check(GuestOffer.Runtime(storage,game)==parked,"private guest runtime selected");
            Check(Path.GetFileName(parked)==GuestOffer.RuntimeId(true,true),"guest map and Nautilus selected");
            GuestOffer.VerifyMap(parked);
        }
        var fixture = Path.Combine(Environment.GetEnvironmentVariable("BZ_TEST_SCRATCH"), "bep", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        Environment.CurrentDirectory = fixture;
        var api = BepCompatibility.Prepare(game, parked, fixture);
        var paths = api.GetType("BepInEx.Paths",true);
        Check(api.GetName().Version == new Version(5,4,23,5), "BepInEx API");
        Check((string)paths.GetProperty("PluginPath").GetValue(null) == plugins, "parked plugins");
        Check((string)paths.GetProperty("ConfigPath").GetValue(null) == Path.Combine(fixture,"config"), "isolated config");
        if (guest)
            Check(!BepCompatibility.BindSizes(plugins) && BepCompatibility.ResizeItem==null, "guest uses built-in sizing");
        else
        {
            Check(BepCompatibility.BindSizes(plugins), "1x1 delegate");
            var dimensions = new Vector2int(3,4);
            BepCompatibility.ResizeItem(ref dimensions);
            Check(dimensions.x == 1 && dimensions.y == 1, "original 1x1 patch");
        }
        var map = BepCompatibility.BindMap(mapDir);
        var entry = BepCompatibility.MapEntry(mapDir);
        Check(entry.BaseType.Assembly == api, "BepInEx map class");
        Check(entry.GetCustomAttributes(false).Any(a => a.GetType().FullName == "BepInEx.BepInPlugin"), "BepInEx metadata");
        Check(Harmony.GetPatchInfo(entry.GetMethod("Awake")).Prefixes.Any(p => p.owner == "lena.bz.map.entry"), "map adapter entry");
        var settings = map.GetType("SubnauticaMap.Settings",true);
        var local = Activator.CreateInstance(settings);
        foreach (var r in new[]{ Rules.Default, Rules.Default.With(Key.Coordinates,1).With(Key.Fog,0)
                   .With(Key.Radius,180).With(Key.FogTransparency,40).With(Key.IconSize,140).With(Key.MapOpacity,65), Rules.Default })
        {
            MapPolicy.Apply(local,r);
            Check((int)settings.GetField("revealingDistance").GetValue(local) == r[Key.Radius], "map radius");
            Check(Math.Abs((float)settings.GetField("iconsScale").GetValue(local)-r[Key.IconSize]/100f)<0.000001f &&
                Math.Abs((float)settings.GetField("mapTransparency").GetValue(local)-r[Key.MapOpacity]/100f)<0.000001f,"map zoom and opacity");
            Check((bool)settings.GetField("showCoordinates").GetValue(local) == (r[Key.Coordinates] == 1), "coordinates");
            Check(Convert.ToInt32(settings.GetField("fogStyle").GetValue(local)) == 1-r[Key.Fog], "map fog");
            Check(Math.Abs((float)settings.GetField("fogTransparency").GetValue(local) - r[Key.FogTransparency]/100f) < 0.000001f, "fog transparency");
        }
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "BepInEx.Preloader"), "no preloader");
        Check(AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "0Harmony") == typeof(Harmony).Assembly, "single Harmony");
        Check(!BepCompatibility.BindSizes(fixture), "absent optional mod");
        Directory.CreateDirectory(Path.Combine(fixture,"AllItems1x1"));
        File.WriteAllText(Path.Combine(fixture,"AllItems1x1","AllItems1x1.dll"),"Unknown plugin");
        try { BepCompatibility.BindSizes(fixture); throw new Exception("accepted changed plugin"); }
        catch (InvalidDataException) { Check(true,"unknown binary skipped"); }
    }

    private static void Solo()
    {
        var mod = Assembly.Load("BelowZeroSolo");
        var chain = Assembly.Load("BepInEx").GetType("BepInEx.Bootstrap.Chainloader", true);
        var fixture = Path.Combine(Environment.GetEnvironmentVariable("BZ_TEST_SCRATCH"), "solo", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        Environment.CurrentDirectory = fixture;
        var paths = chain.Assembly.GetType("BepInEx.Paths", true);
        AccessTools.Property(paths, "ConfigPath").SetValue(null,fixture);
        AccessTools.Property(paths, "BepInExConfigPath").SetValue(null,Path.Combine(fixture,"BepInEx.cfg"));
        using (var resolver = new Mono.Cecil.DefaultAssemblyResolver())
        {
            foreach (string dir in Environment.GetCommandLineArgs().Skip(2)) resolver.AddSearchDirectory(dir);
            using var module = Mono.Cecil.ModuleDefinition.ReadModule(mod.Location,
                new Mono.Cecil.ReaderParameters { AssemblyResolver = resolver });
            var plugin = chain.GetMethod("ToPluginInfo").Invoke(null, new object[] { module.GetType("BelowZeroMods.SoloPlugin") });
            Check(plugin != null, "real BepInEx discovery");
            var metadata = plugin.GetType().GetProperty("Metadata").GetValue(plugin);
            Check((string)metadata.GetType().GetProperty("GUID").GetValue(metadata) == "lena.bz.solo", "solo GUID");
        }
        Check(!mod.GetReferencedAssemblies().Any(a => a.Name.StartsWith("Subnautica.")), "no MP dependency");
        var existing = new Harmony("bz.existing.tests");
        var framework = Assembly.Load("Nautilus");
        var readouts = Assembly.LoadFrom(Path.Combine(Scratch,"fixtures","BelowZeroReadouts.dll"));
        Check(!readouts.GetReferencedAssemblies().Any(a=>a.Name.StartsWith("BelowZero") || a.Name.StartsWith("Subnautica.")),
            "readouts is an independent BepInEx plugin");
        var addon = new Harmony("bz.readouts.solo.tests");
        addon.PatchAll(readouts);
        Check(addon.GetPatchedMethods().Count() == 4,"readouts solo hooks");
        foreach (var name in new[] { "CraftTreePatcher", "CraftDataPatcher" })
            existing.CreateClassProcessor(framework.GetType("Nautilus.Patchers." + name, true)).Patch();
        foreach (var name in new[] { "EasyCraft_BZ", "AllItems1x1", "SeaTruckSpeedModifier_BZ", "SubnauticaMap_BZ" })
        {
            Console.WriteLine("Checking installed " + name);
            var otherMod = Assembly.Load(name);
            existing.PatchAll(otherMod);
            Check(existing.GetPatchedMethods().Any(m => Harmony.GetPatchInfo(m).Prefixes
                .Concat(Harmony.GetPatchInfo(m).Postfixes).Any(p => p.PatchMethod.DeclaringType.Assembly == otherMod)), "bound " + name);
        }
        Console.WriteLine("Bound " + existing.GetPatchedMethods().Count() + " existing solo methods");
        var h = new Harmony("bz.solo.tests");
        foreach (var t in mod.GetTypes().Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length != 0))
        {
            Console.WriteLine("Checking solo " + t.Name);
            h.CreateClassProcessor(t).Patch();
        }
        var speed = Assembly.Load("SeaTruckSpeedModifier_BZ");
        Check((bool)AccessTools.Method(mod.GetType("BelowZeroMods.LockerPrivacy",true),"Attach")
            .Invoke(null,new object[]{h,Assembly.Load("EasyCraft_BZ")}),"EasyCraft respects private sorting lockers");
        AccessTools.Method(mod.GetType("BelowZeroMods.SoloSpeed", true), "Attach").Invoke(null, new object[] { h, speed });
        Check(h.GetPatchedMethods().Any(m => m.DeclaringType.Assembly == speed), "speed compatibility");
        Console.WriteLine("Bound " + h.GetPatchedMethods().Count() + " solo methods");
        Check(h.GetPatchedMethods().Count() >= 16, "solo hooks");
        VerifySoloLocker(mod);
        SoloProfiles(mod);
        VerifySoloRecipes(mod);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void VerifySoloLocker(Assembly mod)
    {
        var type=mod.GetType("BelowZeroMods.LockerCapacity",true);
        var model=new ProtobufSerializerPrecompiled();
        StorageContainer Empty() => (StorageContainer)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(StorageContainer));
        var original=Empty();
        original.storageLabel="StorageLabel";
        original.OnProtoSerializeObjectTree(null);
        Check(original.version==3,"ordinary locker format unchanged");
        AccessTools.Method(type,"ExpandLocker").Invoke(null,new object[]{original});
        original.OnProtoSerializeObjectTree(null);
        using var buffer=new MemoryStream();
        model.SerializeWithLengthPrefix(buffer,original,typeof(StorageContainer),ProtoBuf.PrefixStyle.Base128,0);
        buffer.Position=0;
        var restored=Empty();
        model.DeserializeWithLengthPrefix(buffer,restored,typeof(StorageContainer),ProtoBuf.PrefixStyle.Base128,0);
        Check(restored.version==0x425A0503,"dedicated locker save format");
        AccessTools.Method(type,"Loading").Invoke(null,new object[]{restored});
        Check(restored.version==3 && restored.width==8 && restored.height==10 &&
            restored.storageLabel=="BZSortingStorage","8 by 10 before native item restore");
        Check(mod.GetManifestResourceNames().Where(s=>s.EndsWith(".png")).SequenceEqual(new[]{"BelowZeroMods.BZTechPistol.png"}),
            "solo excludes retired icons and installed third-party assets");
        Check(Array.IndexOf(mod.GetManifestResourceNames(),"BelowZeroMods.TechPistol.mesh")>=0,"fallback for local-only pistol art");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void VerifySoloRecipes(Assembly mod)
    {
        var modules = mod.GetType("BelowZeroMods.Modules", true);
        AccessTools.Method(modules, "Register").Invoke(null, null);
        AccessTools.Method(typeof(TechData), "Cache").Invoke(null,null);
        for (int pass = 0; pass < 2; pass++)
        {
            var bench = CraftTree.GetTree(CraftTree.Type.Workbench);
            var fab = CraftTree.GetTree(CraftTree.Type.Fabricator);
            Check(bench.nodes.FindNodeById("BZPrawnJets2") != null, "Nautilus steam workbench");
            Check(fab.nodes.FindNodeById("BZSeatruckDrive1") != null, "Nautilus steam fabricator");
            Check(TechData.GetIngredients((TechType)28502)?.Count == 4, "Nautilus drive recipe");
        }
    }

    private static void Patch()
    {
        var events = Assembly.Load("Subnautica.Events");
        var native = new Harmony("bz.native.tests");
        foreach (var name in new[] { "Inventory.EquipmentEquiped", "Inventory.ItemRemoved", "Storage.ItemToggle" })
            native.CreateClassProcessor(events.GetType("Subnautica.Events.Patches.Events." + name, true)).Patch();
        foreach (var field in typeof(LockerCraft).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
            .Where(f => typeof(MemberInfo).IsAssignableFrom(f.FieldType)))
            Check(field.GetValue(null) != null, "locker game reference " + field.Name);
        var transfer = (MethodInfo)AccessTools.Field(typeof(LockerCraft), "Transfer").GetValue(null);
        Check(Harmony.GetPatchInfo(transfer)?.Prefixes.Any(p =>
            p.PatchMethod.DeclaringType?.FullName == "Subnautica.Events.Patches.Events.Storage.ItemToggle") == true, "native MP transfer hook");
        Check(AccessTools.Field(typeof(Convenience), "Held").GetValue(null) != null, "pickup ownership");
        native.PatchAll(Assembly.Load("SubnauticaMap_BZ"));
        var harmony = new Harmony("bz.tests");
        BindGamePatches(harmony);
        CheckMultiplayerLifecycle(harmony);
        var destroyPreview = AccessTools.Method(typeof(MultiplayerBuilder), nameof(MultiplayerBuilder.Destroy),
            new[] { typeof(string), typeof(bool), typeof(bool) });
        var preview = PatchProcessor.GetOriginalInstructions(destroyPreview);
        var unload = AccessTools.Method(typeof(UnityEngine.Resources), nameof(UnityEngine.Resources.UnloadAsset));
        var destroy = AccessTools.Method(typeof(UnityObject), nameof(UnityObject.Destroy), new[] { typeof(UnityObject) });
        var create = PatchProcessor.GetOriginalInstructions(AccessTools.Constructor(typeof(MultiplayerBuilder),
            new[] { typeof(TechType), typeof(string) }));
        int setter = create.FindIndex(op => op.Calls(AccessTools.PropertySetter(typeof(MultiplayerBuilder), "GhostStructureMaterial")));
        Check(setter > 0 && create[setter - 1].opcode == System.Reflection.Emit.OpCodes.Newobj &&
            Equals(create[setter - 1].operand, AccessTools.Constructor(typeof(UnityEngine.Material), new[] { typeof(UnityEngine.Material) })),
            "3.0.5 owns a runtime copy of its building preview material");
        int slot = preview.FindIndex(op => op.Calls(unload));
        var before = preview.Select(op => op.operand).ToArray();
        var after = WorldLifecycle.ReleasePreview(preview).ToList();
        Check(harmony.GetPatchedMethods().Contains(destroyPreview) && slot > 0 && after[slot].Calls(destroy) &&
            after.Count == before.Length && after.Where((op, i) => !Equals(op.operand, before[i])).Count() == 1,
            "only the preview material unload changes in the live builder method");
        Check(WorldLifecycle.ReleasePreview(new[] { new CodeInstruction(System.Reflection.Emit.OpCodes.Call, unload) })
            .Single().Calls(unload), "unrelated assets retain native unload behavior");
        var timeline = new WeatherTimeline();
        Check(!WorldLifecycle.CanAdvance(timeline,false,false) && timeline.GetHeadNode()==null,
            "exiting co-op without a local forecast leaves the host event alone");
        Check(WorldLifecycle.CanAdvance(timeline,true,false) && WorldLifecycle.CanAdvance(timeline,false,true),
            "ordinary forecasts and scripted weather retain native simulation");
        Check(!WorldLifecycle.CanAdvance(null,false,false), "no forecast on a torn down timeline");
        Check(SeatruckExit.ExitClipFinished("idle", true, 0.1f), "missed exit returned to idle");
        Check(SeatruckExit.ExitClipFinished("get_out_chair", false, 1f), "missed exit stopped on its last frame");
        Check(!SeatruckExit.ExitClipFinished("get_out_chair", false, .99f) &&
            !SeatruckExit.ExitClipFinished("get_out_chair", true, 2f) &&
            !SeatruckExit.ExitClipFinished("get_out_chair", false, float.NaN) &&
            !SeatruckExit.ExitClipFinished("get_in_chair", false, 3f),
            "never end an unfinished, looping or unrelated animation");
        foreach (var method in new[] {
            AccessTools.Method(typeof(WeatherManager),"AdvanceSimulation"),
            AccessTools.Method(typeof(CellManager),"RegisterGlobalEntity"),
            AccessTools.Method(typeof(CellManager),"UnregisterEntity",new[]{typeof(LargeWorldEntity)}),
            AccessTools.Method(typeof(LargeWorldStreamer),"OnGlobalRootLoaded"),
            AccessTools.Method(typeof(LargeWorldStreamer),"Deinitialize"),
            AccessTools.Method(typeof(Subnautica.API.MonoBehaviours.SpawnPointComponent),"StartAutoRespawn"),
            AccessTools.Method(typeof(Subnautica.Client.MonoBehaviours.Entity.Components.EntityVisibility),"ToggleChangeEntityPhysicsState"),
            AccessTools.Method(typeof(MoonpoolExpansionManager),"StartGetupSequence"),
            AccessTools.Method(typeof(Subnautica.Server.Core.ServerListener),"OnNetworkLatencyUpdate") })
            Check(method != null && harmony.GetPatchedMethods().Contains(method), "world lifecycle hook " + method);
        Check(harmony.GetPatchedMethods().Count() > 24, "coverage");
        Check(AccessTools.Method(typeof(SpriteManager), nameof(SpriteManager.Get),
            new[] { typeof(SpriteManager.Group), typeof(string), typeof(UnityEngine.Sprite) }) != null, "deferred icon target");
        Console.WriteLine("Bound " + harmony.GetPatchedMethods().Count() + " methods");
        VerifyPatches();
    }

    private static void BindGamePatches(Harmony harmony)
    {
        foreach (var type in typeof(Modules).Assembly.GetTypes().Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Length != 0))
        {
            Console.WriteLine("Checking " + type.Name);
            // MP's static world data initializer accesses BZ internals that only
            // the shipped Mono runtime permits. monohooks binds this class too.
            if (type==typeof(ExtraResources) && Type.GetType("Mono.Runtime")==null)
            {
                Check(AccessTools.Method(typeof(Subnautica.API.Features.NetworkUtility.WorldStreamer),
                    "GetPrefabForSlot")?.ReturnType==typeof(EntitySlot.Filler),"MP slot signature");
                continue;
            }
            var methods = harmony.CreateClassProcessor(type).Patch();
            Check(methods?.Count > 0, "hook " + type.Name);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void VerifyPatches()
    {
        Modules.Register();
        Modules.RegisterData();
        Check(TechData.GetIngredients(Modules.Jets)?.Count == 4, "patched recipe");
        Check(CraftTree.GetTree(CraftTree.Type.Workbench).nodes.FindNodeById("BZPrawnJets2") != null, "patched workbench");
        Check(!KnownTech.Contains(Modules.Jets), "no unlock outside modded session");
        var old = new Subnautica.Network.Models.Metadata.StorageItem { Size=32 };
        Check(old.GetSizeX() == 2 && old.GetSizeY() == 3, "stock dimensions outside session");
        var server = (Subnautica.Server.Core.Server)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Subnautica.Server.Core.Server));
        Subnautica.Server.Core.Server.Instance = server;
        server.IsConnected = true;
        Check(old.GetSizeX() == 1 && old.GetSizeY() == 1 && old.Size == 32, "host packs existing items without overwriting them");
        server.IsConnected = false;
        Check(old.GetSizeX() == 2 && old.GetSizeY() == 3, "dimensions reset on disconnect");
        Subnautica.Server.Core.Server.Instance = null;
    }
}
