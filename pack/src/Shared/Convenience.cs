using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class Convenience
{
    private static StorageContainer Target(ColoredLabel label)
    {
        var unit = label.GetComponentInParent<Constructable>();
        if (!unit || !unit.constructed || (unit.techType != TechType.SmallLocker && unit.techType != TechType.Locker)) return null;
        var locker=unit.GetComponentInChildren<StorageContainer>();
        if(locker && locker.GetComponent<LockerDisplay>()) return locker;
#if COOP
        if(locker && !LockerAuthority.MayEdit(Runtime.Current,Transport.IsHost) &&
            (locker.storageLabel==LockerCapacity.Title || LockerAuthority.RoutingSign(AutoSort.Label(locker)))) return locker;
#endif
        return Runtime.Current?[Key.Labels]==1 && !Input.GetKey(KeyCode.LeftControl) ? locker : null;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ColoredLabel), nameof(ColoredLabel.OnHandClick)), HarmonyPriority(Priority.First)]
    private static bool Click(ColoredLabel __instance, GUIHand __0)
    {
        var locker = Target(__instance);
        if (!locker) return true;
        locker.OnHandClick(__0);
        return false;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ColoredLabel), nameof(ColoredLabel.OnHandHover))]
    private static void Hover(ColoredLabel __instance, GUIHand __0)
    {
        var locker = Target(__instance);
        if (locker) locker.OnHandHover(__0);
    }

    internal static void Pickup()
    {
        if (!Input.GetKeyDown(KeyCode.P) || Runtime.Current?[Key.Pickup] != 1 || !Player.main ||
            !Player.main.guiHand || !Player.main.guiHand.IsFreeToInteract() ||
            !AvatarInputHandler.main || !AvatarInputHandler.main.IsEnabled() || Player.main.GetVehicle() ||
            (EventSystem.current && EventSystem.current.currentSelectedGameObject)) return;
        var camera = MainCamera.camera;
        if (!camera) return;
        var from = camera.transform.position;
        Pickupable best = null;
        float limit = 3;
        foreach (var hit in Physics.OverlapSphere(from, limit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            var item = hit.GetComponentInParent<Pickupable>();
            if (!item || !item.isPickupable || Held.GetValue(item) != null || !item.isActiveAndEnabled ||
                item.GetComponentInParent<StorageContainer>() || item.GetComponentInParent<Vehicle>()) continue;
            var to = hit.bounds.center - from;
            if (to.magnitude >= limit || Vector3.Dot(to, camera.transform.forward) <= 0 ||
                !Physics.Raycast(from, to.normalized, out var first, limit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                first.collider.GetComponentInParent<Pickupable>() != item) continue;
            best = item;
            limit = to.magnitude;
        }
        if (best) best.OnHandClick(Player.main.guiHand);
    }

    private static readonly System.Reflection.FieldInfo Held = AccessTools.Field(typeof(Pickupable), "inventoryItem");
}
