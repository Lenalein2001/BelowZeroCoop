using System;
using System.Collections.Generic;
using UnityEngine;
#if COOP
using ShooterProfile = Subnautica.Server.Core.AuthorizationProfile;
using Server = Subnautica.Server.Core.Server;
#else
using ShooterProfile = Player;
#endif

namespace BelowZeroMods;

// Distance is a function of elapsed game time, never of the target at release.
// The first three metres converge from the barrel to the crosshair. From then
// on the flight follows the shooter's original aim, even after they turn.
internal readonly struct PlasmaPath
{
    internal readonly Vector3 Eye, Muzzle, Aim;
    internal readonly float Strength;
    internal readonly int Range;
    internal const float Convergence = 3;

    internal PlasmaPath(Vector3 eye, Vector3 muzzle, Vector3 aim, float strength, int range)
    {
        Eye = eye;
        Muzzle = muzzle;
        Aim = aim;
        Strength = strength;
        Range = range;
    }

    internal static float Diameter(float strength) => .34f + .44f * strength;
    // The solid core fills about three quarters of the luminous sprite.
    internal float Radius => Diameter(Strength) * .37f;
    internal static float Distance(float seconds) => !(seconds > 0) ? 0 :
        seconds < .16f ? seconds * (20 + 250 * seconds) : 9.6f + 100 * (seconds - .16f);
    internal Vector3 At(float metres) =>
        Eye + Aim * metres + (Muzzle - Eye) * Mathf.Max(0, 1 - metres / Convergence);

    internal bool Valid =>
        Eye.sqrMagnitude < 1e10f && (Muzzle - Eye).sqrMagnitude <= 2.25f &&
        Aim.sqrMagnitude >= .999f && Aim.sqrMagnitude <= 1.001f &&
        Strength >= .25f && Strength <= 1 &&
        Range >= Rules.Options[(int)Key.PistolRange].Min && Range <= Rules.Options[(int)Key.PistolRange].Max;

    // Do not extend existing shots when the range is increased, or reverse
    // them when a new cap is shorter than the distance already travelled.
    internal int Limit(int liveRange) => Math.Min(Range, liveRange);
}

internal interface IPlasmaCollision
{
    bool Check(Vector3 from, Vector3 to);
}

internal enum PlasmaStep { Waiting, Flying, Impact, Expired }

// Keep collision queries separate from the clock. Guest replicas only move.
internal struct PlasmaFlight
{
    internal float Moved { get; private set; }
    private bool finished;

    internal PlasmaStep Advance(PlasmaPath path, float elapsed, int liveRange, IPlasmaCollision world)
    {
        if (finished || !(elapsed > 0)) return PlasmaStep.Waiting;
        int limit = path.Limit(liveRange);
        float next = Math.Min(limit, PlasmaPath.Distance(elapsed));
        if (next > Moved)
        {
            if (world != null && Collide(path, next, world))
            {
                finished = true;
                return PlasmaStep.Impact;
            }
            Moved = next;
        }
        if (Moved < limit) return PlasmaStep.Flying;
        finished = true;
        return PlasmaStep.Expired;
    }

    private bool Collide(PlasmaPath path, float next, IPlasmaCollision world)
    {
        // Check for cover between the eye and barrel once, then sweep only
        // the newly travelled path. Split a slow frame at the convergence.
        if (Moved == 0 && path.Eye != path.Muzzle && world.Check(path.Eye, path.Muzzle)) return true;
        var from = path.At(Moved);
        if (Moved < PlasmaPath.Convergence && next > PlasmaPath.Convergence)
        {
            var bend = path.At(PlasmaPath.Convergence);
            if (world.Check(from, bend)) return true;
            from = bend;
        }
        return world.Check(from, path.At(next));
    }
}

