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
    private static bool pressed;
    private static VFXElectricLine[] lines;
    private static float beamUntil;
    private static Vector3 beamTarget;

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
    // The pistol uses the installed propulsion cannon rig and animation states.
    [HarmonyPostfix, HarmonyPatch(typeof(PlayerTool), "get_animToolName")]
    private static void Animation(PlayerTool __instance, ref string __result)
    {
        if (Pistol(__instance)) __result = TechType.PropulsionCannon.AsString(true);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(PropulsionCannonWeapon), "OnRightHandDown")]
    private static bool Trigger(PropulsionCannonWeapon __instance, ref bool __result)
    {
        if (!Pistol(__instance)) return true;
        if (__instance == drawn) pressed = true;
        __result = true;
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(PropulsionCannonWeapon), "OnAltDown")]
    private static bool Change(PropulsionCannonWeapon __instance, ref bool __result)
    {
        if (!Pistol(__instance)) return true;
        if (__instance == drawn && Runtime.Current?[Key.Pistol] == 1) Cycle();
        __result = true;
        return false;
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
        var fire = GameInput.GetBindingName(GameInput.Button.RightHand, GameInput.BindingSet.Primary);
        var change = GameInput.GetBindingName(GameInput.Button.AltTool, GameInput.BindingSet.Primary);
        string action = mode == Cannon ? (local.Charging
            ? $"Release to fire ({local.Fraction(Time.time, rules[Key.CannonCharge]):0%})" : "Hold to charge")
            : mode == Laser ? "Hold to fire" : "Resize";
        string reset = mode is Big or Small
            ? "   " + GameInput.GetBindingName(GameInput.Button.Deconstruct, GameInput.BindingSet.Primary) + ": Reset" : "";
        __result = $"{Names[mode]}  {local.Charge(Time.time):0}%   {fire}: {action}   {change}: Mode{reset}";
        string targetName=null,hp=null;
        if (MainCamera.camera && Trace(MainCamera.camera.transform.position, MainCamera.camera.transform.forward,
            rules[Key.PistolRange], out var hit) && Target(hit.collider) is Creature creature && creature && creature.liveMixin)
        {
            var health = creature.liveMixin;
            targetName=Language.main.Get(CraftData.GetTechType(creature.gameObject));
            hp=$"{health.health:0}/{health.maxHealth:0} HP";
            __result += $"\n{targetName}  {hp}";
        }
        if(sight && drawn==__instance) sight.Show(Names[mode],local.Charge(Time.time),targetName,hp,
            local.Charging ? local.Fraction(Time.time,rules[Key.CannonCharge]) : -1f);
        return false;
    }

    private static void Cycle()
    {
        mode = mode == Small ? Laser : (byte)(mode + 1);
        local.Cancel();
        pressed = false;
    }

    internal static void Tick()
    {
        UpdateScales();
        var rules = Runtime.Current;
        var tool = rules?[Key.Pistol] == 1 && Player.main && Inventory.main
            ? Inventory.main.GetHeldTool() as PropulsionCannonWeapon : null;
        if (!tool || !tool.isDrawn || !Pistol(tool)) tool = null;
        if (tool != drawn || !tool)
        {
            if (drawn) StopBeam();
            if (sight) sight.Sleep();
            sight=tool ? tool.GetComponentInChildren<PistolSight>(true) : null;
            lines = null;
            drawn = tool;
            pressed = false;
            local.Cancel();
            if (tool)
            {
                var weapon = tool.propulsionCannon;
                lines = weapon && weapon.fxBeam ? weapon.fxBeam.GetComponentsInChildren<VFXElectricLine>(true) : null;
            }
            return;
        }
        bool down = pressed;
        pressed = false;
        if (!AvatarInputHandler.main || !AvatarInputHandler.main.IsEnabled() || !Player.main.IsAlive() ||
            Player.main.GetVehicle() || Player.main.IsInside() || GameInput.IsScanningInput() ||
            !tool.propulsionCannon || !MainCamera.camera || Time.timeScale <= 0)
        {
            local.Cancel();
            StopBeam();
            return;
        }
        if (Input.GetKeyDown(KeyCode.H) && !GameInput.GetButtonDown(GameInput.Button.AltTool))
        {
            Cycle();
            return;
        }
        var eye = MainCamera.camera.transform;
        UpdateBeam(eye.forward);
        bool held = Player.main.GetRightHandHeld();
        if (mode == Cannon)
        {
            if (down && !local.Charging) Request(StartCharge, eye, rules);
            if (local.Charging && !held) Request(Cannon, eye, rules);
        }
        else if (mode is Big or Small && GameInput.GetButtonDown(GameInput.Button.Deconstruct))
            Request(Reset, eye, rules);
        else if (down || (mode == Laser && held))
            Request(mode, eye, rules);
    }

    private static void Request(byte selected, Transform eye, Rules rules)
    {
        if (!local.Fire(selected, Time.time, rules[Key.CannonCharge], out var strength))
        {
            if (selected == Cannon) local.Cancel();
            return;
        }
        if (selected != StartCharge)
        {
            var weapon = drawn.propulsionCannon;
            weapon.PlayShootFxAndSound();
            if (weapon.fxBeam && weapon.muzzle && lines?.Length > 0)
            {
                beamUntil = Time.time + (selected == Laser ? .26f : .12f);
                beamTarget = Trace(eye.position, eye.forward, rules[Key.PistolRange], out var hit)
                    ? hit.point : eye.position + eye.forward * rules[Key.PistolRange];
                weapon.fxBeam.SetActive(true);
                UpdateBeam(eye.forward);
            }
        }
#if COOP
        if (!Transport.IsHost)
        {
            Transport.SendPistol(Encode(selected, eye.forward));
            return;
        }
#endif
        if (selected != StartCharge) Hit(eye.position, eye.forward, selected, strength, rules);
    }

    private static void UpdateBeam(Vector3 aim)
    {
        if (beamUntil == 0) return;
        if (Time.time >= beamUntil)
        {
            StopBeam();
            return;
        }
        foreach (var line in lines)
        {
            if (!line) continue;
            line.origin = drawn.propulsionCannon.muzzle.position;
            line.originVector = aim;
            line.target = beamTarget;
        }
    }

    private static void StopBeam()
    {
        if (beamUntil > 0 && drawn && drawn.propulsionCannon && drawn.propulsionCannon.fxBeam)
            drawn.propulsionCannon.fxBeam.SetActive(false);
        beamUntil = 0;
    }
}
