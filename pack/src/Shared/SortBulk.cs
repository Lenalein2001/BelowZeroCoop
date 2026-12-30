using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
#if COOP
using Subnautica.API.Features;
#endif

namespace BelowZeroMods;

[HarmonyPatch]
internal static class SortBulk
{
    private static readonly Type Node = AccessTools.Inner(typeof(uGUI_CraftingMenu), "Node");
    private static readonly FieldInfo Kind = AccessTools.Field(Node, "action");
    private static readonly FieldInfo Product = AccessTools.Field(Node, "techType");
    private static readonly FieldInfo Icon = AccessTools.Field(Node, "icon");
    private static readonly MethodInfo Click = AccessTools.Method(typeof(uGUI_CraftingMenu), "Action");
    private static readonly FieldInfo Locked=AccessTools.Field(typeof(uGUI_CraftingMenu),"locked");
    private static readonly FieldInfo Interactive=AccessTools.Field(typeof(uGUI_CraftingMenu),"interactable");
    private static readonly FieldInfo Relay=AccessTools.Field(typeof(GhostCrafter),"powerRelay");
    private static readonly FieldInfo Habitat=AccessTools.Field(typeof(GhostCrafter),"baseComp");

    internal static PowerRelay Power(GhostCrafter machine) => (PowerRelay)Relay.GetValue(machine);
    internal static bool Powered(GhostCrafter machine) =>
        !(Habitat.GetValue(machine) is Base habitat && habitat) || habitat.IsPowered(machine.transform.position);

    private sealed class Batch
    {
        internal Rules Session;
        internal uGUI_CraftingMenu Menu;
        internal GhostCrafter Machine;
        internal object Node;
        internal TechType Recipe;
        internal int Total;
    }

    private static Batch queue;
    private static bool submitting;
    private static uGUI_ItemIcon hover;
    private static uGUI_CraftingMenu menu;
    private static object selected;
    private static int quantity=1;
    private static readonly MethodInfo Find=AccessTools.Method(typeof(uGUI_CraftingMenu),"GetNode");

    internal static int Quantity(int current,int maximum,float scroll,bool shift=false) =>
        Math.Max(1,Math.Min(maximum,shift ? maximum : current+(scroll>0?1:scroll<0?-1:0)));

