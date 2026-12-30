using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BelowZeroMods;

// Version negotiation over an authenticated Steam socket. Gameplay still goes
// through the normal 3.0.5 lobby, NetBird, login and mod-profile handshake.
internal interface IFriendLink
{
    bool IsFriend(ulong account);
    uint Listen();
    void StopListening(uint listener);
    uint Dial(ulong account);
    bool Accept(uint handle);
    void Close(uint handle);
    bool SetPresence(string value);
    bool HasPresence(string value);
    bool Send(uint handle,byte[] bytes);
    byte[] Read(uint handle);
}

internal sealed class SteamSessions : IDisposable
{
    internal const int RequestLength=24, ResponseLength=RequestLength+6+32;
    internal const int BlockSize=128*1024, OfferSize=RequestLength+LauncherRelease.ReceiptSize+32;
    private const byte Hello=1, Invite=2, Offer=3, Pull=4, Block=5, Unavailable=6;
    private readonly string root;
    private readonly int version;
    private readonly byte[] launcherPin;
    private readonly Action<SteamReturn> updated;
    private Task<byte[]> source;
    private const int MaxPeers=8;
    private sealed class Peer
    {
        internal readonly SteamTarget Target;
        internal double Expires;
        internal readonly double Maximum;
        internal bool Preparing;
        internal LauncherRelease Release;
        internal int Offset, Progress;
        internal byte[] Image;
        internal string Profile;
        internal Task<bool> Saving;
        internal readonly bool Guest;
        internal bool Connected, Sent;
        internal Peer(SteamTarget target,double now,bool guest)
        { Target=target; Expires=now+20; Maximum=now+300; Guest=guest; }
    }

    private readonly Dictionary<uint,Peer> peers=new();
    private readonly IFriendLink link;
    private readonly ulong self;
    private readonly Action<string> notify;
    private readonly Action<ulong,string,byte[]> join;
    private uint listener;
    private string code;
    private Guid session;
    private SteamTarget pending;
    private double expiry, retryAt, suppressUntil, checkAt;
    internal bool SocketOpen => listener!=0;
    private SteamTarget recent;
    private bool published, disposed, clearPending;
    internal bool Listening => listener!=0 && published;
    internal SteamTarget Accepted { get; private set; }
    internal bool WaitingForMenu => pending.Account!=0;
    internal bool Connecting => pending.Account!=0 || peers.Values.Any(p=>p.Guest);
    internal bool CanCancel => pending.Account!=0 || peers.Values.Any(p=>p.Guest && p.Saving==null);
    internal void CancelGuest()
    {
        pending=default;
        foreach(var handle in peers.Where(p=>p.Value.Guest && p.Value.Saving==null).Select(p=>p.Key).ToArray())
        {
            peers.Remove(handle);
            link.Close(handle);
        }
        suppressUntil=0;
    }
    internal bool Owns(uint socket,uint handle) =>
        (listener!=0 && socket==listener) || peers.ContainsKey(handle);

    internal SteamSessions(IFriendLink link,ulong self,Action<string> notify,Action<ulong,string,byte[]> join,
        string root=null,Action<SteamReturn> updated=null,int version=0)
    {
        this.root=root; this.updated=updated; this.version=version==0?LauncherRelease.Current:version;
        this.self=self; this.link=link; this.notify=notify; this.join=join;
        // The launcher records the whole EXE hash at install. Read it once,
        // outside Tick. A missing pin must never match another missing pin.
        if(root!=null && this.version>=14000)
        {
            try
            {
                string pin=GuestOffer.ReadPointer(root,"Launcher.sha256");
                if(pin!=null)launcherPin=Encoding.ASCII.GetBytes(pin);
            }
            catch(Exception) { /* Older guests can still request a signed upgrade. */ }
        }
    }

    internal static bool ValidCode(string value) => value?.Length==6 && value.All(c=>
        (c>='0' && c<='9') || (c>='A' && c<='Z') || (c>='a' && c<='z'));

