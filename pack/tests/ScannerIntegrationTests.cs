using System.Collections.Generic;
using BelowZeroMods;
using HarmonyLib;
using RoomData = Subnautica.Network.Models.Metadata.BaseMapRoom;
using ScannerHost = Subnautica.Server.Logic.Furnitures.BaseMapRoom;
using Subnautica.Network.Models.Server;
using Subnautica.Server.Core;
using Subnautica.Network.Structures;

internal static partial class Integration
{
    private static void ScannerIntegrationTests()
    {
        var settings=Rules.Default;
        Check(ScannerIntegration.Range(0,settings)==400 && ScannerIntegration.Range(1,settings)==450 &&
            ScannerIntegration.Range(3,settings)==500 && ScannerIntegration.Range(4,settings)==500,"scanner HUD ceiling");
        Check(ScannerIntegration.Interval(0,settings)==10 && ScannerIntegration.Interval(3,settings)==1 &&
            ScannerIntegration.Interval(4,settings)==1,"one second minimum scan time");
        var tuned=settings.With(Key.ScanRadius,250).With(Key.ScanLimit,450).With(Key.ScanBonus,75)
            .With(Key.ScanSeconds,22).With(Key.ScanFaster,5).With(Key.ScanPulse,0);
        Check(ScannerIntegration.Range(1,tuned)==325 && ScannerIntegration.Range(3,tuned)==450 &&
            ScannerIntegration.Interval(3,tuned)==7,"custom module bonuses");
        var room = new RoomData { ScanTechType = TechType.Quartz };
        room.ResourceNodes.Add("first");
        ScannerIntegration.Refresh(room, null);
        Check(!room.IsChanged && room.ResourceNodes.Count == 1, "vanilla scanner left alone");
        ScannerIntegration.Refresh(room, settings);
        Check(room.IsChanged && room.ResourceNodes.Count == 1, "live boost invalidates cache without losing results");
        room.IsChanged = false;
        ScannerIntegration.Refresh(room, settings);
        Check(!room.IsChanged, "unchanged rule reuses sorted scan cache");
        ScannerIntegration.Refresh(room, null);
        Check(room.IsChanged && room.ResourceNodes.Count == 0 && room.ScanTechType == TechType.Quartz,
            "shrinking range rescans with same selection");
        Check(!ScannerIntegration.Visible("private*") && !ScannerIntegration.Visible("private*\u200B") &&
            ScannerIntegration.Visible("ores"), "monitor respects locker privacy");
        var totals = new Dictionary<TechType, int>
        {
            [TechType.Titanium] = 12, [TechType.Quartz] = 4, [TechType.Copper] = 2,
            [TechType.Gold] = 1, [TechType.None] = 9, [TechType.Silver] = 0
        };
        var pages = ScannerIntegration.Pages(totals, t => t.ToString());
        Check(pages.Length == 2 && string.Join(" ", pages).Contains("Titanium ×12") &&
            !string.Join(" ", pages).Contains("None") && !string.Join(" ", pages).Contains("Silver"),
            "monitor pages count distinct present types");
        Check(ScannerIntegration.Pages(new(), t => t.ToString()).Length == 0, "empty monitor");
        ScannerIntegration.Refresh(room,settings);
        room.IsChanged=false;room.ResourceNodes.Add("earlier");
        ScannerIntegration.Refresh(room,settings.With(Key.Fog,0));
        Check(!room.IsChanged && room.ResourceNodes.Count==1,"unrelated change preserves results");
        ScannerIntegration.Refresh(room,tuned);
        Check(room.IsChanged && room.ResourceNodes.Count==0,"live reduction resets stale results");
        const string id = "bz.scanner.integration";
        var hooks = new Harmony(id).CreateClassProcessor(typeof(ScannerIntegration)).Patch();
        Check(hooks.Count == 12, "host, scanner room, HUD, locker and Sea Monkey hooks");
        var oldServer=Server.Instance;
        var policy=AccessTools.Field(typeof(Runtime),"local");
        var before=(Rules)policy.GetValue(null);
        var roomLogic=new ScannerHost();
        try
        {
            var stub=(Server)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Server));
            stub.IsConnected=true;
            Server.Instance=stub;
            policy.SetValue(null,Rules.Default);
            Check(roomLogic.GetMaxDistance(null)==90000 && roomLogic.GetScanInterval(null)==14,"stock scanner before profile approval");
            string dir=System.IO.Path.Combine(Scratch,"host-vx-"+System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            var set=ModSet.Capture(dir).WithFiles(new Dictionary<string,byte[]>{
                {VortexPolicy.Path,VortexPolicy.Encode(new[]{"SnapBuilder","NoShinyForYou","BetterScannerRoom"})}});
            VortexPolicy.Bind(set);
            Check(roomLogic.GetMaxDistance(null)==160000 && roomLogic.GetScanInterval(null)==10,"3.0.5 server scanner boost active");
            policy.SetValue(null,tuned);
            Check(roomLogic.GetMaxDistance(null)==62500 && roomLogic.GetScanInterval(null)==22 && ScannerIntegration.Pulse(1)==0,
                "live scanner settings reach game methods");
            var limit=AccessTools.Method(typeof(ScannerIntegration),"DynamicLimit");
            Check((float)limit.Invoke(null,new object[]{300f,new Subnautica.Network.Models.Storage.Construction.ConstructionItem{Component=room}})==62500,
                "loose items and streamed deposits use the same squared range");
            policy.SetValue(null,Rules.Default);
            Check(ScannerIntegration.Pulse(1)==1,"map pulse restored");
            var check=AccessTools.Method(typeof(ScannerIntegration),"AllowAction");
            bool Allowed(bool release)
            {
                var args=new object[]{new CreatureProcessArgs{
                    Component=new Subnautica.Network.Models.Creatures.SeaMonkey{IsDropHeldItem=release}},true};
                return (bool)check.Invoke(null,args);
            }
            Check(!Allowed(false) && Allowed(true),"block new monkey requests while allowing drops");
            var player=new AuthorizationProfile{IsAuthorized=true,IsFullConnected=true,Position=new ZeroVector3(1,2,3)};
            ConstructionGhostTryPlacingArgs Grid(float x=1)=>new(){
                TechType=TechType.SmallLocker, LastRotation=0x5b500003, Position=new ZeroVector3(x,3,4),
                Rotation=new ZeroQuaternion(0,0,0,1), IsCanPlace=true };
            var request=Grid();
            Check(BuildingTweaks.Validate(request,player,Runtime.Current) && request.LastRotation==3,"host accepts grid and strips placement flag");
            Check(!BuildingTweaks.Validate(Grid(30),player,Runtime.Current),"host rejects out-of-range snapped furniture");
            policy.SetValue(null,Rules.Default.With(Key.ScannerBoost,0).With(Key.NoShiny,0).With(Key.SnapGrid,0));
            Check(roomLogic.GetMaxDistance(null)==90000 && roomLogic.GetScanInterval(null)==14,"host scanner reverts on live toggle");
            Check(Allowed(false),"monkey requests return on live toggle");
            Check(!BuildingTweaks.Validate(Grid(),player,Runtime.Current),"host rejects late requests after grid disabled");
        }
        finally
        {
            VortexPolicy.Bind(null);
            policy.SetValue(null,before);
            Server.Instance=oldServer;
        }
    }
}
