using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using LiteNetLib;
using LiteNetLib.Utils;
using Subnautica.Server.Core;

namespace BelowZeroMods;

// A mismatched client receives a transfer-only connection, before BZ MP
// creates a player or sends the world. The server can only serve one frozen,
// locally approved byte sequence. No request names a file on the host.
internal static class ModShare
{
    internal const int Chunk=32*1024;
    private const byte Offer=0xa1, Request=0xa2, Block=0xa3;
    private const int Header=26;
    private static readonly object Gate=new();
    private sealed class Transfer
    {
        internal NetPeer Peer;
        internal Guid Nonce;
        internal int Offset;
        internal long Deadline;
        internal byte[] Bytes, Id;
        internal bool Bootstrap, Steam;
        internal GuestDownload Question;
        internal SteamReturn Rejoin;
        internal int Progress;
    }
    private static readonly Dictionary<NetPeer,Transfer> uploads=new();
    private static Transfer incoming;
    private static string storage;
    internal static string Storage => storage;
    private static ModSet published;
    private static GuestOffer guestPack;
    private static long Now=>Stopwatch.GetTimestamp();
    private static long Timeout=>Now+Stopwatch.Frequency*20;
    private static long OfferTimeout=>Now+Stopwatch.Frequency*45;
    internal static byte[] Id { get; private set; }=new byte[32];
    internal static byte[] LocalArtworkId { get; private set; }
    internal static byte[] Pistol { get; private set; }
    internal static IconApproval Icons { get; private set; }

    internal static string Prepare(string root,string game=null)
    {
        published=null;
        guestPack=null;
        Pistol=null;
        Icons=null;
        LocalArtworkId=null;
        Id=new byte[32];
        VortexPolicy.Bind(null);
        storage=root;
        if(GuestOffer.Shared(root))
        {
            try { ResumeSteamDownload(root,game); }
            catch(Exception) { Notices.Enqueue("Couldn't use the download. Check it in Below Zero Co-op."); }
        }
        string folder=ModSet.Active(root);
        Directory.CreateDirectory(folder);
        var set=ModSet.Inspect(root,folder,out var id);
        if(set?.RequiresPistol==true)
            Pistol=ModSet.FindPistol(root,game,true,out _) ??
                throw new InvalidDataException("Missing the approved Tech Pistol artwork. Close the game and run Open BZ MP.");
        Id=id;
        if(set!=null && ModSet.Approved(root,"Current.txt",set.Digest))
            VortexPolicy.Bind(set);
        bool approved=AutoShare.Enabled(root,set);
        published=approved ? set : null;
        // A guest ZIP can require the verified original even when the host
        // isn't serving files. Only accept that exact extension of our own
        // profile, never a different plugin or the reverse downgrade.
        if(published==null && set!=null && !set.RequiresPistol &&
            !File.Exists(Path.Combine(root,"Sync","Current.txt")) &&
            set.Bytes.Length<=ModSet.Limit-PistolArtwork.Digest.Length &&
            ModSet.FindPistol(root,game,false,out _)!=null)
            LocalArtworkId=set.IncludePistol().Id;
        if (approved)
        {
            try { Icons=AutoShare.Artwork(root,game,set); }
            catch(IOException) { Notices.Enqueue("Couldn't verify the original icons. Review sharing in Mods."); }
            catch(UnauthorizedAccessException) { Notices.Enqueue("Couldn't read the original icons. Check file access."); }
            try { guestPack=GuestOffer.Active(root,published); }
            catch(Exception e) { Notices.Enqueue("Guest setup unavailable. "+e.Message); }
        }
        return folder;
    }

    private static byte[] Frame(byte kind,Guid nonce,int number,byte[] body=null,int start=0,int count=0)
    {
        byte[] data=new byte[Header+count];
        Wire.Prefix(data,kind,nonce);
        BitConverter.GetBytes(number).CopyTo(data,22);
        if(count>0) Buffer.BlockCopy(body,start,data,Header,count);
        return data;
    }

    private static bool HeaderMatches(NetPacketReader reader,byte kind,Guid nonce,out int value)
    {
        value=0;
        var data=reader.RawData;
        int offset=reader.Position;
        if(reader.AvailableBytes<Header || !Wire.Reserved(data,offset,reader.AvailableBytes) || data[offset+5]!=kind) return false;
        var key=nonce.ToByteArray();
        for(int i=0;i<16;++i) if(data[offset+6+i]!=key[i]) return false;
        value=BitConverter.ToInt32(data,offset+22);
        return true;
    }

