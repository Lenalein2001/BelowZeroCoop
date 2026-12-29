using System;
using System.Globalization;
using HarmonyLib;
using Subnautica.API.Enums;
using Subnautica.API.Extensions;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.WorldStreamer;
using Subnautica.Network.Structures;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.World;
using Subnautica.Server.Processors.Vehicle;
using Net = Subnautica.API.Features.Network;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class ResourceScaling
{
    internal static int Bonus(Rules rules,int players,int original=1)
    {
        if (rules==null || players<=1 || original<1) return 0;
        return Math.Min(Math.Max(0,rules[Key.ResourceCap]-original), (Math.Min(players,8)-1)*rules[Key.Resources]);
    }

    private static bool Mineral(TechType type) => ExtraResources.Mineral(type);

    internal static bool Matches(TechType node,TechType item,bool broken)
    {
        if(!Mineral(item)) return false;
        if(!broken) return node==item;
        return node switch {
            TechType.LimestoneChunk => item is TechType.Titanium or TechType.Copper,
            TechType.BreakableLead => item is TechType.Titanium or TechType.Lead,
            TechType.BreakableGold => item is TechType.Titanium or TechType.Gold,
            TechType.BreakableSilver => item is TechType.Titanium or TechType.Silver,
            _ => false };
    }

    // Only the native server's successful DisableSlot path generates a NEW
    // custom ID. Reject a pre-filled ID, duplicate packet or client-supplied
    // replacement. Never multiply a dynamic drop or an inventory move.
    internal static bool Eligible(EntitySlotProcessArgs packet,string original,AuthorizationProfile player,
        ZeroSpawnPointSimple saved,ZeroSpawnPoint slot)
    {
        var pickup=packet?.WorldPickupItem;
        if(player?.IsAuthorized!=true || !player.IsFullConnected || player.Position==null ||
            !string.IsNullOrEmpty(original) || pickup?.Source!=PickupSourceType.EntitySlot || pickup.Item==null ||
            string.IsNullOrEmpty(pickup.CustomUniqueId) || saved==null || slot?.LeashPosition==null ||
            !slot.IsActive || slot.SlotId!=saved.SlotId || saved.TechType!=slot.TechType ||
            pickup.Item.ItemId!=saved.SlotId.ToString(CultureInfo.InvariantCulture) ||
            !Matches(saved.TechType,pickup.Item.TechType,packet.IsBreakable) ||
            !(slot.LeashPosition.Distance(player.Position)<=100f)) return false;
        if (packet.IsBreakable) return packet.Entity?.UniqueId==pickup.CustomUniqueId && packet.Entity.TechType==pickup.Item.TechType;
        return player.InventoryItems?.Items?.Exists(i=>i.ItemId==pickup.CustomUniqueId && i.TechType==pickup.Item.TechType)==true;
    }

    [HarmonyPrefix,HarmonyPatch(typeof(EntitySlotSpawnProcessor),nameof(EntitySlotSpawnProcessor.OnExecute))]
    private static void Before(NetworkPacket networkPacket,out string __state) =>
        __state=(networkPacket as EntitySlotProcessArgs)?.WorldPickupItem?.CustomUniqueId;

    [HarmonyPostfix,HarmonyPatch(typeof(EntitySlotSpawnProcessor),nameof(EntitySlotSpawnProcessor.OnExecute))]
    private static void After(AuthorizationProfile profile,NetworkPacket networkPacket,string __state,bool __result)
    {
        if (!__result || !Transport.IsHost || networkPacket is not EntitySlotProcessArgs packet ||
            packet.WorldPickupItem?.Source!=PickupSourceType.EntitySlot ||
            !int.TryParse(packet.WorldPickupItem.Item?.ItemId,NumberStyles.Integer,CultureInfo.InvariantCulture,out int id)) return;
        int extra=Bonus(Runtime.Current,Transport.Playing);
        if(extra==0) return;
        var host=Server.Instance;
        var saved=host.Logices.WorldStreamer.GetSpawnPointById(id);
        var slot=Net.WorldStreamer.GetSlotById(id);
        if(!Eligible(packet,__state,profile,saved,slot)) return;
        var pos=slot.LeashPosition;
        for(int i=0;i<extra;i++)
        {
            // Use the server's own slot coordinates, fresh IDs and empty
            // metadata. Persist each uncollected mineral as a normal world item.
            double angle=i*2.399963;
            var at=new ZeroVector3(pos.X+0.28f*(float)Math.Cos(angle),pos.Y+0.24f+i*0.06f,pos.Z+0.28f*(float)Math.Sin(angle));
            var entity=host.Logices.World.CreateDynamicEntity(Net.Identifier.GenerateUniqueId(),packet.WorldPickupItem.Item.TechType,
                at,new ZeroQuaternion(0,0,0,1),profile.UniqueId,isDeployed:false);
            if(entity!=null) Server.SendPacketToAllClient(new ItemDropArgs { Entity=entity },true);
        }
    }

    // The drill processor itself charges damage, awards ore every 200 health
    // and handles Prawn inventory overflow. Only change the award count.
    [ThreadStatic] private static bool drill;
    [HarmonyPrefix,HarmonyPatch(typeof(ExosuitDrillProcessor),nameof(ExosuitDrillProcessor.OnExecute))]
    private static void Drilling(AuthorizationProfile profile,NetworkPacket networkPacket,out bool __state)
    {
        __state=drill;
        drill=Transport.IsHost && profile?.IsAuthorized==true && profile.IsFullConnected &&
            networkPacket is ExosuitDrillArgs packet && !string.IsNullOrEmpty(packet.UniqueId) &&
            packet.UniqueId==profile.VehicleId && Mineral(packet.DropTechType) && packet.DropPositions?.Count>0;
    }

    [HarmonyFinalizer,HarmonyPatch(typeof(ExosuitDrillProcessor),nameof(ExosuitDrillProcessor.OnExecute))]
    private static void Drilled(bool __state) => drill=__state;

    [HarmonyPostfix,HarmonyPatch(typeof(ExosuitDrillProcessor),nameof(ExosuitDrillProcessor.GetDropAmount))]
    private static void Award(ref byte __result)
    {
        if (drill) __result+=(byte)Bonus(Runtime.Current,Transport.Playing,__result);
    }
}
