using System;
using BelowZeroMods;
using Subnautica.Server.Core;
using Subnautica.Network.Models.Metadata;

internal static partial class Integration
{
    private sealed class TestCollision : IPlasmaCollision
    {
        internal float Obstacle = float.PositiveInfinity;
        internal float End;
        internal int Calls;
        public bool Check(UnityEngine.Vector3 a, UnityEngine.Vector3 b)
        {
            ++Calls;
            End = b.z;
            return a.z <= Obstacle && Obstacle <= b.z;
        }
    }

    private static void PlasmaTests()
    {
        Check(Transport.AcceptTrigger(7,8,true,TechPistol.StartCharge,TechPistol.Cannon) &&
            !Transport.AcceptTrigger(7,7,true,TechPistol.StartCharge,TechPistol.Cannon) &&
            !Transport.AcceptTrigger(7,9,true,TechPistol.StartCharge,TechPistol.Cannon) &&
            !Transport.AcceptTrigger(8,9,true,TechPistol.Cannon,TechPistol.Cannon) &&
            !Transport.AcceptTrigger(7,8,true,TechPistol.StartCharge,TechPistol.Laser) &&
            Transport.AcceptTrigger(8,9,false,TechPistol.Cannon,TechPistol.StartCharge),
            "only one sequential charge release may accompany a press in the same delivery");
        var eye = UnityEngine.Vector3.zero;
        var muzzle = new UnityEngine.Vector3(.2f, -.1f, .6f);
        var aim = UnityEngine.Vector3.forward;
        var path = new PlasmaPath(eye, muzzle, aim, 1, 60);
        Check(path.Valid && path.At(0) == muzzle && path.At(3) == aim * 3 && path.At(60) == aim * 60,
            "barrel converges and remains on the original sight line");
        Check(PlasmaPath.Distance(-1) == 0 && PlasmaPath.Distance(0) == 0 &&
            Math.Abs(PlasmaPath.Distance(.16f) - 9.6f) < .001f &&
            Math.Abs(PlasmaPath.Distance(.26f) - 19.6f) < .001f, "acceleration becomes constant speed");
        var world = new TestCollision { Obstacle = 15 };
        var flight = new PlasmaFlight();
        Check(flight.Advance(path, 0, 60, world) == PlasmaStep.Waiting && world.Calls == 0, "no firing trace");
        Check(flight.Advance(path, .16f, 60, world) == PlasmaStep.Flying && world.Calls == 3 && world.End < 15,
            "no early damage, include barrel and bend in slow frame");
        world.Obstacle = float.PositiveInfinity;
        Check(flight.Advance(path, .31f, 60, world) == PlasmaStep.Flying && world.End > 15,
            "target dodged after release");
        world.Obstacle = 29;
        Check(flight.Advance(path, .7f, 60, world) == PlasmaStep.Impact, "new blocker during skipped frames");
        int seen = world.Calls;
        Check(flight.Advance(path, 1, 60, world) == PlasmaStep.Waiting && world.Calls == seen,
            "cannot hit twice");
        world.Obstacle = .3f;
        Check(new PlasmaFlight().Advance(path, .05f, 60, world) == PlasmaStep.Impact,
            "thin cover between camera and muzzle");
        world.Obstacle = 60.1f;
        flight = new PlasmaFlight();
        Check(flight.Advance(path, 2, 150, world) == PlasmaStep.Expired && world.End == 60,
            "increased range cannot extend a fired shot");
        Check(flight.Advance(path, 3, 150, world) == PlasmaStep.Waiting, "expired shots never burst");
        flight = new PlasmaFlight();
        Check(flight.Advance(path, .16f, 60, world) == PlasmaStep.Flying, "moving before live edit");
        seen = world.Calls;
        Check(flight.Advance(path, .2f, 5, world) == PlasmaStep.Expired && world.Calls == seen,
            "shrinking range never sweeps backwards");
        Check(new PlasmaFlight().Advance(path, 1, 60, null) == PlasmaStep.Expired && world.Calls == seen,
            "observer cannot trigger impact");
        for (int fps = 1; fps <= 240; fps++)
        {
            world.Obstacle = 18.001f;
            flight = new PlasmaFlight();
            int hits = 0;
            for (int frame = 0; frame <= fps; frame++)
            {
                float now = (float)frame / fps;
                if (flight.Advance(path, now, 60, world) != PlasmaStep.Impact) continue;
                hits++;
                Check(PlasmaPath.Distance(now) >= world.Obstacle &&
                    PlasmaPath.Distance((frame - 1f) / fps) < world.Obstacle, "hit precisely on crossing " + fps);
            }
            Check(hits == 1, "one hit per shot at " + fps + " fps");
        }
        var session = Guid.NewGuid();
        foreach (var e in new[] { new PlasmaEvent(130, 7, path), PlasmaEvent.End(130, 7, true, aim * 12),
            PlasmaEvent.End(130, 7, false, default) })
        {
            var frame = e.Frame(session);
            var buffer = new byte[frame.Length + 5];
            frame.CopyTo(buffer, 3);
            Check(PlasmaEvent.Read(buffer, 3, frame.Length, session, out var r) && r.Id == e.Id &&
                r.Owner == e.Owner && r.Action == e.Action && r.Point == e.Point &&
                (r.Action != PlasmaEvent.Launch || (r.Path.Muzzle == muzzle && r.Path.Aim == aim &&
                r.Path.Range == 60 && r.Path.Strength == 1)), "plasma event offset and fields");
            Check(!PlasmaEvent.Read(frame, 0, frame.Length, Guid.NewGuid(), out _) &&
                !PlasmaEvent.Read(frame, 0, frame.Length, Guid.Empty, out _) &&
                !PlasmaEvent.Read(frame, 1, frame.Length, session, out _) &&
                !Transport.ReadEffect(frame, 0, frame.Length, session, out _, out _, out _, out _) &&
                !TechPistol.ValidAim(frame, out _), "plasma messages isolated from shots and beams");
            for (int len = 0; len < frame.Length; ++len)
                Check(!PlasmaEvent.Read(frame, 0, len, session, out _), "truncated event");
            var bad = e.Frame(session);
            Array.Clear(bad, 22, 4);
            Check(!PlasmaEvent.Read(bad, 0, bad.Length, session, out _), "zero id");
            bad = e.Frame(session);
            bad[27] = (byte)(frame.Length == 70 ? 2 : 1);
            Check(!PlasmaEvent.Read(bad, 0, bad.Length, session, out _), "wrong event length");
            for (int i = 28; i + 4 <= frame.Length; i += 4)
            {
                bad = e.Frame(session);
                BitConverter.GetBytes(float.NaN).CopyTo(bad, i);
                Check(!PlasmaEvent.Read(bad, 0, bad.Length, session, out _), "nonfinite plasma field");
            }
        }
        foreach(var invalid in new[]{new PlasmaPath(eye,muzzle,aim,1,151),new PlasmaPath(eye,muzzle,aim,1,0),
            new PlasmaPath(eye,muzzle,aim,.1f,40),new PlasmaPath(eye,muzzle,aim,2,40),
            new PlasmaPath(eye,aim*2,aim,1,40),new PlasmaPath(eye,muzzle,eye,1,40)})
            Check(!PlasmaEvent.Read(new PlasmaEvent(4,1,invalid).Frame(session),0,70,session,out _),
                "reject untrusted path");
        Check(!Transport.ReadEffect(Transport.EffectFrame(session, 7, TechPistol.Cannon, 1, aim),
            0, 40, session, out _, out _, out _, out _), "legacy cannon event cannot create a duplicate ball");
    }