    internal static bool OfferTo(ConnectionRequest request)
    {
        var host=Server.Instance;
        if (published==null || host?.IsConnected!=true || ManagedSync.Failed ||
            host.GetConnectedPeerCount()>=host.MaxPlayer) return false;
        var data=request.Data;
        int old=data.Position;
        Guid id;
        bool bootstrap;
        try
        {
            if(data.AvailableBytes>256 || data.AvailableBytes<54+2 ||
                data.GetString()!=host.Version) return false;
            bootstrap=data.AvailableBytes==54;
            id=bootstrap ? guestPack?.Recognize(data.RawData,data.Position,data.AvailableBytes)??Guid.Empty :
                Wire.TransferNonce(data.RawData,data.Position,data.AvailableBytes);
            if(id==Guid.Empty) return false;
        }
        catch(Exception) { return false; }
        finally { data.SetPosition(old); }
        lock(Gate)
        {
            if(uploads.Count>=4) return false;
            var peer=request.Accept();
            if(peer==null) return true;
            if(!ReferenceEquals(peer.NetManager,host.GetNetworkServer())) { peer.Disconnect(); return true; }
            var bytes=bootstrap ? guestPack.Bytes : published.Bytes;
            var digest=bootstrap ? guestPack.Id : published.Id;
            uploads[peer]=new Transfer{Peer=peer,Nonce=id,Deadline=bootstrap?Timeout:OfferTimeout,Bytes=bytes,Bootstrap=bootstrap};
            peer.Send(Frame(bootstrap?GuestOffer.Offer:Offer,id,bytes.Length,digest,0,32),0,DeliveryMethod.ReliableOrdered);
            Notices.Enqueue(bootstrap?"Sending the approved guest pack.":"Sending the approved mod profile to a guest.");
            return true;
        }
    }

    internal static bool HostPacket(NetPeer peer,NetPacketReader reader,byte channel,DeliveryMethod delivery)
    {
        lock(Gate)
        {
            if(!uploads.TryGetValue(peer,out var tx)) return false;
            // Drop all native packets, including the stock client's early join.
            if(channel!=0 || delivery!=DeliveryMethod.ReliableOrdered || reader.AvailableBytes!=Header ||
                !HeaderMatches(reader,tx.Bootstrap?GuestOffer.Request:Request,tx.Nonce,out int offset) || offset!=tx.Offset ||
                published==null || offset>=tx.Bytes.Length || tx.Deadline<Now) return true;
            int size=Math.Min(Chunk,tx.Bytes.Length-offset);
            tx.Offset+=size;
            tx.Deadline=Timeout;
            peer.Send(Frame(tx.Bootstrap?GuestOffer.Block:Block,tx.Nonce,offset,tx.Bytes,offset,size),0,DeliveryMethod.ReliableOrdered);
            return true;
        }
    }

    // Only the active host peer, expected reliable channel and connection nonce
    // are routed here by Transport. Request the next block after copying one.
    internal static bool GuestPacket(NetPeer peer,NetPacketReader reader,GuestState guest,bool alreadyJoined)
    {
        lock(Gate)
        {
            var nonce=guest.Nonce;
            if(alreadyJoined || storage==null || nonce==Guid.Empty) return false;
            if(incoming==null && reader.AvailableBytes==Header+32 && HeaderMatches(reader,Offer,nonce,out int size))
            {
                if(size<8 || size>ModSet.Limit) return true;
                var id=new byte[32];
                Buffer.BlockCopy(reader.RawData,reader.Position+Header,id,0,32);
                if(id.SequenceEqual(Id)) return true;
                if(!guest.AcceptsOffer(id))
                {
                    Notices.Enqueue("This download doesn't match your Steam friend's mods. Try Join Game again.");
                    return true;
                }
                // Only retain the 32-byte digest and the bounded size until the
                // player accepts. Never call Unity from LiteNetLib's callback.
                incoming=new Transfer{Peer=peer,Nonce=nonce,Deadline=Now+Stopwatch.Frequency*40,Id=id,
                    Steam=guest.SteamProfile!=null,Rejoin=guest.Rejoin,Question=new GuestDownload(peer,size)};
                return true;
            }
            else
            {
                var rx=incoming;
                if(rx==null || !ReferenceEquals(rx.Peer,peer) || rx.Nonce!=nonce) return false;
                if(rx.Bytes==null)return true;
                int count=Math.Min(Chunk,rx.Bytes.Length-rx.Offset);
                if(count<=0 || reader.AvailableBytes!=Header+count || !HeaderMatches(reader,Block,nonce,out int offset) ||
                    offset!=rx.Offset || rx.Deadline<Now) return true;
                Buffer.BlockCopy(reader.RawData,reader.Position+Header,rx.Bytes,offset,count);
                rx.Deadline=Timeout;
                rx.Offset+=count;
                if(rx.Bytes.Length>=1024*1024 && rx.Offset<rx.Bytes.Length && rx.Offset*4/rx.Bytes.Length>rx.Progress)
                {
                    rx.Progress=rx.Offset*4/rx.Bytes.Length;
                    Notices.Enqueue("Downloading mods… "+(rx.Progress*25)+"%");
                }
                if(rx.Offset==rx.Bytes.Length)
                {
                    string root=storage;
                    ThreadPool.QueueUserWorkItem(_=>Finish(rx,root));
                    return true;
                }
            }
            peer.Send(Frame(Request,nonce,incoming.Offset),0,DeliveryMethod.ReliableOrdered);
            return true;
        }
    }

