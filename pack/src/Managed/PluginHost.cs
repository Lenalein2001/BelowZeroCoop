using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Mono.Cecil;
using UnityEngine;

namespace BelowZeroManaged;

// This assembly is embedded. The MP loader can enumerate the main plugin even
// on machines without a BepInEx installation.
public static class PluginHost
{
    internal const string NautilusId = "com.snmodding.nautilus";
    private const string NautilusHash = "5F8F2F1621D87BB57FF7DBA098D92190BB89E376EF979B1042FFD7E712DF8154";
    private static readonly HashSet<string> BuiltIn = new(StringComparer.OrdinalIgnoreCase) {
        "lena.bz.solo", "snbz.easycraft.mod", "snbz.subnauticamap.mod",
        "com.mroshaw.seatruckspeedmodbz", "AllItems1x1" };
    private sealed class Library
    {
        internal string Path, Name, Hash;
        internal Assembly Loaded;
    }
    private sealed class Entry
    {
        internal PluginInfo Info;
        internal string Class;
        internal Library File;
        internal string Id => Info.Metadata.GUID;
    }
    private static readonly Dictionary<string,Library> files = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SortedDictionary<string,Entry> entries = new(StringComparer.Ordinal);
    private static readonly HashSet<string> loaded = new(StringComparer.Ordinal);
    private static Func<byte[],string,Assembly> adapt;
    private static Func<string,Assembly> loadNautilus;
    private static readonly object gate = new();
    private static bool started;
    private static readonly List<BaseUnityPlugin> Plugins =
        (List<BaseUnityPlugin>)AccessTools.Field(typeof(Chainloader), "_plugins").GetValue(null);