    private static void TechPistolTests()
    {
        byte selected = TechPistol.Laser;
        foreach (byte expected in new[] { TechPistol.Cannon, TechPistol.Big, TechPistol.Small, TechPistol.Laser })
        {
            selected = TechPistol.NextMode(selected);
            Check(selected == expected, "one mode per alternate press " + expected);
        }
        Check(TechPistol.ActionFor(TechPistol.Laser, false, false, true, false) == TechPistol.Laser,
            "sustained laser while the mapped trigger is held");
        Check(TechPistol.ActionFor(TechPistol.Cannon, false, true, true, false) == TechPistol.StartCharge &&
            TechPistol.ActionFor(TechPistol.Cannon, true, false, true, false) == 0 &&
            TechPistol.ActionFor(TechPistol.Cannon, true, false, false, false) == TechPistol.Cannon &&
            TechPistol.ActionFor(TechPistol.Cannon, false, false, false, false) == 0,
            "press, hold, release and idle use distinct samples");
        Check(TechPistol.ActionFor(TechPistol.Cannon, false, false, true, false) == 0,
            "switching while held requires a fresh cannon press");
        foreach (byte resize in new[] { TechPistol.Big, TechPistol.Small })
            Check(TechPistol.ActionFor(resize, false, true, true, false) == resize &&
                TechPistol.ActionFor(resize, false, false, true, false) == resize &&
                TechPistol.ActionFor(resize, false, true, true, true) == TechPistol.Reset,
                "resize while held, deconstruct takes priority " + resize);
        foreach (byte beam in new[] { TechPistol.Laser, TechPistol.Big, TechPistol.Small })
        {
            var pulses = new TechPistol.Capacitor();
            float delay = beam == TechPistol.Laser ? .25f : .5f;
            Check(pulses.Fire(beam, 0, 100, out _) &&
                TechPistol.Sustain(0, beam, true, false) &&
                !pulses.Fire(beam, delay - .01f, 100, out _) &&
                TechPistol.Sustain(beam, beam, false, pulses.Cooling(delay - .01f)) &&
                pulses.Fire(beam, delay, 100, out _), "beam spans cooldown without extra hits " + beam);
            Check(!TechPistol.Sustain(beam, 0, false, true) && !TechPistol.Sustain(beam, beam, false, false) &&
                !TechPistol.Sustain(beam, TechPistol.Cannon, true, true) &&
                !TechPistol.Sustain(beam, TechPistol.Reset, true, false) &&
                !TechPistol.Sustain(0, beam, false, true), "release, empty, cannon, reset, and blocked press " + beam);
        }
        PlasmaTests();
        var energy = new TechPistol.Capacitor();
        Check(!energy.Fire(0, 0, 100, out _) && !energy.Fire(7, 0, 100, out _) &&
            !energy.Fire(1, float.NaN, 100, out _) && !energy.Fire(1, float.PositiveInfinity, 100, out _),
            "reject invalid shots and time");
        Check(!energy.Fire(2, 0, 100, out _), "cannot release without charge");
        Check(energy.Fire(5, 0, 100, out _) && !energy.Fire(5, .1f, 100, out _), "only one charge");
        Check(energy.Fire(2, 1, 100, out float strength) && strength == 1 && energy.Charge(1) == 60, "cannon cost");
        Check(!energy.Fire(1, 1.99f, 100, out _) && energy.Fire(5, 2, 100, out _), "shared cooldown");
        Check(energy.Fire(2, 2.5f, 100, out strength) && strength == .5f && energy.Charge(2.5f) == 55, "partial shot");
        Check(!energy.Fire(2, 3.5f, 100, out _) && energy.Fire(5, 3.5f, 100, out _), "no release replay");
        Check(energy.Fire(2, 3.5f, 100, out strength) && strength == .25f, "minimum tap");
        Check(energy.Fire(5, 5, 300, out _) && energy.Fire(2, 5.5f, 300, out strength) && strength == 1, "fast charge cap");
        Check(energy.Fire(5, 7, 25, out _) && !energy.Fire(2, 16, 25, out _), "stale charge expires");
        energy.Cancel();
        Check(!energy.Fire(2, 16, 25, out _) && energy.Charge(1000) == 100, "cancel and recharge");
        var drained = new TechPistol.Capacitor();
        for (int i = 0; i < 17; i++) Check(drained.Fire(1, i / 4f, 100, out _), "laser pulse " + i);
        Check(!drained.Fire(1, 4.25f, 100, out _) && drained.Fire(1, 4.5f, 100, out _), "cannot overdraw");
        Check(drained.Fire(5, 6, 100, out _) && drained.Fire(2, 7, 100, out strength) &&
            strength == .65f && drained.Charge(7) == 0, "partially charged capacitor limits shot power");
        Check(TechPistol.Damage(1, Rules.Default, 1) == Rules.Default[Key.LaserPower] &&
            TechPistol.Damage(2, Rules.Default, 1) == Rules.Default[Key.PistolPower] &&
            TechPistol.Damage(2, Rules.Default, .5f) == 75 &&
            TechPistol.Damage(3, Rules.Default, 1) == 0 && TechPistol.Damage(4, Rules.Default, 1) == 0,
            "laser settings, charged cannon and harmless resizing");
        Check(TechPistol.Splash(150, 0, 0) == 0 && TechPistol.Splash(150, 1, 5) == 120 &&
            TechPistol.Splash(150, 5, 5) == 0 && TechPistol.Splash(150, 6, 5) == 0 &&
            TechPistol.Splash(150, float.NaN, 5) == 0, "bounded splash falloff");
        Check(TechPistol.ScaleFactor(3) == 1.5f && TechPistol.ScaleFactor(4) == .65f &&
            TechPistol.ScaleFactor(6) == 1f, "bounded size and reset");
        byte[] aim = new byte[13];
        aim[0] = 1;
        Check(!TechPistol.ValidAim(null, out _) && !TechPistol.ValidAim(new byte[12], out _) &&
            !TechPistol.ValidAim(new byte[14], out _) && !TechPistol.ValidAim(aim, out _), "packet length and zero aim");
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 2f, .9f })
        {
            BitConverter.GetBytes(invalid).CopyTo(aim, 9);
            Check(!TechPistol.ValidAim(aim, out _), "invalid direction");
        }
        BitConverter.GetBytes(-1f).CopyTo(aim, 9);
        for (int mode = 0; mode < 256; mode++)
        {
            aim[0] = (byte)mode;
            Check(TechPistol.ValidAim(aim, out _) == (mode >= 1 && mode <= 6), "request mode " + mode);
        }
        var session = Guid.NewGuid();
        foreach (byte visual in new byte[] { 0, 1, 3, 4 })
        {
            var frame = Transport.EffectFrame(session, 7, visual, .75f, new UnityEngine.Vector3(-3, 1, 2));
            Check(Transport.ReadEffect(frame, 0, frame.Length, session, out var owner, out var effect, out var power, out var target) &&
                owner == 7 && effect == visual && power == .75f && target.x == -3 && target.z == 2,
                "observer frame " + visual);
            Check(!Transport.ReadEffect(frame, 0, frame.Length, Guid.NewGuid(), out _, out _, out _, out _) &&
                !Transport.ReadEffect(frame, 0, 39, session, out _, out _, out _, out _) &&
                !TechPistol.ValidAim(frame, out _), "effects are session scoped and cannot fire shots");
            frame[23] = TechPistol.StartCharge;
            Check(!Transport.ReadEffect(frame, 0, 40, session, out _, out _, out _, out _), "cannot transmit charge as effect");
            frame[23] = visual;
            BitConverter.GetBytes(float.NaN).CopyTo(frame, 28);
            Check(!Transport.ReadEffect(frame, 0, 40, session, out _, out _, out _, out _), "reject nonfinite target");
        }
        var hand = new Subnautica.Network.Models.Server.PlayerUpdatedArgs { ItemInHand = Workshop.Pistol };
        var movement = Subnautica.Network.Core.NetworkTools.Deserialize<Subnautica.Network.Models.Server.PlayerUpdatedArgs>(
            Subnautica.Network.Core.NetworkTools.Serialize(hand));
        Check(TechPistol.Armed(movement), "pistol survives native movement packet with no grip payload");
        movement.ItemInHand = TechType.PropulsionCannon;
        Check(!TechPistol.Armed(movement), "stock tool cannot arm custom shots");
        movement.ItemInHand = Workshop.Pistol;
        movement.IsInWaterPark = true;
        Check(!TechPistol.Armed(movement), "water park rejected");
        movement.IsInWaterPark = false;
        movement.HandItemComponent = new Subnautica.Network.Models.Items.PropulsionCannon();
        Check(!TechPistol.Armed(movement), "stock grasp payload rejected");
        var bag = (Subnautica.Network.Models.Metadata.StorageContainer)
            System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Subnautica.Network.Models.Metadata.StorageContainer));
        bag.Items = new System.Collections.Generic.List<StorageItem>();
        var profile = new AuthorizationProfile { IsAuthorized = true, IsFullConnected = true, InventoryItems = bag };
        Check(!TechPistol.Equipped(profile), "no tool");
        bag.Items.Add(new StorageItem { TechType = TechType.PropulsionCannon });
        Check(!TechPistol.Equipped(profile) && !TechPistol.IsPistol(TechType.PropulsionCannon), "vanilla cannon excluded");
        bag.Items.Add(new StorageItem { TechType = Workshop.Pistol });
        Check(TechPistol.Equipped(profile) && TechPistol.IsPistol(Workshop.Pistol), "dedicated pistol only");
        profile.Health = 0;
        Check(!TechPistol.Equipped(profile), "dead shooter");
        profile.Health = 10;
        profile.VehicleId = "test";
        Check(!TechPistol.Equipped(profile), "in vehicle");
        profile.VehicleId = null;
        profile.IsAuthorized = false;
        Check(!TechPistol.Equipped(profile), "authorization expired");
    }
}
