using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using BelowZeroMods;
using HarmonyLib;
using Subnautica.API.Extensions;
using Subnautica.Network.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Structures;
using Subnautica.Server.Core;
using Metadata=Subnautica.Network.Models.Metadata;

internal static partial class Integration
{
    private static void WorkshopTests()
    {
        Modules.Register();
        Modules.RegisterData();
        AccessTools.Method(typeof(TechData),"Cache").Invoke(null,null);
        var rules=Rules.Default;
        var list=new List<TechType>();
        CraftData.GetBuilderGroupTech(TechGroup.InteriorModules,list);
        foreach(var type in new[]{Workshop.Sorter,Workshop.Target,Workshop.StandingSorter,Workshop.StandingTarget,Workshop.Unloader,MonitorItems.Small,MonitorItems.Large})
        {
            Check(list.Count(t=>t==type)==1,"already registered in builder");
            Check(CraftData.GetBuilderIndex(type,out var group,out var category,out var idx) &&
                group==TechGroup.InteriorModules && category==TechCategory.InteriorModule && idx>0,"builder index");
            Workshop.Install(list);
            Check(list.Count(t=>t==type)==1,"no duplicate builder entry");
        }
        var artwork=new HashSet<string>();
        foreach(var m in Modules.All.Concat(Workshop.Entries).Concat(MonitorItems.Entries))
        {
            string key=m.Name;
            Modules.Icon(SpriteManager.Group.Item,ref key);
            Check(key==m.Model.AsString(),"native alias "+m.Name);
            if(m.Id==Workshop.Pistol)
            {
                var png=WorkshopIcons.Read(m.Name);
                Check(png.Length>512 && png.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) &&
                    png[19]==128 && png[23]==128 && png[25]==6,"fallback pistol art");
            }
            else if(Modules.Lookup(m.Id)!=null)
                Check(WorkshopIcons.Asset(m.Name).File==null && artwork.Add(key),"distinct stock upgrade "+m.Name);
            else Check(WorkshopIcons.Asset(m.Name).File!=null,"reviewed local artwork "+m.Name);
        }
        foreach(var m in MonitorItems.Entries)
        {
            var cost=TechData.GetIngredients(m.Id);
            Check(Modules.Entry(m.Id)==m && !Workshop.IsLocker(m.Id) && m.Unlock==TechType.Workbench &&
                m.Id.EncodeKey().DecodeKey()==m.Id && m.Model==TechType.PictureFrame,"separate monitor identity");
            Check(cost.Select(i=>i.techType).SequenceEqual(new[]{TechType.Glass,TechType.ComputerChip,TechType.AdvancedWiringKit}) &&
                cost.All(i=>i.amount==(m.Id==MonitorItems.Small?1:2)),"monitor construction cost");
        }
        foreach(var m in Workshop.Entries)
        {
            Check(m.Id.AsString()==m.Name && m.Id.EncodeKey().DecodeKey()==m.Id &&
                TechTypeExtensions.FromString(m.Name.ToLowerInvariant(),out var parsed,true) && parsed==m.Id,"typed ID "+m.Name);
            Check(!Enum.IsDefined(typeof(TechType),m.Id) && Modules.Lookup(m.Id)==null && Workshop.Lookup(m.Id)==m,"ID isolation");
            Check(TechData.GetEquipmentType(m.Id)==m.Equipment && TechData.GetSlotType(m.Id)==
                (m.Id==Workshop.Pistol?QuickSlotType.Selectable:QuickSlotType.None),"slot type");
            Check(Workshop.Unlocked(m,rules,k=>k==m.Unlock) && !Workshop.Unlocked(m,null,k=>true) &&
                !Workshop.Unlocked(m,rules,k=>false) && !Workshop.Unlocked(m,rules.With(m.Id==Workshop.Pistol?Key.Pistol:Key.AutoSort,0),k=>true),"host unlock");
            var ingredients=TechData.GetIngredients(m.Id);
            Check(ingredients.Count==m.Cost.Count && ingredients.All(i=>i.amount>0 && i.techType!=TechType.None),"valid ingredients");
            if(m.Model==TechType.Locker) Check(ingredients.Count==2 && ingredients[0].techType==TechType.Quartz &&
                ingredients[0].amount==1 && ingredients[1].techType==TechType.Titanium && ingredients[1].amount==2,"native standing cost and refund");
            else if(m.Id!=Workshop.Pistol) Check(ingredients.Single().techType==TechType.Titanium && ingredients[0].amount==2,"easy locker recipe");
            var tree=CraftTree.GetTree(CraftTree.Type.Fabricator).nodes;
            Modules.Populate(CraftTree.Type.Fabricator,tree);
            Modules.Populate(CraftTree.Type.Fabricator,tree);
            int found=0;
            using var it=tree.Traverse(false);
            while(it.MoveNext()) if(it.Current.techType0==m.Id) ++found;
            Check(found==(m.Id==Workshop.Pistol?1:0),"fabricator registration");
            if(m.Id==Workshop.Pistol) Check(tree.FindNodeById("Tools").FindNodeById(m.Name)!=null,"Personal / Tools");
        }
        var gun=Workshop.Lookup(Workshop.Pistol);
        Check(artwork.Count==5,"five native upgrade sprites");
        var parts=TechData.GetIngredients(gun.Id);
        Check(TechData.GetCraftAmount(gun.Id)==1 && TechData.GetCraftTime(gun.Id,out var seconds) && seconds==5 &&
            TechData.GetItemSize(gun.Id).x==2 && TechData.GetItemSize(gun.Id).y==2,"pistol output");
        Check(parts.Select(i=>i.techType).SequenceEqual(new[]{TechType.TitaniumIngot,TechType.Lubricant,
            TechType.AdvancedWiringKit,TechType.EnameledGlass}) && parts.All(i=>i.amount==1),"SN1 pistol recipe");
        var bag=(Metadata.StorageContainer)FormatterServices.GetUninitializedObject(typeof(Metadata.StorageContainer));
        bag.Items=parts.Select(i=>new Metadata.StorageItem{ItemId=i.techType.ToString(),TechType=i.techType}).ToList();
        var flags=CraftAuthority.Flags(true,t=>t==TechType.PropulsionCannon);
        Check(CraftAuthority.Allowed(gun,TechType.Fabricator,bag,flags),"host validates pistol ingredients");
        Check(!CraftAuthority.Allowed(gun,TechType.Fabricator,bag,0),"locked blueprint");
        foreach(var station in new[]{TechType.Workbench,TechType.BaseUpgradeConsole,TechType.SeaTruckFabricatorModule,TechType.None})
            Check(!CraftAuthority.Allowed(gun,station,bag,flags),"invalid station "+station);
        bag.Items.RemoveAt(0);
        Check(!CraftAuthority.Allowed(gun,TechType.Fabricator,bag,flags),"missing ingredient");
        var model=new ProtobufSerializerPrecompiled();
        using var buffer=new MemoryStream();
        var pickup=(Pickupable)FormatterServices.GetUninitializedObject(typeof(Pickupable));
        pickup.overrideTechType=Workshop.Pistol; pickup.overrideTechUsed=true;
        model.SerializeWithLengthPrefix(buffer,pickup,typeof(Pickupable),ProtoBuf.PrefixStyle.Base128,0);
        buffer.Position=0;
        var loaded=(Pickupable)FormatterServices.GetUninitializedObject(typeof(Pickupable));
        model.DeserializeWithLengthPrefix(buffer,loaded,typeof(Pickupable),ProtoBuf.PrefixStyle.Base128,0);
        Check(loaded.overrideTechUsed && loaded.GetTechType()==Workshop.Pistol,"saved tool identity");
        var slot=NetworkTools.Deserialize<Metadata.StorageItem>(NetworkTools.Serialize(new Metadata.StorageItem {
            ItemId="pistol", TechType=Workshop.Pistol, Size=11 }));
        Check(slot.ItemId=="pistol" && slot.TechType==Workshop.Pistol,"MP inventory identity");
        var player=new AuthorizationProfile{ IsAuthorized=true, IsFullConnected=true, Position=new ZeroVector3(1,1,1) };
        foreach(var type in new[]{Workshop.Sorter,Workshop.Target,Workshop.StandingSorter,Workshop.StandingTarget,Workshop.Unloader})
        {
            var ghost=new ConstructionGhostTryPlacingArgs{UniqueId="locker",SubrootId="base",TechType=type,
                IsCanPlace=true,Position=new ZeroVector3(2,2,2),Rotation=new ZeroQuaternion(0,0,0,1)};
            var p=NetworkTools.Deserialize<ConstructionGhostTryPlacingArgs>(NetworkTools.Serialize(ghost));
            Check(p.TechType==type && WorkshopHost.CanPlace(p,player,rules,true),"host accepts locker ghost");
            Check(!WorkshopHost.CanPlace(p,player,rules,false) && !WorkshopHost.CanPlace(p,player,rules.With(Key.AutoSort,0),true),"locked or disabled");
            player.IsAuthorized=false;
            Check(!WorkshopHost.CanPlace(p,player,rules,true),"unauthorized locker");
            player.IsAuthorized=true;
            p.Position.X=100;
            Check(!WorkshopHost.CanPlace(p,player,rules,true),"remote placement");
            p.Position.X=float.NaN;
            Check(!WorkshopHost.CanPlace(p,player,rules,true),"bad position");
            if(Type.GetType("Mono.Runtime")==null) continue;
            var built=new ConstructionItem{UniqueId=p.UniqueId,BaseId="base",TechType=type,ConstructedAmount=1f};
            WorkshopHost.Store(built);
            Check(built.TechType==Workshop.Lookup(type).Model && built.Component is Metadata.StorageContainer,"native locker");
            var bin=(Metadata.StorageContainer)built.Component;
            Check(LockerCapacity.Expanded(bin) && bin.Size==108 && bin.Sign.Text==Workshop.Label(type),"initialized storage and filter");
            Check(!LockerCapacity.Expanded(Metadata.StorageContainer.Create(5,6)),"ordinary wall locker unchanged");
            bin.Items.Add(new Metadata.StorageItem{TechType=TechType.Quartz,ItemId="stored",Size=11});
            if(type==Workshop.Target) bin.Sign.Text="+Gem";
            var saved=NetworkTools.Deserialize<ConstructionItem>(NetworkTools.Serialize(built));
            WorkshopHost.Store(saved);
            var contents=(Metadata.StorageContainer)saved.Component;
            Check(LockerCapacity.Expanded(contents) && saved.TechType==Workshop.Lookup(type).Model && saved.BaseId=="base" &&
                contents.Sign.Text==bin.Sign.Text && contents.Items.Single().ItemId=="stored","MP save/restore/filter preservation");
            for(int i=1;i<80;i++) contents.AddItem(new Metadata.StorageItem{ItemId="stored"+i,TechType=TechType.Quartz,Size=11});
            Check(!contents.HasRoomFor(new Metadata.StorageItem{ItemId="overflow",TechType=TechType.Quartz,Size=11}),"reject item 81");
            var full=NetworkTools.Deserialize<ConstructionItem>(NetworkTools.Serialize(saved));
            var restored=(Metadata.StorageContainer)full.Component;
            Check(restored.Items.Count==80 && restored.Items.Select(i=>i.ItemId).Distinct().Count()==80 &&
                LockerCapacity.Expanded(restored) && restored.Sign.Text==bin.Sign.Text,"full 8 x 10 after reload");
            Check(restored.RemoveItem("stored79") && restored.HasRoomFor(new Metadata.StorageItem{ItemId="fresh",TechType=TechType.Quartz,Size=11}),"capacity after removal");
        }
        var nonce=Guid.NewGuid();
        var sight=Transport.SightFrame(nonce,65532,1877,2000);
        Check(Transport.ReadSight(sight,0,sight.Length,nonce,out var seen,out var hp,out var maximum) &&
            seen==65532 && hp==1877 && maximum==2000,"host-confirmed pistol sight");
        Check(!Transport.ReadSight(sight,0,31,nonce,out _,out _,out _) &&
            !Transport.ReadSight(sight,0,32,Guid.NewGuid(),out _,out _,out _) &&
            !Transport.ReadSight(sight,2,32,nonce,out _,out _,out _),"wrong sight session or length");
        foreach(float invalid in new[]{float.NaN,float.PositiveInfinity,-1f,0f,2001f})
            Check(!Transport.ReadSight(Transport.SightFrame(nonce,4,invalid,2000),0,32,nonce,out _,out _,out _),
                "invalid creature health");
        foreach(byte mode in new byte[]{0,3,4})
        {
            var frame=Transport.ScaleFrame(nonce,65532,mode);
            Check(Transport.ReadScale(frame,0,25,nonce,out ushort id,out byte got) && id==65532 && got==mode,"resize frame");
            Check(!Transport.ReadScale(frame,0,24,nonce,out _,out _) &&
                !Transport.ReadScale(frame,0,25,Guid.NewGuid(),out _,out _),"wrong session/length");
            frame[24]=2;
            Check(!Transport.ReadScale(frame,0,25,nonce,out _,out _),"bad resize mode");
        }
    }
}