internal static partial class TechPistol
{
    private sealed class Plasma : IPlasmaCollision
    {
        internal uint Id;
        internal PlasmaPath Path;
        internal float Start;
        internal PlasmaFlight Flight;
        internal Contact Hit;
        public bool Check(Vector3 from, Vector3 to) => Sweep(this, from, to, out Hit);
        internal PistolEffects View;
        internal ShooterProfile Shooter;
        internal Transform Ignore;
        internal Player World;
#if COOP
        internal object Session;
        internal byte Owner;
#endif
    }

    private static readonly List<Plasma> balls = new();
    private static uint nextBall;
    private static readonly RaycastHit[] sweep = new RaycastHit[16];
    private static readonly Collider[] overlaps = new Collider[16];

    private static bool Launch(Vector3 eye, Vector3 aim, float strength, Rules rules,
        Vector3 muzzle, FMODAsset sound, ShooterProfile shooter = null, Transform ignore = null)
    {
        if (!Player.main || rules?[Key.Pistol] != 1 || balls.Count >= 64) return false;
#if COOP
        if (!Transport.IsHost) return false;
        shooter ??= Server.Instance.GetServerOwner();
        if (!Transport.ShooterConnected(shooter)) return false;
#else
        shooter = Player.main;
#endif
        // A missing or stale third-person model must not move a shot through
        // cover. A remote client never supplies the muzzle or the target.
        var offset = muzzle - eye;
        if (!(offset.sqrMagnitude <= 2.25f && Vector3.Dot(offset, aim) >= 0)) muzzle = eye;
        var path = new PlasmaPath(eye, muzzle, aim, strength, rules[Key.PistolRange]);
        if (!path.Valid) return false;
        if (++nextBall == 0) ++nextBall;
        var ball = new Plasma { Id = nextBall, Path = path, Shooter = shooter, Ignore = ignore,
            Start = Time.time, World = Player.main };
#if COOP
        ball.Session = Server.Instance;
        ball.Owner = shooter.PlayerId;
#endif
        balls.Add(ball);
#if COOP
        Transport.BroadcastPlasma(new PlasmaEvent(ball.Id, ball.Owner, path));
#endif
        ShowBall(ball, sound);
        return true;
    }

    private static void ShowBall(Plasma ball, FMODAsset sound)
    {
        try { ball.View = PistolEffects.Orb(ball.Path.Muzzle, ball.Path.Strength, sound); }
        catch (Exception e) { Debug.LogWarning("[BZ Mods] Plasma visual unavailable. " + e.Message); }
    }

    private static bool Solid(Plasma ball, Collider c) =>
        c && !(ball.Ignore && c.transform.IsChildOf(ball.Ignore)) &&
        !c.GetComponentInParent<Player>() && !c.GetComponentInParent<PlayerTool>();

    private readonly struct Contact
    {
        internal readonly Collider Body;
        internal readonly Vector3 Point, Normal;
        internal Contact(Collider body, Vector3 point, Vector3 normal)
        {
            Body = body;
            Point = point;
            Normal = normal;
        }
    }

