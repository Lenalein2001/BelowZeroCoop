using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Subnautica.API.Features;

namespace BelowZeroMods;

internal static class LockerCraft
{
    private static readonly Type Node = AccessTools.Inner(typeof(uGUI_CraftingMenu), "Node");
    private static readonly FieldInfo ActionKind = AccessTools.Field(Node, "action");
    private static readonly FieldInfo Product = AccessTools.Field(Node, "techType");
    private static readonly FieldInfo Icon = AccessTools.Field(Node, "icon");
    private static readonly MethodInfo Power = AccessTools.Method(typeof(GhostCrafter), "HasEnoughPower");
    private static readonly MethodInfo Occupied = AccessTools.Method(typeof(Crafter), "HasCraftedItem");
    private static readonly FieldInfo Opened = AccessTools.Field(typeof(GhostCrafter), "_opened");
    private static readonly MethodInfo Transfer = AccessTools.Method(typeof(Inventory), "AddOrSwap",
        new[] { typeof(InventoryItem), typeof(IItemsContainer), typeof(InventoryItem) });

    private sealed class Request
    {
        internal Rules Session;
        internal uGUI_CraftingMenu Menu;
        internal GhostCrafter Machine;
        internal Inventory Bag;
        internal object Sender;
        internal TechType Recipe;
        internal StorageContainer Source;
        internal TechType Incoming;
        internal int Before;
        internal int Total;
        internal string ItemId;
        internal float Deadline;
    }

    private static Request pending;

    private static bool Ready(Request job)
    {
        var machine = job.Machine;
        return job.Session != null && Runtime.Current == job.Session && job.Session[Key.Range] > 0 &&
            Network.IsMultiplayerActive && job.Menu && job.Menu.isActiveAndEnabled &&
            ReferenceEquals(job.Menu.client, machine) && machine && machine.isActiveAndEnabled &&
            machine.craftTree == CraftTree.Type.Fabricator && !job.Menu.client.inProgress &&
            (bool)Opened.GetValue(machine) && !(bool)Occupied.Invoke(machine, null) &&
            (bool)Power.Invoke(machine, null) && job.Bag && job.Bag == Inventory.main && Player.main &&
            Vector3.Distance(machine.transform.position, Player.main.transform.position) < machine.closeDistance &&
            (TechType)Product.GetValue(job.Sender) == job.Recipe &&
            Icon.GetValue(job.Sender) is uGUI_ItemIcon icon && icon && icon.gameObject.activeInHierarchy &&
            CrafterLogic.IsCraftRecipeUnlocked(job.Recipe);
    }

    // EasyCraft treats a trailing star as a request to keep that locker private.
    internal static bool Reserved(string label) => label != null &&
        (LockerProfile.View(label) is {Private:true} or {Target:false} || label.EndsWith("*", StringComparison.Ordinal) || label.EndsWith("*\u200B", StringComparison.Ordinal));

    private static bool Eligible(StorageContainer locker, Base habitat, int range)
    {
        if (!locker || !locker.isActiveAndEnabled || locker.GetOpen() || locker.container?.tr == null ||
            locker.GetComponentInParent<Base>() != habitat ||
            Vector3.Distance(Player.main.transform.position, locker.transform.position) > range) return false;
        var build = locker.container.tr.parent?.GetComponent<Constructable>();
        if (!build || !build.constructed || (build.techType != TechType.Locker && build.techType != TechType.SmallLocker)) return false;
        string label=AutoSort.Label(locker) ?? locker.GetComponentInChildren<TMPro.TextMeshProUGUI>()?.text;
        return !Reserved(label) && !(Runtime.Current?[Key.AutoSort]==1 && SortBulk.IsInput(label));
    }

    internal static Dictionary<TechType, int> Missing(IEnumerable<Ingredient> recipe, Func<TechType, int> count,int total=1)
    {
        var costs = new Dictionary<TechType, int>();
        if (recipe == null) return costs;
        foreach (var part in recipe)
        {
            if (part == null || part.amount <= 0 || part.techType == TechType.None) continue;
            costs.TryGetValue(part.techType, out int sum);
            costs[part.techType] = checked(sum + part.amount*total);
        }
        foreach (var type in costs.Keys.ToArray())
            costs[type] = Math.Max(0, costs[type] - count(type));
        return costs;
    }

