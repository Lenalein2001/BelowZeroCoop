using System;
using System.IO;
using System.Linq;
using System.Text;

namespace BelowZeroMods;

internal static partial class GuestSetup
{
    // Only the launcher's own derived files may be rebuilt. Never pass a
    // profile choice, permission, custom plugin, settings or save to this path.
    private static byte[] CacheBytes(string path,int bound)
    {
        ModSet.Plain(path);
        if(!File.Exists(path))return null;
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>bound)
            throw new IOException(Path.GetFileName(path)+" is unusually large. Back it up before repairing co-op.");
        using var reader=new BinaryReader(stream);
        var bytes=reader.ReadBytes((int)stream.Length);
        if(bytes.Length!=stream.Length)throw new EndOfStreamException();
        return bytes;
    }

    private static void CheckCacheFile(string path,byte[] expected,int bound)
    {
        var before=CacheBytes(path,bound);
        if(before==null || !before.SequenceEqual(expected))
            throw new IOException("Open your original Below Zero Co-op download to repair "+Path.GetFileName(path)+".");
    }

    private static void CheckLauncherCache(string launcher,byte[] helper)
    {
        var image=GuestBundle.ReadFile(launcher,LauncherRelease.Limit);
        var release=LauncherRelease.Inspect(image);
        if(release==null || release.Version!=LauncherRelease.Current)
            throw new InvalidDataException("This launcher is incomplete or has changed. Get a fresh copy from the pack creator.");
        CheckCacheFile(LauncherRelease.Active(Storage),release.Receipt,4096);
        CheckCacheFile(Path.Combine(Storage,"Sync","Launcher.sha256"),
            Encoding.ASCII.GetBytes(ModSet.Hex(ModSet.Hash(image))),4096);
        string cached=SteamReturn.Launcher(Storage);
        CheckCacheFile(cached,image,LauncherRelease.Limit);
        string dir=Path.GetDirectoryName(cached);
        foreach(string name in Tools)
            CheckCacheFile(Path.Combine(dir,name),GuestBundle.Resource("Guest."+name),4*1024*1024);
        CheckCacheFile(Path.Combine(dir,"BZModSync.exe"),helper,4*1024*1024);
    }

    // A broken receipt previously blocked even a good portable copy at
    // startup. Restore only the release already pinned on this PC. Never run
    // a file found by scanning directories, or infer a version from a name.
    public static void RestoreReceipt(string portable)
    {
        string marker=LauncherRelease.Active(Storage);
        var bytes=CacheBytes(marker,4096);
        if(bytes==null || LauncherRelease.Verify(bytes)!=null)return;
        Program.CheckClosed();
        var pin=GuestOffer.ReadPointer(Storage,"Launcher.sha256");
        if(pin!=null)
        {
            foreach(var file in new[]{portable,SteamReturn.Launcher(Storage),
                LauncherRelease.FileFor(Storage,13000),LauncherRelease.FileFor(Storage,12000)})
            {
                var image=CacheBytes(file,LauncherRelease.Limit);
                if(image==null || ModSet.Hex(ModSet.Hash(image))!=pin)continue;
                var verified=LauncherRelease.Inspect(image);
                if(verified==null)continue;
                using var tx=new Activation();
                tx.RestoreCache(marker,verified.Receipt,bytes);
                tx.Commit();
                return;
            }
        }
        throw new IOException("Couldn't verify the last launcher update. Open the original download for the version you installed.");
    }

    private sealed partial class Activation
    {
        private string repairFolder;
        internal int Repairs {get; private set;}

        internal void RestoreCache(string path,byte[] expected,byte[] before)
        {
            if(before!=null)
            {
                if(before.SequenceEqual(expected))return;
                repairFolder??=Path.Combine(Directory.GetParent(Storage).FullName,"Backups","Repair",Guid.NewGuid().ToString("N"));
                var copy=Path.Combine(repairFolder,Path.GetFileName(path)+".bak");
                GuestBundle.PutOnce(copy,before);
                CheckCacheFile(copy,before,before.Length);
                Repairs++;
            }
            Set(path,expected,before);
            CheckCacheFile(path,expected,expected.Length);
        }

        internal void Tool(string path,byte[] expected) => RestoreCache(path,expected,CacheBytes(path,4*1024*1024));

        internal void SignedCopy(string path,byte[] image)
        {
            var before=CacheBytes(path,LauncherRelease.Limit);
            if(before!=null && before.SequenceEqual(image))return;
            if(LauncherRelease.Inspect(image)==null || LauncherRelease.Inspect(before)!=null)
                throw new IOException("A different signed launcher is already installed. Open your latest download.");
            RestoreCache(path,image,before);
        }

        internal void DerivedPin(string path,string digest)
        {
            var before=CacheBytes(path,4096);
            var expected=Encoding.ASCII.GetBytes(digest);
            // Legitimate version changes use the regular pointer transaction.
            if(before==null || before.Length==64 && before.All(b=>b>='0' && b<='9' || b>='A' && b<='F'))
                Set(path,expected,before);
            else RestoreCache(path,expected,before);
        }
    }
}