    // Ignore duplicate callback/launch notifications. Never queue a request
    // made while in a game for an unexpected join after leaving that game.
    internal void Request(SteamTarget target,ulong via,double now,bool busy)
    {
        if(disposed || target.Account==0 || target.Account==self || target.Session==Guid.Empty ||
            (via!=0 && via!=target.Account) || Connecting ||
            (now<suppressUntil && target.Account==recent.Account && target.Session==recent.Session)) return;
        if(busy || listener!=0) { notify("Return to the main menu before joining a Steam friend."); return; }
        pending=target;
        expiry=now+180;
    }

    internal void Incoming(uint socket,uint handle,ulong account,double now)
    {
        if(socket==0 || socket!=listener || handle==0 || peers.ContainsKey(handle)) return;
        if(!Listening || account==0 || account==self || peers.Count>=MaxPeers ||
            peers.Values.Any(p=>p.Target.Account==account) || !link.IsFriend(account) || !link.Accept(handle))
        { link.Close(handle); return; }
        peers.Add(handle,new Peer(new SteamTarget(account,session),now,false));
    }

    internal void Connected(uint handle,ulong account)
    {
        if(!peers.TryGetValue(handle,out var peer)) return;
        if(peer.Target.Account!=account || !link.IsFriend(account)) { Left(handle); return; }
        peer.Connected=true;
    }

    internal void Left(uint handle)
    {
        if(!peers.TryGetValue(handle,out var peer)) return;
        peers.Remove(handle);
        link.Close(handle);
        if(!disposed && peer.Guest) notify("Couldn't reach your friend. Check that their game is still open and try again.");
    }

    // Steam carries a version and an ephemeral session ID. An update never
    // includes an invite, a file path or instructions from a remote player.
    private static byte[] Frame(Guid session,byte kind,int number,int length=RequestLength)
    {
        var bytes=new byte[length];
        bytes[0]=(byte)'B'; bytes[1]=(byte)'Z'; bytes[2]=3; bytes[3]=kind;
        session.ToByteArray().CopyTo(bytes,4);
        BitConverter.GetBytes(number).CopyTo(bytes,20);
        return bytes;
    }

    private static bool Matches(byte[] bytes,Peer peer)
    {
        if(!ValidLength(bytes.Length) || bytes[0]!='B' || bytes[1]!='Z' || bytes[2]!=3)return false;
        byte[] nonce=peer.Target.Session.ToByteArray();
        for(int i=0;i<16;++i) if(bytes[i+4]!=nonce[i]) return false;
        return true;
    }

    internal static bool ValidLength(int length) => length>=RequestLength && length<=RequestLength+BlockSize;

    private bool Answer(uint handle,Peer peer,byte[] data,double now)
    {
        if(!Listening || session!=peer.Target.Session)return false;
        int number=BitConverter.ToInt32(data,20);
        if(data[3]==Pull && data.Length==RequestLength && peer.Image!=null)
        {
            if(number!=peer.Offset || number>=peer.Release.Size)return false;
            int count=Math.Min(BlockSize,peer.Release.Size-number);
            var block=Frame(session,Block,number,RequestLength+count);
            Buffer.BlockCopy(peer.Image,number,block,RequestLength,count);
            if(!link.Send(handle,block))return false;
            peer.Offset+=count;
            peer.Expires=now+45;
            return true;
        }
        if(peer.Sent || data[3]!=Hello || number<=0 || number>=1000000000)return false;
        peer.Sent=true;
        if(number==version)
        {
            if(root!=null && version>=14000)
            {
                if(launcherPin==null || data.Length!=RequestLength+64 ||
                    !data.Skip(RequestLength).SequenceEqual(launcherPin))
                {
                    notify("Your Steam friend needs the same Below Zero Co-op launcher. Send them your copy.");
                    return link.Send(handle,Frame(session,Unavailable,version));
                }
            }
            else if(data.Length!=RequestLength)return false;
            var answer=Frame(session,Invite,version,ResponseLength);
            Encoding.ASCII.GetBytes(code).CopyTo(answer,RequestLength);
            ModShare.Id.CopyTo(answer,RequestLength+6);
            return link.Send(handle,answer);
        }
        if(data.Length!=RequestLength && !(number>=14000 && data.Length==RequestLength+64))return false;
        if(number>version || root==null || peers.Values.Count(p=>!p.Guest && (p.Preparing || p.Image!=null))>=3)
            return link.Send(handle,Frame(session,Unavailable,version));
        // Read a single frozen release off the game thread, shared by guests.
        // Never answer a request with the current mod folder or arbitrary files.
        if(source==null)
            source=Task.Run(()=>{try{return LauncherRelease.Local(root);}catch(Exception){return null;}});
        peer.Preparing=true;
        return true;
    }

