using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Stopwatch = System.Diagnostics.Stopwatch;
using HarmonyLib;
using Subnautica.API.Extensions;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Creatures;
using Subnautica.Server.Processors.Player;
using UnityEngine;
using Network = Subnautica.API.Features.Network;

namespace BelowZeroMods;

internal static partial class TechPistol
{
    private sealed class Shooter
    {
        internal readonly Capacitor Power = new();
        internal bool Armed;
        internal Vector3 Position;
        internal int Forward;
        internal long At;
    }

    private static readonly ConditionalWeakTable<AuthorizationProfile, Shooter> players = new();

    // The stock movement processor retains position and rotation, but discards
    // the camera direction and item in hand after broadcasting them.
    [HarmonyPostfix, HarmonyPatch(typeof(UpdatedProcessor), nameof(UpdatedProcessor.OnExecute))]
    private static void Observe(AuthorizationProfile profile, NetworkPacket networkPacket, bool __result)
    {
        if (!__result || networkPacket is not PlayerUpdatedArgs update || profile == null) return;
        var state = players.GetOrCreateValue(profile);
        // The server calls this on its receive thread. Publish one coherent
        // movement sample without touching the Unity clock or scene.
        var position = profile.Position;
        lock (state)
        {
            // Updated.GetTechTypeInHand passes custom pickup IDs through.
            // GetItemComponent only creates a grab payload for the vanilla ID.
            state.Armed = position != null && Armed(update);
            if (!state.Armed) return;
            state.Position = new Vector3(position.X, position.Y, position.Z);
            state.Forward = update.CompressedCameraForward;
            state.At = Stopwatch.GetTimestamp();
        }
    }

    internal static bool Armed(PlayerUpdatedArgs packet) =>
        packet != null && IsPistol(packet.ItemInHand) && packet.HandItemComponent == null && !packet.IsInWaterPark;

    private static byte[] Encode(byte selected, Vector3 aim)
    {
        var bytes = new byte[13];
        bytes[0] = selected;
        BitConverter.GetBytes(aim.x).CopyTo(bytes, 1);
        BitConverter.GetBytes(aim.y).CopyTo(bytes, 5);
        BitConverter.GetBytes(aim.z).CopyTo(bytes, 9);
        return bytes;
    }

    internal static bool ValidAim(byte[] bytes, out Vector3 aim)
    {
        aim = default;
        if (bytes?.Length != 13 || bytes[0] < Laser || bytes[0] > Reset) return false;
        aim = new Vector3(BitConverter.ToSingle(bytes, 1), BitConverter.ToSingle(bytes, 5), BitConverter.ToSingle(bytes, 9));
        float length = aim.x * aim.x + aim.y * aim.y + aim.z * aim.z;
        return length >= .999f && length <= 1.001f;
    }

    internal static bool Equipped(AuthorizationProfile profile) =>
        profile?.IsAuthorized == true && profile.IsFullConnected && profile.Health > 0 &&
        !profile.IsFrozen && !profile.IsStoryCinematicModeActive && string.IsNullOrEmpty(profile.VehicleId) &&
        profile.InventoryItems?.GetCount(Workshop.Pistol) > 0;

    internal static void Receive(AuthorizationProfile profile, byte[] payload)
    {
        var rules = Runtime.Current;
        if (!Transport.IsHost || rules?[Key.Pistol] != 1 || !ValidAim(payload, out var aim) ||
            profile == null || !players.TryGetValue(profile, out var state)) return;
        Vector3 origin;
        int forward;
        lock (state)
        {
            if (!state.Armed || Stopwatch.GetTimestamp() - state.At > 2 * Stopwatch.Frequency) return;
            origin = state.Position;
            forward = state.Forward;
        }
        if (!(origin.sqrMagnitude < 1e10f) || !(Vector3.Dot(forward.ToVector3().normalized, aim) >= .85f) ||
            !Equipped(profile) || !state.Power.Fire(payload[0], Time.time, rules[Key.CannonCharge], out float strength) || payload[0] == StartCharge) return;
        Hit(origin, aim.normalized, payload[0], strength, rules, profile);
    }

    // Only the host resolves colliders to registered creatures. Stock server
    // code handles damage calculation, death, despawning and health broadcasts.
    private static void Apply(AuthorizationProfile shooter, Creature creature, byte selected, int damage, Vector3 point)
    {
        if (shooter == null) return;
        string id = Network.Identifier.GetIdentityId(creature.gameObject, false);
        const string prefix = "MultiplayerCreature_";
        if (id == null || !id.StartsWith(prefix, StringComparison.Ordinal) ||
            !ushort.TryParse(id.Substring(prefix.Length), out var number) || number.ToCreatureStringId() != id ||
            !Server.Instance.Logices.CreatureWatcher.TryGetCreature(number, out var target) ||
            !target.Data.IsCanBeAttacked || target.LiveMixin.IsDead || Resolve(number) != creature) return;
        if (selected is Big or Small or Reset)
        {
            ReceiveScale(number, selected == Reset ? (byte)0 : selected);
            Transport.BroadcastScale(number, selected == Reset ? (byte)0 : selected);
            return;
        }
        if (damage <= 0) return;
        new HealthProcessor().OnExecute(shooter, new CreatureHealthArgs
        {
            CreatureId = number, Damage = damage, DamageType = DamageType.Normal, DealerId = shooter.UniqueId
        });
    }

    // The stock death path copies scale to its replacement object.
    [HarmonyPrefix, HarmonyPatch(typeof(Subnautica.API.Features.Creatures.MultiplayerCreature), "OnKill")]
    private static void Death(Subnautica.API.Features.Creatures.MultiplayerCreature __instance)
    {
        if (sizes.Count != 0 && __instance.Creature) Detach(__instance.Creature);
    }

    private static readonly Dictionary<ushort, Resize> sizes = new();
    private static readonly List<ushort> expired = new();

    internal static IEnumerable<(ushort Id, byte Mode)> ActiveScales()
    {
        foreach (var pair in sizes) yield return (pair.Key, pair.Value.Mode);
    }

    internal static void ReceiveScale(ushort creatureId, byte mode)
    {
        if (mode == 0)
        {
            if (sizes.TryGetValue(creatureId, out var prior)) prior.Restore();
            sizes.Remove(creatureId);
            return;
        }
        if (mode is not (Big or Small)) return;
        if (!sizes.TryGetValue(creatureId, out var current)) sizes[creatureId] = current = new Resize();
        current.Until = Time.time + 20;
        current.Show(Resolve(creatureId), mode);
    }

    private static Creature Resolve(ushort number)
    {
        if (!Network.Creatures.TryGetActiveCreatureObject(number, out var active) ||
            active?.CreatureItem?.Id != number || !active.Creature || !active.Creature.gameObject.activeInHierarchy ||
            !active.Creature.liveMixin || !active.Creature.liveMixin.IsAlive()) return null;
        return active.Creature;
    }

    private static void UpdateScales()
    {
        if (sizes.Count == 0) return;
        bool host = Transport.IsHost;
        expired.Clear();
        foreach (var pair in sizes)
        {
            if (Runtime.Current?[Key.Pistol] != 1 || (host && (Time.time >= pair.Value.Until ||
                !Server.Instance.Logices.CreatureWatcher.TryGetCreature(pair.Key, out var target) || target.LiveMixin.IsDead)))
                expired.Add(pair.Key);
            else pair.Value.Show(Resolve(pair.Key), pair.Value.Mode);
        }
        foreach (ushort id in expired)
        {
            ReceiveScale(id, 0);
            if (host) Transport.BroadcastScale(id, 0);
        }
    }
}