    // Unity's sphere casts miss colliders already covering the start point.
    // Test those too, including a creature that swam into the ball since the
    // last frame. A full non-alloc buffer cannot guarantee the nearest hit.
    private static bool Sweep(Plasma ball, Vector3 from, Vector3 to, out Contact contact)
    {
        contact = default;
        const int mask = Physics.DefaultRaycastLayers;
        const QueryTriggerInteraction triggers = QueryTriggerInteraction.Ignore;
        float radius = ball.Path.Radius;
        int n = Physics.OverlapSphereNonAlloc(from, radius, overlaps, mask, triggers);
        var bodies = n < overlaps.Length ? overlaps : Physics.OverlapSphere(from, radius, mask, triggers);
        if (bodies != overlaps) n = bodies.Length;
        Collider inside = null;
        for (int i = 0; i < n; i++)
        {
            var c = bodies[i];
            if (!Solid(ball, c)) continue;
            inside = c;
            if (!Target(c)) break; // an overlapping wall takes precedence
        }
        Array.Clear(overlaps, 0, Math.Min(n, overlaps.Length));
        var delta = to - from;
        float length = delta.magnitude;
        var direction = length > 0 ? delta / length : ball.Path.Aim;
        if (inside)
        {
            contact = new Contact(inside, from, -direction);
            return true;
        }
        if (!(length > 0)) return false;
        n = Physics.SphereCastNonAlloc(from, radius, direction, sweep, length, mask, triggers);
        var hits = n < sweep.Length ? sweep : Physics.SphereCastAll(from, radius, direction, length, mask, triggers);
        if (hits != sweep) n = hits.Length;
        float closest = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            var hit = hits[i];
            if (!(hit.distance >= 0 && hit.distance < closest) || !Solid(ball, hit.collider)) continue;
            closest = hit.distance;
            contact = hit.distance > 0 ? new Contact(hit.collider, hit.point, hit.normal)
                : new Contact(hit.collider, from, -direction);
        }
        return contact.Body;
    }

    private static void Impact(Plasma ball, Contact hit, Rules rules)
    {
        var creature = Target(hit.Body);
        int damage = Damage(Cannon, rules, ball.Path.Strength);
        if (creature) Apply(ball.Shooter, creature, Cannon, damage, hit.Point);
        int radius = rules[Key.PistolBlast];
        if (radius > 0)
            Blast(ball.Shooter, ball.Path.Eye, hit.Point + hit.Normal * .05f, creature,
                radius, ball.Path.Limit(rules[Key.PistolRange]), damage);
    }

    private static void Finish(Plasma ball, bool hit, Vector3 point)
    {
        if (!ball.View) return;
        if (hit) ball.View.Burst(point);
        else ball.View.Close();
    }

    private static void TickPlasma()
    {
        if (balls.Count == 0) return;
        var rules = Runtime.Current;
        for (int i = balls.Count - 1; i >= 0; --i)
        {
            var ball = balls[i];
            bool current = rules?[Key.Pistol] == 1 && Player.main && ball.World == Player.main;
#if COOP
            bool simulated = ball.Shooter != null;
            current &= simulated
                ? ReferenceEquals(ball.Session, Server.Instance) && Transport.ShooterConnected(ball.Shooter)
                : ReferenceEquals(ball.Session, Transport.PlasmaSession) && !Transport.IsHost;
#else
            const bool simulated = true;
#endif
            if (!current)
            {
                balls.RemoveAt(i);
                Finish(ball, false, default);
#if COOP
                if (simulated && ReferenceEquals(ball.Session, Server.Instance) && Transport.IsHost)
                    Transport.BroadcastPlasma(PlasmaEvent.End(ball.Id, ball.Owner, false, default));
#endif
                continue;
            }
            float elapsed = Time.time - ball.Start;
            if (elapsed <= 0 || Time.timeScale <= 0) continue;
            var step = ball.Flight.Advance(ball.Path, elapsed, rules[Key.PistolRange], simulated ? ball : null);
            if (step == PlasmaStep.Flying)
            {
                if (ball.View) ball.View.transform.position = ball.Path.At(ball.Flight.Moved);
                continue;
            }
            bool struck = step == PlasmaStep.Impact;
            var hit = ball.Hit;
#if COOP
            // A guest may reach the end slightly ahead of the ordered stop.
            // Wait briefly for it with the graphic hidden. Never predict damage.
            if (!simulated && elapsed < 2.5f)
            {
                if (ball.View) ball.View.gameObject.SetActive(false);
                continue;
            }
#endif
            // Retire before invoking any game callbacks. A death or re-entrant
            // update can never detonate the same shot twice.
            balls.RemoveAt(i);
            Finish(ball, struck, hit.Point);
#if COOP
            if (simulated) Transport.BroadcastPlasma(PlasmaEvent.End(ball.Id, ball.Owner, struck, hit.Point));
#endif
            if (struck) Impact(ball, hit, rules);
        }
    }
}
