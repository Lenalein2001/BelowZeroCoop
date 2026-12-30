using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using BelowZeroMods;
using Subnautica.Network.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Structures;
using Subnautica.Server.Core;
using Metadata=Subnautica.Network.Models.Metadata;

internal static partial class Integration
{
    private static void CustomTests()
    {
        var rules=Rules.Default;
        var face=LockerProfile.New(Workshop.Unloader);
        var sorter=LockerProfile.New(Workshop.Sorter);
        Check(LockerDisplay.DoorColor(sorter)=="FF0000" && LockerDisplay.DoorColor(face)=="0000FF" &&
            LockerDisplay.DoorColor(LockerProfile.New(Workshop.Target))=="4D4D4D" &&
            LockerDisplay.DoorColor(LockerProfile.New(Workshop.StandingTarget))=="4D4D4D",
            "original role colours on fresh profiles");
        var customPaint=LockerProfile.New(Workshop.StandingSorter);
        customPaint.Colors[4]="12EDBA";
        Check(LockerDisplay.DoorColor(LockerProfile.Decode(customPaint.Encode()))=="12EDBA",
            "custom door finish overrides role colour after reload");
        Check(LockerDisplay.Summary(sorter,"Ready",0)=="Ready to sort" &&
            LockerDisplay.Summary(sorter,"Ready",5)=="Unsorted items: 5" &&
            LockerDisplay.Summary(face,"Paused",1)=="Paused   1 item" &&
            LockerDisplay.Summary(LockerProfile.New(Workshop.Target),"Ready",2)=="Ready   2 items",
            "sort queue wording only on active intakes");
        string savedFace=face.Encode();
        Check(LockerEditor.Swatch(face,4)=="0000FF" && LockerEditor.Swatch(face,1)==face.Colors[1] &&
            LockerEditor.Swatch(customPaint,4)=="12EDBA" && LockerEditor.Swatch(sorter,4)=="FF0000" &&
            LockerEditor.Swatch(LockerProfile.New(Workshop.StandingTarget),4)=="4D4D4D" && savedFace==face.Encode(),
            "editor swatches match the door without rewriting saved colors");
        Check(LockerDisplay.State(face,rules,4,80)=="Ready" &&
            LockerDisplay.State(face,rules.With(Key.RouteCargo,0),4,80)=="Store here" &&
            LockerDisplay.State(face,rules,80,80)=="Full","display follows space and cargo routing");
        Check(LockerDisplay.State(face,rules.With(Key.Unload,0),4,80)=="Paused" &&
            LockerDisplay.State(face,rules.With(Key.AutoSort,0),4,80)=="Paused" && face.Encode()==savedFace,
            "live host rules pause the display without changing saved metadata");
        face.Private=true;
        Check(LockerDisplay.State(face,rules,80,80)=="Private","privacy takes priority over full");
        var receiver=LockerProfile.New(Workshop.StandingTarget);
        receiver.Filters.Clear();
        Check(LockerDisplay.State(receiver,rules,0,80)=="No filters","empty filter warning");
        receiver.Enabled=false;
        Check(LockerDisplay.State(receiver,rules,0,80)=="Paused","disabled receiver");
        Check(rules[Key.Unload]==1 && rules[Key.LockerEdits]==0 && rules[Key.LockerDisplay]==3 &&
            rules[Key.ShowAllFilters]==1 && Wire.Schema==14,"safe synchronized defaults");
        Check(!Workshop.Unlocked(Workshop.Lookup(Workshop.Unloader),rules.With(Key.Unload,0),_=>true),"unloader is gated");
        var customized=rules.With(Key.WallColumns,5).With(Key.WallRows,6).With(Key.SorterRows,7)
            .With(Key.StandingColumns,6).With(Key.StandingRows,8).With(Key.SorterStart,1);
        foreach(var type in new[]{Workshop.Sorter,Workshop.StandingSorter,Workshop.Unloader,Workshop.StandingTarget,Workshop.Target})
        {
            var recipe=Workshop.Lookup(type);
            Check(Workshop.Unlocked(recipe,customized,_=>false) && !Workshop.Unlocked(recipe,rules,_=>false),"unlock at start");
            var configured=LockerProfile.Create(type,customized);
            int expected=type==Workshop.Target ? 65 : type==Workshop.StandingTarget ? 86 : 78;
            string value=configured.Encode();
            Check(configured.Size==expected && LockerProfile.Decode(value).Size==expected,"custom dimensions");
            Check(LockerProfile.Approve(value,Workshop.Label(type),recipe.Model)==null,"no resize by profile edit");
            var info=(Metadata.StorageContainer)FormatterServices.GetUninitializedObject(typeof(Metadata.StorageContainer));
            info.Sign=new Metadata.Sign{Text=value};
            info.Size=(byte)expected;
            Check(LockerCapacity.Expanded(info),"recognized custom size");
            info.Size++;
            Check(!LockerCapacity.Expanded(info),"ignore mismatched shape");
        }
        Check(!Workshop.Unlocked(Workshop.Lookup(Workshop.Pistol),customized,_=>false),"no pistol unlock from locker option");
        string unload=Workshop.Label(Workshop.Unloader);
        Check(AutoSort.CanRoute(unload,rules,true) && !AutoSort.CanRoute(unload,rules.With(Key.RouteCargo,0),true) &&
            !AutoSort.CanRoute(unload,rules,false),"unloader forwards only with host setting and dedicated storage");
        Check(AutoSort.CanRoute("SORT",rules,false) && !AutoSort.CanRoute("SORT",rules.With(Key.SortSigns,0),false) &&
            AutoSort.CanRoute("SORT",rules.With(Key.SortSigns,0),true) &&
            !AutoSort.ReceiverAllowed("+Ore",rules.With(Key.SortSigns,0),false),"optional label compatibility");
        foreach(var m in Workshop.Entries.Where(x=>Workshop.IsLocker(x.Id)))
        {
            var p=LockerProfile.New(m.Id);
            var text=p.Encode();
            Check(text==Workshop.Label(m.Id) && LockerProfile.Decode(text).Recipe==m.Id,"role persisted");
            Check(Workshop.NativeLocker(m.Model) && AutoSort.IsInput(text)!=p.Target,"intake/receiver");
            Check(AutoSort.IsUnloader(text)==(m.Id==Workshop.Unloader?3:0),"only unloader can pull cargo");
            Check(LockerCraft.Reserved(text)==!p.Target,"intakes excluded from crafting");
            p.Private=true;
            Check(!AutoSort.IsInput(p.Encode()) && AutoSort.Rank(p.Encode(),TechType.Copper,true)==0 &&
                LockerCraft.Reserved(p.Encode()),"private excludes sorting and crafts");
            p.Private=false;
            p.Enabled=false;
            Check(!AutoSort.IsInput(p.Encode()) && !AutoSort.Destination(p.Encode(),TechType.Copper,true),"pause");
            Check(LockerProfile.View(text).Active,"no shared draft state");
            Check(LockerProfile.Decode(LockerProfile.Approve(text,p.Encode(),m.Model)).Revision==1,"host version");
            Check(LockerProfile.Approve(text,p.Encode(),m.Model==TechType.Locker ? TechType.SmallLocker : TechType.Locker)==null,"no model conversion");
        }
        var config=LockerProfile.New(Workshop.StandingTarget);
        config.Name="Cuivre & Métaux";
        config.Filters.Clear();
        config.Filters.AddRange(new[]{-2,(int)TechType.Gold,(int)TechType.Battery,(int)TechType.SeaTruckUpgradeAfterburner,
            (int)Workshop.Pistol,-15,SortCatalog.Samples});
        for(int i=0;i<5;i++) config.Colors[i]=(0x6C2340+i).ToString("X6");
        string encoded=config.Encode();
        var copy=LockerProfile.Decode(encoded);
        Check(copy.Name==config.Name && copy.Filters.SequenceEqual(config.Filters) &&
            copy.Colors.SequenceEqual(config.Colors),"unicode, seven kinds and five separate colors");
        Check(copy.Rank(TechType.Gold,false)==4 && copy.Rank(TechType.Copper,false)==3 &&
            copy.Rank(TechType.CuredArcticPeeper,false)==3 && copy.Rank(TechType.Knife,true)==2 &&
            copy.Rank(TechType.Knife,false)==0 && copy.Rank(Workshop.Pistol,false)==4,"priority and matching");
        Check(AutoSort.Routable(Workshop.Label(Workshop.StandingSorter),TechType.Battery) &&
            !AutoSort.Routable("SORT",TechType.Battery) && !SmallPorts.Material(TechType.Battery),"manual gear only");
        Check(SortCatalog.Items.Count()>160 && SortCatalog.Items.All(id=>SortCatalog.Valid((int)id) &&
            (Enum.IsDefined(typeof(TechType),id) || id==Workshop.Pistol || Modules.Lookup(id)!=null)),"catalog IDs");
        for(int i=1;i<=SortCatalog.Groups.Length;i++)
            Check(SortCatalog.Items.Any(t=>SortCatalog.Score(-i,t,true)>0),"selectable group "+i);
        foreach(var material in ((TechType[])Enum.GetValues(typeof(TechType))).Where(SmallPorts.Material))
            Check(SortCatalog.Score(-6,material,false)==1,"material fallback "+material);
        Check(!SortCatalog.Known(TechType.None) && !SortCatalog.Known(Workshop.Target) &&
            SortCatalog.Score(-6,TechType.Battery,false)==0,"exclude unknown types and regular gear from all materials");
        foreach(string value in new[]{null,"","BZ6|","BZ6|bad",encoded+"|",encoded+" ",encoded.Replace("|28510|","|28511|"),
            encoded.Replace("|28510|","|28512|"),encoded.Replace("|0|","|-1|"),encoded.Replace("|0|","|00|"),
            encoded.Replace("6C2340","00000G"),encoded.Replace("6C2340","6c2340"),encoded.Replace(config.Name,"<b>Trick"),
            encoded.Replace(config.Name," "),encoded.Replace(config.Name,"A\nB"),encoded.Replace(config.Name,"A*"),
            encoded.Replace(config.Name,new string('X',25)),encoded.Replace("-2,","-99,"),encoded.Replace("|108",",-3|108"),encoded.Replace("|108","|109"),encoded.Replace("-2,","-7,"),
            encoded.Replace("-2,","0,"),encoded.Replace("-2,","99999,"),encoded.Replace("-2,","2147483648,")})
            Check(LockerProfile.Decode(value)==null && LockerProfile.View(value)==null && !AutoSort.IsInput(value) &&
                !AutoSort.Destination(value,TechType.Gold,true),"reject malformed profile "+value);
        Check(LockerProfile.Draft("+Ti,Cu*\u200B") is {Private:true} legacy && legacy.Rank(TechType.Copper,true)==0 &&
            legacy.Filters.SequenceEqual(new[]{(int)TechType.Titanium,(int)TechType.Copper}),"legacy combined label");
        Check(LockerProfile.Draft("+Shelf").Filters.Single()==SortCatalog.Samples &&
            LockerProfile.Approve("SORT",Workshop.Label(Workshop.Sorter),TechType.SmallLocker)!=null &&
            LockerProfile.Approve("+Ore",Workshop.Label(Workshop.Unloader),TechType.SmallLocker)==null,"legacy migration protects role");
        var unit=new ConstructionItem{UniqueId="id",BaseId="habitat",TechType=TechType.Locker,
            PlacePosition=new ZeroVector3(10,5,7),ConstructedAmount=1f};
        var bin=(Metadata.StorageContainer)FormatterServices.GetUninitializedObject(typeof(Metadata.StorageContainer));
        bin.Size=108;
        bin.Sign=new Metadata.Sign{Text=Workshop.Label(Workshop.StandingTarget)};
        bin.Items=new List<Metadata.StorageItem>{new(){ItemId="stored",TechType=TechType.Copper,Size=11}};
        unit.Component=bin;
        var player=new AuthorizationProfile{IsAuthorized=true,IsFullConnected=true,Position=new ZeroVector3(11,5,7)};
        var request=new Metadata.Sign{Text=encoded,IsSave=true,ColorIndex=int.MaxValue,ElementsState=new[]{true}};
        var packet=new MetadataComponentArgs{UniqueId="id",SecretTechType=TechType.Sign,Component=request};
        Metadata.Sign Evaluate(bool held=true)=>LockerAuthority.Validate(player,unit,packet,rules,held);
        Check(Evaluate()==null,"guests cannot write by default");
        rules=rules.With(Key.LockerEdits,1);
        Check(Evaluate()!=null && Evaluate(false)==null,"guest permission requires their lock");
        rules=Rules.Default;
        player.IsHost=true;
        var authorized=Evaluate();
        Check(authorized!=null && authorized.ColorIndex==0 && authorized.ElementsState==null &&
            LockerProfile.Decode(authorized.Text).Revision==1,"host sanitizes sign metadata and bumps revision");
        rules=rules.With(Key.AutoSort,0);
        Check(Evaluate()==null,"settings revoked");
        rules=Rules.Default;
        player.IsAuthorized=false; Check(Evaluate()==null,"unauthorized"); player.IsAuthorized=true;
        player.IsFullConnected=false; Check(Evaluate()==null,"connecting"); player.IsFullConnected=true;
        player.Position.X=16.1f; Check(Evaluate()==null,"distance");
        player.Position.X=float.NaN; Check(Evaluate()==null,"bad coordinates"); player.Position.X=10;
        packet.UniqueId="wrong"; Check(Evaluate()==null,"wrong id"); packet.UniqueId="id";
        request.Text=Workshop.Label(Workshop.StandingSorter); Check(Evaluate()==null,"wrong role");request.Text=encoded;
        unit.ConstructedAmount=.99f; Check(Evaluate()==null,"still building"); unit.ConstructedAmount=1;
        bin.Size=86; Check(Evaluate()==null,"regular locker"); bin.Size=108;
        request.Text="SORT"; Check(Evaluate()==null,"ordinary sign cannot overwrite profile");
        request.Text=encoded;
        bin.Sign=authorized;
        Check(Evaluate()==null && bin.Items.Single().ItemId=="stored","reject replay and preserve contents");
        var broadcast=LockerAuthority.Update("id",authorized);
        var echo=NetworkTools.Deserialize<MetadataComponentArgs>(NetworkTools.Serialize(broadcast));
        Check(echo.UniqueId=="id" && echo.TechType==TechType.Sign && echo.SecretTechType==Workshop.Sorter &&
            ((Metadata.Sign)echo.Component).Text==authorized.Text,"native update echo");
        if(Type.GetType("Mono.Runtime")==null) return;
        var saved=NetworkTools.Deserialize<ConstructionItem>(NetworkTools.Serialize(unit));
        var restored=(Metadata.StorageContainer)saved.Component;
        Check(LockerCapacity.Expanded(restored) && restored.Items.Single().ItemId=="stored" &&
            LockerProfile.Decode(restored.Sign.Text).Filters.SequenceEqual(config.Filters),"late join and reload");
        var input=new ConstructionItem{TechType=Workshop.StandingSorter,BaseId=unit.BaseId,UniqueId="stand",
            PlacePosition=new ZeroVector3(11,5,7),ConstructedAmount=1};
        WorkshopHost.Store(input);
        var bag=(Metadata.StorageContainer)input.Component;
        var battery=new Metadata.StorageItem{ItemId="charged",TechType=TechType.Battery,Size=11,Item=new byte[]{81,44}};
        bag.AddItem(battery);
        var packets=new List<MetadataComponentArgs>();
        var service=new Subnautica.Server.Logic.Storage();
        bool Move(string busy)=>SortBulkHost.Sweep(input,new[]{input,saved},10,id=>id==busy,service,packets.Add,rules);
        rules=rules.With(Key.AutoSort,0);
        Check(!Move(null) && bag.Items.Count==1,"live sorting disable");
        rules=Rules.Default;
        Check(!Move(saved.UniqueId) && !Move(input.UniqueId) && packets.Count==0,"open locker locks");
        saved.BaseId="elsewhere"; Check(!Move(null),"no cross-base transfer");saved.BaseId=unit.BaseId;
        Check(Move(null) && !Move(null) && packets.Count==2 && packets.All(p=>p.TechType==TechType.Locker) &&
            bag.Items.Count==0 && restored.Items.Single(i=>i.ItemId=="charged").Item.SequenceEqual(battery.Item),
            "standing sorter to standing receiver, battery identity preserved");
        LockerSession();
    }

