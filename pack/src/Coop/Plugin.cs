using System;
using System.IO;
using Subnautica.API.Enums;
using Subnautica.API.Features;
using UnityEngine;

namespace BelowZeroMods;

public sealed class CoopPlugin : SubnauticaPlugin
{
    public override string Name => "Below Zero co-op mods";
    public override SubnauticaPluginPriority Priority => SubnauticaPluginPriority.Last;
    // Each player installs this client plugin locally. The built-in catalog
    // can only distribute its own server/client entries.
    public override SubnauticaPluginType PluginType => SubnauticaPluginType.Client;
    private static readonly Version Supported = new(3, 0, 5, 0);
    internal static bool SupportedBuild =>
        typeof(SubnauticaPlugin).Assembly.GetName().Version == Supported &&
        typeof(Subnautica.Client.Main).Assembly.GetName().Version == Supported &&
        typeof(Subnautica.Network.Models.Core.NetworkPacket).Assembly.GetName().Version == Supported &&
        typeof(Subnautica.Events.Main).Assembly.GetName().Version == Supported &&
        typeof(Subnautica.Server.Core.Server).Assembly.GetName().Version == Supported;

    public override void OnEnabled()
    {
        if (!SupportedBuild)
        {
            Debug.LogError("[BZ Mods] This build requires BZ Multiplayer 3.0.5.");
            return;
        }
        Runtime.Enable();
        try
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            BepCompatibility.Start(root);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[BZ Mods] Optional BepInEx integration failed. " + e.GetBaseException().Message);
        }
    }
}
