using BelowZeroMods;
using System;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Structures;
using Subnautica.Server.Core;

internal static partial class Integration
{
    private static void SurvivalTests()
    {
        var rules=Rules.Default;
        Check(SurvivalOptions.Duration(4,null)==4 && SurvivalOptions.Duration(0,rules)==0,"unmodified crafting");
        Check(SurvivalOptions.Duration(6,rules.With(Key.CraftSpeed,200))==3 && SurvivalOptions.Duration(1,rules.With(Key.CraftSpeed,300))==.9f,"speed and animation floor");
        foreach(var key in new[]{Key.UnderwaterEating,Key.UnderwaterHealing})
        {
            Check(!SurvivalOptions.Blocked(null,key,true) && !SurvivalOptions.Blocked(rules,key,true),"native "+key);
            Check(SurvivalOptions.Blocked(rules.With(key,0),key,true) && !SurvivalOptions.Blocked(rules.With(key,0),key,false),"water restriction "+key);
        }
        foreach(var key in new[]{Key.KnifeDamage,Key.KnifeReach,Key.FoodDecay,Key.SuitDamage,Key.ToolCost})
            Check(GameplayTweaks.Scale(20,key,rules)==20 && GameplayTweaks.Scale(20,key,rules.With(key,150))==30,"live "+key);
        Check(GameplayTweaks.Scale(20,Key.FoodDecay,rules.With(Key.FoodDecay,0))==0,"no spoiling");
        var swim=rules.With(Key.SwimSpeed,75).With(Key.GlideSpeed,150);
        Check(Mobility.SwimmingLimit(10,false,swim)==7.5f && Mobility.SwimmingLimit(10,true,swim)==15f &&
            Mobility.SwimmingLimit(10,true,null)==10f,"independent swim and Seaglide speeds");
        Check(Math.Abs(rules.With(Key.MotorCost,40).Draw(2,true)-.36f)<.0001f &&
            rules.With(Key.MotorCost,40).Draw(1,false)==.4f,"motor cost with and without upgrades");
        Check(GameplayTweaks.Scale(10,Key.Starvation,rules.With(Key.Starvation,0))==0 &&
            GameplayTweaks.Scale(4,Key.WalkSpeed,rules.With(Key.WalkSpeed,125))==5,"walking and hunger damage");
        Check(ExtraResources.Resource(TechType.BreakableSilver) && ExtraResources.Resource(TechType.Nickel) &&
            !ExtraResources.Resource(TechType.ConstructorFragment) && !ExtraResources.Resource(TechType.Bladderfish),"mineral pool");
        Check(ExtraResources.Empty(default,1,false,rules),"empty mineral spot");
        Check(!ExtraResources.Empty(default,1,true,rules) && !ExtraResources.Empty(default,1,false,null) &&
            !ExtraResources.Empty(default,1,false,rules.With(Key.ResourceRolls,0)),"creatures and disabled rolls");
        Check(!ExtraResources.Empty(new EntitySlot.Filler{ count=1 },1,false,rules) &&
            !ExtraResources.Empty(new EntitySlot.Filler{classId="native"},1,false,rules),"keep all native picks");
        foreach(var invalid in new[]{float.NaN,float.PositiveInfinity,-1f,0f})
            Check(!ExtraResources.Empty(default,invalid,false,rules),"bad density");
        Check(!ExtraResources.Chance(.5f,1,1,.6f) && ExtraResources.Chance(.5f,1,2,.6f) &&
            !ExtraResources.Chance(.5f,1,2,.75f),"independent empty rolls");
        Check(!ExtraResources.Chance(1,1,0,0) && !ExtraResources.Chance(0,1,1,0) &&
            !ExtraResources.Chance(.5f,1,1,float.NaN) && ExtraResources.Chance(2,1,1,.999f),"bounded rolls");
        Check(SortBulk.Quantity(1,10,-1)==1 && SortBulk.Quantity(5,10,1)==6 && SortBulk.Quantity(5,10,-1)==4,"wheel");
        Check(SortBulk.Quantity(5,4,0)==4 && SortBulk.Quantity(1,8,0,true)==8 && SortBulk.Quantity(2,2,1)==2,"host batch clamp");
        var profile=new AuthorizationProfile { IsAuthorized=true,IsFullConnected=true,Position=new ZeroVector3(1,2,3) };
        ConstructionGhostTryPlacingArgs Ghost(int bits) => new() {TechType=Workshop.Target,LastRotation=0x5b400003|(bits<<16),Position=new ZeroVector3(1,3,4),
            Rotation=new ZeroQuaternion(0,0,0,1),IsCanPlace=true};
        Check(!BuildingTweaks.Validate(Ghost(4),profile,rules),"free disabled by default");
        var locked=Ghost(8);
        Check(BuildingTweaks.Validate(locked,profile,rules) && locked.LastRotation==3,"locked custom locker");
        Check(!BuildingTweaks.Validate(Ghost(8),profile,rules.With(Key.BuildLock,0)),"host lock disabled");
        Check(BuildingTweaks.Validate(Ghost(15),profile,rules.With(Key.BuildFree,1)) &&
            !BuildingTweaks.Validate(Ghost(15),profile,rules.With(Key.BuildFree,1).With(Key.Ceiling,0)),"combined placement permissions");
    }
}
