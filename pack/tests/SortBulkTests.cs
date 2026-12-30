using BelowZeroMods;
using Subnautica.API.Enums;
using Subnautica.Network.Models.WorldEntity.DynamicEntityComponents.Shared;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Network.Structures;
using Metadata = Subnautica.Network.Models.Metadata;

internal static partial class Integration
{
    private static void SortBulkTests()
    {
        var policy = Rules.Default.With(Key.Bulk, 5);
        Check(BatchAuthority.Requested(BatchAuthority.Marker(5),policy)==5,"one request for all five");
        Check(BatchAuthority.Requested(BatchAuthority.Marker(6),policy)==0 &&
            BatchAuthority.Requested(BatchAuthority.Marker(1),policy)==0 &&
            BatchAuthority.Requested(BatchAuthority.Marker(4),null)==0 &&
            BatchAuthority.Requested(BatchAuthority.Marker(2),policy.With(Key.Bulk,1))==0,"host cap and disconnect");
        Check(BatchAuthority.Requested(float.NaN,policy)==0 &&
            BatchAuthority.Requested(-20002.5f,policy)==0,"malformed quantities");
        for(int count=2;count<=Rules.BatchLimit;++count)
        {
            float seconds=2.7f*count;
            float duration=BatchAuthority.Encode(seconds,count);
            Check(BatchAuthority.Copies(duration)==count && System.Math.Abs(duration-seconds)<.03f,"one stored job");
            foreach (float extended in new[]{511.98f,511.984375f,512f,540f,967.3f,2901.25f})
            {
                var job=BatchAuthority.Encode(extended,count);
                Check(BatchAuthority.Copies(job)==count && System.Math.Abs(job-extended)<.21f,"long stored job");
            }
        }
        Check(BatchAuthority.Copies(2.7f)==1 && BatchAuthority.Copies(0)==1,"ordinary jobs");
        var cost=System.Array.AsReadOnly(new[]{new Ingredient(TechType.Quartz,1),new Ingredient(TechType.Quartz,1)});
        var stock=(Metadata.StorageContainer)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Metadata.StorageContainer));
        stock.Items=new System.Collections.Generic.List<Metadata.StorageItem> { new Metadata.StorageItem{ItemId="1",TechType=TechType.Quartz} };
        Check(!BatchAuthority.HasMaterials(stock,cost) && !BatchAuthority.HasMaterials(null,cost),"no duplicated materials");
        stock.Items.Add(new Metadata.StorageItem{ItemId="2",TechType=TechType.Quartz});
        Check(BatchAuthority.HasMaterials(stock,cost) && BatchAuthority.HasMaterials(null,null),"host inventory and creative mode");
        Check(!BatchAuthority.HasMaterials(stock,cost,2) && BatchAuthority.HasMaterials(null,null,Rules.BatchLimit) && !BatchAuthority.HasMaterials(null,null,Rules.BatchLimit+1),
            "scaled host cost and free craft mode");
        Check(SortBulk.Affordable(5,cost,_=>7)==3 && SortBulk.Affordable(5,cost,_=>10)==5,
            "combine repeated ingredients before clamping");
        Check(SortBulk.IsInput("sOrT\u200B") && !SortBulk.IsInput("SORT*") && !SortBulk.IsInput(null), "input label");
        Check(SortBulk.Destination("+Ore", TechType.Quartz, true), "seeded destination");
        Check(!SortBulk.Destination("+Ore*\u200B", TechType.Quartz, true), "private destination");
        Check(!SortBulk.Destination("Ore", TechType.Quartz, true), "ordinary locker");
        Check(!SortBulk.Destination("+Shelf", TechType.Quartz, false), "unseeded destination");
        Check(!SortBulk.Destination("+Gear", TechType.Knife, true), "equipment excluded");

        // BZ MP's StorageContainer ctor accesses a private Unity ItemGroup.
        // The installed Mono VM supports this, Windows desktop CLR rejects it.
        if (System.Type.GetType("Mono.Runtime") == null) return;
        ConstructionItem Locker(string id, float x, string text)
        {
            var bin = Metadata.StorageContainer.Create(2, 1);
            bin.Sign = new Metadata.Sign { Text = text };
            bin.Items.Add(new Metadata.StorageItem { ItemId = id + "-seed", TechType = TechType.Quartz, Size = 11 });
            return new ConstructionItem { UniqueId = id, BaseId = "base", PlacePosition = new ZeroVector3(x, 0, 0),
                ConstructedAmount = 1, TechType = TechType.SmallLocker, Component = bin };
        }

        var source = Locker("input", 1, "SORT");
        var near = Locker("near", 4, "+Shelf");
        var far = Locker("far", 6, "+Shelf2");
        var outside = Locker("outside", 6.01f, "+Quartz");
        var other = Locker("other", 2, "+Other");
        other.BaseId = "different";
        var partial = Locker("partial", 2, "+Partial");
        partial.ConstructedAmount = 0.9f;
        var item = new Metadata.StorageItem { ItemId = "deposit", TechType = TechType.Quartz, Size = 11 };
        var all = new[] { source, near, other, partial, far, outside };
        Check(SortBulkHost.Find(source, all, item, 5, _ => false) == near, "closest eligible locker");
        Check(SortBulkHost.Find(source, all, item, 5, id => id == "near") == far, "busy locker and exact radius");
        Check(SortBulkHost.Find(source, all, item, 5, _ => true) == null, "all busy");
        var bin = (Metadata.StorageContainer)near.Component;
        Check(bin.Items.Count == 1 && !bin.IsItemExists(item.ItemId), "selection does not transfer");
        bin.AddItem(new Metadata.StorageItem { ItemId = "other", TechType = TechType.Gold, Size = 11 });
        Check(SortBulkHost.Find(source, all, item, 5, _ => false) == far, "capacity fallback");
        Check(SortBulkHost.Find(source, all, item, 4, _ => false) == null, "no room within range");
        var bag = Metadata.StorageContainer.Create(2, 1);
        bag.AddItem(item);
        var move = WorldPickupItem.Create(item, PickupSourceType.PlayerInventory);
        var service = new Subnautica.Server.Logic.Storage();
        var target = (Metadata.StorageContainer)far.Component;
        Check(service.TryPickupItem(move, target, bag), "native host accepts transfer");
        Check(!bag.IsItemExists(item.ItemId) && target.GetCount(item.TechType) == 2, "one debit and credit");
        Check(!service.TryPickupItem(move, target, bag), "native host rejects replay");
        Check(bag.Items.Count == 0 && target.GetCount(item.TechType) == 2, "no duplicate after replay");
        target.RemoveItem(item);
        item.ItemId = "far-seed";
        Check(SortBulkHost.Find(source, all, item, 5, _ => false) == null, "duplicate ID");
    }
}