    private static void ClearSelection()
    {
        hover=null;
        menu=null;
        selected=null;
        quantity=1;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_CraftingMenu),"uGUI_IIconManager.OnPointerEnter")]
    private static void Enter(uGUI_CraftingMenu __instance,uGUI_ItemIcon __0)
    {
        ClearSelection();
        if (__instance.client is not GhostCrafter craft || craft.craftTree!=CraftTree.Type.Fabricator) return;
        var node=Find.Invoke(__instance,new object[]{__0});
        if (node==null || (TreeAction)Kind.GetValue(node)!=TreeAction.Craft) return;
        menu=__instance;
        hover=__0;
        selected=node;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_CraftingMenu),"uGUI_IIconManager.OnPointerExit")]
    private static void Exit(uGUI_ItemIcon __0)
    {
        if(ReferenceEquals(hover,__0)) ClearSelection();
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_CraftingMenu),"uGUI_IIconManager.GetTooltip")]
    private static void Hint(uGUI_CraftingMenu __instance,uGUI_ItemIcon __0,TooltipData __1)
    {
        var rules=Runtime.Current;
        if(rules==null || rules[Key.Bulk]<=1 || queue!=null || __instance.client is not GhostCrafter machine ||
            machine.craftTree!=CraftTree.Type.Fabricator) return;
        var node=Find.Invoke(__instance,new object[]{__0});
        if(node==null || (TreeAction)Kind.GetValue(node)!=TreeAction.Craft) return;
        var type=(TechType)Product.GetValue(node);
        if(!CrafterLogic.IsCraftRecipeUnlocked(type) || TechData.GetCraftAmount(type)<=0) return;
        if (TechData.GetLinkedItems(type)?.Count>0)
        {
            __1.postfix.Append("\n<size=85%>This recipe returns extra items. Craft it one at a time.</size>");
            return;
        }
        int n=ReferenceEquals(node,selected)?Quantity(quantity,rules[Key.Bulk],0):1;
        __1.postfix.Append("\n<size=85%>Scroll to change quantity. Shift-click for up to ")
            .Append(rules[Key.Bulk]).Append(" crafts.</size>");
        if(n<=1) return;
        __1.postfix.Append("\n<color=#8FE9FF>").Append(n).Append(" crafts   ·   ")
            .Append(n*TechData.GetCraftAmount(type)).Append(" items</color>");
        var parts=TechData.GetIngredients(type);
        if(parts!=null) foreach(var part in parts)
            __1.postfix.Append("\n").Append(n*part.amount).Append(" × ").Append(Language.main.Get(part.techType));
    }

    private static void Wheel()
    {
        if (selected==null) return;
        var rules=Runtime.Current;
        if (!menu || !menu.isActiveAndEnabled || !hover || !hover.gameObject.activeInHierarchy ||
            !ReferenceEquals(Icon.GetValue(selected),hover) || rules==null || rules[Key.Bulk]<=1)
        { ClearSelection(); return; }
        float delta=Input.mouseScrollDelta.y;
        if(delta==0 || (bool)Locked.GetValue(menu) || !(bool)Interactive.GetValue(menu)) return;
        int changed=Quantity(quantity,rules[Key.Bulk],delta);
        if(changed==quantity) return;
        quantity=changed;
        uGUI_Tooltip.Set(hover);
    }

    internal static int CountFor(uGUI_CraftingMenu owner,object node) =>
        queue!=null && ReferenceEquals(queue.Menu,owner) && ReferenceEquals(queue.Node,node) ? queue.Total : 1;

    internal static void Cancel(uGUI_CraftingMenu owner,object node)
    {
        if(CountFor(owner,node)>1) queue=null;
    }

    // Only the preparatory locker transfer needs the menu. Acknowledgement
    // resumes the original click once, even if Shift has since been released.
    internal static void Submit(uGUI_CraftingMenu owner,object node)
    {
        submitting=true;
        try { Click.Invoke(owner,new[]{node}); }
        finally { submitting=false; queue=null; }
    }

    internal static int Affordable(int requested,System.Collections.Generic.IList<Ingredient> parts,Func<TechType,int> count)
    {
        if(parts==null || parts.Count==0) return 0;
        for(int i=0;i<parts.Count;++i)
        {
            var part=parts[i];
            if(part==null || part.amount<=0 || part.techType==TechType.None) return 0;
            long total=part.amount;
            for(int j=0;j<i;++j) if(parts[j].techType==part.techType) total+=parts[j].amount;
            requested=Math.Min(requested,(int)(count(part.techType)/total));
        }
        return requested;
    }

    internal static int InBag(TechType recipe,int wanted) =>
        GameModeManager.GetOption<bool>(GameOption.CraftingRequiresResources)
            ? Affordable(wanted,TechData.GetIngredients(recipe),Inventory.main.GetPickupCount) : wanted;

    // Run before LockerCraft. No deferred craft is held by the menu once the
    // native action has been submitted, even while the server response is in flight.
    [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(uGUI_CraftingMenu), "Action")]
    private static bool Start(uGUI_CraftingMenu __instance, object __0, bool ___interactable, bool ___locked)
    {
        if (submitting) return queue==null || (queue.Session==Runtime.Current && ReferenceEquals(queue.Machine,__instance.client) &&
            InBag(queue.Recipe,queue.Total)==queue.Total);
        queue = null;
        var rules = Runtime.Current;
        if (rules == null || rules[Key.Bulk] <= 1 || !___interactable || ___locked ||
            !(__instance.client is GhostCrafter machine) || machine.craftTree != CraftTree.Type.Fabricator ||
            (TreeAction)Kind.GetValue(__0) != TreeAction.Craft) return true;
        int total=Quantity(ReferenceEquals(selected,__0)?quantity:1,rules[Key.Bulk],0,
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        quantity=1;
        if (total<=1) return true;
        var recipe = (TechType)Product.GetValue(__0);
        if (!CrafterLogic.IsCraftRecipeUnlocked(recipe) || TechData.GetCraftAmount(recipe)<=0 ||
            TechData.GetLinkedItems(recipe)?.Count>0) return true;
        if (machine.needsPower && GameModeManager.GetOption<bool>(GameOption.TechnologyRequiresPower))
            total=Math.Min(total,Power(machine) is PowerRelay relay && relay ? (int)(relay.GetPower()/5f) : 0);
        if (total<1) return false;
        int bag=InBag(recipe,total);
#if COOP
        while(total>bag && !LockerCraft.CanSupply(__instance,__0,total)) --total;
#else
        total=bag;
#endif
        if(total<2) return total==1;
        queue = new Batch { Session = rules, Menu = __instance, Machine = machine, Node = __0, Recipe = recipe, Total=total };
        return true;
    }

    [HarmonyFinalizer,HarmonyPatch(typeof(uGUI_CraftingMenu),"Action")]
    private static void Submitted(uGUI_CraftingMenu __instance,object __0)
    {
#if COOP
        if(LockerCraft.Waiting(__instance,__0)) return;
#endif
        Cancel(__instance,__0);
    }

#if COOP
    [HarmonyPrefix, HarmonyPatch(typeof(Subnautica.Client.Core.NetworkClient), "SendPacket")]
    private static void Mark(Subnautica.Network.Models.Core.NetworkPacket __0)
    {
        var job=queue;
        if (job==null || job.Session!=Runtime.Current ||
            (!submitting && LockerCraft.Waiting(job.Menu,job.Node)) ||
            __0 is not Subnautica.Network.Models.Server.MetadataComponentArgs packet ||
            packet.Component is not Subnautica.Network.Models.Metadata.Crafter action ||
            action.IsOpened || action.IsPickup || action.CraftingTechType!=job.Recipe) return;
        action.CraftingStartTime=BatchAuthority.Marker(job.Total);
        queue=null;
    }
#else
    [HarmonyPrefix,HarmonyPatch(typeof(GhostCrafter),"Craft")]
    private static bool Pay(GhostCrafter __instance,TechType __0)
    {
        var job=queue;
        if(job==null || job.Machine!=__instance || job.Recipe!=__0) return true;
        if(job.Session!=Runtime.Current || InBag(__0,job.Total)<job.Total ||
            !Powered(__instance)) return false;
        if(__instance.needsPower && !CrafterLogic.ConsumeEnergy(Power(__instance),5f*(job.Total-1))) return false;
        for(int i=1;i<job.Total;++i) if(!CrafterLogic.ConsumeResources(__0)) return false;
        return true;
    }

    // SurvivalOptions has already applied the live speed setting to one
    // recipe. Extend this same timer before CrafterLogic starts it.
    [HarmonyPrefix,HarmonyPriority(Priority.Last),HarmonyPatch(typeof(Crafter),"Craft")]
    private static void TimeBatch(Crafter __instance,TechType __0,ref float __1)
    {
        if(queue!=null && queue.Machine==__instance && queue.Recipe==__0)
            __1*=queue.Total;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(CrafterLogic),"Craft")]
    private static void Finish(CrafterLogic __instance,TechType __0,bool __result)
    {
        var job=queue;
        if(__result && job!=null && job.Machine.logic==__instance && job.Recipe==__0)
            __instance.numCrafted*=job.Total;
    }
#endif

    internal static void Tick() => Wheel();

    internal static bool IsInput(string label) => AutoSort.IsInput(label);
    internal static bool Destination(string label, TechType type, bool seeded) => AutoSort.Destination(label,type,seeded);
}
