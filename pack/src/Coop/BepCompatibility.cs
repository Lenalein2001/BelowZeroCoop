using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

// BZ MP owns startup and Harmony. Only the dedicated co-op folder is scanned.
// The parked solo pack supplies the framework and selected integrations.
internal static class BepCompatibility
{
    private static readonly Dictionary<string, Assembly> libraries = new(StringComparer.OrdinalIgnoreCase);
    private static Assembly framework;
    private static MethodInfo localMap;
    private static GameObject manager;
    internal delegate void Resize(ref Vector2int size);
    internal static Resize ResizeItem { get; private set; }

    internal static void Start(string root)
    {
        string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BelowZeroCoopMods", "BepInEx");
        string parked;
        try { parked=GuestOffer.Runtime(config,root); }
        catch (Exception ex) { ManagedSync.Fail(ex.Message); return; }
        if (!Directory.Exists(parked))
        {
            if (Directory.Exists(Path.Combine(config,"plugins")) &&
                Directory.EnumerateFileSystemEntries(Path.Combine(config,"plugins")).Any())
                ManagedSync.Fail("Install the Below Zero BepInEx pack before using managed plugins.");
            return;
        }
        if (Directory.Exists(Path.Combine(root, "BepInEx")) || File.Exists(Path.Combine(root, "winhttp.dll")) ||
            File.Exists(Path.Combine(root, "doorstop_config.ini")))
            throw new InvalidOperationException("Run BZ Coop with the game and launcher closed.");
        string plugins = Path.Combine(parked, "plugins");
        try
        {
            if (Directory.Exists(Path.Combine(parked,"plugins","SubnauticaMap_BZ")) &&
                !string.Equals(parked,Path.Combine(root,"BepInEx.solo"),StringComparison.OrdinalIgnoreCase))
                GuestOffer.VerifyMap(parked);
            Prepare(root, parked, config);
            Debug.Log("[BZ Mods] Managed BepInEx API 5.4.23.5 ready. Multiplayer owns startup.");
            manager = new GameObject("BZ Multiplayer managed plugins");
            manager.AddComponent<SceneCleanerPreserve>();
            UnityEngine.Object.DontDestroyOnLoad(manager);
            ManagedSync.Start(config, plugins, manager, game:root);
        }
        catch (Exception ex)
        {
            ManagedSync.Fail(ex.GetBaseException().Message);
            return;
        }
        try
        {
            if (BindSizes(plugins)) Debug.Log("[BZ Mods] All Items 1x1 connected to session storage.");
        }
        catch (Exception ex) { Debug.LogWarning("[BZ Mods] Using built-in sizing. " + ex.GetBaseException().Message); }

        var mapDir = Path.Combine(plugins, "SubnauticaMap_BZ");
        if (!File.Exists(Path.Combine(mapDir, "subnauticamap")) || !Directory.Exists(Path.Combine(mapDir, "maps", "default"))) return;
        var map = BindMap(mapDir);
        if (map == null) return;
        var adapter = Path.Combine(mapDir, "SubnauticaMap_BZ_bepinex.dll");
        if (framework != null && manager && File.Exists(adapter))
        {
            try
            {
                var entry = MapEntry(mapDir);
                var plugin = manager.AddComponent(entry);
                var info = AccessTools.Property(entry, "Info").GetValue(plugin);
                var chain = framework.GetType("BepInEx.Bootstrap.Chainloader", true);
                var registry = (IDictionary)AccessTools.Property(chain, "PluginInfos").GetValue(null);
                registry["snbz.subnauticamap.mod"] = info;
                Debug.Log("[BZ Mods] SubnauticaMap BepInEx plugin loaded.");
                return;
            }
            catch (Exception ex) { Debug.LogWarning("[BZ Mods] Map adapter unavailable. " + ex.GetBaseException().Message); }
        }
        StartLocalMap();
    }