    private bool SendOffer(uint handle,Peer peer,double now)
    {
        if(!Listening || session!=peer.Target.Session || !link.IsFriend(peer.Target.Account))return false;
        if(!source.IsCompleted)return true;
        peer.Preparing=false;
        var image=source.Result;
        var release=image==null?null:LauncherRelease.Verify(image.Skip(image.Length-LauncherRelease.ReceiptSize).ToArray());
        if(release==null || release.Version!=version)return link.Send(handle,Frame(session,Unavailable,version));
        peer.Release=release;
        peer.Image=image;
        peer.Expires=now+45;
        var offer=Frame(session,Offer,version,OfferSize);
        release.Receipt.CopyTo(offer,RequestLength);
        ModShare.Id.CopyTo(offer,RequestLength+LauncherRelease.ReceiptSize);
        return link.Send(handle,offer);
    }

    private bool Receive(uint handle,Peer peer,byte[] data,double now)
    {
        int number=BitConverter.ToInt32(data,20);
        if(peer.Release==null)
        {
            if(data[3]==Invite && data.Length==ResponseLength && number==version)
            {
                string received=Encoding.ASCII.GetString(data,RequestLength,6);
                if(!ValidCode(received))return false;
                peers.Remove(handle);
                link.Close(handle);
                Accepted=peer.Target;
                join(peer.Target.Account,received,data.Skip(RequestLength+6).ToArray());
                return true;
            }
            if(data[3]==Unavailable && data.Length==RequestLength)
            {
                peers.Remove(handle);
                link.Close(handle);
                notify(number==version?"Use the same Below Zero Co-op launcher as your host. Ask them for their copy.":
                    number<version?"Your friend needs to update Below Zero Co-op before you can join.":
                    "Your friend's launcher update isn't available. Try joining again in a moment.");
                return true;
            }
            if(data[3]!=Offer || data.Length!=OfferSize || number<=version || root==null || updated==null)return false;
            var release=LauncherRelease.Verify(data.Skip(RequestLength).Take(LauncherRelease.ReceiptSize).ToArray());
            if(release==null || release.Version!=number)return false;
            peer.Release=release;
            peer.Profile=ModSet.Hex(data.Skip(RequestLength+LauncherRelease.ReceiptSize).ToArray());
            peer.Image=new byte[release.Size+LauncherRelease.ReceiptSize];
            release.Receipt.CopyTo(peer.Image,release.Size);
            notify("Downloading Below Zero Co-op "+LauncherRelease.Name(number)+" from your Steam friend…");
        }
        else
        {
            int count=Math.Min(BlockSize,peer.Release.Size-peer.Offset);
            if(data[3]!=Block || count<=0 || number!=peer.Offset || data.Length!=RequestLength+count)return false;
            Buffer.BlockCopy(data,RequestLength,peer.Image,peer.Offset,count);
            peer.Offset+=count;
            int progress=peer.Offset*4/peer.Release.Size;
            if(progress>peer.Progress)
            {
                peer.Progress=progress;
                notify(progress==4?"Verifying the launcher update…":"Launcher update "+progress*25+"%");
            }
            if(peer.Offset==peer.Release.Size)
            {
                peer.Saving=Task.Run(()=>{try{return LauncherRelease.Stage(root,peer.Image,version);}catch(Exception){return false;}});
                return true;
            }
        }
        peer.Expires=now+45;
        return link.Send(handle,Frame(peer.Target.Session,Pull,peer.Offset));
    }

