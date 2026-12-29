using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;

[assembly: AssemblyVersion("3.0.5.0")]
[assembly: AssemblyFileVersion("3.0.5.0")]

internal static class Adapter
{
    const string LauncherHash = "3E7B093CE44BF6D783C044F91653EC17D2554C01394F1EFA225CF8E3FBABBEF0";
    const string HarmonyHash = "E96FC01100B6BBDC094B900EFE47850CF97AA9DF7C6A78CBE723B1DECF5A506A";
    const string ApiHash = "CC3A2C38BDD33A635CE4D6E181B53E29CCB127BAC4BB5CC13D834BB752BCE1F5";

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length != 2 || args[0] != "--launcher") return 2;
        try
        {
            string path = Path.GetFullPath(args[1]);
            Directory.SetCurrentDirectory(Path.GetDirectoryName(path));
            MethodInfo decoder;
            Assembly launcher = Prepare(path, out decoder);
            launcher.EntryPoint.Invoke(null, null);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.GetBaseException().Message);
            return 1;
        }
    }

    static void Verify(Stream input, string expected)
    {
        using (var hash = SHA256.Create())
            if (BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "") != expected)
                throw new InvalidDataException("This adapter requires the original 3.0.5 launcher and dependencies.");
    }

    internal static Assembly Prepare(string path, out MethodInfo decoder, string mpDir = null)
    {
        if (mpDir == null) mpDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ".botbenson", "Subnautica Below Zero", "Game");
        string harmonyPath = Path.GetFullPath(Path.Combine(mpDir, "Dependencies", "0Harmony.dll"));
        using (var exe = File.OpenRead(path))
        using (var library = File.OpenRead(harmonyPath))
        {
            Verify(exe, LauncherHash);
            Verify(library, HarmonyHash);
            var launcher = Assembly.LoadFrom(path);
            if (launcher.Location != path || launcher.EntryPoint.GetParameters().Length != 0 ||
                !launcher.EntryPoint.IsDefined(typeof(STAThreadAttribute), false))
                throw new InvalidDataException("Unexpected launcher entry point.");

            // Load the launcher resource before Costura or a directory probe can choose another API.
            Assembly api;
            using (var resource = launcher.GetManifestResourceStream("costura.subnautica.api.dll.compressed"))
            using (var compressed = new DeflateStream(resource, CompressionMode.Decompress))
            using (var bytes = new MemoryStream())
            {
                compressed.CopyTo(bytes);
                bytes.Position = 0;
                Verify(bytes, ApiHash);
                api = Assembly.Load(bytes.ToArray());
            }
            AppDomain.CurrentDomain.AssemblyResolve += (sender, request) =>
                request.Name == api.FullName ? api : null;
            if (Assembly.Load(api.FullName) != api)
                throw new InvalidDataException("Conflicting launcher API.");
            // Register the original executable's idempotent embedded-library resolver.
            // This also covers the API loaded from bytes before the WinForms entry point.
            launcher.GetType("Costura.AssemblyLoader", true).GetMethod("Attach").Invoke(null, null);
            var harmony = Assembly.LoadFrom(harmonyPath);
            if (harmony.Location != harmonyPath || harmony.GetName().Version != new Version(2, 3, 3, 0))
                throw new InvalidDataException("Unexpected Harmony build.");
            decoder = api.GetType("Subnautica.API.Features.Tools", true)
                         .GetMethod("GZipUncompress", new[] { typeof(string) });
            AppDomain.CurrentDomain.AssemblyResolve += (sender, request) =>
                request.Name == harmony.FullName ? harmony : null;
            Install(decoder, harmony);
            return launcher;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Install(MethodInfo decoder, Assembly library)
    {
        if (typeof(Harmony).Assembly != library) throw new InvalidDataException("Conflicting Harmony library.");
        var patch = new Harmony("bzcoop.launcher.zlib");
        patch.Patch(decoder, prefix: new HarmonyMethod(typeof(Adapter), "Decode"));
    }

    static bool Decode(string __0, ref string __result)
    {
        if (__0 == null || __0.Length > LauncherData.Limit * 2) throw new InvalidDataException("Invalid message size.");
        byte[] bytes = Convert.FromBase64String(__0);
        if (bytes.Length >= 2 && bytes[0] == 31 && bytes[1] == 139) return true;
        __result=LauncherData.ReadZlib(bytes);
        return false;
    }
}
