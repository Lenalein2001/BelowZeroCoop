using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Server.Core;
using Metadata=Subnautica.Network.Models.Metadata;

namespace BelowZeroMods;

// BZ MP supplies the real start time from its server clock. Encode an ordinal
// in the unused request field and erase it before native handling or storage.
internal static class BatchAuthority
{
    internal static float Marker(int ordinal) => -20000f-ordinal;

    internal sealed class Batch
    {
        private string station;
        private TechType recipe;
        private Rules rules;
        private int last;
        internal bool Advance(string id,TechType item,Rules current,float marker)
        {
            float step=-20000f-marker;
            if (current==null || current[Key.Bulk]<=1 || !(step>=1 && step<=current[Key.Bulk]) ||
                step!=(int)step || string.IsNullOrEmpty(id) || item==TechType.None) return false;
            if (step!=1 && (step!=last+1 || id!=station || item!=recipe || rules!=current)) return false;
            station=id;
            recipe=item;
            last=(int)step;
            rules=current;
            return true;
        }
    }

    private sealed class Recipe
    {
        internal ReadOnlyCollection<Ingredient> Cost;
        internal float Duration;
    }

    private static readonly ConditionalWeakTable<AuthorizationProfile,Batch> batches=new();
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
                recipes[type]=new Recipe { Cost=paid?cost:null,Duration=Math.Max(duration,2.7f) };
            }
        }
        available=recipes;
    }

    internal static bool HasMaterials(Metadata.StorageContainer inventory,ReadOnlyCollection<Ingredient> cost)
    {
        if(cost==null) return true;
        if(inventory?.Items==null || cost.Count==0) return false;
        for(int i=0;i<cost.Count;++i)
        {
            var part=cost[i];
            if(part.amount<=0 || part.techType==TechType.None) return false;
            long total=part.amount;
            for(int j=0;j<i;++j) if(cost[j].techType==part.techType) total+=cost[j].amount;
            if(inventory.GetCount(part.techType)<total) return false;
        }
        return true;
    }

    internal static bool Accept(AuthorizationProfile profile,string id,ConstructionItem station,Metadata.Crafter action)
    {
        if (action.CraftingStartTime>=0)
        {
            if(!action.IsPickup) batches.Remove(profile);
            if(!action.IsOpened && !action.IsPickup && action.CraftingTechType!=TechType.None &&
                station.TechType==TechType.Fabricator && Runtime.Current is Rules rules && rules[Key.CraftSpeed]!=100 &&
                available?.TryGetValue(action.CraftingTechType,out var ordinary)==true)
            {
                if (!HasMaterials(profile.InventoryItems,ordinary.Cost)) return false;
                action.CraftingDuration=SurvivalOptions.Duration(ordinary.Duration,rules);
            }
            return true;
        }
        var recipes=available;
        if(!Transport.IsHost || !profile.IsAuthorized || !profile.IsFullConnected || recipes==null ||
            action.IsOpened || action.IsPickup || string.IsNullOrEmpty(id) || station.UniqueId!=id ||
            station.TechType!=TechType.Fabricator ||
            station.Component is not Metadata.Crafter { IsOpened:true, CraftingTechType:TechType.None } ||
            !Server.Instance.Logices.Interact.IsBlockedByPlayer(profile.UniqueId,id) ||
            !recipes.TryGetValue(action.CraftingTechType,out var recipe) ||
            !HasMaterials(profile.InventoryItems,recipe.Cost) ||
            !batches.GetOrCreateValue(profile).Advance(id,action.CraftingTechType,Runtime.Current,action.CraftingStartTime)) return false;
        action.CraftingStartTime=0;
        action.CraftingDuration=SurvivalOptions.Duration(recipe.Duration,Runtime.Current);
        return true;
    }
}
