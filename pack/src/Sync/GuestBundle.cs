using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace BelowZeroMods;

// BZJ1 is a fixed table. Only ModSet can contain relative plugin paths,
// including when the transfer arrived in a file instead of over LiteNetLib.
internal sealed class GuestBundle
{
    internal const string PluginName="BelowZeroCoopMods.dll";
    internal const string MapCredit="Map 1.3.0 by newman55 for Below Zero. https://www.nexusmods.com/subnauticabelowzero/mods/15";
    internal const string Helper="Join BZ Mods.exe";
    internal static string Executable => typeof(GuestBundle).Assembly.Location;
    internal static string MpDir => Path.Combine(Environment.GetEnvironmentVariable("APPDATA") ??
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),".botbenson","Subnautica Below Zero","Game");
    internal static string Plugin => Path.Combine(MpDir,"Plugins",PluginName);
    private static string Pin(string name) => Encoding.UTF8.GetString(Resource(name)).Trim('\uFEFF',' ','\r','\n');
    private static readonly string CorePin=Pin("GuestCorePin");
    private static readonly string ReadoutsPin=Pin("GuestReadoutsPin");
    private const int CoreLimit=4*1024*1024;
    internal readonly GuestOffer Offer;
    internal readonly ModSet Profile;
    internal readonly byte[] Core;
    internal readonly bool Nautilus, Map;
    internal readonly Dictionary<string,byte[]> Maps=new();

    internal static byte[] Resource(string name)
    {
        using var stream=typeof(GuestBundle).Assembly.GetManifestResourceStream(name) ??
            throw new InvalidDataException("This join helper is incomplete. Ask the host for another copy.");
        using var buffer=new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static Guid? verifiedModule;
    private static Guid VerifyCore(byte[] core)
    {
        // Match the exact build known to this helper, before even reading metadata.
        if (ModSet.Hex(ModSet.Hash(core))!=CorePin)
            throw new InvalidDataException("The base pack and join helper are from different builds. Use the host's current helper.");
        // The build step reads its own output back. Framework disallows loading
        // a second byte array for the same assembly in a reflection-only context.
        // Cache metadata only after checking the exact core pin on every call.
        return verifiedModule??=Assembly.ReflectionOnlyLoad(core).ManifestModule.ModuleVersionId;
    }

    internal static byte[] ReadFile(string path,int limit)
    {
        ModSet.Plain(path);
        using var file=File.OpenRead(path);
        if (file.Length<1 || file.Length>limit) throw new InvalidDataException("Unexpected file size for "+Path.GetFileName(path));
        using var reader=new BinaryReader(file);
        return Exact(reader,(int)file.Length,limit);
    }

    private static byte[] Exact(BinaryReader reader,int length,int limit)
    {
        if(length<=0 || length>limit) throw new InvalidDataException("Invalid guest pack length.");
        byte[] bytes=reader.ReadBytes(length);
        if(bytes.Length!=length) throw new InvalidDataException("Incomplete guest pack.");
        return bytes;
    }

    internal static GuestOffer Create(string storage,string game,ModSet set)
    {
        string runtime=GuestOffer.Runtime(storage,game);
        var plugins=Path.Combine(runtime,"plugins");
        bool naut=File.Exists(Path.Combine(plugins,"Nautilus","Nautilus.dll"));
        GuestLibraries.Verify(runtime,naut);
        string map=Path.Combine(plugins,"SubnauticaMap_BZ");
        bool withMap=File.Exists(Path.Combine(map,"SubnauticaMap_BZ.dll"));
        if (withMap) GuestOffer.VerifyMap(runtime);
        var core=ReadFile(Plugin,CoreLimit);
        var module=VerifyCore(core);
        Console.WriteLine("Guests get the co-op base pack. Setup checks BepInEx libraries"+(naut?" and Nautilus.":"."));
        if (withMap) Console.WriteLine("Includes "+MapCredit);
        if (StandardProfile(set,naut))
            Console.WriteLine("Guests can approve the standard ZIP without a setup code.");
        var offer=Encode(core,module,set,naut,withMap,entry=>{
            var bytes=ReadFile(Path.Combine(map,entry.Name),entry.Size);
            if(bytes.Length!=entry.Size || ModSet.Hex(ModSet.Hash(bytes))!=entry.Hash)
                throw new InvalidDataException("Map changed. Close BZ and try sharing again.");
            return bytes;
        });
        Console.WriteLine("Guest pack SHA-256  "+offer.Digest);
        return offer;
    }

    private static GuestOffer Encode(byte[] core,Guid module,ModSet set,bool naut,bool withMap,
        Func<(string Name,int Size,string Hash),byte[]> mapFile)
    {
        using var output=new MemoryStream();
        using var writer=new BinaryWriter(output,Encoding.UTF8,true);
        writer.Write(GuestOffer.Format);
        writer.Write(set.Id);
        writer.Write(module.ToByteArray());
        writer.Write((byte)((naut?1:0)|(withMap?2:0)));
        using(var compressed=new DeflateStream(output,CompressionLevel.Optimal,true))
        using(var data=new BinaryWriter(compressed))
        {
            data.Write(core.Length);
            data.Write(core);
            data.Write(set.Bytes.Length);
            data.Write(set.Bytes);
            if(withMap) foreach(var entry in GuestOffer.MapFiles) data.Write(mapFile(entry));
        }
        return new GuestOffer(output.ToArray());
    }

    internal static bool StandardProfile(ModSet set,bool naut)
    {
        if(set.Files.Count==0) return true;
        if(!naut || set.Files.Count!=1) return false;
        var entry=set.Files[0];
        if(entry.Path!="BelowZeroReadouts/BelowZeroReadouts.dll") return false;
        using var hash=System.Security.Cryptography.SHA256.Create();
        return ModSet.Hex(hash.ComputeHash(set.Bytes,entry.Start,entry.Size))==ReadoutsPin;
    }

    // This check is for a trusted helper beside a local pack only. The reader
    // below has already pinned the base, map and optional artwork identifier.
    // DeflateStream can consume bytes past the compressed end. Require the exact
    // writer output too, so no extra bytes ride along on the code-free path.
    internal bool IsStandard()
    {
        if (!StandardProfile(Profile,Nautilus)) return false;
        var canonical=Encode(Core,Module,Profile,Nautilus,Map,entry=>Maps[entry.Name]);
        if(!canonical.Id.SequenceEqual(Offer.Id))
            throw new InvalidDataException("The guest pack doesn't match the standard ZIP. Extract a fresh copy.");
        return true;
    }

    private readonly Guid Module;

    internal GuestBundle(GuestOffer offer)
    {
        Offer=offer;
        using var stream=new MemoryStream(offer.Bytes,false);
        using var header=new BinaryReader(stream);
        if(header.ReadInt32()!=GuestOffer.Format) throw new InvalidDataException("Unsupported guest pack.");
        byte[] id=header.ReadBytes(32);
        Module=new Guid(header.ReadBytes(16));
        int flags=header.ReadByte();
        if (flags>3) throw new InvalidDataException("Unknown guest pack requirements.");
        Nautilus=(flags&1)!=0;
        Map=(flags&2)!=0;
        using var compressed=new DeflateStream(stream,CompressionMode.Decompress);
        using var data=new BinaryReader(compressed);
        Core=Exact(data,data.ReadInt32(),CoreLimit);
        if(VerifyCore(Core)!=Module) throw new InvalidDataException("The base pack version changed.");
        Profile=new ModSet(Exact(data,data.ReadInt32(),ModSet.Limit));
        if(!Profile.Id.SequenceEqual(id)) throw new InvalidDataException("The host profile does not match the guest pack.");
        if(Map) foreach(var entry in GuestOffer.MapFiles)
        {
            var bytes=Exact(data,entry.Size,entry.Size);
            if (ModSet.Hex(ModSet.Hash(bytes))!=entry.Hash) throw new InvalidDataException("Invalid Map data.");
            Maps.Add(entry.Name,bytes);
        }
        if(compressed.ReadByte()!=-1) throw new InvalidDataException("Unexpected guest data.");
    }

    internal static void Export(string storage,GuestOffer offer)
    {
        string pack=GuestOffer.Distribution(storage,offer.Digest);
        string dir=Path.GetDirectoryName(pack);
        string exe=Path.Combine(dir,Helper);
        string zip=Path.Combine(dir,"BZ Guest.zip");
        var helper=ReadFile(Executable,4*1024*1024);
        // Keep the transfer blob private to this immutable invitation.
        foreach (var item in new[]{(pack,offer.Bytes),(exe,helper)})
            PutOnce(item.Item1,item.Item2);
        using var output=new MemoryStream();
        using (var archive=new ZipArchive(output,ZipArchiveMode.Create,true))
        {
            foreach(var item in new[]{("Host.bzpack",offer.Bytes),(Helper,helper)})
            {
                var entry=archive.CreateEntry(item.Item1,CompressionLevel.NoCompression);
                entry.LastWriteTime=new DateTimeOffset(2020,1,1,0,0,0,TimeSpan.Zero);
                using var dest=entry.Open();
                dest.Write(item.Item2,0,item.Item2.Length);
            }
        }
        PutOnce(zip,output.ToArray());
        Console.WriteLine("For direct connections, send just "+exe);
        Console.WriteLine("For Steam friends, send "+zip);
        Console.WriteLine("Direct transfers and custom packs need this setup code over a trusted channel.");
        Console.WriteLine(offer.Digest);
    }

    internal static void PutOnce(string path,byte[] content)
    {
        ModSet.Plain(path);
        if (File.Exists(path))
        {
            if (!ReadFile(path,content.Length).SequenceEqual(content))
                throw new IOException("An existing file has different contents. Check "+path);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string part=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
        bool created=false;
        try
        {
            using(var file=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;
                file.Write(content,0,content.Length);
                file.Flush(true);
            }
            File.Move(part,path);
        }
        finally { if (created && File.Exists(part)) File.Delete(part); }
    }
}
