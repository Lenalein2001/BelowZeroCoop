using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Runtime.CompilerServices;
using HarmonyLib;

internal static class OfflineTest
{
    static string fixture;
    static int requests;

    static bool ReadFixture(ref string __result)
    {
        requests++;
        __result = fixture;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CheckVersion(Assembly api, string reply)
    {
        // Only this test process substitutes a saved response for the HTTP call.
        // Exercise the official version gate and cache writer, with an empty user profile.
        var root = Path.Combine(Path.GetDirectoryName(reply), "launcher", Guid.NewGuid().ToString("N"));
        var paths = api.GetType("Subnautica.API.Features.Paths", true);
        paths.GetMethod("SetCustomAppDataPath").Invoke(null, new object[]{root});
        string cache = (string)paths.GetMethod("GetLauncherApiFilePath").Invoke(null, null);
        if (!cache.StartsWith(root + Path.DirectorySeparatorChar)) throw new Exception("Test profile escaped.");
        Directory.CreateDirectory(Path.GetDirectoryName(cache));
        var settings = api.GetType("Subnautica.API.Features.Settings", true);
        settings.GetProperty("LauncherVersion").SetValue(null, "3.0.5.0");
        fixture = File.ReadAllText(reply);
        var request = api.GetType("Subnautica.API.Features.Request", true).GetMethod("GetContent");
        new Harmony("bzcoop.test.response").Patch(request, prefix: new HarmonyMethod(typeof(OfflineTest), "ReadFixture"));
        var tools = api.GetType("Subnautica.API.Features.Tools", true);
        var status = tools.GetMethod("CheckLauncherVersion").Invoke(null, new object[] { true });
        if (requests != 1 || status.ToString() != "NewVersionNotFound" || !File.Exists(cache) ||
            !(bool)settings.GetMethod("InitializeApiFromCache").Invoke(null, null))
            throw new Exception("Version or cache check failed: " + status);
        Console.WriteLine("PASS original version check, cache write and reload with offline HTTP fixture");
    }

    static void Reject(MethodInfo method, string value)
    {
        try { method.Invoke(null, new object[] { value }); }
        catch (TargetInvocationException e)
        {
            if (e.InnerException is InvalidDataException || e.InnerException is FormatException) return;
            throw;
        }
        throw new Exception("Invalid message accepted.");
    }

    static void Main(string[] args)
    {
        MethodInfo method;
        var launcher = Adapter.Prepare(args[0], out method, args[2]);
        if (launcher.GetType("Subnautica.Multiplayer.Program", true).Assembly != launcher)
            throw new Exception("Launcher type unavailable.");
        Func<string, string> decode = input => (string)method.Invoke(null, new object[] { input });
        const string sample = "eJzLSM3JyQcABiwCFQ==";
        if (decode(sample) != "hello") throw new Exception("Zlib mismatch.");
        using (var stream = new MemoryStream())
        {
            using (var gzip = new GZipStream(stream, CompressionMode.Compress, true))
                gzip.Write(Encoding.UTF8.GetBytes("hello"), 0, 5);
            if (decode(Convert.ToBase64String(stream.ToArray())) != "hello")
                throw new Exception("Gzip mismatch.");
        }
        using (var stream = new MemoryStream())
        {
            stream.WriteByte(120);
            stream.WriteByte(156);
            using (var raw = new DeflateStream(stream, CompressionMode.Compress, true))
                raw.Write(new byte[8388609], 0, 8388609);
            const uint sum = (8388609U % 65521U) * 65536U + 1U;
            for (int shift = 24; shift >= 0; shift -= 8)
                stream.WriteByte((byte)(sum >> shift));
            Reject(method, Convert.ToBase64String(stream.ToArray()));
        }
        Reject(method, "!");
        Reject(method, "");
        Reject(method, "eJzLSM3JyQcABiwCFg==");
        Reject(method, "eJzLSM3JyQcGLAIV");
        Reject(method, "eJzLSM3JyQcAAAYsAhU=");
        Reject(method, new string('A', 16777217));
        Console.WriteLine("PASS embedded decoder, gzip, zlib, malformed input, checksum, truncation, trailing data and input/output limits");
        if (File.Exists(args[1]))
        {
            string json = decode(File.ReadAllText(args[1]));
            if (!json.Contains("3.0.5") || !json.Contains("Response")) throw new Exception("Unexpected API response.");
            Console.WriteLine("PASS cached API response, {0} characters", json.Length);
            CheckVersion(method.DeclaringType.Assembly, args[1]);
        }
    }
}