    private static string Digest(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    private static IEnumerable<string> Dlls(string root, int depth = 0)
    {
        if (depth > 8 || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Use ordinary folders for co-op plugins.");
        foreach (var path in Directory.GetFiles(root,"*.dll").OrderBy(p => p,StringComparer.OrdinalIgnoreCase))
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("A linked co-op DLL needs review.");
            yield return path;
        }
        foreach (var sub in Directory.GetDirectories(root).OrderBy(p => p,StringComparer.OrdinalIgnoreCase))
            foreach (var path in Dlls(sub,depth+1)) yield return path;
    }

    private static byte[] Read(string path)
    {
        if (new FileInfo(path).Length > 64 * 1024 * 1024)
            throw new InvalidDataException("Managed DLL exceeds 64 MiB: " + Path.GetFileName(path));
        return File.ReadAllBytes(path);
    }

    private static void Scan(string path, DefaultAssemblyResolver resolver, bool isNautilus)
    {
        var bytes = Read(path);
        using var module = ModuleDefinition.ReadModule(new MemoryStream(bytes), new ReaderParameters { AssemblyResolver=resolver });
        string name = module.Assembly.Name.Name;
        var file = new Library { Path=path, Name=name, Hash=Digest(bytes) };
        if (isNautilus && file.Hash != NautilusHash) throw new InvalidDataException("Use Nautilus BZ 1.0.0-pre.57.");
        if (files.ContainsKey(name) || AppDomain.CurrentDomain.GetAssemblies().Any(a =>
            string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase)) ||
            (!isNautilus && name == "Nautilus") || name == "0Harmony" || name.StartsWith("BepInEx", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("MonoMod.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Subnautica.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Assembly-CSharp", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Duplicate or reserved assembly " + name + ". Keep only the plugin and its own dependencies.");
        files.Add(name,file);
        var bep = module.AssemblyReferences.FirstOrDefault(r => r.Name == "BepInEx");
        if (bep == null) return; // Local helper libraries are loaded only when requested.
        if (bep.Version.Major != 5 || bep.Version > typeof(BaseUnityPlugin).Assembly.GetName().Version)
            throw new InvalidDataException(name + " targets a different BepInEx version.");
        foreach (var type in module.GetTypes().Where(t => t.CustomAttributes.Any(a => a.AttributeType.FullName == "BepInEx.BepInPlugin")))
        {
            var info = Chainloader.ToPluginInfo(type) ?? throw new InvalidDataException("Invalid BepInEx entry " + type.FullName);
            string id = info.Metadata.GUID;
            if (BuiltIn.Contains(id) || (id == NautilusId) != isNautilus || entries.ContainsKey(id) || Chainloader.PluginInfos.ContainsKey(id))
                throw new InvalidDataException("Duplicate or built-in plugin " + id + ". Remove its extra copy from co-op plugins.");
            if (info.Processes.Any() && !info.Processes.Any(p =>
                string.Equals(Path.GetFileNameWithoutExtension(p.ProcessName),"SubnauticaZero",StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.ProcessName,"Subnautica Below Zero",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException(id + " does not target Below Zero.");
            AccessTools.Property(typeof(PluginInfo),"Location").SetValue(info,path);
            entries.Add(id,new Entry { File=file, Info=info, Class=type.FullName.Replace('/','+') });
        }
    }

    private static List<Entry> Ordered()
    {
        var remaining = new List<Entry>(entries.Values);
        var result = new List<Entry>();
        foreach (var entry in remaining)
        {
            foreach (var incompatibility in entry.Info.Incompatibilities)
                if (entries.ContainsKey(incompatibility.IncompatibilityGUID) || Chainloader.PluginInfos.ContainsKey(incompatibility.IncompatibilityGUID))
                    throw new InvalidDataException(entry.Id + " conflicts with " + incompatibility.IncompatibilityGUID);
            foreach (var dep in entry.Info.Dependencies)
            {
                if ((dep.Flags & BepInDependency.DependencyFlags.HardDependency) == 0) continue;
                if (!entries.TryGetValue(dep.DependencyGUID, out var required) || required.Info.Metadata.Version < dep.MinimumVersion)
                    throw new InvalidDataException(entry.Id + " needs " + dep.DependencyGUID + " " + dep.MinimumVersion);
            }
        }
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(e => !e.Info.Dependencies.Any(d => remaining.Any(r => r.Id == d.DependencyGUID)))
                .OrderByDescending(e => e.Id == NautilusId).FirstOrDefault();
            // Soft cycles may be broken, but never reorder a hard dependency.
            ready ??= remaining.FirstOrDefault(e => !e.Info.Dependencies.Any(d =>
                (d.Flags & BepInDependency.DependencyFlags.HardDependency) != 0 && remaining.Any(r => r.Id == d.DependencyGUID)));
            if (ready == null) throw new InvalidDataException("Circular plugin dependencies.");
            result.Add(ready);
            remaining.Remove(ready);
        }
        return result;
    }

    private static Assembly Load(Library file)
    {
        lock (gate)
        {
            if (file.Loaded != null) return file.Loaded;
            var bytes = Read(file.Path);
            if (Digest(bytes) != file.Hash) throw new IOException("Plugin changed while loading " + file.Name);
            return file.Loaded = file.Name == "Nautilus" ? loadNautilus(file.Path) : adapt(bytes,file.Path);
        }
    }

    private static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        var requested = new AssemblyName(args.Name);
        if (requested.Name == "BepInEx" && requested.Version?.Major == 5) return typeof(BaseUnityPlugin).Assembly;
        if (requested.Name == "0Harmony" && requested.Version?.Major == 2) return typeof(Harmony).Assembly;
        return files.TryGetValue(requested.Name,out var file) ? Load(file) : null;
    }

    // Only the test harness provides a non-Unity factory. Its objects never enter the game.
    public static byte[] Start(string folder, string nautilus, GameObject manager,
        Func<string,Assembly> bootstrap, Func<byte[],string,Assembly> translate, Action<string> log,
        Func<Type,object> factory, Action<string> addSearchDirectory)
    {
        // Mono can reuse the same embedded assembly after a rejected scan.
        // Discard metadata from a failed preflight but never start a second loader.
        if (started) throw new InvalidOperationException("The co-op plugins are already running.");
        files.Clear();
        entries.Clear();
        loadNautilus = bootstrap;
        adapt = translate;
        Directory.CreateDirectory(folder);
        var dlls = Dlls(folder).Take(129).ToArray();
        if (dlls.Length > 128) throw new InvalidDataException("The co-op folder has more than 128 assemblies.");
        AccessTools.Property(typeof(Paths),"PluginPath").SetValue(null,folder);
        using var resolver = new DefaultAssemblyResolver();
        foreach (var dir in new[] { Paths.BepInExAssemblyDirectory, Paths.ManagedPath, folder, Path.GetDirectoryName(nautilus) }
            .Concat(dlls.Select(Path.GetDirectoryName)).Distinct()) resolver.AddSearchDirectory(dir);
        if (File.Exists(nautilus)) Scan(nautilus,resolver,true);
        foreach (var path in dlls) Scan(path,resolver,false);
        var plan = Ordered();
        foreach (var dir in dlls.Select(Path.GetDirectoryName).Distinct()) addSearchDirectory(dir);
        if (dlls.Length > 0 && plan.All(e => e.Id == NautilusId))
            throw new InvalidDataException("No BepInEx 5 plugin found in the co-op folder.");
        if (!ReferenceEquals(manager,null))
        {
            AccessTools.Property(typeof(Chainloader),"ManagerObject").SetValue(null,manager);
            AccessTools.Method(typeof(ThreadingHelper),"Initialize")?.Invoke(null,null);
        }
        started = true;
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        // Preflight assembly references and entry types before any plugin Awake can run.
        foreach (var entry in plan)
        {
            var type = Load(entry.File).GetType(entry.Class,true);
            if (!typeof(BaseUnityPlugin).IsAssignableFrom(type)) throw new TypeLoadException(entry.Class);
        }
        var schema = new StringBuilder("bz-managed-v1\n");
        foreach (var file in files.Values.OrderBy(x => x.Name,StringComparer.Ordinal))
            schema.Append(file.Name).Append('=').AppendLine(file.Hash);
        foreach (var entry in plan)
        {
            var info = entry.Info;
            var type = entry.File.Loaded.GetType(entry.Class,true);
            Chainloader.PluginInfos.Add(entry.Id,info);
            try
            {
                var plugin = factory == null ? (BaseUnityPlugin)manager.AddComponent(type) : (BaseUnityPlugin)factory(type);
                if (ReferenceEquals(plugin,null) || plugin.Config == null) throw new InvalidOperationException("Plugin failed to initialize.");
                AccessTools.Property(typeof(PluginInfo),"Instance").SetValue(info,plugin);
                Plugins.Add(plugin);
                loaded.Add(entry.Id);
                if (entry.Id != NautilusId) Settings.AddBep(entry.Id,plugin.Config);
                log("Loaded " + entry.Id + " " + info.Metadata.Version);
            }
            catch
            {
                Chainloader.PluginInfos.Remove(entry.Id);
                throw;
            }
        }
        if (loaded.Contains(NautilusId)) Settings.AddNautilus(entries[NautilusId].File.Loaded);
        Settings.Freeze(schema,log);
        if (files.Count == 0) return new byte[32];
        using var sha = SHA256.Create();
        return sha.ComputeHash(Encoding.UTF8.GetBytes(schema.ToString()));
    }

    public static byte[] ReadValues() => Settings.ReadValues();
    public static bool ValidFrame(byte[] bytes) => Settings.ValidFrame(bytes);
    public static void ApplyValues(byte[] bytes) => Settings.ApplyValues(bytes);
    public static void PollFiles() => Settings.PollFiles();
}
