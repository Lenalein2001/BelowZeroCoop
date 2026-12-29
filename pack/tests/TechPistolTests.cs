using System;
using BelowZeroMods;
using Subnautica.Server.Core;
using Subnautica.Network.Models.Metadata;

internal static partial class Integration
{
    private static void TechPistolTests()
    {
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
