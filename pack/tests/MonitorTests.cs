using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using BelowZeroMods;
using Subnautica.Network.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Structures;
using Subnautica.Server.Core;
using Metadata=Subnautica.Network.Models.Metadata;
using Result=BelowZeroMods.MonitorHost.Result;

internal static partial class Integration
{
    private static void MonitorTests()
    {
        var rules=Rules.Default.With(Key.Bulk,17);
        string old=rules.Serialize().Split(new[]{"MonitorScreens="},StringSplitOptions.None)[0];
        Check(old.Split('\n').Count(l=>l.Length>0)==88 && Rules.Parse(old)?.Serialize()==rules.Serialize() &&
            Rules.Parse(old+"MonitorScreens=0\n")==null,"migrate complete 88-setting profiles only");
        Check(!VortexPolicy.On(Key.MonitorScreens) && !VortexPolicy.On(Key.MonitorTake) &&
            VortexPolicy.Features["ResourceMonitor"].Length==4,"no monitor authority without an approved profile");
        var hooks=new Harmony("bz.monitor.tests");
        foreach(Type t in new[]{typeof(MonitorHost),typeof(MonitorItems),typeof(ScreenHand)})
            Check(hooks.CreateClassProcessor(t).Patch().Count==(t==typeof(MonitorItems)?4:2),"host and client hooks "+t.Name);
        foreach(var name in new[]{ nameof(PictureFrame.OnHandHover), nameof(PictureFrame.OnHandClick) })
            Check(Harmony.GetPatchInfo(AccessTools.Method(typeof(PictureFrame),name)).Prefixes
                .Any(p=>p.owner==hooks.Id && p.priority>Priority.Normal),"monitor precedes BZ MP's disabled frame check "+name);
        foreach(var m in MonitorItems.Entries)
        {
            var frame=(Constructable)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Constructable));
            frame.constructedAmount=.5f;
            MonitorItems.SetRecipe(frame,m.Id);
            var resources=(List<TechType>)AccessTools.Field(typeof(Constructable),"resourceMap").GetValue(frame);
            Check(frame.techType==m.Id && resources.SequenceEqual(m.Cost.SelectMany(p=>Enumerable.Repeat(p.techType,p.amount))) &&
                frame.GetRemainingResources().Values.Sum()==resources.Count/2,"half-built monitor resumes native recipe");
            Check(Subnautica.API.Extensions.TechExtensions.IsFurniture(m.Id) && !CraftAuthority.CanMake(m,TechType.Fabricator,null,false),
                "BZ MP furniture only");
        }
        Check(Subnautica.API.Extensions.TechExtensions.IsFurniture(TechType.PictureFrame) &&
            !Subnautica.API.Extensions.TechExtensions.IsFurniture(TechType.Quartz),"stock furniture unchanged");
        var owner=new AuthorizationProfile{PlayerId=2,UniqueId="two",IsAuthorized=true,IsFullConnected=true,
            Position=new ZeroVector3(1,0,0),SubrootId="home",Health=70};
        var ghost=new ConstructionGhostTryPlacingArgs{TechType=MonitorItems.Small,UniqueId="wall",SubrootId="home",
            Position=new ZeroVector3(3,0,0),Rotation=new ZeroQuaternion(0,0,0,1),IsCanPlace=true};
        bool Place()=>MonitorItems.CanPlace(ghost,owner,rules,true);
        Check(Place() && !MonitorItems.CanPlace(ghost,owner,rules,false) &&
            !MonitorItems.CanPlace(ghost,owner,rules.With(Key.MonitorScreens,0),true),"host blueprint and enable switch");
        ghost.TechType=MonitorItems.Large;
        Check(Place(),"large monitor placement");
        ghost.Position.X=float.NaN;Check(!Place(),"invalid position");ghost.Position.X=3;
        ghost.SubrootId="other";Check(!Place(),"other base");ghost.SubrootId="home";
        ghost.IsBasePiece=true;Check(!Place(),"structural impersonation");ghost.IsBasePiece=false;
        ghost.Rotation.W=0;Check(!Place(),"zero rotation");ghost.Rotation.W=1;
        var unit=new ConstructionItem{UniqueId="wall",TechType=MonitorItems.Large,BaseId="home",PlacePosition=ghost.Position,ConstructedAmount=1};
        var saved=NetworkTools.Deserialize<ConstructionItem>(NetworkTools.Serialize(unit));
        Check(saved.TechType==MonitorItems.Large && saved.BaseId=="home" && MonitorHost.Nearby(owner,saved,2.5f),
            "BZ MP saved screen identity");
        saved.ConstructedAmount=.99f; Check(!MonitorHost.Nearby(owner,saved,5),"unfinished build");saved.ConstructedAmount=1;
        owner.VehicleId="prawn"; Check(!MonitorHost.Nearby(owner,saved,5),"no vehicle transfer");owner.VehicleId=null;
        owner.SetFreeze(true);Check(!MonitorHost.Nearby(owner,saved,5),"frozen player");owner.SetFreeze(false);
        owner.Position.X=0;
        Check(!MonitorHost.Nearby(owner,saved,2.5f) && MonitorHost.Nearby(owner,saved,5),"view versus withdrawal distance");owner.Position.X=1;
        var rows=new Dictionary<TechType,int>{{TechType.Gold,4},{TechType.Quartz,10},{TechType.Copper,4}};
        string NameOf(TechType t)=>t.ToString();
        Check(ResourceScreen.Ordered(rows,false,NameOf).SequenceEqual(new[]{TechType.Copper,TechType.Gold,TechType.Quartz}) &&
            ResourceScreen.Ordered(rows,true,NameOf).SequenceEqual(new[]{TechType.Quartz,TechType.Copper,TechType.Gold}),"stable count and name ordering");
        foreach(bool big in new[]{false,true})
        {
            int nx=big?4:3,ny=big?3:2;
            for(int i=0;i<nx*ny;i++)
                Check(ResourceScreen.Hit(22+(i%nx+.5f)*796/nx,83+(i/nx+.5f)*292/ny,big)==i,"aim at cell "+i);
            Check(ResourceScreen.Hit(float.NaN,300,big)==-1 && ResourceScreen.Hit(21,83,big)==-1 &&
                ResourceScreen.Hit(700,30,big)==-4 && ResourceScreen.Hit(600,415,big)==-2 &&
                ResourceScreen.Hit(770,415,big)==-3 && ResourceScreen.Hit(700,415,big)==-1,"screen navigation bounds");
        }
        var session=new MonitorHost.Session();
        long s=Stopwatch.Frequency;
        Check(session.Due(s) && !session.Due(s+1) && session.Due(2*s),"rate limit");
        var token=session.Offer("wall",rows.Keys,2*s);
        Check(!session.Spend("other",token,TechType.Quartz,3*s) && !session.Spend("wall",token,TechType.Knife,3*s) &&
            session.Spend("wall",token,TechType.Quartz,3*s) && !session.Spend("wall",token,TechType.Quartz,3*s),"one withdrawal per grant");
        token=session.Offer("wall",rows.Keys,4*s);
        Check(!session.Spend("wall",token,TechType.Quartz,10*s),"expired click");
        var wire=MonitorHost.Packet("wall",MonitorItems.Large,MonitorHost.Encode(token,Result.Taken,rows));
        var packet=NetworkTools.Deserialize<MetadataComponentArgs>(NetworkTools.Serialize(wire));
        Check(packet.UniqueId=="wall" && packet.TechType==MonitorItems.Large && packet.SecretTechType==packet.TechType &&
            packet.Component is Metadata.Sign sign && MonitorHost.Read(sign.Text,out var permit,out var reply,out var decoded) &&
            token==permit && reply==Result.Taken && decoded.Count==3 && decoded[TechType.Quartz]==10,"BZ MP monitor message roundtrip");
        Check(MonitorHost.Request("list",out _,out var empty) && empty==TechType.None &&
            MonitorHost.Request(token+"|"+(int)TechType.Gold,out var offered,out var picked) &&
            offered==token && picked==TechType.Gold,"bounded click");
        foreach(var bad in new[]{null,"","list|0",token+"|0",token+"|-1",token+"|65536",token+"|1|1",token+"| 1"})
            Check(!MonitorHost.Request(bad,out _,out _),"invalid withdrawal");
        foreach(var bad in new[]{null,"",token+"|1|2,1|2,1",token+"|0|1,-1",token+"|99",token+"|0|0,3",token+"|0|1,99999999999"})
            Check(!MonitorHost.Read(bad,out _,out _,out _),"invalid response");

        string home=Path.Combine(Scratch,"monitor-"+Guid.NewGuid().ToString("N"));
        Check(Workshop.Entries.Skip(1).Select(m=>WorkshopIcons.Asset(m.Name).File).SequenceEqual(new[]{
            "AutosortLocker.png","AutosortTarget.png","AutosortLocker.png","AutosortTargetStanding.png","AutosortExUnload.png"}),
            "Sub 1 buildable sprite names, including the actual vehicle unloader");
        Check(MonitorItems.Entries.Select(m=>WorkshopIcons.Asset(m.Name).File).SequenceEqual(new[]{
            "ResourceMonitorBuildableSmall.png","ResourceMonitorBuildableLarge.png"}),"matching Vortex screen icons");
        Check(Workshop.Entries.Skip(1).Concat(MonitorItems.Entries).All(m=>
            WorkshopIcons.Supplied(m.Name,null,null)==null),"clean guest uses stock icons without local sources");
        string art=Path.Combine(home,"Assets","AutosortLockers");
        Directory.CreateDirectory(art);
        string path=Path.Combine(art,"AutosortLocker.png");
        File.WriteAllBytes(path,new byte[109992]);
        Check(WorkshopIcons.Supplied("BZAutoSorter",null,home)==null && WorkshopIcons.Supplied("../AutosortLocker",null,home)==null,
            "refuse unreviewed same-length file and path names");
        var game=Environment.GetEnvironmentVariable("BZ_MONITOR_TEST_GAME");
        if(!string.IsNullOrEmpty(game))
        {
            foreach(var m in Workshop.Entries.Skip(1).Concat(MonitorItems.Entries))
            {
                var png=WorkshopIcons.Supplied(m.Name,game,home);
                Check(png!=null && png.Length>0 && png[0]==137 && png[25]==6,"verified deployed PNG "+m.Name);
            }
            Console.WriteLine("PASS verified all five sorter slots and both Resource Monitor icons against local originals");
            IconSyncTests(game,home);
        }
        if(Type.GetType("Mono.Runtime")==null)return;
        MonitorInventory(owner,unit,rules);
    }

    private static void MonitorInventory(AuthorizationProfile owner,ConstructionItem screen,Rules rules)
    {
        ConstructionItem Locker(string id,string label,string itemId)
        {
            var box=Metadata.StorageContainer.Create(4,4);
            box.Sign=new Metadata.Sign{Text=label};
            box.AddItem(new Metadata.StorageItem{ItemId=itemId,TechType=TechType.Quartz,Size=11,Item=new byte[]{2,4,8}});
            return new ConstructionItem{UniqueId=id,BaseId="home",TechType=TechType.SmallLocker,ConstructedAmount=1,Component=box};
        }
        var visible=Locker("a","Ores","serial");
        var other=Locker("b","","far");other.BaseId="elsewhere";
        var started=Locker("c","","unfinished");started.ConstructedAmount=.5f;
        var duplicate=Locker("d","regular","serial");
        var world=new List<ConstructionItem>{other,started,Locker("e","SORT","sorting"),Locker("f","Ore*","reserved"),
            Locker("g",Workshop.Label(Workshop.Unloader),"vehicle"),visible,duplicate};
        var totals=MonitorHost.Totals(world,"home");
        Check(totals.Count==1 && totals[TechType.Quartz]==1 && MonitorHost.Visible(Locker("h",Workshop.Label(Workshop.Target),"v"),"home"),
            "private, unfinished, unloader, intake and other-base lockers excluded, deduplicate serials");
        var service=new Subnautica.Server.Logic.Storage();
        var sent=new List<MetadataComponentArgs>();
        owner.InventoryItems=Metadata.StorageContainer.Create(1,1);
        Result Take(AuthorizationProfile p,Rules r,bool busy=false)=>
            MonitorHost.Take(p,screen,world,TechType.Quartz,r,_=>busy,service,sent.Add);
        Check(Take(owner,rules)==Result.Changed,"ambiguous item stays put");world.Remove(duplicate);
        Check(Take(owner,rules.With(Key.MonitorTake,0))==Result.ReadOnly &&
            Take(owner,rules.With(Key.MonitorScreens,0))==Result.ReadOnly && Take(owner,rules,true)==Result.Busy,"live settings and open locker");
        owner.Position.X=0; Check(Take(owner,rules)==Result.TooFar,"cannot withdraw at view distance");owner.Position.X=1;
        owner.InventoryItems.AddItem(new Metadata.StorageItem{ItemId="kept",TechType=TechType.Gold,Size=11});
        Check(Take(owner,rules)==Result.Full && sent.Count==0 && MonitorHost.Totals(world,"home")[TechType.Quartz]==1,"full inventory leaves source intact");
        owner.InventoryItems=Metadata.StorageContainer.Create(1,1);
        var guest=new AuthorizationProfile{PlayerId=3,UniqueId="three",IsAuthorized=true,IsFullConnected=true,Health=60,
            Position=owner.Position,SubrootId="home",InventoryItems=Metadata.StorageContainer.Create(1,1)};
        Result a=Result.Ready,b=Result.Ready;
        Parallel.Invoke(()=>a=Take(owner,rules),()=>b=Take(guest,rules));
        Check((a==Result.Taken && b==Result.Changed || b==Result.Taken && a==Result.Changed) &&
            sent.Count==1 && MonitorHost.Totals(world,"home").Count==0,"two players, one remaining item, one transfer");
        var winner=a==Result.Taken?owner:guest;
        var move=NetworkTools.Deserialize<MetadataComponentArgs>(NetworkTools.Serialize(sent.Single()));
        Check(move.UniqueId=="a" && move.GetPacketOwnerId()==winner.PlayerId && move.Component is Metadata.StorageLocker change &&
            !change.IsAdded && change.WorldPickupItem.GetItemId()=="serial" && winner.InventoryItems.Items.Single().Item.SequenceEqual(new byte[]{2,4,8}) &&
            owner.InventoryItems.Items.Count+guest.InventoryItems.Items.Count==1,"native pickup preserves bytes and player ID");
        Console.WriteLine("PASS monitor host inventory, privacy, range, concurrent pickup and native transfer");
    }
}
