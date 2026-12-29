using System;
using System.IO;
using System.Security.Cryptography;

namespace BelowZeroMods;

// Same allowlist in the game and the offline helper. Only the helper can
// download anything. The host can request this one revision, never a URL.
internal static class PistolArtwork
{
    internal const int Length = 2098337;
    internal const string Digest = "E982A949F7249CE38993FACD6118B64ECC0CB05B1DFBCE3A95D2369A2E63FB3D";

    internal static string[] Paths(string game, string modHome)
    {
        string manual = Path.Combine(modHome, "Assets", "TechPistol");
        if (string.IsNullOrEmpty(game)) return new[] { manual };
        var common = Path.GetFullPath(Path.Combine(game, ".."));
        return new[] { Path.Combine(common, "Subnautica", "BepInEx", "plugins", "TechPistol", "Assets", "TechPistol"), manual };
    }

    internal static byte[] Verified(Stream source)
    {
        var bytes = new byte[Length];
        int offset = 0;
        while (offset < Length)
        {
            int read = source.Read(bytes, offset, Length - offset);
            if (read == 0) return null;
            offset += read;
        }
        if (source.ReadByte() != -1) return null;
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") == Digest ? bytes : null;
    }

    internal static byte[] Read(string path)
    {
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return stream.Length == Length ? Verified(stream) : null;
    }
}
