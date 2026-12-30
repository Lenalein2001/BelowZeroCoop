using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace BelowZeroMods;

internal static partial class GuestSetup
{
    // Only the installed publisher-signed release and the signed pending
    // release are candidates. Never scan a folder for arbitrary executables.
    private static LauncherRelease ActiveRelease()
    {
        var path=LauncherRelease.Active(Storage);
        ModSet.Plain(path);
        if(!File.Exists(path))return null;
        return LauncherRelease.Verify(GuestBundle.ReadFile(path,LauncherRelease.ReceiptSize))
            ?? throw new InvalidDataException("Couldn't verify the last launcher update. Open your latest copy of Below Zero Co-op.");
    }

    private static FileStream OpenRelease(LauncherRelease expected)
    {
        string path=LauncherRelease.FileFor(Storage,expected.Version);
        ModSet.Plain(path);
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try
        {
            if(!expected.Matches(LauncherRelease.Read(file)) ||
                LauncherRelease.Number(AssemblyName.GetAssemblyName(path).Version)!=expected.Version)
                throw new InvalidDataException("The saved launcher changed. Open your latest copy of Below Zero Co-op.");
            return file;
        }
        catch {file.Dispose(); throw;}
    }

    // The launcher holds this read lock until Windows has opened the image.
    // --check only follows the already active release. It never applies a download.
    private static bool Tried(LauncherRelease release)
    {
        string path=LauncherRelease.Attempt(Storage);
        ModSet.Plain(path);
        return File.Exists(path) && new FileInfo(path).Length==64 && File.ReadAllText(path)==release.Digest;
    }

    public static FileStream NextLauncher(Version running,bool check)
    {
        var current=LauncherRelease.Number(running);
        var active=ActiveRelease();
        if(!check)
        {
            Program.CheckClosed();
            var pending=LauncherRelease.Pending(Storage,out var bytes);
            if(pending!=null && pending.Version>current && pending.Version>(active?.Version??0) && !Tried(pending))
            {
                // If this process or the new one dies before setup commits,
                // the next launch can use the last working signed release.
                ModSet.Write(LauncherRelease.Attempt(Storage),Encoding.ASCII.GetBytes(pending.Digest));
                var copy=LauncherRelease.FileFor(Storage,pending.Version);
                using var repair=new Activation();
                repair.SignedCopy(copy,bytes);
                var next=OpenRelease(pending);
                repair.Commit();
                return next;
            }
        }
        return active!=null && active.Version>current?OpenRelease(active):null;
    }

    // Only the three publisher-signed private builds may be replaced
    // without a version bump. Never move between them or back to one.
    private static bool TestDigest(string digest) => digest is
        "22E12CFA2CCE721B987FF0CE0D1A3AD4EE1CEF0333DD58AB2B0E4A44E41C3837" or
        "3323BF5343C32BBE35130D6ED9BE945A967A26BA9694D7CEA419C1715C241A1D" or
        "6B548FB149415DA0732BB30D27CE02A13B60AFCB91D41ED0DEEC0CED6374389C";

    private static bool PreviousTest(LauncherRelease active, LauncherRelease release) =>
        active?.Version == 14000 && release?.Version == 14000 &&
        TestDigest(active.Digest) && !TestDigest(release.Digest);

    public static void VerifyLauncher(string path)
    {
        var release=LauncherRelease.Inspect(GuestBundle.ReadFile(path,LauncherRelease.Limit));
        if(release==null || release.Version!=LauncherRelease.Current)
            throw new InvalidDataException("This launcher is incomplete or has changed. Get a fresh copy from the pack creator.");
        var active=ActiveRelease();
        if(active!=null && (active.Version>release.Version ||
            (active.Version==release.Version && active.Digest!=release.Digest && !PreviousTest(active,release))))
            throw new InvalidDataException("Another release is already installed. Open your latest copy of Below Zero Co-op.");
    }

    public static bool PreviousLauncher(string path)
    {
        // Only a signed older launcher in our own exact cache location.
        var parent=Directory.GetParent(Storage).FullName;
        var shared=Path.Combine(parent,"Shared");
        if(!path.StartsWith(shared+"\\",StringComparison.OrdinalIgnoreCase) || !File.Exists(path))return false;
        var release=LauncherRelease.Inspect(GuestBundle.ReadFile(path,LauncherRelease.Limit));
        return release!=null && release.Version<LauncherRelease.Current &&
            string.Equals(path,LauncherRelease.FileFor(Storage,release.Version),StringComparison.OrdinalIgnoreCase);
    }

    private static void CacheLauncher(Activation activation,string path)
    {
        byte[] image=GuestBundle.ReadFile(path,LauncherRelease.Limit);
        var release=LauncherRelease.Inspect(image);
        if(release==null || release.Version!=LauncherRelease.Current)
            throw new InvalidDataException("The local launcher failed verification.");
        var predecessor=ActiveRelease();
        string cached=SteamReturn.Launcher(Storage);
        if(PreviousTest(predecessor,release))
        {
            // Validate both the active receipt and the exact installed bytes.
            byte[] previous=CacheBytes(cached,LauncherRelease.Limit);
            if(!predecessor.Matches(previous))
                throw new IOException("The installed test launcher changed. Repair it with your previous download first.");
            activation.RestoreCache(cached,image,previous);
        }
        else activation.SignedCopy(cached,image);
        using var locked=OpenRelease(release);
        string digest=ModSet.Hex(ModSet.Hash(image));
        string marker=LauncherRelease.Active(Storage);
        string pin=Path.Combine(Storage,"Sync","Launcher.sha256");
        var old=ActiveRelease();
        if(old!=null && (old.Version>release.Version || old.Version==release.Version && old.Digest!=release.Digest && !PreviousTest(old,release)))
            throw new IOException("A newer or different launcher was already activated.");
        // Share the profile transaction. If the launcher pin, receipt, game
        // switch or runtime fails, all previously active pointers are restored.
        activation.DerivedPin(pin,digest);
        if(old==null || !old.Receipt.SequenceEqual(release.Receipt))
            activation.Set(marker,release.Receipt,old?.Receipt);
    }

    private static string FinishUpdate()
    {
        try
        {
            var staged=LauncherRelease.Pending(Storage,out _);
            if(staged!=null && staged.Version>LauncherRelease.Current && Tried(staged))
                return "The update didn't finish. You're using your previous version. Choose Join Game in Steam to try again.";
            if(staged!=null && staged.Version<=LauncherRelease.Current)
            {
                File.Delete(LauncherRelease.Staged(Storage));
                string path=LauncherRelease.Attempt(Storage);
                ModSet.Plain(path);
                if(File.Exists(path))File.Delete(path);
            }
            if(staged==null && File.Exists(LauncherRelease.Staged(Storage)))
                return "The downloaded update didn't pass verification. Choose Join Game in Steam to download it again.";
        }
        catch(IOException) {return "Your launcher is ready. Windows couldn't clear the old update files.";}
        catch(UnauthorizedAccessException) {return "Your launcher is ready. Windows couldn't clear the old update files.";}
        return null;
    }
}
