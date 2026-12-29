using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
#if COOP
using ShooterProfile = Subnautica.Server.Core.AuthorizationProfile;
#else
using ShooterProfile = Player;
#endif

namespace BelowZeroMods;

internal static partial class TechPistol
{
    private static bool Trace(Vector3 origin, Vector3 aim, int range, out RaycastHit hit) =>
        Physics.Raycast(origin, aim, out hit, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

    private static Creature Target(Collider collider)
    {
        if (!collider) return null;
        var creature = collider.GetComponentInParent<Creature>();
        if (!creature || !creature.liveMixin || !creature.liveMixin.IsAlive() ||
            creature.GetComponentInParent<Player>() || creature.GetComponentInParent<Vehicle>() ||
            creature.GetComponentInParent<WaterPark>()) return null;
        return creature;
    }

    private static void Hit(Vector3 origin, Vector3 direction, byte selected, float strength, Rules rules,
        ShooterProfile shooter = null)
    {
        int range = rules[Key.PistolRange];
        if (!Trace(origin, direction, range, out var hit)) return;
        var creature = Target(hit.collider);
        int damage = Damage(selected, rules, strength);
#if COOP
        shooter ??= Subnautica.Server.Core.Server.Instance?.GetServerOwner();
        if (shooter == null) return;
#else
        shooter = Player.main;
#endif
        if (creature) Apply(shooter, creature, selected, damage, hit.point);
        if (selected == Cannon && rules[Key.PistolBlast] > 0)
            Blast(shooter, origin, hit.point + hit.normal * .05f, creature, rules[Key.PistolBlast], range, damage);
    }

    internal static int Splash(int damage, float distance, int radius)
    {
        if (radius <= 0 || !(distance >= 0 && distance < radius)) return 0;
        return (int)(damage * (1 - distance / radius));
    }

    // One victim per creature, even if several body parts overlap. Keep the
    // impact on the near side of a wall and check sight to each splash target.
    private static void Blast(ShooterProfile shooter, Vector3 origin, Vector3 center, Creature direct,
        int radius, int range, int damage)
    {
        var victims = new HashSet<Creature>();
        foreach (var collider in Physics.OverlapSphere(center, radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            var creature = Target(collider);
            if (!creature || creature == direct || victims.Contains(creature)) continue;
            var point = collider.bounds.center;
            if ((point - origin).sqrMagnitude > range * range) continue;
            int amount = Splash(damage, (point - center).magnitude, radius);
            if (amount <= 0 || (Physics.Linecast(center, point, out var obstacle, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore) && obstacle.collider.GetComponentInParent<Creature>() != creature)) continue;
            victims.Add(creature);
            Apply(shooter, creature, Cannon, amount, point);
        }
    }

    internal static float ScaleFactor(byte selected) => selected == Big ? 1.5f : selected == Small ? .65f : 1f;

    // Hold the original transform, never compound scales. Restore when a
    // creature dies, unloads, gets picked up, or returns to the MP pool.
    private sealed class Resize
    {
        internal byte Mode;
        internal float Until;
        internal Creature Target;
        private Vector3 original;

        internal void Restore()
        {
            if (Target) Target.transform.localScale = original;
            Target = null;
        }

        internal void Show(Creature creature, byte selected)
        {
            if (creature == Target && selected == Mode) return;
            Restore();
            Mode = selected;
            if (!creature || !creature.gameObject.activeInHierarchy || !creature.liveMixin || !creature.liveMixin.IsAlive()) return;
            Target = creature;
            original = creature.transform.localScale;
            creature.transform.localScale = original * ScaleFactor(selected);
        }
    }

    // SerializeGameObject calls Creature.OnProtoSerialize synchronously before
    // serializing Transform. Reapply on the next tick, after serialization.
    // The disable hook also restores pooled creatures before they can be reused.
    [HarmonyPrefix, HarmonyPatch(typeof(Creature), nameof(Creature.OnProtoSerialize))]
    private static void Saving(Creature __instance) => Detach(__instance);

    [HarmonyPrefix, HarmonyPatch(typeof(Creature), nameof(Creature.OnDisable))]
    private static void Unloaded(Creature __instance) => Detach(__instance);

    private static void Detach(Creature creature)
    {
        if (sizes.Count == 0) return;
        foreach (var size in sizes.Values)
            if (size.Target == creature) size.Restore();
    }

#if !COOP
    private static readonly Dictionary<Creature, Resize> sizes = new();
    private static readonly List<Creature> expired = new();

    private static void UpdateScales()
    {
        if (sizes.Count == 0) return;
        expired.Clear();
        foreach (var entry in sizes)
        {
            var creature = entry.Key;
            if (Runtime.Current?[Key.Pistol] == 1 && creature && creature.gameObject.activeInHierarchy &&
                creature.liveMixin && creature.liveMixin.IsAlive() && Time.time < entry.Value.Until)
            {
                entry.Value.Show(creature, entry.Value.Mode);
                continue;
            }
            entry.Value.Restore();
            expired.Add(creature);
        }
        foreach (var creature in expired) sizes.Remove(creature);
    }

    private static void Apply(Player shooter, Creature creature, byte selected, int damage, Vector3 point)
    {
        if (damage > 0)
        {
            creature.liveMixin.TakeDamage(damage, point, DamageType.Normal, shooter.gameObject);
            return;
        }
        if (selected == Reset)
        {
            if (sizes.TryGetValue(creature, out var undo)) undo.Restore();
            sizes.Remove(creature);
            return;
        }
        if (!sizes.TryGetValue(creature, out var change)) sizes[creature] = change = new Resize();
        change.Until = Time.time + 20;
        change.Show(creature, selected);
    }
#endif
}
