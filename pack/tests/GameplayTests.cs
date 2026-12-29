using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using BelowZeroMods;
using Subnautica.API.Enums;
using Subnautica.Network.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.World.Childrens;
using Subnautica.Network.Models.WorldEntity.DynamicEntityComponents.Shared;
using Subnautica.Network.Models.WorldStreamer;
using Subnautica.Network.Structures;
using Subnautica.Server.Core;
using Metadata=Subnautica.Network.Models.Metadata;

internal static partial class Integration
{
    private static void GameplayTests()
    {
        var rules=Rules.Default;
        Check(GameplayTweaks.Scale(20,Key.FoodLoss,rules)==10 && GameplayTweaks.Scale(80,Key.WaterLoss,rules)==40,"SN1 food/water settings");
        Check(GameplayTweaks.Scale(20,Key.Charging,rules.With(Key.Charging,200))==40,"charging");
        Check(GameplayTweaks.Scale(4,Key.OxygenCost,rules.With(Key.OxygenCost,75))==3,"oxygen");
        Check(GameplayTweaks.Scale(5,Key.FoodLoss,null)==5 && GameplayTweaks.Scale(5,Key.FoodLoss,rules.With(Key.FoodLoss,0))==0,"no host and no loss");
        var profile=new AuthorizationProfile { IsAuthorized=true,IsFullConnected=true,Position=new ZeroVector3(1,2,3) };
        ConstructionGhostTryPlacingArgs Ghost() => new ConstructionGhostTryPlacingArgs {
            TechType=TechType.SmallLocker, LastRotation=0x5b430003, Position=new ZeroVector3(1,3,4),
            Rotation=new ZeroQuaternion(0,0,0,1), IsCanPlace=true };
        var g=Ghost();
        Check(BuildingTweaks.Validate(g,profile,rules) && g.LastRotation==3,"host accepts and strips furniture metadata");
        foreach(var k in new[]{Key.Attach,Key.Ceiling})
            Check(!BuildingTweaks.Validate(Ghost(),profile,rules.With(k,0)),"host denied "+k);
        Check(!BuildingTweaks.Validate(Ghost(),profile,null),"waiting for host");
        foreach (var t in new[]{TechType.BaseHatch,TechType.BaseLadder, TechType.BaseWaterPark,TechType.BaseUpgradeConsole,TechType.None})
        { g=Ghost(); g.TechType=t; Check(!BuildingTweaks.Validate(g,profile,rules),"protected structural type "+t); }
        g=Ghost(); g.IsBasePiece=true;
        Check(!BuildingTweaks.Validate(g,profile,rules),"base flag");
        foreach(float x in new[]{100,float.NaN,float.PositiveInfinity})
        { g=Ghost(); g.Position.X=x; Check(!BuildingTweaks.Validate(g,profile,rules),"invalid position"); }
        g=Ghost();g.Rotation.W=0;
        Check(!BuildingTweaks.Validate(g,profile,rules),"zero rotation");
        g=Ghost();g.LastRotation=4;
        Check(BuildingTweaks.Validate(g,profile,null) && g.LastRotation==4,"stock placement unchanged");
        for (int players=0;players<=12;++players)
        {
            Check(ResourceScaling.Bonus(rules,players)==Math.Min(3,Math.Max(0,players-1)),"per-player yield "+players);
            Check(ResourceScaling.Bonus(rules.With(Key.Resources,0),players)==0,"host off");
            Check(ResourceScaling.Bonus(rules.With(Key.ResourceCap,1),players,2)==0,"no reduction of stock roll");
            Check(ResourceScaling.Bonus(rules.With(Key.Resources,3).With(Key.ResourceCap,8),players,2)==
                Math.Min(6,3*Math.Max(0,players-1)),"drill cap");
        }
        foreach(var pair in new[]{(TechType.BreakableGold,TechType.Gold),(TechType.BreakableSilver,TechType.Silver),
            (TechType.LimestoneChunk,TechType.Copper),(TechType.BreakableLead,TechType.Lead)})
        {
            Check(ResourceScaling.Matches(pair.Item1,pair.Item2,true),"primary outcrop");
            Check(ResourceScaling.Matches(pair.Item1,TechType.Titanium,true),"secondary outcrop");
            Check(!ResourceScaling.Matches(pair.Item1,TechType.Diamond,true),"wrong mineral");
        }
        foreach(var type in new[]{TechType.Bladderfish,TechType.PrecursorIonCrystal,TechType.ConstructorFragment,TechType.Battery,TechType.TitaniumIngot})
            Check(!ResourceScaling.Matches(type,type,false),"non-resource excluded "+type);
        var saved=new ZeroSpawnPointSimple {SlotId=7,TechType=TechType.Quartz};
        var slot=new ZeroSpawnPoint { SlotId=7,IsActive=true,TechType=TechType.Quartz,LeashPosition=new ZeroVector3(2,2,3) };
        var item=new Metadata.StorageItem{ItemId="7",TechType=TechType.Quartz};
        var packet=new EntitySlotProcessArgs{WorldPickupItem=new WorldPickupItem{Item=item,CustomUniqueId="new",Source=PickupSourceType.EntitySlot}};
        profile.InventoryItems=(Metadata.StorageContainer)FormatterServices.GetUninitializedObject(typeof(Metadata.StorageContainer));
        profile.InventoryItems.Items=new List<Metadata.StorageItem>();
        bool Valid()=>ResourceScaling.Eligible(packet,null,profile,saved,slot);
        Check(!Valid(),"inventory rejection");
        profile.InventoryItems.Items.Add(packet.WorldPickupItem.GetStorageItem());
        Check(Valid(),"real host pickup");
        Check(!ResourceScaling.Eligible(packet,"new",profile,saved,slot),"no replay");
        packet.WorldPickupItem.Source=PickupSourceType.Dynamic;
        Check(!Valid(),"no multiplication of drops");
        packet.WorldPickupItem.Source=PickupSourceType.EntitySlot;
        slot.LeashPosition.X=12;
        Check(!Valid(),"remote player");
        slot.LeashPosition.X=3;
        packet.IsBreakable=true;
        saved.TechType=slot.TechType=TechType.BreakableLead;
        item.TechType=TechType.Lead;
        Check(!Valid(),"break without an authorized spawn");
        packet.Entity=new WorldDynamicEntity{UniqueId="new",TechType=TechType.Lead,Position=slot.LeashPosition,Rotation=new ZeroQuaternion(0,0,0,1)};
        Check(Valid(),"authorized outcrop");
        var transfer=NetworkTools.Deserialize<ItemDropArgs>(NetworkTools.Serialize(new ItemDropArgs{Entity=packet.Entity}));
        Check(transfer.Entity.TechType==TechType.Lead && transfer.Entity.UniqueId=="new" &&
            transfer.Entity.Position.X==3 && transfer.GetPacketOwnerId()==0,"native drop packet persistence");
        profile.IsFullConnected=false;
        Check(!Valid(),"loading peer excluded");
    }
}
