using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
#if COOP
using System.Linq;
using Network = Subnautica.API.Features.Network;
using Interact = Subnautica.API.Features.Interact;
#endif

namespace BelowZeroMods;

internal static class SmallPorts
{
    internal const int Limit = 24;
    private const float Timeout = 5f;
    private static StoreJob pending;

    private sealed class StoreJob
    {
        internal Rules Session;
        internal Inventory Bag;
        internal StorageContainer Locker;
        internal int Moved;
        internal float Deadline;
        internal TechType Type;
        internal bool Sorting;
#if COOP
        internal string ItemId;
        internal bool Confirmed;
#else
        internal InventoryItem Item;
#endif
    }

    // Only nonperishable crafting materials. Leave tools, batteries, food,
    // equipment, living specimens, quest items and custom tech in the backpack.
    internal static bool Material(TechType type) => type switch
    {
        TechType.Titanium or TechType.TitaniumIngot or TechType.Copper or TechType.CopperWire or
        TechType.PlasteelIngot or TechType.Gold or TechType.Silver or TechType.Lead or TechType.Quartz or
        TechType.Lithium or TechType.Diamond or TechType.Magnetite or TechType.Salt or TechType.Sulphur or
        TechType.Kyanite or TechType.Nickel or TechType.AluminumOxide or TechType.UraniniteCrystal or
        TechType.WiringKit or TechType.AdvancedWiringKit or TechType.Glass or TechType.EnameledGlass or
        TechType.ComputerChip or TechType.FiberMesh or TechType.Silicone or TechType.Lubricant or
        TechType.Aerogel or TechType.Benzene or TechType.Polyaniline or TechType.AramidFibers or
        TechType.ScrapMetal or TechType.SnowStalkerFur or TechType.KelpRootPustule => true,
        _ => false
    };

    internal static bool CanContinue(Rules session, Rules current, int moved) =>
        session != null && ReferenceEquals(session, current) && session[Key.QuickStore] == 1 &&
        moved >= 0 && moved < Limit;

    internal static bool Matches(TechType type, int inLocker, int quickSlot,bool sorting=false) =>
        (sorting || inLocker > 0) && quickSlot == -1 && Material(type);

    internal static bool LockerOpen(Inventory bag, StorageContainer locker,bool editing=false)
    {
        if (!bag || bag != Inventory.main || !Player.main || !locker || !locker.isActiveAndEnabled ||
            !locker.GetOpen() || bag.GetUsedStorageCount() != 1 || bag.GetUsedStorage(0) != locker.container ||
            locker.container == null || !locker.container.tr || !locker.container.tr.parent || ItemDragManager.isDragging)
            return false;
        var pda = Player.main.GetPDA();
        if (!pda || !pda.isOpen || !pda.isFocused || pda.ui.currentTabType != PDATab.Inventory ||
            pda.currentRecyclotron || GameInput.IsScanningInput()) return false;
        var focused = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
        if (!editing && focused && (focused.GetComponentInParent<TMPro.TMP_InputField>() ||
            focused.GetComponentInParent<UnityEngine.UI.InputField>())) return false;
        var unit = locker.container.tr.parent.GetComponent<Constructable>();
        if (!unit || !unit.constructed || (unit.techType != TechType.Locker && unit.techType != TechType.SmallLocker))
            return false;
#if COOP
        if (!Network.IsMultiplayerActive || ChatBoxManager.IsActivated) return false;
        var id = Network.Identifier.GetIdentityId(unit.gameObject, false);
        if (string.IsNullOrEmpty(id) || !Interact.IsBlockedByMe(id)) return false;
#endif
        return true;
    }

#if COOP
    // AddOrSwap returns false while MP is waiting for the host. Require the
    // installed MP prefix even when starting a session after a plug-in reload.
    private static readonly MethodInfo Transfer = AccessTools.Method(typeof(Inventory), "AddOrSwap",
        new[] { typeof(InventoryItem), typeof(IItemsContainer), typeof(InventoryItem) });
    internal static bool UsesMultiplayerTransfer() => Harmony.GetPatchInfo(Transfer)?.Prefixes.Any(p =>
        p.PatchMethod.DeclaringType?.FullName == "Subnautica.Events.Patches.Events.Storage.ItemToggle" &&
        p.PatchMethod.DeclaringType.Assembly == typeof(Subnautica.Events.Handlers.Storage).Assembly) == true;
#endif

