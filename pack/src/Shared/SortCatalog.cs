using System;
using System.Collections.Generic;

namespace BelowZeroMods;

// Positive keys are exact item IDs. Negative keys are stable group IDs.
// Build the same catalog on the client and the MP receive thread without
// touching Unity objects, translated names or a player's blueprint cache.
internal static class SortCatalog
{
    internal const int Samples=-7;
    internal static readonly string[] Groups={
        "Ores","Metals","Crystals","Parts","Plant materials","All materials","Match contents",
        "Electronics","Synthetics","Chemicals","Seeds","Fruit and vegetables","Fish","Cooked fish",
        "Cured fish","Food and drinks","Water","Batteries and power cells","Tools","Equipment",
        "Deployables","Eggs","Prawn upgrades","Seatruck upgrades","Snowfox upgrades","Scanner room",
        "Reactor rods","Ion technology","First aid and heat","Everything"
    };
    private static readonly Dictionary<TechType,uint> items=new();
    private const int All=30;
    private static uint Bit(int group)=>1u<<(group-1);
    internal static IEnumerable<TechType> Items => items.Keys;

    static SortCatalog()
    {
        void Add(TechType type,int group)
        {
            items.TryGetValue(type,out uint mask);
            items[type]=mask | Bit(group) | Bit(All);
        }
        void AddGroup(int group,string names)
        {
            foreach(string name in names.Split(' '))
                if(Enum.TryParse(name,out TechType t) && t!=TechType.None) Add(t,group);
        }
        foreach(TechType t in Enum.GetValues(typeof(TechType)))
        {
            if(SmallPorts.Material(t))
            {
                Add(t,6);
                if(AutoSort.Metal(t)) { Add(t,2); Add(t,1); }
                else if(AutoSort.Gem(t)) { Add(t,3); Add(t,1); }
                else if(AutoSort.Plant(t)) Add(t,5);
                else if(AutoSort.Part(t)) Add(t,4);
            }
            if(t>=TechType.SeaMonkeyEgg && t<=TechType.RockPuncherEggUndiscovered &&
                t.ToString().Contains("Egg")) Add(t,22);
        }
        AddGroup(5,"CreepvinePiece CreepvineSeedCluster GenericRibbon GenericSpiralChunk JeweledDiskPiece DeepLilyShroom TwistyBridgesMushroomChunk SnowStalkerPlantLeaf DeepLilyFlower");
        AddGroup(8,"ComputerChip WiringKit AdvancedWiringKit CopperWire PowerCell Battery PrecursorIonBattery PrecursorIonPowerCell");
        AddGroup(9,"AramidFibers FiberMesh Silicone Glass EnameledGlass Aerogel Polyaniline PlasteelIngot");
        AddGroup(10,"Benzene Lubricant HydrochloricAcid Polyaniline Salt Sulphur");
        AddGroup(11,"CreepvineSeedCluster MelonSeed GenericRibbonSeed KelpRootPustuleSeed DeepLilyShroomSeed FrozenRiverPlant2Seeds SmallMaroonPlantSeed");
        AddGroup(12,"HeatFruit LeafyFruit IceFruit SmallMaroonPlantFruit SnowStalkerFruit PurpleVegetable HangingFruit Melon SmallMelon");
        AddGroup(13,"ArcticPeeper Bladderfish Boomerang Hoopfish Spinefish SpinnerFish Symbiote ArrowRay NootFish Triops FeatherFish FeatherFishRed DiscusFish");
        foreach(string fish in "ArcticPeeper Bladderfish Boomerang Hoopfish Spinefish Spinnerfish Symbiote ArrowRay NootFish Triops FeatherFish FeatherFishRed DiscusFish".Split(' '))
        {
            AddGroup(14,"Cooked"+fish);
            AddGroup(15,"Cured"+fish);
            AddGroup(16,"Cooked"+fish+" Cured"+fish);
        }
        AddGroup(16,"NutrientBlock SpicyFruitSalad Snack1 Snack2 Snack3 Coffee HeatFruit IceFruit LeafyFruit BigFilteredWater FilteredWater DisinfectedWater WaterFiltrationSuitWater");
        AddGroup(17,"FilteredWater DisinfectedWater BigFilteredWater WaterFiltrationSuitWater WaterPurificationTablet SnowBall");
        AddGroup(18,"Battery PowerCell PrecursorIonBattery PrecursorIonPowerCell");
        AddGroup(19,"Knife Scanner Builder Flashlight MetalDetector Welder LaserCutter PropulsionCannon HeatBlade AirBladder Seaglide FireExtinguisher Flare LEDLight SpyPenguinRemote TeleportationTool");
        Add(Workshop.Pistol,19);
        AddGroup(20,"Fins Tank Compass Rebreather ReinforcedDiveSuit ReinforcedGloves MapRoomHUDChip DoubleTank FlashlightHelmet PlasteelTank HighCapacityTank SwimChargeFins WaterFiltrationSuit ColdSuit ColdSuitGloves ColdSuitHelmet SuitBoosterTank");
        AddGroup(21,"Beacon SmallStorage Gravsphere SpyPenguin Constructor Thumper Pipe PipeSurfaceFloater");
        AddGroup(22,"CrashEgg CrashEggUndiscovered");
        AddGroup(23,"ExosuitJetUpgradeModule ExosuitDrillArmModule ExosuitThermalReactorModule ExosuitPropulsionArmModule ExosuitGrapplingArmModule ExosuitTorpedoArmModule VehicleStorageModule VehiclePowerUpgradeModule ExoHullModule1 ExoHullModule2 WhirlpoolTorpedo GasTorpedo");
        AddGroup(24,"SeaTruckUpgradeAfterburner SeaTruckUpgradeEnergyEfficiency SeaTruckUpgradePerimeterDefense SeaTruckUpgradeHorsePower SeaTruckUpgradeHull1 SeaTruckUpgradeHull2 SeaTruckUpgradeHull3");
        foreach(var m in Modules.All) Add(m.Id,m.Equipment==EquipmentType.SeaTruckModule ? 24 : 23);
        AddGroup(25,"HoverbikeJumpModule HoverbikeIceWormReductionModule");
        AddGroup(26,"MapRoomHUDChip MapRoomCamera MapRoomUpgradeScanRange MapRoomUpgradeScanSpeed");
        AddGroup(27,"ReactorRod DepletedReactorRod");
        AddGroup(28,"PrecursorIonCrystal PrecursorIonPowerCell PrecursorIonBattery");
        AddGroup(29,"FirstAidKit HeatingGel Coffee HeatFruit SpicyFruitSalad");
    }

    internal static bool Known(TechType type)=>items.ContainsKey(type);
    internal static bool Valid(int key)=>key<0 ? key>=-Groups.Length : Known((TechType)key);
    internal static int Score(int key,TechType type,bool seeded)
    {
        if(key==Samples) return seeded ? 2 : 0;
        if(key>=0 || key< -Groups.Length || !items.TryGetValue(type,out uint mask) || (mask & Bit(-key))==0) return 0;
        return key is -6 or -All ? 1 : 3;
    }
}
