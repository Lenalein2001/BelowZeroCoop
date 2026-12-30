using System;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

[HarmonyPatch]
internal static partial class TechPistol
{
    internal const byte Laser = 1, Cannon = 2, Big = 3, Small = 4, StartCharge = 5, Reset = 6;
    private static readonly string[] Names = { "", "Laser", "Cannon", "Big", "Small" };
    private static readonly Capacitor local = new();
    private static PropulsionCannonWeapon drawn;
    private static PistolSight sight;
    private static byte mode = Laser;
    private static PistolEffects beam;
    private static int sampledFrame;
    // Capacitor state belongs to the shooter. The host independently times
    // charge start and release. A release packet cannot select its own damage.
    internal sealed class Capacitor
    {
        private float energy = 100;
        private float updated;
        private float nextShot;
        private float started;
        internal bool Charging { get; private set; }

        internal float Charge(float now) => Math.Min(100, energy + Math.Max(0, now - updated) * 10);
        internal float Fraction(float now, int speed) => Charging
            ? Math.Min(Math.Min(1, Charge(now) / 40f), Math.Max(0, now - started) * speed / 100f) : 0;
        internal bool Cooling(float now) => now < nextShot;
        internal void Cancel() => Charging = false;

        internal bool Fire(byte selected, float now, int speed, out float strength)
        {
            strength = 0;
            if (!(now >= nextShot) || float.IsInfinity(now) || selected < Laser || selected > Reset) return false;
            float available = Charge(now);
            if (selected == StartCharge)
            {
                if ((Charging && now - started < .25f) || available < 10) return false;
                Charging = true;
                started = now;
                return true;
            }
            if (selected == Cannon && (!Charging || now < started || now - started > 8))
            {
                Cancel();
                return false;
            }
            strength = selected == Cannon ? Math.Max(.25f, Fraction(now, speed)) : 1;
            Cancel();
            float cost = selected == Cannon ? 40 * strength : selected == Laser ? 8 : 10;
            if (!(available >= cost)) return false;
            energy = available - cost;
            updated = now;
            nextShot = now + (selected == Laser ? .25f : selected == Cannon ? 1f : .5f);
            return true;
        }
    }

    internal static int Damage(byte selected, Rules rules, float fraction) => selected switch
    {
        Cannon => Math.Max(1, (int)Math.Round(rules[Key.PistolPower] * fraction)),
        Laser => rules[Key.LaserPower],
        _ => 0
    };

    internal static bool IsPistol(TechType type) => type == Workshop.Pistol;

    private static bool Pistol(PlayerTool tool) =>
        tool is PropulsionCannonWeapon && tool && tool.pickupable && IsPistol(tool.pickupable.GetTechType());

    // PlayerTool normally derives animation parameter names from the item's ID.
    // Choose the arms clip that matches the actual first-person mesh.
    [HarmonyPostfix, HarmonyPatch(typeof(PlayerTool), "get_animToolName")]
    private static void Animation(PlayerTool __instance, ref string __result)
    {
        if (Pistol(__instance)) __result = PistolModel.ArmPose.AsString(true);
    }

    // OnDraw checks the tracker by pickup ID even when QuickSlots selected
    // the correct animation name. Keep the donor's draw/IK timing on redraw.
    [HarmonyPrefix, HarmonyPatch(typeof(AnimatedPlayerToolTracker), nameof(AnimatedPlayerToolTracker.IsToolAnimationActive), typeof(TechType))]
    private static void DrawState(ref TechType __0)
    {
        if (IsPistol(__0)) __0 = PistolModel.ArmPose;
    }

    // The donor's first-use animation grabs the player's other hand, then
    // discharges the cannon. Use its normal draw for every pistol instead.
    [HarmonyPrefix, HarmonyPatch(typeof(PropulsionCannonWeapon), nameof(PropulsionCannonWeapon.OnEquip))]
    private static bool Equip(PropulsionCannonWeapon __instance) => !Pistol(__instance);

    // Saved games can restore the pistol after the donor's Awake cached
    // two-handed IK. Apply the grip once the draw event restores its targets.
    [HarmonyPostfix, HarmonyPatch(typeof(PlayerTool), nameof(PlayerTool.OnToolAnimDraw))]
    private static void Grip(PlayerTool __instance)
    {
        if (Pistol(__instance) && __instance.GetComponentInChildren<PistolSight>(true))
        {
            __instance.leftHandIKTarget = null;
            __instance.OverrideIKAim(__instance.ikAimRightArm, false, false);
        }
    }

