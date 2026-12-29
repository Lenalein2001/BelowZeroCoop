using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BelowZeroMods;

// The first connection uses BZ MP's installed network library, before the
// client plugin is present. Never give these peers a player ticket.
internal sealed class GuestOffer
{
    internal const int Limit=64*1024*1024;
    internal const int Format=0x314a5a42; // BZJ1
    internal const int Header=4+32+16+1;
    internal const byte Hello=0xd1, Offer=0xd2, Request=0xd3, Block=0xd4;
    internal readonly byte[] Bytes, Id;
    internal string Digest => ModSet.Hex(Id);

    internal GuestOffer(byte[] bytes)
    {
        if (bytes==null || bytes.Length<=Header || bytes.Length>Limit || BitConverter.ToInt32(bytes,0)!=Format)
            throw new InvalidDataException("Invalid guest pack.");
        Bytes=bytes;
        Id=ModSet.Hash(bytes);
    }

    internal static string ReadPointer(string storage,string name)
    {
        string path=Path.Combine(storage,"Sync",name);
        ModSet.Plain(path);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length==64)
        {
            string id=File.ReadAllText(path);
            if (Regex.IsMatch(id,@"\A[0-9A-F]{64}\z")) return id;
        }
        throw new InvalidDataException("Invalid guest profile. Run Join BZ Mods again.");
    }

    internal static string Distribution(string storage,string id) =>
        Path.Combine(storage,"Sync","Invites",id,"Host.bzpack");

    internal static GuestOffer Active(string storage,ModSet profile)
    {
        string id=ReadPointer(storage,"GuestShare.txt");
        if (id==null) return null;
        string file=Distribution(storage,id);
        ModSet.Plain(file);
        using var stream=File.OpenRead(file);
        if (stream.Length>Limit) throw new InvalidDataException("Guest pack exceeds 64 MiB.");
        using var reader=new BinaryReader(stream);
        var guest=new GuestOffer(reader.ReadBytes((int)stream.Length));
        // A previous build or a different set of plugins cannot be served.
        if (guest.Digest!=id || !guest.Bytes.Skip(4).Take(32).SequenceEqual(profile.Id) ||
            !guest.Bytes.Skip(36).Take(16).SequenceEqual(typeof(GuestOffer).Module.ModuleVersionId.ToByteArray()))
            throw new InvalidDataException("Run Share BZ Mods again to approve this version.");
        return guest;
    }

    internal Guid Recognize(byte[] data,int offset,int size)
    {
        if(size!=54 || offset<0 || offset>data.Length-size ||
            data[offset]!=0xc1 || data[offset+1]!=0x42 || data[offset+2]!=0x5a ||
            data[offset+3]!=0x43 || data[offset+4]!=0x4d || data[offset+5]!=Hello) return Guid.Empty;
        for(int i=0;i<32;++i) if(data[offset+22+i]!=Id[i]) return Guid.Empty;
        byte[] nonce=new byte[16];
        Buffer.BlockCopy(data,offset+6,nonce,0,16);
        return new Guid(nonce);
    }

    internal static string RuntimeId(bool map,bool nautilus) =>
        ModSet.Hex(ModSet.Hash(Encoding.ASCII.GetBytes("BZ-3.0.5-pre57-map130-v1-"+map+"-"+nautilus)));

    internal static bool Shared(string storage)
    {
        string id=ReadPointer(storage,"SharedRuntime.txt");
        if(id==null) return false;
        if(id!=RuntimeId(true,true)) throw new InvalidDataException("Open Below Zero Co-op to repair the shared libraries.");
        return true;
    }

    internal static string Runtime(string storage,string game)
    {
        // The shared launcher installs one private runtime for either role.
        // An older explicitly selected guest profile keeps its own runtime.
        string id=ReadPointer(storage,"Current.txt")!=null ? ReadPointer(storage,"GuestRuntime.txt") : null;
        if(id==null && Shared(storage)) id=RuntimeId(true,true);
        if(id!=null)
        {
            string runtime=Path.Combine(storage,"Sync","Runtime",id);
            ModSet.Plain(runtime);
            if (!Directory.Exists(runtime) ||
                RuntimeId(Directory.Exists(Path.Combine(runtime,"plugins","SubnauticaMap_BZ")),
                    File.Exists(Path.Combine(runtime,"plugins","Nautilus","Nautilus.dll")))!=id)
                throw new IOException("Co-op libraries changed. Run Below Zero Co-op again.");
            return runtime;
        }
        string parked=Path.Combine(game,"BepInEx.solo");
        return Directory.Exists(parked) ? parked : Path.Combine(game,"BepInEx");
    }

    // Only the verified, unchanged Map 1.3.0 release by newman55. No folder
    // scans, extra maps, private settings, or files managed by Vortex.
    internal static readonly (string Name,int Size,string Hash)[] MapFiles={
        ("subnauticamap",987701,"5777D42ACB68DD93432DBB6E5CEB6887EF1EEC8A3D55DC0EF309A4F1DE184A69"),
        ("SubnauticaMap_BZ_bepinex.dll",4096,"BBC2719E1CE6F237F061431F7EC5154BECAB8CBDC7C7595FDC2FD1C3E8ED2112"),
        ("SubnauticaMap_BZ_nitrox.dll",4608,"FC0D1566D6873CF809E94088489C1922A37D03AE36C963BBE5E7F05E2CCE404E"),
        ("SubnauticaMap_BZ.dll",75264,"4C7244EC3D166C26E22101266F31DC16851B2EB038BB71D3149130ED08DA2B13"),
        ("maps/default/0.json",229,"BFB288EE45A5A916944977546C9AA90DB11F0A68D28FB3889BA1A2B7AB40BE8F"),
        ("maps/default/1.json",99,"3C3879A80AACAD181364C41F8323D6BB4A314427A8613526082276225B66A504"),
        ("maps/default/base.dds",8388736,"48C7CC1D0D3BF51853D2086CC4B1FD45442339B0C5563A8F2144F023058CE9CA"),
        ("maps/default/biome.dds",8388736,"DEBD6821B4E7D0BFE4260A554FE543F919E906E97B86D26F347AC68DC04DAF14"),
        ("maps/default/depth.dds",33554560,"7CC36F279813002F4E89032E22402F62179ACE0DB24EC6236B2243864138177B"),
        ("maps/default/palette.dds",2128,"007D491FF638166D2E3DD8089442C0FEE612933F0BDA032994EBDBBA2CD1B10C")
    };

    internal static void VerifyMap(string runtime)
    {
        foreach(var entry in MapFiles)
        {
            string path=Path.Combine(runtime,"plugins","SubnauticaMap_BZ",entry.Name);
            ModSet.Plain(path);
            using var stream=File.OpenRead(path);
            using var sha=System.Security.Cryptography.SHA256.Create();
            if (stream.Length!=entry.Size || ModSet.Hex(sha.ComputeHash(stream))!=entry.Hash)
                throw new InvalidDataException("Check the installed Map 1.3.0 file "+entry.Name);
        }
    }
}