    private static InventoryItem Plan(Request job)
    {
        var needed = Missing(TechData.GetIngredients(job.Recipe), t => job.Bag.GetPickupCount(t),job.Total);
        if (!needed.Values.Any(n => n > 0)) return null;
        var habitat = job.Machine.GetComponentInParent<Base>();
        if (!habitat) return null;
        var lockers = habitat.GetComponentsInChildren<StorageContainer>()
            .Where(s => Eligible(s, habitat, job.Session[Key.Range])).ToArray();
        var sizes = new List<Vector2int>();
        InventoryItem first = null;
        var seen = new HashSet<InventoryItem>();
        foreach (var ingredient in needed)
        {
            int need = ingredient.Value;
            if (need <= 0) continue;
            foreach (var locker in lockers)
            {
                var items = locker.container.GetItems(ingredient.Key);
                if (items == null) continue;
                foreach (var entry in items)
                {
                    if (!entry.item || entry.container != locker.container || !entry.CanDrag(false) ||
                        string.IsNullOrEmpty(Network.Identifier.GetIdentityId(entry.item.gameObject, false)) ||
                        !((IItemsContainer)job.Bag.container).AllowedToAdd(entry.item, false) || !seen.Add(entry)) continue;
                    if (first == null)
                    {
                        first = entry;
                        job.Source = locker;
                        job.Incoming = ingredient.Key;
                    }
                    sizes.Add(new Vector2int(entry.width, entry.height));
                    if (--need == 0) break;
                }
                if (need == 0) break;
            }
            if (need > 0) return null;
        }
        return first != null && job.Bag.container.HasRoomFor(sizes) ? first : null;
    }

    private static Request Candidate(uGUI_CraftingMenu menu, object sender,int total)
    {
        var rules = Runtime.Current;
        if (rules == null || rules[Key.Range] == 0 || !(menu.client is GhostCrafter machine) ||
            (TreeAction)ActionKind.GetValue(sender) != TreeAction.Craft) return null;
        var job = new Request { Session = rules, Menu = menu, Machine = machine, Bag = Inventory.main,
            Sender = sender, Total=total, Recipe = (TechType)Product.GetValue(sender) };
        return Ready(job) && SortBulk.InBag(job.Recipe,total)<total ? job : null;
    }

    internal static bool CanSupply(uGUI_CraftingMenu menu,object sender,int total=1)
    {
        if(pending!=null) return false;
        var job=Candidate(menu,sender,total);
        return job!=null && Plan(job)!=null;
    }

    internal static bool Waiting(uGUI_CraftingMenu menu,object sender) =>
        pending!=null && ReferenceEquals(pending.Menu,menu) && ReferenceEquals(pending.Sender,sender);

    [HarmonyPatch(typeof(uGUI_CraftingMenu), "ActionAvailable")]
    internal static class Availability
    {
        private static void Postfix(uGUI_CraftingMenu __instance, object __0, ref bool __result)
        {
            if (!__result && CanSupply(__instance,__0)) __result=true;
        }
    }

    [HarmonyPatch(typeof(uGUI_CraftingMenu), "Action")]
    internal static class Start
    {
        private static bool Prefix(uGUI_CraftingMenu __instance, object __0, bool ___interactable, bool ___locked)
        {
            if (pending != null) { Stop(); return false; }
            if (!___interactable || ___locked) return true;
            var total = SortBulk.CountFor(__instance,__0);
            var job = Candidate(__instance, __0,total);
            if (job == null) return true;
            var item = Plan(job);
            if (item == null) return total==1;
            pending = job;
            Pull(job, item);
            return false;
        }
    }

    [HarmonyPatch(typeof(uGUI_CraftingMenu), "Close")]
    internal static class Close
    {
        private static void Prefix(uGUI_CraftingMenu __instance)
        {
            if (pending?.Menu == __instance) Stop();
        }
    }

    private static void Pull(Request job, InventoryItem item)
    {
        // The multiplayer prefix suppresses local mutation and sends the storage request.
        if (Harmony.GetPatchInfo(Transfer)?.Prefixes.Any(p =>
            p.PatchMethod.DeclaringType?.FullName == "Subnautica.Events.Patches.Events.Storage.ItemToggle") != true)
        {
            Stop();
            return;
        }
        job.Deadline = Time.realtimeSinceStartup + 10f;
        job.ItemId = Network.Identifier.GetIdentityId(item.item.gameObject, false);
        job.Before = job.Bag.GetPickupCount(job.Incoming);
        Inventory.AddOrSwap(item, job.Bag.container);
    }

    private static void Stop()
    {
        if(pending!=null) SortBulk.Cancel(pending.Menu,pending.Sender);
        pending = null;
        ErrorMessage.AddMessage("Crafting stopped. Check your inventory.");
    }

    internal static void Tick()
    {
        var job = pending;
        if (job == null) return;
        try
        {
            if (Time.realtimeSinceStartup >= job.Deadline || Input.GetKeyDown(KeyCode.Escape) || !Ready(job) ||
                !Eligible(job.Source, job.Machine.GetComponentInParent<Base>(), job.Session[Key.Range]))
            {
                Stop();
                return;
            }
            if (job.Bag.GetPickupCount(job.Incoming) <= job.Before ||
                job.Bag.container.GetItems(job.Incoming)?.Any(i => i.item &&
                    Network.Identifier.GetIdentityId(i.item.gameObject, false) == job.ItemId) != true) return;
            if (SortBulk.InBag(job.Recipe,job.Total)==job.Total)
            {
                pending = null;
                SortBulk.Submit(job.Menu,job.Sender);
                return;
            }
            var item = Plan(job);
            if (item == null) Stop();
            else Pull(job, item);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[BZ Mods] Locker crafting stopped. " + ex.Message);
            Stop();
        }
    }
}
