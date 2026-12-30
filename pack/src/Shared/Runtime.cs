using System;
using System.Collections.Concurrent;
using System.IO;
using HarmonyLib;
using UnityEngine;
#if COOP
using Network = Subnautica.API.Features.Network;
#endif

namespace BelowZeroMods;

internal static class Notices
{
    private static readonly ConcurrentQueue<string> queue = new();
    internal static void Enqueue(string message)
    {
        if (queue.Count < 4) queue.Enqueue(message);
    }

    internal static void Tick()
    {
        if (uGUI.isInitialized && queue.TryDequeue(out var message)) ErrorMessage.AddMessage(message);
    }
}

internal sealed partial class Runtime : MonoBehaviour
{
#if COOP
    private const string Mode = "Coop";
    internal static Rules Current => Transport.IsHost ? local : Transport.Remote;
    private static bool CanEdit => Transport.IsHost || (Subnautica.Client.Core.NetworkClient.Client == null && !Network.IsMultiplayerActive);
#else
    private const string Mode = "Solo";
    internal static Rules Current => local;
    private static bool CanEdit => true;
#endif
    private static volatile Rules local = Rules.Default;
    private static readonly string ConfigPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BelowZeroCoopMods", Mode + ".cfg");
    private static DateTime lastRead;
    private static bool unsaved;
#if COOP
    private static readonly System.Collections.Generic.HashSet<Key> edits=new();
#endif
    private static float nextWrite;
    private float nextCheck;
    private Harmony iconPatch;

    internal static void Enable()
    {
        var harmony = new Harmony("lena.bz." + Mode);
        try
        {
            Load();
            harmony.PatchAll(typeof(Runtime).Assembly);
            Modules.Register();
            Slots.Register();
            var root = new GameObject("Below Zero " + Mode + " mods");
            // SceneCleaner destroys unmarked roots, including DontDestroyOnLoad objects.
            root.AddComponent<SceneCleanerPreserve>();
            DontDestroyOnLoad(root);
            root.AddComponent<Runtime>().iconPatch = harmony;
#if COOP
            // Scene unloads can run OnDestroy without the player exiting.
            Application.quitting -= MultiplayerLifecycle.DetachQuitTargets;
            Application.quitting += MultiplayerLifecycle.DetachQuitTargets;
#endif
            Debug.Log("[BZ Mods] Enabled " + Mode + " 0.14.0");
        }
        catch (Exception e)
        {
#if COOP
            harmony.UnpatchAll(harmony.Id);
#else
            harmony.UnpatchSelf();
#endif
            Debug.LogError("[BZ Mods] Could not initialize. " + e);
            throw;
        }
    }

    private static void Load()
    {
        try
        {
            if (!File.Exists(ConfigPath)) Save();
            var info = new FileInfo(ConfigPath);
            if (!info.Exists || info.LastWriteTimeUtc == lastRead) return;
            lastRead = info.LastWriteTimeUtc;
            var contents = info.Length <= 4096 ? File.ReadAllText(ConfigPath) : null;
            var parsed = contents == null ? null : Rules.Parse(contents);
            if (parsed == null)
            {
                Notices.Enqueue("Invalid mod settings. Your last valid settings are still active.");
                return;
            }
            Set(parsed);
            if (!contents.Contains(nameof(Key.MonitorScreens) + "=")) Save();
        }
        catch (Exception e) { Debug.LogWarning("[BZ Mods] Could not read settings. " + e.Message); }
    }

    private static void Set(Rules next)
    {
        local = next;
#if COOP
        Transport.Publish(next);
#endif
    }

    internal static void Change(Key key, int value)
    {
        if (!CanEdit || local[key] == value || !Rules.Options[(int)key].Accepts(value)) return;
        Set(local.With(key, value));
#if COOP
        edits.Add(key);
#endif
        unsaved = true;
        nextWrite = Time.realtimeSinceStartup + 0.35f;
    }

    private static void Save()
    {
        try
        {
#if COOP
            using var guard=HostRuleFile.Lock(ConfigPath);
            if(edits.Count!=0)
            {
                var merged=HostRuleFile.Merge(HostRuleFile.Read(ConfigPath,out _),local,edits);
                if(local.Serialize()!=merged.Serialize())Set(merged);
            }
            HostRuleFile.Write(ConfigPath,local);
            edits.Clear();
#else
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            var temp = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, local.Serialize());
            if (File.Exists(ConfigPath)) File.Replace(temp, ConfigPath, null);
            else File.Move(temp, ConfigPath);
#endif
            lastRead = File.GetLastWriteTimeUtc(ConfigPath);
            unsaved = false;
        }
        catch (Exception e)
        {
            nextWrite = Time.realtimeSinceStartup + 30;
            Debug.LogWarning("[BZ Mods] Couldn't save settings. " + e.Message);
            Notices.Enqueue("Couldn't save mod settings. Check the config folder.");
        }
    }

    private void OnApplicationQuit()
    {
#if COOP
        SteamJoin.Stop();
        HostRuleFile.Announce(ConfigPath,false);
#endif
        if (unsaved) Save();
    }

#if COOP
    private void OnDestroy() { HostRuleFile.Announce(ConfigPath,false); SteamJoin.Stop(); }
#endif

    private void Update()
    {
        if (iconPatch != null && uGUI.isInitialized)
        {
            var harmony = iconPatch;
            iconPatch = null;
            try { Modules.BindIcons(harmony); }
            catch (Exception e) { Debug.LogWarning("[BZ Mods] Could not load module icons. " + e.Message); }
        }
#if COOP
        Transport.Tick();
        WorkshopIcons.RefreshSession();
        HostRuleFile.Announce(ConfigPath,Transport.IsHost);
        SteamJoin.Tick();
        SteamMenu.Tick();
        CraftAuthority.Refresh(Time.realtimeSinceStartup);
        LockerCraft.Tick();
        MapPolicy.Tick();
#endif
        float now = Time.realtimeSinceStartup;
        if (unsaved && now >= nextWrite) Save();
        if (!unsaved && CanEdit && now >= nextCheck)
        {
            nextCheck = now + 1;
            Load();
        }
        LockerEditor.Tick();
        Menu.Refresh();
        Convenience.Pickup();
        SmallPorts.Tick();
        AutoSort.Tick();
        SortBulk.Tick();
        TechPistol.Tick();
        Notices.Tick();
    }
}
