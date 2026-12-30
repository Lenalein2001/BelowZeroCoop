using System;
using System.IO;

namespace BelowZeroMods;

internal static class Wire
{
    // 0xc1 is reserved in MessagePack. No native 3.0.5 packet starts with it.
    private static readonly byte[] Magic = { 0xc1, 0x42, 0x5a, 0x43, 0x4d };
    internal const byte Schema = 14;
    internal const int HelloLength = 5 + 1 + 16 + 32 + 32;
    internal static int SnapshotLength => HelloLength + 8 + 2 * Rules.Options.Length + ManagedSync.Size;

    internal static bool Reserved(byte[] bytes, int start, int count)
    {
        if (bytes == null || start < 0 || count < Magic.Length || start > bytes.Length - count) return false;
        for (int i = 0; i < Magic.Length; i++)
            if (bytes[start + i] != Magic[i]) return false;
        return true;
    }

    internal static void Prefix(byte[] data,byte kind,Guid nonce)
    {
        Magic.CopyTo(data, 0);
        data[Magic.Length] = kind;
        nonce.ToByteArray().CopyTo(data, Magic.Length + 1);
    }

    internal static byte[] Hello(Guid nonce)
    {
        var data = new byte[HelloLength];
        Prefix(data,Schema,nonce);
        ManagedSync.Fingerprint.CopyTo(data,Magic.Length + 17);
        ModShare.Id.CopyTo(data,54);
        return data;
    }

    internal static Guid TransferNonce(byte[] data,int start,int count)
    {
        if(count!=HelloLength || !Reserved(data,start,count) || data[start+5]!=Schema) return Guid.Empty;
        bool different=false, capable=false;
        for(int i=0;i<32;++i)
        {
            different|=data[start+54+i]!=ModShare.Id[i];
            capable|=data[start+54+i]!=0;
        }
        if(!different || !capable) return Guid.Empty;
        var nonce=new byte[16];
        Buffer.BlockCopy(data,start+6,nonce,0,16);
        return new Guid(nonce);
    }

    internal static Guid Challenge(byte[] data, int start, int count, bool host=false)
    {
        if (count != HelloLength || !Reserved(data, start, count) || data[start + Magic.Length] != Schema)
            return Guid.Empty;
        if (ManagedSync.Failed) return Guid.Empty;
        var digest = ManagedSync.Fingerprint;
        var alternate=host ? ModShare.LocalArtworkId : null;
        bool primary=true, artwork=alternate!=null;
        for (int i = 0; i < digest.Length; ++i)
        {
            if(data[start + Magic.Length + 17 + i] != digest[i]) return Guid.Empty;
            primary &= data[start+54+i]==ModShare.Id[i];
            if(artwork) artwork=data[start+54+i]==alternate[i];
        }
        if(!primary && !artwork) return Guid.Empty;
        var guid = new byte[16];
        Buffer.BlockCopy(data, start + Magic.Length + 1, guid, 0, guid.Length);
        return new Guid(guid);
    }

    internal static byte[] Snapshot(Guid nonce, long revision, Rules rules, byte[] plugins = null)
    {
        using var data = new MemoryStream(SnapshotLength);
        using var writer = new BinaryWriter(data);
        writer.Write(Hello(nonce));
        writer.Write(revision);
        for (int i = 0; i < Rules.Options.Length; ++i) writer.Write((ushort)rules[(Key)i]);
        if (plugins != null && plugins.Length != ManagedSync.Size) throw new InvalidDataException("Mismatched plugin settings.");
        writer.Write(plugins ?? new byte[ManagedSync.Size]);
        return data.ToArray();
    }
}

// Updated under the transport lock. The network callback never touches Unity.
internal sealed class GuestState
{
    internal readonly Guid Nonce;
    internal readonly IconStream.Receiver Icons=new();
    internal byte[] SteamProfile;
    internal SteamReturn Rejoin;
    internal bool AcceptsOffer(byte[] id) => SteamProfile==null || System.Linq.Enumerable.SequenceEqual(SteamProfile,id);
    internal Rules Value { get; private set; }
    internal byte[] Plugins { get; private set; }
    internal long Revision { get; private set; }
    internal GuestState(Guid nonce) => Nonce = nonce;
    internal bool Receive(bool fromHost, byte[] data, int start, int length)
    {
        if (!fromHost || Nonce == Guid.Empty || length != Wire.SnapshotLength ||
            !Wire.Reserved(data, start, length) || Wire.Challenge(data, start, Wire.HelloLength) != Nonce)
            return false;
        using var reader = new BinaryReader(new MemoryStream(data, start + Wire.HelloLength, length - Wire.HelloLength, false));
        long next = reader.ReadInt64();
        if (next <= Revision) return false;
        var settings = new int[Rules.Options.Length];
        for (int i = 0; i < settings.Length; i++) settings[i] = reader.ReadUInt16();
        var parsed = Rules.Create(settings);
        if (parsed == null) return false;
        var plugins = reader.ReadBytes(ManagedSync.Size);
        if (!ManagedSync.ValidFrame(plugins)) return false;
        Plugins = plugins;
        Value = parsed;
        Revision = next;
        return true;
    }
}
