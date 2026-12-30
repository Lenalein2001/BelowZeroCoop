using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Server.Core;
using Metadata=Subnautica.Network.Models.Metadata;

namespace BelowZeroMods;

internal static class BatchAuthority
{
    // BZ MP overwrites the request start time with its own clock. Never trust
    // request duration or retain this request marker in the world.
    internal static float Marker(int count) => -20000f-count;

    internal static int Requested(float marker,Rules rules)
    {
        float count=-20000f-marker;
        return rules!=null && count>=2 && count<=rules[Key.Bulk] && count==(int)count ? (int)count : 0;
    }

    // 3.0.5 saves and replays the same float duration through CrafterClone
    // and station snapshots. Reserve a sub-millisecond pattern in each 1/32 s
    // interval so joining clients can reconstruct the count without a second
    // packet or a change to the save schema. Keep native timers positive.
    // Beyond 512 s the float cannot distinguish adjacent 1/32768 s tags.
    // Use 1/4096 s above that point. All existing short jobs retain their encoding.
    internal static float Encode(float seconds,int count)
    {
        if (seconds >= 511.984375f)
            return (float)(Math.Round(Math.Max(512, seconds)*4)/4 + (256+count)/4096d);
        return (float)(Math.Round(seconds*32)/32 + (256+count)/32768d);
    }

    internal static int Copies(float duration)
    {
        if(!(duration>0 && duration<4096)) return 1;
        float tag=duration*(duration<512 ? 32768 : 4096)%1024-256;
        return tag>=2 && tag<=Rules.BatchLimit && tag==(int)tag ? (int)tag : 1;
    }

    private sealed class Recipe
    {
        internal ReadOnlyCollection<Ingredient> Cost;
        internal float Duration;
        internal bool Supported;
    }

    private static volatile Dictionary<TechType,Recipe> available;
    private static float refresh;

    internal static void Reset() { available=null; refresh=0; }

    internal static void Refresh(float now,bool paid)
    {
        if(Runtime.Current is not Rules rules || (rules[Key.Bulk]<=1 && rules[Key.CraftSpeed]==100)) { Reset(); return; }
        if(now<refresh) return;
        refresh=now+1;
        var tree=CraftTree.GetTree(CraftTree.Type.Fabricator);
        var recipes=new Dictionary<TechType,Recipe>();
        if (tree?.nodes!=null)
        {
            using var it=tree.nodes.Traverse(false);
            while(it.MoveNext())
            {
                var node=it.Current;
                var type=node.techType0;
                if(node.action!=TreeAction.Craft || type==TechType.None || !KnownTech.Contains(type) ||
                    TechData.GetCraftAmount(type)<=0) continue;
                var cost=TechData.GetIngredients(type);
                if(paid && (cost==null || cost.Count==0)) continue;
                TechData.GetCraftTime(type,out var duration);
                recipes[type]=new Recipe { Cost=paid?cost:null,Duration=Math.Max(duration,2.7f), Supported=!(TechData.GetLinkedItems(type)?.Count>0) };
            }
        }
        available=recipes;
    }

    internal static bool HasMaterials(Metadata.StorageContainer inventory,ReadOnlyCollection<Ingredient> cost,int count=1)
    {
        if(count<1 || count>Rules.BatchLimit) return false;
        if(cost==null) return true;
        if(inventory?.Items==null || cost.Count==0) return false;
        for(int i=0;i<cost.Count;++i)
        {
            var part=cost[i];
            if(part.amount<=0 || part.techType==TechType.None) return false;
            long total=part.amount;
            for(int j=0;j<i;++j) if(cost[j].techType==part.techType) total+=cost[j].amount;
            if(inventory.GetCount(part.techType)<total*count) return false;
        }
        return true;
    }

    internal static bool StillFunded(AuthorizationProfile owner,TechType type,int count) =>
        owner?.IsAuthorized==true && owner.IsFullConnected && available?.TryGetValue(type,out var recipe)==true &&
        recipe.Supported && HasMaterials(owner.InventoryItems,recipe.Cost,count);

    internal static bool Accept(AuthorizationProfile profile,string id,ConstructionItem station,Metadata.Crafter action)
    {
        if (float.IsNaN(action.CraftingStartTime) || float.IsInfinity(action.CraftingStartTime)) return false;
        if (action.IsPickup && station.Component is Metadata.Crafter active && Copies(active.CraftingDuration)>1 &&
            Server.Instance.Logices.World.GetServerTime()<active.CraftingStartTime+active.CraftingDuration) return false;
        if (action.CraftingStartTime>=0)
        {
            if(!action.IsOpened && !action.IsPickup && action.CraftingTechType!=TechType.None &&
                station.TechType==TechType.Fabricator && Runtime.Current is Rules rules && rules[Key.CraftSpeed]!=100 &&
                available?.TryGetValue(action.CraftingTechType,out var ordinary)==true)
            {
                if (!HasMaterials(profile.InventoryItems,ordinary.Cost)) return false;
                action.CraftingDuration=SurvivalOptions.Duration(ordinary.Duration,rules);
            }
            // An ordinary request cannot supply a tagged duration.
            if(Copies(action.CraftingDuration)>1) action.CraftingDuration=(float)Math.Round(action.CraftingDuration*32)/32;
            return true;
        }
        var rulesNow=Runtime.Current;
        int count=Requested(action.CraftingStartTime,rulesNow);
        var recipes=available;
        if(count<2 || !Transport.IsHost || !profile.IsAuthorized || !profile.IsFullConnected || recipes==null ||
            action.IsOpened || action.IsPickup || string.IsNullOrEmpty(id) || station.UniqueId!=id ||
            station.TechType!=TechType.Fabricator ||
            station.Component is not Metadata.Crafter { IsOpened:true, CraftingTechType:TechType.None } ||
            !Server.Instance.Logices.Interact.IsBlockedByPlayer(profile.UniqueId,id) ||
            !recipes.TryGetValue(action.CraftingTechType,out var recipe) ||
            !recipe.Supported || !HasMaterials(profile.InventoryItems,recipe.Cost,count)) return false;
        action.CraftingStartTime=0;
        action.CraftingDuration=Encode(SurvivalOptions.Duration(recipe.Duration,rulesNow)*count,count);
        return Copies(action.CraftingDuration)==count;
    }
}