    private static StoreJob Start()
    {
        var session = Runtime.Current;
        if (session?[Key.QuickStore] != 1 || !Inventory.main || Inventory.main.GetUsedStorageCount() != 1 ||
            !(Inventory.main.GetUsedStorage(0) is ItemsContainer target) || !target.tr || !target.tr.parent) return null;
        var locker = target.tr.parent.GetComponent<StorageContainer>();
        if (LockerEditor.Visible || !LockerOpen(Inventory.main, locker)) return null;
        var label=AutoSort.Label(locker);
        if(LockerProfile.View(label) is {Private:true}) return null;
        bool sorting=AutoSort.CanRoute(label,session,locker.storageLabel==LockerCapacity.Title);
        var bindings = new List<KeyValuePair<GameInput.Button, GameInput.BindingSet>>();
        GameInput.GetAllBindings(GameInput.Device.Keyboard, "B", bindings);
        if (bindings.Count > 0)
        {
            Notices.Enqueue("B is already assigned. Change its binding to use Quick Store.");
            return null;
        }
#if COOP
        if (!UsesMultiplayerTransfer())
        {
            Notices.Enqueue("Quick Store needs multiplayer storage sync.");
            return null;
        }
#endif
        return new StoreJob { Session = session, Bag = Inventory.main, Locker = locker, Sorting=sorting };
    }

#if COOP
    internal static void Confirm(string id,TechType type)
    {
        var job=pending;
        if(job!=null && job.Sorting && !string.IsNullOrEmpty(id) && job.ItemId==id && job.Type==type)
            job.Confirmed=true;
    }
#endif

    private static bool Arrived(StoreJob job)
    {
#if COOP
        if(job.Sorting)
        {
            if(!job.Confirmed) return false;
            // An acknowledged item can land in a different, unloaded locker.
            // Wait for the native MP queue to remove this exact inventory ID.
            foreach(var entry in job.Bag.container)
                if(entry?.item && entry.techType==job.Type &&
                    Network.Identifier.GetIdentityId(entry.item.gameObject,false)==job.ItemId) return false;
            return true;
        }
        var entries = job.Locker.container.GetItems(job.Type);
        if (entries == null) return false;
        foreach (var entry in entries)
            if (entry.item && entry.container == job.Locker.container &&
                Network.Identifier.GetIdentityId(entry.item.gameObject, false) == job.ItemId) return true;
        return false;
#else
        return job.Sorting ? job.Item.container!=null && job.Item.container!=job.Bag.container :
            job.Item.container==job.Locker.container;
#endif
    }

    private static void Stop(string reason)
    {
        pending = null;
        Notices.Enqueue(reason);
    }

    private static void Next(StoreJob job, float now)
    {
        var dest = job.Locker.container;
        bool full = false;
        // Submit at most one matching item per frame. Never modify a collection
        // while walking its live enumerator and never replay a timed-out request.
        InventoryItem selected = null;
        foreach (var entry in job.Bag.container)
        {
            if (entry == null || !entry.item || !entry.isEnabled || entry.container != job.Bag.container ||
                !Matches(entry.techType, dest.GetCount(entry.techType), job.Bag.quickSlots.GetSlotByItem(entry),job.Sorting) ||
                !entry.CanDrag(false) || !((IItemsContainer)dest).AllowedToAdd(entry.item, false)) continue;
            if (!dest.HasRoomFor(entry.item)) { full = true; continue; }
#if COOP
            job.ItemId = Network.Identifier.GetIdentityId(entry.item.gameObject, false);
            if (string.IsNullOrEmpty(job.ItemId)) continue;
#endif
            selected = entry;
            break;
        }
        if (selected == null)
        {
            Stop(full ? "No room for more matching resources." :
                job.Moved > 0 ? $"Stored {job.Moved} resources." : "No matching resources to store.");
            return;
        }
        job.Type = selected.techType;
        job.Deadline = now + Timeout;
#if COOP
        job.Confirmed=false;
        Inventory.AddOrSwap(selected, dest);
#else
        job.Item = selected;
        if (!Inventory.AddOrSwap(selected, dest)) Stop("Couldn't move that item.");
#endif
    }

