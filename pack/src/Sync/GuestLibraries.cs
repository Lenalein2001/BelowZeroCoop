using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Threading;

namespace BelowZeroMods;

internal static class GuestLibraries
{
    private sealed class Pin
    {
        internal readonly string Path, Digest;
        internal readonly int Size;

        internal Pin(string path, int size, string digest)
        {
            Path = path;
            Size = size;
            Digest = digest;
        }

        internal byte[] Read(Stream stream)
        {
            var bytes = new byte[Size];
            int offset = 0;
            while (offset < Size)
            {
                int count = stream.Read(bytes, offset, Size - offset);
                if (count == 0) return null;
                offset += count;
            }
            return stream.ReadByte() == -1 && ModSet.Hex(ModSet.Hash(bytes)) == Digest ? bytes : null;
        }

        internal byte[] Local(string folder)
        {
            string path = System.IO.Path.Combine(folder, Path);
            ModSet.Plain(path);
            if (!File.Exists(path)) return null;
            using var file = File.OpenRead(path);
            return file.Length == Size ? Read(file) : null;
        }
    }

    private static readonly Pin Pack = new(
        "https://github.com/toebeann/BepInEx.SubnauticaZero/releases/download/v5.4.23-pack.1.10.2/Tobey.s.BepInEx.Pack.for.Subnautica.Below.Zero.zip",
        4585483, "70E93B949466224F7C7E756322AE9FBBA1A8B4278050C69F4E2AA6A1CD30BA2C");
    private static readonly Pin Nautilus = new(
        "https://github.com/SubnauticaModding/Nautilus/releases/download/1.0.0-pre.57/Nautilus_BZ.STABLE_1.0.0.57.zip",
        432393, "9A93446D5B192C8893F2B6EBE1867D7B41AFE301C24D3B3C6784FBD83D13181B");
    private static readonly Pin[] Core =
    {
        new("core/BepInEx.dll", 128512, "19EB836818955E4F86818306AAF2BAAEE989BE566D7DA697F835B429AB585149"),
        new("core/Mono.Cecil.dll", 339456, "7AE470288FFF4A402899C254D0A76CEFEF55877F5C54F96E83C797CC5BB6E2F6"),
        new("core/MonoMod.Utils.dll", 187904, "9D1495F147AC93C4F81F84538C1A326E8F8A6AEFC78D6289D798F3CE1162C5E9")
    };
    private static readonly Pin Plugin = new("plugins/Nautilus/Nautilus.dll", 877056,
        "5F8F2F1621D87BB57FF7DBA098D92190BB89E376EF979B1042FFD7E712DF8154");

    private static byte[] Download(Pin archive)
    {
        for(int attempt=0;;attempt++)
        {
            try {return Fetch(archive);}
            catch(WebException e)
            {
                if(!ReleaseChannel.Transient(e) || attempt!=0)
                    throw new IOException("Couldn't download "+(archive==Pack?"BepInEx":"Nautilus")+" from GitHub. Check your connection and choose Try again.",e);
                Thread.Sleep(750);
            }
        }
    }

    private static byte[] Fetch(Pin archive)
    {
        var uri = new Uri(archive.Path);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var request = WebRequest.CreateHttp(uri);
            request.UserAgent = "BelowZeroCoopMods";
            request.AllowAutoRedirect = false;
            request.Timeout = 40000;
            request.ReadWriteTimeout = 20000;
            using var limit = new Timer(_ => request.Abort(), null, 65000, Timeout.Infinite);
            using var response = (HttpWebResponse)request.GetResponse();
            if (attempt == 0 && response.StatusCode == HttpStatusCode.Found &&
                Uri.TryCreate(response.Headers["Location"], UriKind.Absolute, out var redirect) &&
                redirect.Scheme == Uri.UriSchemeHttps && redirect.IsDefaultPort &&
                redirect.Host == "release-assets.githubusercontent.com" && redirect.UserInfo.Length == 0)
            {
                uri = redirect;
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK ||
                (response.ContentLength != -1 && response.ContentLength != archive.Size)) break;
            using var stream = response.GetResponseStream();
            return archive.Read(stream) ?? throw new InvalidDataException("The download didn't match the approved version.");
        }
        throw new InvalidDataException("GitHub returned an unexpected download.");
    }

    private static void PrepareGroup(string destination, string game, string cache, Pin archive, string prefix, params Pin[] files)
    {
        ZipArchive zip = null;
        try
        {
            foreach (var file in files)
            {
                var bytes = (cache==null?null:file.Local(cache)) ??
                    file.Local(Path.Combine(game, "BepInEx.solo")) ?? file.Local(Path.Combine(game, "BepInEx"));
                if (bytes == null)
                {
                    zip ??= new ZipArchive(new MemoryStream(Download(archive), false), ZipArchiveMode.Read);
                    var entry = zip.GetEntry(prefix + file.Path);
                    if (entry?.Length != file.Size) throw Invalid(file);
                    using var stream = entry.Open();
                    bytes = file.Read(stream) ?? throw Invalid(file);
                }
                ModSet.Write(Path.Combine(destination, file.Path), bytes);
            }
        }
        finally { zip?.Dispose(); }
    }

    private static InvalidDataException Invalid(Pin file) =>
        new InvalidDataException(Path.GetFileName(file.Path) + " is missing or doesn't match the approved version.");

    internal static void Prepare(string destination, string game, bool nautilus,string cache=null)
    {
        PrepareGroup(destination, game, cache, Pack, "BepInEx/", Core);
        if (nautilus) PrepareGroup(destination, game, cache, Nautilus, "", Plugin);
        Verify(destination, nautilus);
    }

    internal static void Verify(string destination, bool nautilus)
    {
        foreach (var file in Core)
            if (file.Local(destination) == null) throw Invalid(file);
        if (nautilus && Plugin.Local(destination) == null) throw Invalid(Plugin);
    }
}
