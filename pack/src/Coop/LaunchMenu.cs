using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace BelowZeroMods;

// A local, one-use menu selection. Never contains a peer, a save ID, a
// command line or connection details. Steam joins use SteamReturn instead.
internal static class LaunchMenu
{
    internal const string Multiplayer = "multiplayer", Host = "host", Friends = "friends";
    private static bool Valid(string menu) => menu == Multiplayer || menu == Host || menu == Friends;
    private const long Lifetime = TimeSpan.TicksPerSecond * 90;

    private static string PathFor(string storage)
    {
        string file = Path.Combine(storage, "Sync", "PlayMenu.request");
        ModSet.Plain(file);
        return file;
    }

    internal static void Set(string storage, string menu)
    {
        string file = PathFor(storage);
        if (menu == null)
        {
            if (File.Exists(file)) File.Delete(file);
            return;
        }
        if (!Valid(menu)) throw new ArgumentException("Unknown multiplayer menu.");
        ModSet.Write(file, Encoding.ASCII.GetBytes(menu + "|" +
            DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)));
    }

    internal static string Parse(string text, long now)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 32) return null;
        var parts = text.Split('|');
        if (parts.Length != 2 || !Valid(parts[0]) ||
            !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out long issued) ||
            issued <= 0 || issued > now || now - issued >= Lifetime) return null;
        return parts[0];
    }

    internal static string Take(string storage)
    {
        var path = PathFor(storage);
        if (!File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > 32) return null;
            return Parse(File.ReadAllText(path, Encoding.ASCII), DateTime.UtcNow.Ticks);
        }
        finally { File.Delete(path); }
    }
}