    internal static GuestDownload PendingQuestion
    {
        get { lock(Gate)return incoming?.Question; }
    }

    internal static void Answer(GuestDownload question,bool accept)
    {
        if(question==null)return;
        lock(Gate)
        {
            var rx=incoming;
            if(!ReferenceEquals(rx?.Question,question))return;
            var peer=rx.Peer;
            if(accept && Now<rx.Deadline && peer.ConnectionState==ConnectionState.Connected &&
                ReferenceEquals(peer.NetManager,Subnautica.Client.Core.NetworkClient.Client) &&
                ReferenceEquals(peer,peer.NetManager.FirstPeer))
            {
                rx.Question=null;
                rx.Bytes=new byte[question.Size];
                rx.Deadline=Timeout;
                peer.Send(Frame(Request,rx.Nonce,0),0,DeliveryMethod.ReliableOrdered);
                Notices.Enqueue("Downloading your host's mods…");
                return;
            }
            incoming=null;
        }
        // Disconnect outside Gate because the network library can synchronously
        // dispatch ClientLeft, which acquires the transport lock first.
        question.Peer.Disconnect();
        Notices.Enqueue(accept?"The offer expired. Join again to retry.":"Download declined. Your mods are unchanged.");
    }

    private static void Finish(Transfer rx,string root)
    {
        try
        {
            var set=new ModSet(rx.Bytes);
            if (!set.Id.SequenceEqual(rx.Id)) throw new InvalidDataException();
            lock(Gate)
            {
                if(!ReferenceEquals(rx,incoming)) return;
                set.Stage(root);
                if(rx.Steam && GuestOffer.Shared(root)) ModSet.Write(Path.Combine(root,"Sync","SteamPending.txt"),
                    System.Text.Encoding.ASCII.GetBytes(set.Digest));
            }
            bool steam=rx.Steam && GuestOffer.Shared(root);
            bool trusted=steam && Trusted(root,set.Digest);
            if(steam && rx.Rejoin!=null && rx.Rejoin.Digest==set.Digest)
                SteamJoin.OfferReturn(rx.Rejoin,trusted);
            else Notices.Enqueue(trusted
                ? "Mods downloaded. Close the game and choose Join Game again in Steam."
                : "Close the game and open Below Zero Co-op. Choose Mods > Review download, then restart and rejoin.");
        }
        catch(Exception) { Notices.Enqueue("Mod transfer failed. Check the host's profile and reconnect."); }
        finally
        {
            lock(Gate) if(ReferenceEquals(incoming,rx)) incoming=null;
            rx.Peer.Disconnect();
        }
    }

    private static bool Trusted(string root,string id) => ModSet.Approved(root,"Standard.txt",id) ||
        ModSet.Approved(root,Path.Combine("Approved",id+".txt"),id);

    // This runs before any managed plugins are loaded. Only reuse a completed
    // Steam transfer with an exact local receipt. Never load a new host DLL.
    private static void ResumeSteamDownload(string root,string game)
    {
        string pending=Path.Combine(root,"Sync","Pending.bin");
        if(!File.Exists(pending)) return;
        string id=GuestOffer.ReadPointer(root,"SteamPending.txt");
        if(id==null || !Trusted(root,id)) return;
        var set=ModSet.Pending(root);
        if(set.Digest!=id) return;
        set.Select(root,game);
        set.ClearPending(root);
    }

    internal static void Left(NetPeer peer)
    {
        lock(Gate)
        {
            uploads.Remove(peer);
            if(ReferenceEquals(incoming?.Peer,peer)) incoming=null;
        }
    }

    internal static void Tick()
    {
        List<NetPeer> expired=null;
        lock(Gate)
        {
            if (uploads.Count==0 && incoming==null) return;
            long time=Now;
            foreach(var pair in uploads.Where(p=>p.Value.Deadline<time || p.Key.ConnectionState!=ConnectionState.Connected).ToArray())
            {
                (expired??=new List<NetPeer>()).Add(pair.Key);
                uploads.Remove(pair.Key);
            }
            if(incoming!=null && (incoming.Deadline<time || incoming.Peer.ConnectionState!=ConnectionState.Connected))
            {
                var peer=incoming.Peer;
                bool waiting=incoming.Question!=null;
                incoming=null;
                (expired??=new List<NetPeer>()).Add(peer);
                Notices.Enqueue(waiting?"The mod offer expired. Join again to try again.":
                    "Mod download stopped. Reconnect to try again.");
            }
        }
        // A synchronous disconnect can call back into Transport.
        if(expired!=null) foreach(var peer in expired) peer.Disconnect();
    }
}