    private static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        // The official MP loader loads the pack from bytes. Redirected calls
        // from plugins must resolve to that same instance even without a path.
        if (args.Name == typeof(BepCompatibility).Assembly.FullName) return typeof(BepCompatibility).Assembly;
        if (args.Name == typeof(Harmony).Assembly.FullName) return typeof(Harmony).Assembly;
        // The shipping map adapter targets the previous 5.4 patch release.
        // Restrict unification to this local adapter and its exact reference.
        if (args.Name == "BepInEx, Version=5.4.22.0, Culture=neutral, PublicKeyToken=null" &&
            args.RequestingAssembly?.GetName().Name == "SubnauticaMap_BZ_bepinex") return framework;
        if (libraries.TryGetValue(new AssemblyName(args.Name).Name, out var assembly) &&
            string.Equals(args.Name, assembly.FullName, StringComparison.OrdinalIgnoreCase)) return assembly;
        return null;
    }

    internal static Assembly Prepare(string game, string parked, string config)
    {
        if (framework != null) return framework;
        var core = Path.Combine(parked, "core");
        if (typeof(Harmony).Assembly.GetName().Version != new Version(2, 3, 3, 0))
            throw new InvalidOperationException("Unexpected multiplayer Harmony version.");
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try
        {
            ReadLibrary(core, "Mono.Cecil", "7AE470288FFF4A402899C254D0A76CEFEF55877F5C54F96E83C797CC5BB6E2F6");
            ReadLibrary(core, "MonoMod.Utils", "9D1495F147AC93C4F81F84538C1A326E8F8A6AEFC78D6289D798F3CE1162C5E9");
            var bep = ReadLibrary(core, "BepInEx", "19EB836818955E4F86818306AAF2BAAEE989BE566D7DA697F835B429AB585149");
            var paths = bep.GetType("BepInEx.Paths", true);
            AccessTools.Method(paths, "SetExecutablePath").Invoke(null, new object[] {
                Path.Combine(game, "SubnauticaZero.exe"), config, Path.Combine(game, "SubnauticaZero_Data", "Managed"), null });
            AccessTools.Property(paths, "PluginPath").SetValue(null, Path.Combine(parked, "plugins"));
            AccessTools.Property(paths, "BepInExAssemblyDirectory").SetValue(null, core);
            AccessTools.Property(paths, "BepInExAssemblyPath").SetValue(null, Path.Combine(core, "BepInEx.dll"));
            // Initialize logging and config under LocalAppData without starting Chainloader.
            var registry = AccessTools.Property(bep.GetType("BepInEx.Bootstrap.Chainloader", true), "PluginInfos").GetValue(null);
            if (!(registry is IDictionary)) throw new InvalidOperationException("No BepInEx registry.");
            NautilusAdapter.Configure(game, parked);
            return framework = bep;
        }
        catch
        {
            AppDomain.CurrentDomain.AssemblyResolve -= Resolve;
            throw;
        }
    }

    private static Assembly ReadLibrary(string folder, string name, string hash)
    {
        var path = Path.Combine(folder, name + ".dll");
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
        if (loaded != null)
        {
            if (string.IsNullOrEmpty(loaded.Location) || !Matches(loaded.Location, hash))
                throw new InvalidOperationException("A different " + name + " is already loaded.");
            return libraries[name] = loaded;
        }
        // Load bytes so assembly probing cannot bring in HarmonyX from the solo directory.
        return libraries[name] = Verified(path, hash, false);
    }

    internal static bool Matches(string path, string expected)
    {
        using var file = File.OpenRead(path);
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == expected;
    }

    private static Assembly Verified(string path, string expected, bool useLocation)
    {
        using var guard = File.OpenRead(path);
        if (!Matches(path, expected)) throw new InvalidDataException("Unrecognized " + Path.GetFileName(path));
        var assembly = useLocation ? Assembly.LoadFrom(path) : Assembly.Load(File.ReadAllBytes(path));
        if (useLocation && !string.Equals(Path.GetFullPath(assembly.Location), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A different plugin was already loaded.");
        return assembly;
    }

    internal static bool BindSizes(string plugins)
    {
        var path = Path.Combine(plugins, "AllItems1x1", "AllItems1x1.dll");
        if (!File.Exists(path)) return false;
        // The plugin's Awake calls a HarmonyX-only helper. Bind its actual
        // resizing function behind the session guard instead of running Awake.
        var library = Verified(path, "E5DB58755C10D0896E15EC16ECA2F0A933A43B50748770E3A6238AC2CDB454F6", false);
        var resize = library.GetType("AllItems1x1.Patches.Resizer", true).GetMethod("Postfix");
        ResizeItem = (Resize)Delegate.CreateDelegate(typeof(Resize), resize);
        return true;
    }

    internal static Assembly BindMap(string dir)
    {
        var path = Path.Combine(dir, "SubnauticaMap_BZ.dll");
        if (!File.Exists(path)) return null;
        var map = Verified(path, "4C7244EC3D166C26E22101266F31DC16851B2EB038BB71D3149130ED08DA2B13", true);
        localMap = map.GetType("SubnauticaMap.Mod", true).GetMethod("NitroxLoad", BindingFlags.Public | BindingFlags.Static);
        MapPolicy.Bind(map);
        return map;
    }

    internal static Type MapEntry(string dir)
    {
        var adapter = Verified(Path.Combine(dir, "SubnauticaMap_BZ_bepinex.dll"),
            "BBC2719E1CE6F237F061431F7EC5154BECAB8CBDC7C7595FDC2FD1C3E8ED2112", false);
        var type = adapter.GetType("SubnauticaMap_bepinex.Mod", true);
        if (type.BaseType != framework.GetType("BepInEx.BaseUnityPlugin", true))
            throw new InvalidOperationException("Map plugin uses a different BepInEx runtime.");
        // Use the map's public multiplayer save mode before its idempotent Load.
        new Harmony("lena.bz.map.entry").Patch(AccessTools.Method(type,"Awake"),
            prefix: new HarmonyMethod(typeof(BepCompatibility), nameof(StartLocalMap)));
        return type;
    }

    private static void StartLocalMap() => localMap.Invoke(null, null);
}
