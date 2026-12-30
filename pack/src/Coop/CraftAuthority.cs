using HarmonyLib;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Models.Storage.Construction;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Metadata;
using Metadata = Subnautica.Network.Models.Metadata;

namespace BelowZeroMods;

[HarmonyPatch(typeof(CrafterProcessor), nameof(CrafterProcessor.OnDataReceived))]
internal static class CraftAuthority
{
    // The receive callback runs outside Unity. Snapshot the host's shared
    // blueprints and game-mode flags on the main thread.
    private const int Cost = 1 << 16;
    private static volatile int permissions;
    private static float refreshAfter;

    internal static void Refresh(float now)
    {
        if (!Transport.IsHost || !GameModeManager.HaveGameOptionsSet || !Player.main)
        {
            permissions = 0;
            BatchAuthority.Reset();
            refreshAfter = 0;
            return;
        }
        if (now < refreshAfter) return;
        refreshAfter = now + 0.25f;
        permissions = Flags(GameModeManager.GetOption<bool>(GameOption.CraftingRequiresResources), KnownTech.Contains);
        BatchAuthority.Refresh(now,(permissions & Cost)!=0);
    }

    internal static int Flags(bool paid, System.Func<TechType, bool> known)
    {
        int flags = paid ? Cost : 0;
        foreach (var m in Modules.All)
            if (known(m.Unlock)) flags |= 1 << (m.Id - Modules.Drive1);
        foreach (var entry in Workshop.Entries)
            if (known(entry.Unlock)) flags |= 1 << (entry.Id - Modules.Drive1);
        foreach (var entry in MonitorItems.Entries)
            if (known(entry.Unlock)) flags |= 1 << (entry.Id - Modules.Drive1);
        return flags;
    }

    internal static bool Allowed(Module module, TechType station, Metadata.StorageContainer inventory, int flags) =>
        (flags & (1 << (module.Id - Modules.Drive1))) != 0 && CanMake(module, station, inventory, (flags & Cost) != 0);

    // BZ MP consumes ingredients on the owning client *after* the server
    // broadcasts the craft. Verify its inventory before accepting that request.
    private static bool Prefix(AuthorizationProfile profile, MetadataComponentArgs packet, ConstructionItem construction)
    {
        if (packet?.Component == null || construction == null || profile?.IsAuthorized != true) return false;
        var craft = packet.Component.GetComponent<Metadata.Crafter>();
        if (craft!=null && !BatchAuthority.Accept(profile,packet.UniqueId,construction,craft)) return false;
        var type=craft?.CraftingTechType ?? TechType.None;
        if (Workshop.IsLocker(type) || MonitorItems.IsScreen(type)) return false;
        if (type==Workshop.Pistol && (!profile.IsFullConnected || Runtime.Current?[Key.Pistol]!=1)) return false;
        var module = Modules.Lookup(type) ?? Workshop.Lookup(type);
        if (module == null) return true;
        if (craft.IsOpened || craft.IsPickup || string.IsNullOrEmpty(construction.UniqueId) ||
            packet.UniqueId != construction.UniqueId ||
            !Server.Instance.Logices.Interact.IsBlockedByPlayer(profile.UniqueId, construction.UniqueId) ||
            !Allowed(module, construction.TechType, profile.InventoryItems, permissions)) return false;
        if (BatchAuthority.Copies(craft.CraftingDuration)>1) return true;
        craft.CraftingDuration = construction.TechType==TechType.Fabricator ?
            SurvivalOptions.Duration(Module.CraftSeconds,Runtime.Current) : Module.CraftSeconds;
        craft.CraftingStartTime = 0;
        return true;
    }

    internal static bool CanMake(Module module, TechType station, Metadata.StorageContainer inventory, bool requiresCost)
    {
        if (Workshop.IsLocker(module.Id) || MonitorItems.IsScreen(module.Id) || module.Id==Workshop.Pistol && station!=TechType.Fabricator) return false;
        if (module.Workbench ? station != TechType.Workbench :
            station != TechType.Fabricator && station != TechType.SeaTruckFabricatorModule &&
            station != TechType.BaseUpgradeConsole) return false;
        if (!requiresCost) return true;
        if (inventory?.Items == null) return false;
        foreach (var part in module.Cost)
            if (inventory.GetCount(part.techType) < part.amount) return false;
        return true;
    }

    internal static bool CanBuild(TechType id) => (Workshop.IsLocker(id) || MonitorItems.IsScreen(id)) &&
        (permissions & (1 << (id-Modules.Drive1)))!=0;
}
