using System;
using System.Collections.Concurrent;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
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

internal sealed class Runtime : MonoBehaviour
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
            Debug.Log("[BZ Mods] Enabled " + Mode + " 0.13.0");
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
            if (!contents.Contains(nameof(Key.SteamJoin) + "=")) Save();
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
        unsaved = true;
        nextWrite = Time.realtimeSinceStartup + 0.35f;
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            var temp = ConfigPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, local.Serialize());
            if (File.Exists(ConfigPath)) File.Replace(temp, ConfigPath, null);
            else File.Move(temp, ConfigPath);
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
#endif
        if (unsaved) Save();
    }

#if COOP
    private void OnDestroy() => SteamJoin.Stop();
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
        SteamJoin.Tick();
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

    [HarmonyPatch(typeof(uGUI_OptionsPanel), "AddTabs")]
    private static class Menu
    {
        private static readonly Selectable[] controls = new Selectable[Rules.Options.Length];
        private static Rules displayed;
        private static bool wasEditor;
        private static bool updating;

        [HarmonyPostfix]
        private static void Postfix(uGUI_OptionsPanel __instance)
        {
            Array.Clear(controls, 0, controls.Length);
            var view = CanEdit ? local : Current;
            int tab = __instance.AddTab("BZ Mods");
            if (view == null)
            {
                __instance.AddHeading(tab, "Waiting for host settings");
                return;
            }
            __instance.AddHeading(tab, CanEdit ? "Vehicle upgrades" : "Vehicle upgrades set by the host");
            foreach (Key key in Rules.MenuOrder)
            {
                int i=(int)key;
#if !COOP
                if (key >= Key.Range && key < Key.QuickStore) continue;
                if (key == Key.Resources || key == Key.ResourceCap || key == Key.LockerEdits || key == Key.SteamJoin) continue;
#else
                if (key == Key.SteamJoin) __instance.AddHeading(tab, "Joining a game");
                if (key == Key.Fog) __instance.AddHeading(tab, "Multiplayer map");
#endif
                if (key == Key.Labels) __instance.AddHeading(tab, "Convenience");
                if (key == Key.AutoSort) __instance.AddHeading(tab, "Sorting and bulk crafting");
                if (key == Key.SorterColumns) __instance.AddHeading(tab, "Grid size for new lockers");
                if (key == Key.Attach) __instance.AddHeading(tab, "Building");
                if (key == Key.Pistol) __instance.AddHeading(tab, "Tech Pistol");
                if (key == Key.FoodLoss) __instance.AddHeading(tab, "Survival");
                if (key == Key.ResourceRolls) __instance.AddHeading(tab, "Resource spawns");
                if (key == Key.GlideSpeed) __instance.AddHeading(tab, "Movement and tools");
                Option opt = Rules.Options[i];
                if (opt.Max == 1)
                {
                    controls[i] = __instance.AddToggleOption(tab, opt.Label, view[key] != 0,
                        v => { if (!updating) Change(key, v ? 1 : 0); },
                        key == Key.SteamJoin ? "While hosting, show Join Game to Steam friends. Turning this off keeps current players connected." :
                        key == Key.Labels ? "Hold Left Ctrl to edit a regular locker label." :
                        key == Key.Pickup ? "P picks up one loose item within 3 m." :
                        key == Key.QuickStore ? "Open a locker and press B to add matching resources." :
                        key == Key.AutoSort ? "Open a sorting locker and press F4 to customize it." :
                        key == Key.RouteCargo ? "When off, cargo stays in the dock unloader." :
                        key == Key.SortSigns ? "Use SORT and +Ore on regular wall lockers." :
                        key == Key.Unload ? "Build a dock unloader near a moonpool or Seatruck dock." :
                        key == Key.Attach ? "Press T to toggle attachment while placing furniture." :
                        key == Key.BuildFree ? "Press G while placing furniture. This can cause clipping." :
                        key == Key.BuildLock ? "Press F to hold or release the preview." : null);
                }
                else
                {
                    var obj = __instance.AddSliderOption(tab, opt.Label, view[key], opt.Min, opt.Max, opt.Default, opt.Step,
                        v => { if (!updating) Change(key, Mathf.RoundToInt(v)); },
                        SliderLabelMode.Int, "0", key == Key.Range ? "Set to 0 to use only your inventory." :
                        key == Key.Cruise ? "Applies without a drive. Only the faster setting takes effect." :
                        key == Key.ResourceRolls ? "Affects new resource slots when the world generates." :
                        key == Key.Bulk ? "Use the mouse wheel over a recipe or Shift-click for the maximum." : null);
                    controls[i] = obj.GetComponentInChildren<uGUI_SnappingSlider>();
                }
                if (controls[i]) controls[i].interactable = CanEdit;
            }
            displayed = view;
            wasEditor = CanEdit;
        }

        internal static void Refresh()
        {
            if (!controls[0]) return;
            bool edit = CanEdit;
            Rules view = edit ? local : Current;
            if (view == null || (view == displayed && wasEditor == edit)) return;
            updating = true;
            try
            {
                for (int i = 0; i < controls.Length; ++i)
                {
                    var control = controls[i];
                    if (!control) continue;
                    control.interactable = edit;
                    if (control is Slider slider) slider.value = view[(Key)i];
                    if (control is Toggle toggle) toggle.isOn = view[(Key)i] != 0;
                }
                displayed = view;
                wasEditor = edit;
            }
            finally { updating = false; }
        }
    }
}
