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
    private static readonly MethodInfo Power = AccessTools.Method(typeof(GhostCrafter), "HasEnoughPower");
    private static readonly FieldInfo Opened = AccessTools.Field(typeof(GhostCrafter), "_opened");
    private static readonly FieldInfo Locked = AccessTools.Field(typeof(uGUI_CraftingMenu), "locked");
    private static readonly FieldInfo Interactive = AccessTools.Field(typeof(uGUI_CraftingMenu), "interactable");

    private sealed class Batch
    {
        internal Rules Session;
        internal uGUI_CraftingMenu Menu;
        internal GhostCrafter Machine;
        internal object Node;
        internal TechType Recipe;
        internal int Total,Remaining;
        internal float Deadline;
        internal bool Collected;
    }

    private static Batch queue;
    private static bool repeating;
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

#if COOP
    // The local crafting event sends the normal metadata request from
    // PerformAction. Tag that request only, including the final repeat.
    [HarmonyPrefix, HarmonyPatch(typeof(Subnautica.Client.Core.NetworkClient), "SendPacket")]
    private static void Mark(Subnautica.Network.Models.Core.NetworkPacket __0)
    {
        var job=queue;
        if (job==null || job.Session!=Runtime.Current ||
            __0 is not Subnautica.Network.Models.Server.MetadataComponentArgs packet ||
            packet.Component is not Subnautica.Network.Models.Metadata.Crafter action ||
            action.IsOpened || action.IsPickup || action.CraftingTechType!=job.Recipe) return;
        action.CraftingStartTime=BatchAuthority.Marker(job.Total-job.Remaining);
    }
#endif

    internal static bool Continue(Rules session, Rules current, int remaining) =>
        session != null && ReferenceEquals(session, current) && remaining > 0 && remaining < session[Key.Bulk];

    internal static void Cancel(uGUI_CraftingMenu menu,object node)
    {
        if(ReferenceEquals(queue?.Menu,menu) && ReferenceEquals(queue?.Node,node)) queue=null;
    }

    // Both an automatic repeat and a delayed locker transfer must enter the
    // native click handler exactly once without rereading Shift or the wheel.
    internal static void Submit(uGUI_CraftingMenu owner,object node)
    {
        repeating=true;
        try { Click.Invoke(owner,new[]{node}); }
        finally { repeating=false; }
    }

    private static bool Supplied(uGUI_CraftingMenu owner,object node,TechType type)
    {
        if(CrafterLogic.IsCraftRecipeFulfilled(type)) return true;
#if COOP
        return LockerCraft.CanSupply(owner,node);
#else
        return false;
#endif
    }

    // Keep the receiver, node and recipe together. A delayed network response
    // must never start another craft in a different menu or at another station.
    [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(uGUI_CraftingMenu), "Action")]
    private static void Start(uGUI_CraftingMenu __instance, object __0, bool ___interactable, bool ___locked)
    {
        if (repeating) return;
        queue = null;
        var rules = Runtime.Current;
        if (rules == null || rules[Key.Bulk] <= 1 || !___interactable || ___locked ||
            !(__instance.client is GhostCrafter machine) || machine.craftTree != CraftTree.Type.Fabricator ||
            (TreeAction)Kind.GetValue(__0) != TreeAction.Craft) return;
        int total=Quantity(ReferenceEquals(selected,__0)?quantity:1,rules[Key.Bulk],0,
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        quantity=1;
        if (total<=1) return;
        var recipe = (TechType)Product.GetValue(__0);
        if (!CrafterLogic.IsCraftRecipeUnlocked(recipe) || !Supplied(__instance,__0,recipe) ||
            TechData.GetCraftAmount(recipe) <= 0) return;
        queue = new Batch { Session = rules, Menu = __instance, Machine = machine, Node = __0, Recipe = recipe,
            Total=total, Remaining = total - 1, Deadline = Time.realtimeSinceStartup + 60f };
        Notices.Enqueue($"Queued up to {total} crafts. Close the menu to stop.");
    }

    [HarmonyPostfix, HarmonyPatch(typeof(GhostCrafter), "OnCraftedItemPickup")]
    private static void Collected(GhostCrafter __instance)
    {
        if (queue != null && ReferenceEquals(queue.Machine, __instance) && __instance.logic &&
            __instance.logic.craftingTechType == queue.Recipe) queue.Collected = true;
    }

    private static bool Active(Batch job)
    {
        var machine = job.Machine;
        return Continue(job.Session, Runtime.Current, job.Remaining) && job.Menu && job.Menu.isActiveAndEnabled &&
            machine && machine.isActiveAndEnabled && ReferenceEquals(job.Menu.client, machine) &&
            (bool)Opened.GetValue(machine) && Player.main && Inventory.main && machine.logic &&
            Vector3.Distance(machine.transform.position, Player.main.transform.position) < machine.closeDistance &&
            (TechType)Product.GetValue(job.Node) == job.Recipe &&
            Icon.GetValue(job.Node) is uGUI_ItemIcon icon && icon && icon.gameObject.activeInHierarchy;
    }

    internal static void Tick()
    {
        var job = queue;
        if (job == null) { Wheel(); return; }
        try
        {
#if COOP
            // The final ordinal must survive until the host acknowledges the
            // last ingredient and LockerCraft resumes this exact click.
            if (LockerCraft.Waiting(job.Menu,job.Node)) return;
#endif
            if (!Active(job) || Time.realtimeSinceStartup >= job.Deadline || Input.GetKeyDown(KeyCode.Escape)
#if COOP
                || !Network.IsMultiplayerActive
#endif
                )
            {
                queue = null;
                return;
            }
            // The MP request can precede its acknowledgement by several frames.
            // Wait for real pickup and reset. Never resend on timeout or rejection.
            if (!job.Collected || job.Machine.logic.craftingTechType != TechType.None ||
                job.Menu.client.inProgress || (bool)Locked.GetValue(job.Menu) || !(bool)Interactive.GetValue(job.Menu)) return;
            if (!(bool)Power.Invoke(job.Machine, null) || !CrafterLogic.IsCraftRecipeUnlocked(job.Recipe) ||
                !Supplied(job.Menu,job.Node,job.Recipe))
            {
                queue = null;
                Notices.Enqueue("Batch stopped. Check power and ingredients.");
                return;
            }
            job.Collected = false;
            job.Deadline = Time.realtimeSinceStartup + 60f;
            --job.Remaining;
            Submit(job.Menu,job.Node);
        }
        catch (Exception ex)
        {
            queue = null;
            Debug.LogWarning("[BZ Mods] Batch stopped. " + ex.Message);
        }
    }

    internal static bool IsInput(string label) => AutoSort.IsInput(label);
    internal static bool Destination(string label, TechType type, bool seeded) => AutoSort.Destination(label,type,seeded);
}