    internal static void Tick()
    {
        bool pressed = Runtime.Current?[Key.QuickStore] == 1 && Input.GetKeyDown(KeyCode.B);
        if (!pressed && pending == null) return;
        try
        {
            if (pending == null)
            {
                if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                    Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
                    Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) return;
                pending = Start();
                if (pending == null) return;
            }
            else if (pressed) { Stop("Quick Store stopped."); return; }

            var job = pending;
            float now = Time.realtimeSinceStartup;
            if (!CanContinue(job.Session, Runtime.Current, job.Moved) || !LockerOpen(job.Bag, job.Locker) ||
                (job.Sorting && !AutoSort.CanRoute(AutoSort.Label(job.Locker),job.Session,job.Locker.storageLabel==LockerCapacity.Title)))
            {
                Stop("Quick Store stopped.");
                return;
            }
            if (job.Type != TechType.None)
            {
                if (!Arrived(job))
                {
                    if (now >= job.Deadline) Stop("Transfer timed out. Check the locker.");
                    return;
                }
                if (++job.Moved == Limit) { Stop($"Stored {Limit} resources. Press B to continue."); return; }
            }
            Next(job, now);
        }
        catch (Exception ex)
        {
            Stop("Quick Store stopped. Check the locker.");
            Debug.LogWarning("[BZ Mods] Quick Store stopped. " + ex.GetBaseException().Message);
        }
    }

    // Keep the scanner's own discovered set, projection and icon pool. Only
    // change the visual weight of markers it has already placed in front.
    internal static float Fade(float distance)
    {
        if (float.IsNaN(distance) || distance <= 15f) return 0f;
        if (distance >= 125f) return 1f;
        float t = (distance - 15f) / 110f;
        return t * t * (3f - 2f * t);
    }

    private sealed class Marker
    {
        internal RectTransform Rect;
        internal CanvasRenderer Icon;
        internal CanvasRenderer Label;
        internal Vector3 Scale;
        internal float IconOpacity, LabelOpacity;

        internal Marker(RectTransform rect, CanvasRenderer text)
        {
            Rect = rect;
            Scale = rect.localScale;
            Icon = rect.GetComponent<CanvasRenderer>();
            Label = text;
            if (Icon) IconOpacity = Icon.GetAlpha();
            if (Label) LabelOpacity = Label.GetAlpha();
        }

        internal void Display(float fade)
        {
            if (Rect) Rect.localScale = Scale * (1f - 0.4f * fade);
            if (Icon) Icon.SetAlpha(IconOpacity * (1f - 0.5f * fade));
            if (Label) Label.SetAlpha(LabelOpacity * (1f - 0.8f * fade));
        }
    }

    [HarmonyPatch(typeof(uGUI_ResourceTracker), "UpdateBlips")]
    internal static class Scanner
    {
        private static readonly FieldInfo Rect = AccessTools.Field(AccessTools.Inner(typeof(uGUI_ResourceTracker), "Blip"), "rect");
        private static readonly FieldInfo Text = AccessTools.Field(AccessTools.Inner(typeof(uGUI_ResourceTracker), "Blip"), "text");
        private static readonly ConditionalWeakTable<uGUI_ResourceTracker, List<Marker>> Views = new();

        private static void Reset(uGUI_ResourceTracker tracker)
        {
            if (!Views.TryGetValue(tracker, out var pool)) return;
            foreach (var marker in pool) marker.Display(0);
            Views.Remove(tracker);
        }

        private static void Postfix(uGUI_ResourceTracker __instance, bool ___showGUI, IList ___blips,
            HashSet<ResourceTrackerDatabase.ResourceInfo> ___nodes)
        {
            if (!___showGUI || Runtime.Current?[Key.ScannerBlips] != 1 || !MainCamera.camera)
            {
                Reset(__instance);
                return;
            }
            var eye = MainCamera.camera.transform;
            var from = eye.position;
            var forward = eye.forward;
            var markers = Views.GetOrCreateValue(__instance);
            int i = 0;
            foreach (var node in ___nodes)
            {
                var delta = node.position - from;
                if (Vector3.Dot(delta, forward) <= 0f) continue;
                if (i >= ___blips.Count) break;
                if (i == markers.Count)
                {
                    var rect = Rect.GetValue(___blips[i]) as RectTransform;
                    if (!rect) return;
                    var text = Text.GetValue(___blips[i]) as TMPro.TextMeshProUGUI;
                    markers.Add(new Marker(rect, text ? text.canvasRenderer : null));
                }
                markers[i++].Display(Fade(delta.magnitude));
            }
        }
    }
}
