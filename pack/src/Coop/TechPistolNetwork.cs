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
        internal bool ShowingBeam;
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
        // Release can only silence the sender. Permit it after holster, when
        // the movement snapshot no longer qualifies for a firing request.
        if (payload?.Length == 13 && payload[0] == 0 && profile != null && Transport.IsHost)
        {
            if (!players.TryGetValue(profile, out var previous) || !previous.ShowingBeam) return;
            previous.ShowingBeam = false;
            Present(profile.PlayerId, 0, 0, default);
            Transport.BroadcastEffect(profile.PlayerId, 0, 0, default);
            return;
        }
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
        state.ShowingBeam = IsBeam(payload[0]);
        if (payload[0] == Cannon)
        {
            RemoteBarrel(profile.PlayerId, out var model, out var ignore, out var sound);
            Launch(origin, aim.normalized, strength, rules,
                model ? model.TransformPoint(PistolModel.WorldSocket) : origin, sound, profile, ignore);
            return;
        }
        Relay(profile, origin, aim.normalized, payload[0], strength, rules);
        Hit(origin, aim.normalized, payload[0], strength, rules, profile);
    }

    // Only the host can publish accepted pulses. Remote aim interpolation
    // affects the light and sound alone. Hit still uses the host's trace.
    private static void Relay(AuthorizationProfile profile, Vector3 origin, Vector3 aim, byte selected,
        float strength, Rules rules)
    {
        if (profile == null) return;
        byte visual = selected == Reset ? (byte)0 : selected;
        Vector3 point = Endpoint(origin, aim, rules[Key.PistolRange]);
        Transport.BroadcastEffect(profile.PlayerId, visual, strength, point);
        if (!profile.IsHost) Present(profile.PlayerId, visual, strength, point);
    }

    private sealed class Observer
    {
        internal PistolEffects Beam;
        internal float Until;
        internal Transform Model;
        internal Subnautica.API.Features.ZeroPlayer Player;
        internal Vector3 Point, Destination;
        internal Vector3 Muzzle => Model.TransformPoint(PistolModel.WorldSocket);
    }

    private static readonly Dictionary<byte, Observer> observers = new();
    private static readonly List<byte> stopped = new();

    internal static void Present(byte player, byte action, float strength, Vector3 point)
    {
        if (observers.TryGetValue(player, out var current) && (!current.Beam || current.Beam.Mode != action))
        {
            if (current.Beam) current.Beam.Close();
            observers.Remove(player);
            current = null;
        }
        if (action == 0) return;
        if (current == null)
        {
            var owner = Subnautica.API.Features.ZeroPlayer.GetPlayerById(player);
            if (owner == null || owner.IsMine || !owner.IsCreatedModel || owner.IsDestroyed || !IsPistol(owner.TechTypeInHand)) return;
            var item = owner.GetHandItem();
            if (!item) return;
            // Remote replicas disable the first-person armature. Use the same
            // mesh-space aperture as PistolModel, transformed by the visible gun.
            var model = item.transform.Find("3rd person model/model/Propulsion_Cannon");
            if (!model || !model.gameObject.activeInHierarchy) return;
            current = new Observer { Player = owner, Model = model };
            if (!IsBeam(action)) return;
            current.Beam = PistolEffects.Beam(model, action);
            if (!current.Beam) return;
            observers[player] = current;
        }
        if (current.Until == 0) current.Point = point;
        current.Destination = point;
        current.Until = Time.unscaledTime + (action == Laser ? .55f : .85f);
        current.Beam.Aim(current.Muzzle, current.Point);
    }

    private static void UpdateObservers()
    {
        if (observers.Count == 0) return;
        stopped.Clear();
        foreach (var pair in observers)
        {
            var active = pair.Value;
            var player = active.Player;
            if (!active.Beam || !active.Model || !active.Model.gameObject.activeInHierarchy ||
                player.IsDestroyed || !player.IsCreatedModel || !IsPistol(player.TechTypeInHand) ||
                Runtime.Current?[Key.Pistol] != 1 || !Player.main || Time.timeScale <= 0 ||
                Time.unscaledTime >= active.Until)
            {
                if (active.Beam) active.Beam.Close();
                stopped.Add(pair.Key);
                continue;
            }
            // Smooth only the observer endpoint. A local trigger tracks the
            // crosshair directly and the host always uses the accepted aim.
            active.Point = Vector3.Lerp(active.Point, active.Destination, 1 - Mathf.Exp(-24 * Time.unscaledDeltaTime));
            active.Beam.Aim(active.Muzzle, active.Point);
        }
        foreach (byte id in stopped) observers.Remove(id);
    }

    private static bool CreatureId(Creature creature,out ushort number)
    {
        number=0;
        if(!creature)return false;
        string id = Network.Identifier.GetIdentityId(creature.gameObject, false);
        const string prefix = "MultiplayerCreature_";
        return id!=null && id.StartsWith(prefix,StringComparison.Ordinal) &&
            ushort.TryParse(id.Substring(prefix.Length),out number) && number.ToCreatureStringId()==id &&
            Resolve(number)==creature;
    }

    // Stock MP sends damage effects while the local creature can retain full
    // health. Never infer the remaining HP from its Unity LiveMixin.
    private static bool Health(ushort number,out float value,out float max)
    {
        value=max=0;
        if(Server.Instance?.Logices?.CreatureWatcher==null ||
            !Server.Instance.Logices.CreatureWatcher.TryGetCreature(number,out var target) ||
            target.LiveMixin==null || target.LiveMixin.IsDead || !target.Data.IsCanBeAttacked)return false;
        value=target.LiveMixin.Health;
        max=target.LiveMixin.MaxHealth;
        return value>0 && value<=max && max<float.PositiveInfinity;
    }

    private static string HealthLabel(Creature creature)
    {
        if(!CreatureId(creature,out var id))return null;
        float hp,max;
        bool known=Transport.IsHost?Health(id,out hp,out max):Transport.TrySight(id,out hp,out max);
        return known ? $"{hp:0}/{max:0} HP" : null;
    }

    // Use the last accepted movement sample, never a guest-selected target.
    internal static byte[] Sight(AuthorizationProfile profile,Guid nonce,int range)
    {
        if(!players.TryGetValue(profile,out var state))return null;
        Vector3 origin;
        int forward;
        lock(state)
        {
            if(!state.Armed || Stopwatch.GetTimestamp()-state.At>2*Stopwatch.Frequency)return null;
            origin=state.Position;
            forward=state.Forward;
        }
        if(!(origin.sqrMagnitude<1e10f) || !Equipped(profile) ||
            !Trace(origin,forward.ToVector3().normalized,range,out var hit) ||
            !CreatureId(Target(hit.collider),out var id) || !Health(id,out var hp,out var max))return null;
        return Transport.SightFrame(nonce,id,hp,max);
    }

    // Only the host resolves hits. Stock server code handles damage, death
    // and despawning. The sight message above never changes a creature.
    private static void Apply(AuthorizationProfile shooter, Creature creature, byte selected, int damage, Vector3 point)
    {
        if (shooter == null || !CreatureId(creature,out var number) ||
            !Server.Instance.Logices.CreatureWatcher.TryGetCreature(number, out var target) ||
            !target.Data.IsCanBeAttacked || target.LiveMixin.IsDead) return;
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
