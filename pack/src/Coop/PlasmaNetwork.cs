using System;
using UnityEngine;
using Subnautica.API.Features;

namespace BelowZeroMods;

// These frames travel exclusively from the host to guests. A firing request
// still contains just the action and aim, never a victim, impact or damage.
internal readonly struct PlasmaEvent
{
    internal const byte Kind = 0xb7;
    internal const byte Launch = 1, Contact = 2, Miss = 3;
    internal readonly uint Id;
    internal readonly byte Owner, Action;
    internal readonly PlasmaPath Path;
    internal readonly Vector3 Point;

    internal PlasmaEvent(uint id, byte owner, PlasmaPath path)
    {
        Id = id;
        Owner = owner;
        Action = Launch;
        Path = path;
        Point = path.Eye;
    }

    private PlasmaEvent(uint id, byte owner, byte action, Vector3 point)
    {
        Id = id;
        Owner = owner;
        Action = action;
        Point = point;
        Path = default;
    }

    internal static PlasmaEvent End(uint id, byte owner, bool hit, Vector3 point) =>
        new(id, owner, hit ? Contact : Miss, point);

    private static void Put(byte[] data, int index, Vector3 value)
    {
        BitConverter.GetBytes(value.x).CopyTo(data, index);
        BitConverter.GetBytes(value.y).CopyTo(data, index + 4);
        BitConverter.GetBytes(value.z).CopyTo(data, index + 8);
    }

    private static Vector3 Get(byte[] data, int index) => new(BitConverter.ToSingle(data, index),
        BitConverter.ToSingle(data, index + 4), BitConverter.ToSingle(data, index + 8));

    internal byte[] Frame(Guid nonce)
    {
        var data = new byte[Action == Launch ? 70 : 40];
        Wire.Prefix(data, Kind, nonce);
        BitConverter.GetBytes(Id).CopyTo(data, 22);
        data[26] = Owner;
        data[27] = Action;
        Put(data, 28, Point);
        if (Action == Launch)
        {
            Put(data, 40, Path.Muzzle);
            Put(data, 52, Path.Aim);
            BitConverter.GetBytes(Path.Strength).CopyTo(data, 64);
            BitConverter.GetBytes((ushort)Path.Range).CopyTo(data, 68);
        }
        return data;
    }

    internal static bool Read(byte[] data, int at, int length, Guid nonce, out PlasmaEvent result)
    {
        result = default;
        if (nonce == Guid.Empty || (length != 70 && length != 40) ||
            !Wire.Reserved(data, at, length) || data[at + 5] != Kind) return false;
        var expected = nonce.ToByteArray();
        for (int i = 0; i < expected.Length; i++)
            if (data[at + 6 + i] != expected[i]) return false;
        uint id = BitConverter.ToUInt32(data, at + 22);
        byte owner = data[at + 26], action = data[at + 27];
        var point = Get(data, at + 28);
        if (id == 0 || !(point.sqrMagnitude < 1e10f)) return false;
        if (length == 40)
        {
            if (action != Contact && action != Miss) return false;
            result = new PlasmaEvent(id, owner, action, point);
            return true;
        }
        if (action != Launch) return false;
        var path = new PlasmaPath(point, Get(data, at + 40), Get(data, at + 52),
            BitConverter.ToSingle(data, at + 64), BitConverter.ToUInt16(data, at + 68));
        if (!path.Valid) return false;
        result = new PlasmaEvent(id, owner, path);
        return true;
    }
}

internal static partial class TechPistol
{
    private static void RemoteBarrel(byte player, out Transform model, out Transform ignore, out FMODAsset sound)
    {
        model = ignore = null;
        sound = null;
        var owner = ZeroPlayer.GetPlayerById(player);
        if (owner == null || owner.IsDestroyed || !owner.IsCreatedModel) return;
        if (owner.PlayerModel) ignore = owner.PlayerModel.transform;
        Component item = owner.IsMine ? drawn : owner.GetHandItem();
        if (!item) return;
        if (!owner.IsMine)
            model = item.transform.Find("3rd person model/model/Propulsion_Cannon");
        var weapon = item.GetComponent<PropulsionCannonWeapon>();
        if (weapon && weapon.propulsionCannon) sound = weapon.propulsionCannon.shootSound;
    }

    internal static void PresentPlasma(PlasmaEvent message, object session)
    {
        if (Transport.IsHost || session == null || !ReferenceEquals(session, Transport.PlasmaSession) ||
            !Player.main || Runtime.Current?[Key.Pistol] != 1) return;
        for (int i = balls.Count - 1; i >= 0; --i)
        {
            var pending = balls[i];
            if (pending.Id != message.Id || pending.Owner != message.Owner ||
                pending.Shooter != null || !ReferenceEquals(pending.Session, session)) continue;
            if (message.Action == PlasmaEvent.Launch) return;
            balls.RemoveAt(i);
            if (pending.View && message.Action == PlasmaEvent.Contact)
                pending.View.gameObject.SetActive(true);
            Finish(pending, message.Action == PlasmaEvent.Contact, message.Point);
            return;
        }
        // Ignore endings without a matching launch, including late joins.
        if (message.Action != PlasmaEvent.Launch || balls.Count >= 64) return;
        RemoteBarrel(message.Owner, out _, out _, out var sound);
        var visual = new Plasma { Path = message.Path, Id = message.Id, Owner = message.Owner,
            Session = session, World = Player.main, Start = Time.time };
        balls.Add(visual);
        ShowBall(visual, sound);
    }
}