    private static void SoloProfiles(Assembly mod)
    {
        var save=mod.GetType("BelowZeroMods.LockerSave",true);
        object Run(string method,params object[] args)=>AccessTools.Method(save,method).Invoke(null,args);
        var path=Path.Combine(Scratch,"solo-lockers-"+Guid.NewGuid().ToString("N")+".txt");
        const string data="BZ6|28510|6|1|Minerals|F3FBFF48ECD5A4D7F255D4FF61E2D6|-1,16,21|108";
        Run("Reset");
        Run("Load",path);
        Check((bool)Run("Put","A",data) && !(bool)Run("Put","bad\tID",data) && !(bool)Run("Put","B","SORT"),"validated solo entry");
        Run("Flush",path);
        Run("Reset");
        Check((string)Run("Get","A",(TechType)28510)!=data,"no slot bleed");
        Run("Load",path);
        Check((string)Run("Get","A",(TechType)28510)==data &&
            ((string)Run("Get","A",(TechType)28511)).StartsWith("BZ6|28511|0|12|"),"reload, fail paused for wrong identity");
        string updated=data.Replace("Minerals","Métaux");
        Run("Put","A",updated); Run("Flush",path); Run("Reset"); Run("Load",path);
        Check((string)Run("Get","A",(TechType)28510)==updated,"replace and read solo table");
        Check((bool)Run("Marked",0x425A0604) && !(bool)Run("Marked",0x425A0605) &&
            !(bool)Run("Marked",0x425A0503),"profile marker range");
    }
}
