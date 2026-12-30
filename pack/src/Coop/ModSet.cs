using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BelowZeroMods;

// This type is also compiled into the offline approval helper. A received set
// is one inert, uncompressed data file until reviewed with the game closed.
internal sealed class ModSet
{
    internal const int Limit = 32 * 1024 * 1024;
    internal const int MaxFiles = 512;
    private const int Format = 0x31535a42;
    // BZS2 adds a single fixed content dependency after the magic. The
    // original BZS1 profile and all its existing approvals stay byte-identical.
    private const int WithArtwork = 0x32535a42;
    internal readonly bool RequiresPistol;
    private static readonly UTF8Encoding Utf8 = new(false,true);
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".dll", ".png", ".jpg", ".jpeg", ".bundle", ".assetbundle", ".json", ".ogg", ".wav", ".bank", ".txt", ".xml" };
    private static readonly Regex Device = new(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal readonly byte[] Bytes, Id;
    internal readonly List<Entry> Files = new();
    internal string Digest => Hex(Id);
    internal sealed class Entry
    {
        internal string Path;
        internal int Start, Size;
    }

    internal static string Hex(byte[] value) => BitConverter.ToString(value).Replace("-","");
    internal static byte[] Hash(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(bytes);
    }

    private static bool Content(string name)
    {
        string baseName = Path.GetFileNameWithoutExtension(name);
        if (name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) return true;
        return Extensions.Contains(Path.GetExtension(name)) &&
            !new[]{"config","settings","options","preferences","secrets","credentials","tokens","save","log","player"}.Any(
                s=>baseName.Equals(s,StringComparison.OrdinalIgnoreCase) || baseName.EndsWith("."+s,StringComparison.OrdinalIgnoreCase));
    }

    private static bool Folder(string name) =>
        !new[]{"config","logs","cache","saves","profiles","backup","patchers","core"}.Contains(name,StringComparer.OrdinalIgnoreCase);

    internal static bool ValidName(string relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.Length > 116 || !Content(relative)) return false;
        string[] parts = relative.Split('/');
        return parts.Length <= 9 && parts.All(p=>p.Length > 0 && p.Length <= 90 && p.Trim()==p &&
            p[0]!='.' && p[p.Length-1]!='.' && !Device.IsMatch(p) &&
            p.All(c=>c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || " _-+.()".Contains(c))) &&
            parts.Take(parts.Length-1).All(Folder);
    }

    internal static void Plain(string path)
    {
        for (var p = new DirectoryInfo(Path.GetFullPath(path)); p != null; p=p.Parent)
        {
            if (!Directory.Exists(p.FullName) && !File.Exists(p.FullName)) continue;
            if ((File.GetAttributes(p.FullName)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Remove the link from the mod sync path.");
        }
    }

    private static IEnumerable<string> Walk(string root, string prefix, int depth)
    {
        if (depth>8) throw new IOException("The co-op plugins folder is nested too deeply.");
        foreach (var item in new DirectoryInfo(root).EnumerateFileSystemInfos())
        {
            if ((item.Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException("Mod sync doesn't follow links.");
            string relative = prefix+item.Name;
            if (item is DirectoryInfo)
            {
                foreach(var child in Walk(item.FullName,relative+"/",depth+1))
                    if (Folder(item.Name) || child.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) yield return child;
            }
            else if (Content(item.Name)) yield return relative;
        }
    }

    internal static ModSet Capture(string folder)
    {
        Plain(folder);
        var paths = Walk(folder,"",0).Take(MaxFiles+1).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
        if (paths.Length>MaxFiles) throw new InvalidDataException("A shared profile can contain up to 512 files.");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream,Utf8,true);
        writer.Write(Format);
        writer.Write(paths.Length);
        foreach (var path in paths)
        {
            if (!ValidName(path)) throw new InvalidDataException("Unsupported path in co-op plugins: "+path);
            using var file = File.OpenRead(Path.Combine(folder,path));
            if (file.Length>Limit || stream.Length+file.Length+path.Length+8>Limit)
                throw new InvalidDataException("A shared profile can use up to 32 MiB.");
            writer.Write(path.Length);
            writer.Write(Utf8.GetBytes(path));
            writer.Write((int)file.Length);
            file.CopyTo(stream);
        }
        return new ModSet(stream.ToArray());
    }

    // Merge reviewed in-memory files with the host's local snapshot. Reuse
    // normal parsing, ordering and size checks, without a second disk scan.
    internal ModSet WithFiles(IReadOnlyDictionary<string,byte[]> extra)
    {
        if(Files.Count+extra.Count>MaxFiles) throw new InvalidDataException("Too many shared files.");
        var entries=Files.ToDictionary(f=>f.Path,StringComparer.OrdinalIgnoreCase);
        using var stream=new MemoryStream();
        using var writer=new BinaryWriter(stream,Utf8,true);
        writer.Write(Format);
        writer.Write(Files.Count+extra.Count);
        foreach(var name in Files.Select(f=>f.Path).Concat(extra.Keys).OrderBy(n=>n,StringComparer.Ordinal))
        {
            if(!ValidName(name)) throw new InvalidDataException("Invalid shared filename.");
            bool local=entries.TryGetValue(name,out var entry);
            int size=local?entry.Size:extra[name].Length;
            if(stream.Length+8+name.Length+size>Limit) throw new InvalidDataException("The shared profile exceeds 32 MiB.");
            writer.Write(name.Length);
            writer.Write(Utf8.GetBytes(name));
            writer.Write(size);
            if(local) writer.Write(Bytes,entry.Start,size);
            else writer.Write(extra[name]);
        }
        var result=new ModSet(stream.ToArray());
        return RequiresPistol ? result.IncludePistol() : result;
    }

    internal ModSet IncludePistol()
    {
        if (RequiresPistol) return this;
        var digest=Encoding.ASCII.GetBytes(PistolArtwork.Digest);
        if (Bytes.Length>Limit-digest.Length) throw new InvalidDataException("A shared profile can use up to 32 MiB.");
        var data=new byte[Bytes.Length+digest.Length];
        BitConverter.GetBytes(WithArtwork).CopyTo(data,0);
        digest.CopyTo(data,4);
        Buffer.BlockCopy(Bytes,4,data,4+digest.Length,Bytes.Length-4);
        return new ModSet(data);
    }

    internal static string PistolCache(string storage) =>
        Path.Combine(storage,"Sync","Assets","TechPistol.bundle");

    internal static byte[] FindPistol(string storage,string game,bool allowCache,out string path)
    {
        foreach (var file in PistolArtwork.Paths(game,Directory.GetParent(storage).FullName))
        {
            try
            {
                var bytes=PistolArtwork.Read(file);
                if (bytes!=null) {path=file; return bytes;}
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
        path=null;
        if (!allowCache) return null;
        string cache=PistolCache(storage);
        Plain(cache);
        var cached=PistolArtwork.Read(cache);
        if (cached!=null) path=cache;
        return cached;
    }

    // Keep larger existing installs usable by matching streamed file hashes
    // when the profile can't fit in a downloadable set. No sharing approval
    // is used for these profiles, even if a stale Share.txt exists.
    internal static ModSet Inspect(string storage,string folder,out byte[] id)
    {
        bool selected=File.Exists(Path.Combine(storage,"Sync","Current.txt"));
        ModSet profile;
        try { profile=Capture(folder); }
        catch(InvalidDataException) when (!selected)
        {
            using var sha=SHA256.Create();
            using var fileHash=SHA256.Create();
            using var stream=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write);
            using var writer=new BinaryWriter(stream,Utf8,true);
            writer.Write("Local BZ plugins");
            foreach(var path in Walk(folder,"",0).OrderBy(n=>n,StringComparer.Ordinal))
            {
                using var file=File.OpenRead(Path.Combine(folder,path));
                writer.Write(path);
                writer.Write(fileHash.ComputeHash(file));
            }
            writer.Flush();
            stream.FlushFinalBlock();
            id=sha.Hash;
            return null;
        }
        // Select the extended digest only on an exact match. An old host
        // approval must never start advertising a newly discovered asset.
        string pointer=selected ? "Current.txt" : "Share.txt";
        if (!selected && GuestOffer.Shared(storage)) profile=profile.IncludePistol();
        else if (File.Exists(Path.Combine(storage,"Sync",pointer)) &&
            !Approved(storage,pointer,profile.Digest) && profile.Bytes.Length<=Limit-PistolArtwork.Digest.Length)
        {
            var extended=profile.IncludePistol();
            if (Approved(storage,pointer,extended.Digest)) profile=extended;
        }
        if(selected && (!Approved(storage,"Current.txt",profile.Digest) ||
            !Approved(storage,Path.Combine("Approved",profile.Digest+".txt"),profile.Digest)))
            throw new InvalidDataException("Host profile changed. Run Use Local BZ Mods.");
        id=profile.Id;
        return profile;
    }

    internal ModSet(byte[] bytes)
    {
        if (bytes==null || bytes.Length<8 || bytes.Length>Limit) throw new InvalidDataException("Invalid mod set size.");
        using var input = new MemoryStream(bytes,false);
        using var reader = new BinaryReader(input,Utf8);
        int format=reader.ReadInt32();
        if (format==WithArtwork)
        {
            if (Utf8.GetString(reader.ReadBytes(PistolArtwork.Digest.Length))!=PistolArtwork.Digest)
                throw new InvalidDataException("Unsupported Tech Pistol artwork. Check the co-op pack version.");
            RequiresPistol=true;
        }
        else if (format!=Format) throw new InvalidDataException("Unrecognized mod set.");
        int count = reader.ReadInt32();
        if (count < 0 || count > MaxFiles) throw new InvalidDataException("Invalid file count.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int dlls=0;
        string previous=null;
        for(int i=0;i<count;++i)
        {
            int length=reader.ReadInt32();
            if(length<1 || length>116) throw new InvalidDataException("Invalid mod path length.");
            string path=Utf8.GetString(reader.ReadBytes(length));
            if (!ValidName(path) || !seen.Add(path) || directories.Contains(path) || string.CompareOrdinal(previous,path)>=0)
                throw new InvalidDataException("Invalid or duplicate mod path.");
            for(int slash=path.IndexOf('/');slash>=0;slash=path.IndexOf('/',slash+1))
            {
                string dir=path.Substring(0,slash);
                if(seen.Contains(dir)) throw new InvalidDataException("Conflicting mod file and folder name.");
                directories.Add(dir);
            }
            previous=path;
            int size=reader.ReadInt32();
            if(size<0 || size>input.Length-input.Position) throw new InvalidDataException("Truncated file.");
            if(path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) && (++dlls>128 || size==0))
                throw new InvalidDataException("Invalid plugin library count or size.");
            Files.Add(new Entry{Path=path,Size=size,Start=(int)input.Position});
            input.Position+=size;
        }
        if(input.Position!=input.Length) throw new InvalidDataException("Unexpected trailing mod data.");
        Bytes=bytes;
        if(Files.Any(f=>string.Equals(f.Path,VortexPolicy.Path,StringComparison.OrdinalIgnoreCase)))
            VortexPolicy.Read(this);
        Id=Hash(bytes);
    }

    internal static string Active(string storage)
    {
        string pointer=Path.Combine(storage,"Sync","Current.txt");
        Plain(pointer);
        if (!File.Exists(pointer)) return Path.Combine(storage,"plugins");
        if (new FileInfo(pointer).Length!=64) throw new IOException("Invalid co-op profile. Choose Use Local BZ Mods.");
        string id=File.ReadAllText(pointer);
        if (!Regex.IsMatch(id,@"\A[A-F0-9]{64}\z")) throw new IOException("Invalid co-op profile. Choose Use Local BZ Mods.");
        string folder=Path.Combine(storage,"Sync","Profiles",id,"plugins");
        Plain(folder);
        if (!Directory.Exists(folder)) throw new IOException("The selected co-op profile is missing.");
        return folder;
    }

    internal static void Write(string path,byte[] bytes)
    {
        Plain(path);
        string directory=Path.GetDirectoryName(path);
        Directory.CreateDirectory(directory);
        // Adding a GUID to an approval's full digest can exceed MAX_PATH.
        // Keep the staging file beside the pointer so replacement stays atomic.
        string temp=Path.Combine(directory,Guid.NewGuid().ToString("N")+".tmp");
        bool created=false;
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;
                file.Write(bytes,0,bytes.Length);
            }
            if (File.Exists(path)) File.Replace(temp,path,null);
            else File.Move(temp,path);
        }
        finally { if (created && File.Exists(temp)) File.Delete(temp); }
    }

    internal static bool Approved(string storage,string name,string id)
    {
        string path=Path.Combine(storage,"Sync",name);
        Plain(path);
        return File.Exists(path) && new FileInfo(path).Length==64 && File.ReadAllText(path)==id;
    }

    internal static ModSet Pending(string storage)
    {
        string path=Path.Combine(storage,"Sync","Pending.bin");
        Plain(path);
        using var input=File.OpenRead(path);
        if(input.Length<8 || input.Length>Limit) throw new InvalidDataException("Invalid host profile size.");
        using var reader=new BinaryReader(input);
        return new ModSet(reader.ReadBytes((int)input.Length));
    }

    internal static void ClearSteamReceipt(string storage)
    {
        string path=Path.Combine(storage,"Sync","SteamPending.txt");
        Plain(path);
        if(File.Exists(path)) File.Delete(path);
    }

    internal void Stage(string storage)
    {
        ClearSteamReceipt(storage);
        Write(Path.Combine(storage,"Sync","Pending.bin"),Bytes);
    }

    internal void ClearPending(string storage)
    {
        string path=Path.Combine(storage,"Sync","Pending.bin");
        if(File.Exists(path) && Pending(storage).Digest==Digest)
        {
            ClearSteamReceipt(storage);
            File.Delete(path);
        }
    }

    // Called only by the offline helper following local approval. A complete
    // immutable copy is built before changing the selected profile.
    private void VerifyFolder(string folder)
    {
        var check=Capture(folder);
        if (RequiresPistol) check=check.IncludePistol();
        if (check.Digest!=Digest) throw new IOException("The cached profile changed. Use local mods.");
    }

    internal void PrepareFiles(string storage,string game=null)
    {
        if (RequiresPistol && FindPistol(storage,game,true,out _)==null)
            throw new InvalidDataException("Missing the approved Tech Pistol model. Try opening BZ MP again.");
        string sync=Path.Combine(storage,"Sync");
        string root=Path.Combine(sync,"Profiles",Digest);
        string folder=Path.Combine(root,"plugins");
        Plain(folder);
        if(!Directory.Exists(folder))
        {
            string stage=Path.Combine(sync,"Profiles","new-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(stage,"plugins"));
            foreach(var entry in Files)
            {
                string to=Path.Combine(stage,"plugins",entry.Path);
                Plain(to);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                using var output=new FileStream(to,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                output.Write(Bytes,entry.Start,entry.Size);
            }
            VerifyFolder(Path.Combine(stage,"plugins"));
            Directory.Move(stage,root);
        }
        VerifyFolder(folder);
    }

    internal void Select(string storage,string game=null)
    {
        PrepareFiles(storage,game);
        string sync=Path.Combine(storage,"Sync");
        Write(Path.Combine(sync,"Approved",Digest+".txt"),Utf8.GetBytes(Digest));
        Write(Path.Combine(sync,"Current.txt"),Utf8.GetBytes(Digest));
    }
}
