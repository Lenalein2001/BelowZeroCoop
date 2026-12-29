using System;
using System.Collections.Generic;
using BelowZeroMods;
using Subnautica.Network.Core;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Models.Storage.World.Childrens;
using Subnautica.Network.Models.WorldEntity.DynamicEntityComponents.Shared;
using Subnautica.Network.Structures;
using Models = Subnautica.Network.Models.WorldEntity.DynamicEntityComponents;
using Metadata = Subnautica.Network.Models.Metadata;

internal static partial class Integration
{
    private static void DockUnloadTests()
    {
        var profile = LockerProfile.New(Workshop.Unloader);
        Check(AutoSort.IsUnloader(profile.Encode()) == 3 && AutoSort.IsUnloader("UNLOAD") == 0, "dedicated unloader only");
        profile.Private = true;
        Check(AutoSort.IsUnloader(profile.Encode()) == 0, "private unloader");
        profile.Private = false;
        profile.Enabled = false;
        Check(AutoSort.IsUnloader(profile.Encode()) == 0, "disabled unloader");
        profile.Enabled = true;
        if (Type.GetType("Mono.Runtime") == null) return;

        var suit = new Models.Exosuit { StorageContainer = Metadata.StorageContainer.Create(6, 4) };
        var prawn = new WorldDynamicEntity { UniqueId = "suit", TechType = TechType.Exosuit, Component = suit };
        var pool = new Metadata.BaseMoonpool { IsDocked = true, VehicleId = "suit", Vehicle = prawn };
        var bay = new ConstructionItem { UniqueId = "bay", BaseId = "base", PlacePosition = new ZeroVector3(0, 0, 0),
            ConstructedAmount = 1, TechType = TechType.BaseMoonpool, Component = pool };
        var bin = Metadata.StorageContainer.Create(8, 10);
        bin.Sign = new Metadata.Sign();
        var target = new ConstructionItem { UniqueId = "buffer", BaseId = "base", PlacePosition = new ZeroVector3(5, 0, 0),
            ConstructedAmount = 1, TechType = TechType.SmallLocker, Component = bin };
        var world = new Dictionary<string, WorldDynamicEntity>();
        var links = new Dictionary<string, string>();
        var packets = new List<NetworkPacket>();
        var storage = new Subnautica.Server.Logic.Storage();
        bool Run(string busy = null, int range = 5)
        {
            bin.Sign.Text = profile.Encode();
            return DockUnload.Sweep(bay, new[] { bay, target }, links,
                id => world.TryGetValue(id, out var entity) ? entity : null,
                range, id => id == busy, storage, packets.Add);
        }
        Metadata.StorageItem Ore(string id) =>
            new Metadata.StorageItem { ItemId = id, TechType = TechType.Quartz, Size = 11, Item = new byte[] { 4, 9 } };
        void Credit(string serial)
        {
            var source = NetworkTools.Deserialize<NetworkPacket>(NetworkTools.Serialize(packets[0]));
            Check(packets.Count == 2 && source.ChannelId == packets[1].ChannelId &&
                source.ChannelType == packets[1].ChannelType &&
                packets[0].DeliveryMethod == LiteNetLib.DeliveryMethod.ReliableOrdered &&
                packets[1].DeliveryMethod == LiteNetLib.DeliveryMethod.ReliableOrdered, "debit and credit share ordered channel");
            var add = (MetadataComponentArgs)NetworkTools.Deserialize<NetworkPacket>(NetworkTools.Serialize(packets[1]));
            var locker = add.Component.GetComponent<Metadata.StorageLocker>();
            Check(add.UniqueId == "buffer" && add.GetPacketOwnerId() == 0 && locker.IsAdded &&
                locker.WorldPickupItem.GetItemId() == serial && locker.WorldPickupItem.Item.Item[1] == 9 &&
                bin.IsItemExists(serial), "native ownerless add, same bytes and item ID");
            packets.Clear();
        }
        var input = suit.StorageContainer;
        input.AddItem(new Metadata.StorageItem { ItemId = "tool", TechType = TechType.Knife, Size = 11 });
        input.AddItem(new Metadata.StorageItem { ItemId = "live", TechType = TechType.ArcticPeeper, Size = 11 });
        input.AddItem(new Metadata.StorageItem { ItemId = "unknown", TechType = (TechType)29942, Size = 11 });
        input.AddItem(Ore("quartz"));
        profile.Sources = 2;
        Check(!Run(), "truck-only excludes Prawn");
        profile.Sources = 1;
        Check(!Run("suit") && !Run("bay") && !Run("buffer") && !Run(range: 4), "occupied and outside radius");
        target.BaseId = "elsewhere";
        Check(!Run(), "other base");
        target.BaseId = "base";
        target.ConstructedAmount = .8f;
        Check(!Run(), "incomplete");
        target.ConstructedAmount = 1;
        pool.IsDocked = false;
        Check(!Run(), "undocked");
        pool.IsDocked = true;
        pool.VehicleId = "other";
        Check(!Run(), "mismatched dock");
        pool.VehicleId = "suit";
        world.Add("suit", prawn);
        Check(!Run(), "vehicle still in world");
        world.Clear();
        pool.IsUndocking = true;
        Check(!Run(), "leaving dock");
        pool.IsUndocking = false;
        profile.Private = true;
        Check(!Run(), "private receiver");
        profile.Private = false;
        profile.Enabled = false;
        Check(!Run(), "disabled receiver");
        profile.Enabled = true;
        bin.Resize(6, 8);
        Check(!Run(), "ordinary locker");
        bin.Resize(8, 10);
        bin.AddItem(new Metadata.StorageItem { ItemId = "full", TechType = TechType.Quartz, Size = 108 });
        Check(!Run() && packets.Count == 0 && input.Items.Count == 4, "no room before debit");
        bin.Items.Clear();
        bin.AddItem(Ore("quartz"));
        Check(!Run() && packets.Count == 0 && input.Items.Count == 4, "duplicate destination, no side effects");
        bin.Items.Clear();
        input.Items.Add(Ore("quartz"));
        Check(!Run() && input.Items.Count == 5, "duplicate source");
        input.Items.RemoveAt(4);
        Check(Run() && packets.Count == 2 && input.Items.Count == 3 && !Run(), "one debit, no replay, protected items stay");
        var debit = (ExosuitStorageArgs)NetworkTools.Deserialize<NetworkPacket>(NetworkTools.Serialize(packets[0]));
        Check(!debit.IsAdded && !debit.IsPickup && debit.GetPacketOwnerId() == 0 && debit.UniqueId == "suit" &&
            (int)debit.ExosuitArmType == 0 && debit.WorldPickupItem.GetItemId() == "quartz", "Prawn main cargo debit");
        Credit("quartz");
        var restored = NetworkTools.Deserialize<Metadata.BaseMoonpool>(NetworkTools.Serialize(pool));
        var cargo = restored.Vehicle.Component.GetComponent<Models.Exosuit>().StorageContainer;
        var saved = NetworkTools.Deserialize<Metadata.StorageContainer>(NetworkTools.Serialize(bin));
        Check(!cargo.IsItemExists("quartz") && cargo.IsItemExists("tool") && saved.IsItemExists("quartz") &&
            saved.Items[0].Item[1] == 9, "save-model round trip retains debit, credit and state");

        var module = new Models.SeaTruckStorageModule();
        var locker = module.Lockers[0];
        locker.UniqueId = "cargo";
        locker.StorageContainer = Metadata.StorageContainer.Create(3, 5);
        locker.StorageContainer.AddItem(Ore("truck"));
        var cab = new WorldDynamicEntity { UniqueId = "cab", TechType = TechType.SeaTruck, Component = new Models.SeaTruck() };
        pool.Vehicle = cab;
        pool.VehicleId = "cab";
        world["module"] = new WorldDynamicEntity { UniqueId = "module", TechType = TechType.SeaTruckStorageModule,
            Component = module, ParentId = "cab" };
        links["module"] = "cab";
        pool.ExpansionManager.DockTail("module");
        profile.Sources = 2;
        Check(!Run(), "ordinary moonpool detaches cargo");
        bay.TechType = TechType.BaseMoonpoolExpansion;
        Check(!Run("module") && !Run("cargo"), "busy truck or locker");
        world["module"].IsUsingByPlayer = true;
        Check(!Run(), "piloted module");
        world["module"].IsUsingByPlayer = false;
        world["module"].ParentId = "other";
        Check(!Run(), "stale module parent");
        world["module"].ParentId = "cab";
        pool.ExpansionManager.UndockTail();
        Check(!Run(), "stale coupling");
        pool.ExpansionManager.DockTail("module");
        links["cab"] = "module";
        Check(!Run(), "cycle");
        links.Remove("cab");
        locker.StorageContainer.Sign = new Metadata.Sign { Text = "Private*" };
        Check(!Run() && packets.Count == 0, "private cargo");
        locker.StorageContainer.Sign.Text = "Resources";
        module.Lockers[1].UniqueId = "second";
        module.Lockers[1].StorageContainer = Metadata.StorageContainer.Create(6, 3);
        module.Lockers[1].StorageContainer.AddItem(Ore("truck"));
        Check(!Run() && packets.Count == 0, "same serial in two cargo bins");
        module.Lockers[1].StorageContainer.Items.Clear();
        module.Lockers[1].UniqueId = "cargo";
        Check(!Run(), "duplicate native locker ID");
        module.Lockers[1].UniqueId = "second";
        Check(Run() && locker.StorageContainer.Items.Count == 0, "connected cargo");
        var truck = (SeaTruckStorageModuleArgs)NetworkTools.Deserialize<NetworkPacket>(NetworkTools.Serialize(packets[0]));
        Check(truck.UniqueId == "cargo" && !truck.IsSignProcess && !truck.IsAdded && truck.GetPacketOwnerId() == 0 &&
            truck.WorldPickupItem.GetItemId() == "truck", "truck uses locker ID");
        Credit("truck");

        var fab = new Models.SeaTruckFabricatorModule();
        fab.Lockers[0].UniqueId = "fabricator";
        fab.Lockers[0].StorageContainer = Metadata.StorageContainer.Create(6, 2);
        fab.Lockers[0].StorageContainer.AddItem(Ore("fab"));
        world["rear"] = new WorldDynamicEntity { UniqueId = "rear", TechType = TechType.SeaTruckFabricatorModule,
            Component = fab, ParentId = "module" };
        links["rear"] = "module";
        Check(Run() && fab.Lockers[0].StorageContainer.Items.Count == 0, "attached fabricator bin");
        var fabricator = (SeaTruckFabricatorModuleArgs)NetworkTools.Deserialize<NetworkPacket>(NetworkTools.Serialize(packets[0]));
        Check(fabricator.UniqueId == "fabricator" && !fabricator.IsAdded && !fabricator.IsSignProcess &&
            fabricator.GetPacketOwnerId() == 0 && fabricator.WorldPickupItem.GetItemId() == "fab", "fabricator debit");
        Credit("fab");
        input.AddItem(Ore("piggyback"));
        world["rear"].TechType = TechType.SeaTruckDockingModule;
        world["rear"].Component = new Models.SeaTruckDockingModule { Vehicle = prawn };
        Check(!Run(), "Prawn in docking module obeys source selection");
        profile.Sources = 1;
        Check(Run() && packets[0] is ExosuitStorageArgs { UniqueId: "suit" } && !input.IsItemExists("piggyback"),
            "docked Prawn carried by a docked truck");
        Credit("piggyback");
    }
}