    // GUIHand consumes the native press so it cannot load or grab objects.
    // Read all edges together after the hand has sampled GameInput.
    [HarmonyPrefix, HarmonyPatch(typeof(PropulsionCannonWeapon), "OnRightHandDown")]
    private static bool Trigger(PropulsionCannonWeapon __instance, ref bool __result)
    {
        if (!Pistol(__instance)) return true;
        __result = true;
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(PropulsionCannonWeapon), "OnAltDown")]
    private static bool Change(PropulsionCannonWeapon __instance, ref bool __result) =>
        Trigger(__instance, ref __result);

    // The cutter's sustained-use clip lowers the pistol into the quick
    // slots. Keep its ready pose while the charge and beam are active.
    [HarmonyPostfix, HarmonyPatch(typeof(PlayerTool), nameof(PlayerTool.GetUsedToolThisFrame))]
    private static void UsingPistol(PlayerTool __instance, ref bool __result)
    {
        if (__instance == drawn && drawn)
            __result = !sight && (local.Charging || (IsBeam(mode) && GameInput.GetButtonHeld(GameInput.Button.RightHand)));
    }

    [HarmonyPrefix, HarmonyPatch(typeof(PropulsionCannonWeapon), "OnToolBleederHitAnim")]
    private static bool Bleeder(PropulsionCannonWeapon __instance) => !Pistol(__instance);

    [HarmonyPrefix, HarmonyPatch(typeof(PropulsionCannonWeapon), "UpdateEquipped")]
    private static bool SkipGrab(PropulsionCannonWeapon __instance) => !Pistol(__instance);

    [HarmonyPrefix, HarmonyPatch(typeof(PlayerTool), "OnReloadDown")]
    private static bool Battery(PlayerTool __instance, ref bool __result)
    {
        if (!Pistol(__instance)) return true;
        __result = true;
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(PropulsionCannonWeapon), "GetCustomUseText")]
    private static bool Hint(PropulsionCannonWeapon __instance, ref string __result)
    {
        if (!Pistol(__instance)) return true;
        var rules = Runtime.Current;
        if (rules?[Key.Pistol] != 1)
        {
            __result = "Tech Pistol disabled";
            return false;
        }
        var fire = uGUI.FormatButton(GameInput.Button.RightHand);
        var change = uGUI.FormatButton(GameInput.Button.AltTool);
        string action = mode == Cannon ? (local.Charging
            ? $"Release to fire ({local.Fraction(Time.time, rules[Key.CannonCharge]):0%})" : "Hold to charge")
            : mode == Laser ? "Hold to fire" : "Hold to resize";
        string reset = mode is Big or Small
            ? "   " + uGUI.FormatButton(GameInput.Button.Deconstruct) + " Reset" : "";
        __result = $"{Names[mode]}  {local.Charge(Time.time):0}%   {fire} {action}   {change} Mode{reset}";
        string targetName=null,hp=null;
        if (MainCamera.camera && Trace(MainCamera.camera.transform.position, MainCamera.camera.transform.forward,
            rules[Key.PistolRange], out var hit) && Target(hit.collider) is Creature creature && creature && creature.liveMixin)
        {
            targetName=Language.main.Get(CraftData.GetTechType(creature.gameObject));
#if COOP
            hp=HealthLabel(creature);
#else
            var health = creature.liveMixin;
            hp=$"{health.health:0}/{health.maxHealth:0} HP";
#endif
            __result += "\n"+targetName+(hp==null?"":"  "+hp);
        }
        if(sight && drawn==__instance) sight.Show(Names[mode],local.Charge(Time.time),targetName,hp,
            local.Charging ? local.Fraction(Time.time,rules[Key.CannonCharge]) : -1f);
        return false;
    }

    internal static byte NextMode(byte current) => current == Small ? Laser : (byte)(current + 1);

    internal static byte ActionFor(byte selected, bool charging, bool down, bool held, bool reset)
    {
        if (selected == Cannon)
        {
            if (charging) return held ? (byte)0 : Cannon;
            return down ? StartCharge : (byte)0;
        }
        if (selected is Big or Small && reset) return Reset;
        return IsBeam(selected) && (down || held) ? selected : (byte)0;
    }

    internal static bool IsBeam(byte selected) => selected is Laser or Big or Small;

    internal static bool Sustain(byte previous, byte action, bool accepted, bool coolingDown) =>
        IsBeam(action) && (accepted || (previous == action && coolingDown));

    internal static void Tick()
    {
        UpdateScales();
        TickPlasma();
#if COOP
        UpdateObservers();
#endif
        // GUIHand may stop sampling entirely during a pause, death or a scene change.
        if (!ReferenceEquals(drawn, null) && (!drawn || !drawn.isDrawn || !drawn.isActiveAndEnabled ||
            Runtime.Current?[Key.Pistol] != 1 || !Player.main || Time.timeScale <= 0)) Select(null);
        else if (beam && Time.frameCount - sampledFrame > 1)
        {
            local.Cancel();
            StopBeam();
        }
    }

    private static void Select(PropulsionCannonWeapon tool)
    {
        StopBeam();
        if (sight) sight.Sleep();
        drawn = tool;
        local.Cancel();
        sight = tool ? tool.GetComponentInChildren<PistolSight>(true) : null;
        if (tool) PistolEffects.Prepare();
    }

    // BZ dispatches GUIHand through ManagedUpdate.UpdateInput. A separate
    // MonoBehaviour.Update can see the previous button state, especially on
    // a short cannon tap. GUIHand consumes its own copy of the input flags.
    [HarmonyPostfix, HarmonyPatch(typeof(GUIHand), "OnUpdate")]
    private static void ReadControls(GUIHand __instance)
    {
        if (!Player.main || __instance.player != Player.main) return;
        var rules = Runtime.Current;
        var tool = rules?[Key.Pistol] == 1 && Inventory.main
            ? Inventory.main.GetHeldTool() as PropulsionCannonWeapon : null;
        if (!tool || !tool.isDrawn || !Pistol(tool)) tool = null;
        if (tool != drawn) Select(tool);
        if (!tool) return;
        if (!AvatarInputHandler.main || !AvatarInputHandler.main.IsEnabled() || !Player.main.IsFreeToInteract() ||
            Player.main.GetPDA()?.isInUse == true || Player.main.GetVehicle() || Player.main.IsInside() ||
            GameInput.IsScanningInput() || !tool.propulsionCannon || !MainCamera.camera || Time.timeScale <= 0)
        {
            local.Cancel();
            StopBeam();
            return;
        }
        if (GameInput.GetButtonDown(GameInput.Button.AltTool))
        {
            mode = NextMode(mode);
            local.Cancel();
            StopBeam();
            return;
        }
        var eye = MainCamera.camera.transform;
        sampledFrame = Time.frameCount;
        bool held = GameInput.GetButtonHeld(GameInput.Button.RightHand);
        byte action = ActionFor(mode, local.Charging, GameInput.GetButtonDown(GameInput.Button.RightHand),
            held, GameInput.GetButtonDown(GameInput.Button.Deconstruct));
        if (!IsBeam(action) || (beam && beam.Mode != action)) StopBeam();
        bool accepted = action != 0 && Request(action, eye, rules);
        if (Sustain(beam ? beam.Mode : (byte)0, action, accepted, local.Cooling(Time.time)))
        {
            var muzzle = tool.propulsionCannon.muzzle;
            if (muzzle)
            {
                if (!beam) beam = PistolEffects.Beam(muzzle, action);
                if (beam) beam.Aim(muzzle.position, Endpoint(eye.position, eye.forward, rules[Key.PistolRange]));
            }
            else StopBeam();
        }
        else StopBeam();
        if (action == StartCharge && local.Charging && !held) Request(Cannon, eye, rules);
    }

    private static Vector3 Endpoint(Vector3 origin, Vector3 aim, int range) =>
        Trace(origin, aim, range, out var hit) ? hit.point : origin + aim * range;

    private static bool Request(byte selected, Transform eye, Rules rules)
    {
        if (!local.Fire(selected, Time.time, rules[Key.CannonCharge], out var strength))
        {
            if (selected == Cannon) local.Cancel();
            return false;
        }
#if COOP
        bool host = Transport.IsHost;
        if (!host) return Transport.SendPistol(Encode(selected, eye.forward));
#endif
        if (selected == StartCharge) return true;
        if (selected == Cannon)
        {
            var weapon = drawn.propulsionCannon;
            return Launch(eye.position, eye.forward, strength, rules,
                weapon.muzzle ? weapon.muzzle.position : eye.position, weapon.shootSound);
        }
#if COOP
        Relay(Subnautica.Server.Core.Server.Instance?.GetServerOwner(), eye.position, eye.forward, selected, strength, rules);
#endif
        Hit(eye.position, eye.forward, selected, strength, rules);
        return true;
    }

    private static void StopBeam()
    {
        if (!beam) return;
        beam.Close();
        beam = null;
#if COOP
        if (!Transport.IsHost) Transport.SendPistol(Encode(0, Vector3.forward));
        else if (Subnautica.Server.Core.Server.Instance?.GetServerOwner() is { } owner)
            Transport.BroadcastEffect(owner.PlayerId, 0, 0, default);
#endif
    }
}
