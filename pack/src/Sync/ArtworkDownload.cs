using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace BelowZeroMods;

// This code runs only in the out-of-game approval tool. The download source
// is a specific commit of the publisher's repository. No server input is
// used in the URL, request headers, cache path, size or expected hash.
internal static class ArtworkDownload
{
    private const string Source = "https://raw.githubusercontent.com/MrPurple6411/My-Subnautica-Mods/d1504763a3631bae73f5031bc50e5c4924532798/TechPistol/Assets/TechPistol";

    private static byte[] Fetch()
    {
        var request = WebRequest.CreateHttp(Source);
        request.UserAgent = "BelowZeroCoopMods/0.13.0";
        request.AllowAutoRedirect = false;
        request.AutomaticDecompression = DecompressionMethods.None;
        request.Timeout = 15000;
        request.ReadWriteTimeout = 15000;
        using var limit = new Timer(_ => request.Abort(),null,45000,Timeout.Infinite);
        using var response = (HttpWebResponse)request.GetResponse();
        if (response.StatusCode != HttpStatusCode.OK ||
            (response.ContentLength != -1 && response.ContentLength != PistolArtwork.Length))
            throw new InvalidDataException("Unexpected Tech Pistol download response.");
        using var stream = response.GetResponseStream();
        return PistolArtwork.Verified(stream) ??
            throw new InvalidDataException("The Tech Pistol download didn't match the approved version.");
    }

    internal static void Ensure(string storage,string game)
    {
        if (ModSet.FindPistol(storage,game,true,out _)!=null) return;
        Console.WriteLine("Getting the original Tech Pistol model and icon from MrPurple6411 on GitHub...");
        var path = ModSet.PistolCache(storage);
        string notice = Path.Combine(Path.GetDirectoryName(path),"TechPistol-NOTICE.txt");
        ModSet.Plain(notice);
        try
        {
            var bytes = Fetch();
            using var license = typeof(ArtworkDownload).Assembly.GetManifestResourceStream("TechPistol-NOTICE.txt");
            using var text = new StreamReader(license);
            ModSet.Write(notice,Encoding.UTF8.GetBytes(text.ReadToEnd()));
            ModSet.Write(path,bytes);
            if (PistolArtwork.Read(path)==null) throw new IOException("The cached file changed.");
            Console.WriteLine("Verified the original Tech Pistol model and icon.");
        }
        catch (Exception e) when (e is IOException || e is WebException || e is InvalidDataException ||
            e is UnauthorizedAccessException || e is ObjectDisposedException)
        {
            throw new IOException("Couldn't prepare the Tech Pistol artwork. "+e.Message+
                " Check your connection and run setup again.");
        }
    }
}
