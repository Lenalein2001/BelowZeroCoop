using System.Collections;
using System.Reflection;
using HarmonyLib;
using Subnautica.API.Features;
using UnityEngine;

namespace BelowZeroMods;

// BZ MP has already confirmed docking when the local exit animation starts.
// Sometimes the animation returns to idle without its end event. The dock
// then waits for IsBusyAnimating forever and Player keeps the camera locked.
[HarmonyPatch(typeof(MoonpoolExpansionManager), "StartGetupSequence")]
internal static class SeatruckExit
{
    private static readonly FieldInfo FullyDocked = AccessTools.Field(typeof(MoonpoolExpansionManager), "isFullyDocked");
    private static readonly FieldInfo Rider = AccessTools.Field(typeof(PlayerCinematicController), "player");
    private static readonly FieldInfo GettingUp = AccessTools.Field(typeof(MoonpoolExpansionManager), "inGetUpAnimation");
    private static readonly FieldInfo Started = AccessTools.Field(typeof(PlayerCinematicController), "timeCinematicModeStarted");

    [HarmonyPostfix]
    private static void Postfix(MoonpoolExpansionManager __instance, bool ___inGetUpAnimation)
    {
        if (!___inGetUpAnimation || !Network.IsMultiplayerActive || !__instance.isActiveAndEnabled) return;
        var head = __instance.GetDockedHead();
        if (!head || !head.TryGetComponent<SeaTruckMotor>(out var motor)) return;
        var animation = motor.seatruckanimation;
        if (!animation || animation.animToController == null) return;
        foreach (var binding in animation.animToController)
        {
            if (binding.anim != SeaTruckAnimation.Animation.EndPilot) continue;
            var controller = binding.controller;
            if (controller && Started?.GetValue(controller) is float start &&
                ReferenceEquals(Rider?.GetValue(controller), Player.main) && Player.main)
                __instance.StartCoroutine(FinishExit(__instance, motor, controller, start));
            return;
        }
    }

    private static IEnumerator FinishExit(MoonpoolExpansionManager dock, SeaTruckMotor motor,
        PlayerCinematicController controller, float start)
    {
        yield return new WaitForSeconds(5f);
        // Only recover this particular local player's missed EndPilot event.
        // Leave an active animation, a new docking session or another cinematic alone.
        for (int i = 0; i < 2; i++)
        {
            if (!dock || !motor || !controller || !Player.main || !Network.IsMultiplayerActive ||
                !dock.isActiveAndEnabled || !World.IsLoaded || !(GettingUp?.GetValue(dock) is true) ||
                !dock.GetDockedHead() || dock.GetDockedHead().gameObject != motor.gameObject ||
                motor.IsPiloted() || !motor.seatruckanimation ||
                motor.seatruckanimation.currentAnimation != SeaTruckAnimation.Animation.EndPilot ||
                !controller.IsCinematicModeActive() || !Player.main.cinematicModeActive ||
                PlayerCinematicController.cinematicModeCount != 1 || !ReferenceEquals(Rider.GetValue(controller), Player.main) ||
                !Equals(Started.GetValue(controller), start)) yield break;
            var animator = controller.animator;
            if (!animator || !animator.isActiveAndEnabled || animator.IsInTransition(0)) yield break;
            var clips = animator.GetCurrentAnimatorClipInfo(0);
            // With both callbacks missing the animator can also stay on the
            // final frame of the non-looping exit clip instead of going idle.
            if (clips.Length != 1 || !clips[0].clip) yield break;
            var state = animator.GetCurrentAnimatorStateInfo(0);
            if (!ExitClipFinished(clips[0].clip.name, state.loop, state.normalizedTime)) yield break;
            if (i == 0) yield return new WaitForSeconds(.5f);
        }
        controller.OnPlayerCinematicModeEnd();
        // The animation event normally reaches both components. The controller
        // can release the player without resetting SeaTruckAnimation itself.
        if (motor && motor.seatruckanimation &&
            motor.seatruckanimation.currentAnimation == SeaTruckAnimation.Animation.EndPilot)
            motor.seatruckanimation.OnPlayerCinematicModeEnd();

        yield return new WaitForSeconds(.65f);
        RecoverWalkway(dock, motor);
    }

    internal static bool ExitClipFinished(string clip, bool loop, float normalizedTime) =>
        clip == "idle" || (clip == "get_out_chair" && !loop && normalizedTime >= 1f);

    private static void RecoverWalkway(MoonpoolExpansionManager dock, SeaTruckMotor motor)
    {
        // A missed exit can leave the player below the module in the wet tube.
        // Only move the stranded local pilot, within this same dock and base.
        var player = Player.main;
        if (!dock || !motor || !player || !World.IsLoaded || !Network.IsMultiplayerActive ||
            !dock.GetDockedHead() || dock.GetDockedHead().gameObject != motor.gameObject ||
            !(FullyDocked?.GetValue(dock) is true) || motor.IsPiloted() ||
            player.cinematicModeActive || !player.IsFreeToInteract() ||
            !player.GetCurrentSub() || player.GetCurrentSub() != dock.GetComponentInParent<SubRoot>() ||
            !dock.entranceTriggerUndocked || !dock.tailDockingPosition) return;

        var pos = dock.tailDockingPosition.InverseTransformPoint(player.transform.position);
        if (pos.y < -1f && pos.y > -3.5f && Mathf.Abs(pos.x) < 2.5f && pos.z < 0 && pos.z > -6f)
            player.SetPosition(dock.entranceTriggerUndocked.transform.position);
    }
}