    internal void Tick(double now,string hostCode,bool menuReady,bool busy)
    {
        if(disposed) return;
        hostCode=hostCode?.Trim();
        if(!ValidCode(hostCode)) hostCode=null;
        if(code!=hostCode)
        {
            Withdraw();
            code=hostCode;
            retryAt=0;
        }
        else if(clearPending && code==null && now>=retryAt)
        {
            retryAt=now+5;
            clearPending=!link.SetPresence("");
        }
        // Steam can clear presence on reconnect or when the title menu
        // transitions into a world. Republish the same session if it vanishes.
        if(Listening && now>=checkAt)
        {
            checkAt=now+5;
            if(!link.HasPresence(new SteamTarget(self,session).Argument))
            {
                published=false;
                retryAt=0;
            }
        }
        if(code!=null && !Listening && now>=retryAt)
        {
            retryAt=now+3;
            if(listener==0) listener=link.Listen();
            if(listener!=0)
            {
                if(session==Guid.Empty) session=Guid.NewGuid();
                published=link.SetPresence(new SteamTarget(self,session).Argument);
                if(published) { clearPending=false; checkAt=now+5; }
            }
        }
        if(pending.Account!=0)
        {
            if(busy || code!=null || now>=expiry)
            {
                pending=default;
                notify("Steam join expired. Choose Join Game again from the main menu.");
            }
            else if(menuReady)
            {
                var target=pending;
                pending=default;
                recent=target; suppressUntil=now+3;
                if(link.IsFriend(target.Account))
                {
                    uint id=link.Dial(target.Account);
                    if(id!=0 && !peers.ContainsKey(id))
                    {
                        peers.Add(id,new Peer(target,now,true));
                        notify("Contacting your Steam friend...");
                    }
                    else notify("Steam couldn't start the connection. Try Join Game again.");
                }
                else notify("You can only join a current Steam friend.");
            }
        }

        if(peers.Count==0) return;
        foreach(var handle in peers.Keys.ToArray())
        {
            var peer=peers[handle];
            if(now>=peer.Expires || now>=peer.Maximum || (peer.Guest && (busy || !menuReady || code!=null)))
            { Left(handle); continue; }
            if(!peer.Connected) continue;
            if(peer.Preparing)
            {
                if(!SendOffer(handle,peer,now))Left(handle);
                continue;
            }
            if(peer.Saving!=null)
            {
                if(!link.IsFriend(peer.Target.Account)){Left(handle);continue;}
                if(!peer.Saving.IsCompleted)continue;
                peers.Remove(handle);
                link.Close(handle);
                if(!peer.Saving.Result)notify("Couldn't verify the update. Your launcher hasn't changed. Try joining again.");
                else updated(new SteamReturn(self,peer.Target,peer.Profile,DateTime.UtcNow.Ticks,peer.Release.Digest));
                continue;
            }
            if(peer.Guest && !peer.Sent)
            {
                var hello=Frame(peer.Target.Session,Hello,version,RequestLength+(launcherPin?.Length??0));
                launcherPin?.CopyTo(hello,RequestLength);
                if(!link.Send(handle,hello)) { Left(handle); continue; }
                peer.Sent=true;
            }
            byte[] data=link.Read(handle);
            if(data==null) continue;
            if(!Matches(data,peer) || !link.IsFriend(peer.Target.Account)) { Left(handle); continue; }
            if(!(peer.Guest?Receive(handle,peer,data,now):Answer(handle,peer,data,now)))Left(handle);
        }
    }

    private void Withdraw()
    {
        if(published || clearPending) clearPending=!link.SetPresence("");
        published=false;
        session=Guid.Empty;
        foreach(var key in peers.Where(p=>!p.Value.Guest).Select(p=>p.Key).ToArray()) Left(key);
        if(listener!=0) link.StopListening(listener);
        listener=0;
        source=null;
        code=null;
    }

    public void Dispose()
    {
        disposed=true;
        pending=default;
        Withdraw();
        foreach(var handle in peers.Keys.ToArray()) Left(handle);
    }
}
