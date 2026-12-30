using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Stopwatch = System.Diagnostics.Stopwatch;
using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using Subnautica.Client.Core;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Player;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class Transport
{
    // LiteNetLib callbacks can run on the receive thread. Do not iterate the MP
    // server's mutable Players dictionary or run Unity APIs on that thread.
    private static readonly object Gate = new();
    private static GuestState guest;
    private static NetManager client;
    private static NetPeer source;
    private static volatile Rules remote;
    private static long revision = 1;
    private static Rules published = Rules.Default;
    private static byte[] plugins = Array.Empty<byte>();
    private static readonly List<Subscriber> subscribers = new();
    private static readonly ConditionalWeakTable<NetPeer, Ticket> Tickets = new();
    private const byte PistolKind=0xb1;
    private const byte ScaleKind=0xb2;
    private const byte EffectKind=0xb6;
    private static readonly Queue<(byte Player,byte Mode,float Strength,UnityEngine.Vector3 Target,long At)> effects=new();
    private const byte SightKind=0xb5;
    private static (ushort Id,float HP,float Max,long Until) sight;
    private static readonly Dictionary<ushort,byte> sizes=new();
    private static uint sequence;
    private static readonly Queue<(Subscriber Target,byte[] Data)> shots = new();
    private static readonly Queue<(PlasmaEvent Message, GuestState Session, long At)> plasma = new();
    private static SwimAuthority.Credit fins=new();

    private sealed class Ticket { internal Guid Nonce; internal byte[] ProfileId; }
    private sealed class Subscriber
    {
        internal NetPeer Peer;
        internal AuthorizationProfile Profile;
        internal Guid Nonce;
        internal uint Sequence;
        internal byte LastAction;
        internal long Next;
        internal long NextSight;
        internal bool NeedsScaleSnapshot=true;
        internal readonly SwimAuthority.Track Swim=new();
        internal readonly IconStream.Sender Icons=new();
    }

    internal static Rules Remote => remote;
    private static IconStream.Receiver ActiveIcons()=>source!=null && remote!=null && !IsHost &&
        ReferenceEquals(client,NetworkClient.Client) && source.ConnectionState==ConnectionState.Connected?guest?.Icons:null;
    internal static IconStream.Receiver IconSession { get { lock(Gate)return ActiveIcons(); } }
    internal static byte[] Icon(string name) { lock(Gate)return ActiveIcons()?.Get(name); }
    internal static bool IsHost => Server.Instance?.IsConnected == true;
    internal static object PlasmaSession
    {
        get { lock(Gate) return source != null && ReferenceEquals(client, NetworkClient.Client) ? guest : null; }
    }

    internal static bool ShooterConnected(AuthorizationProfile profile)
    {
        if (profile == null || !IsHost || !profile.IsFullConnected || !profile.IsAuthorized) return false;
        lock(Gate)
        {
            foreach(var s in subscribers)
                if(ReferenceEquals(s.Profile, profile) && Authorized(s)) return true;
            return false;
        }
    }

    internal static void BroadcastPlasma(PlasmaEvent message)
    {
        lock(Gate)
        {
            if (!IsHost || published[Key.Pistol] != 1) return;
            // Send to the shooter too. Only an accepted release creates an orb.
            foreach(var s in subscribers)
            {
                if (!Authorized(s) || !s.Profile.IsFullConnected || s.Profile.IsHost) continue;
                try { s.Peer.Send(message.Frame(s.Nonce), 0, DeliveryMethod.ReliableOrdered); }
                catch(Exception e)
                {
                    // A departing observer must never suppress impact damage.
                    UnityEngine.Debug.LogWarning("[BZ Mods] Plasma update skipped. " + e.Message);
                }
            }
        }
    }
    internal static int Playing
    {
        get { lock(Gate) return subscribers.FindAll(s=>Authorized(s) && s.Profile.IsFullConnected).Count; }
    }

    // Extend the *connection data* after the unmodified BZ MP version string.
    // Stock servers read the string and ignore the trailer. Unmodded clients
    // cannot join a modded world with a different inventory layout.
    [HarmonyPrefix, HarmonyPatch(typeof(NetManager), nameof(NetManager.Connect), typeof(string), typeof(int), typeof(string))]
    private static bool Connect(NetManager __instance, string __0, int __1, string __2, ref NetPeer __result)
    {
        if (!ReferenceEquals(__instance, NetworkClient.Client)) return true;
        if (ManagedSync.Failed)
        {
            Notices.Enqueue("Check the co-op plugin log before joining.");
            __result = null;
            return false;
        }
        var state = new GuestState(Guid.NewGuid()){SteamProfile=SteamJoin.ExpectedProfile(__0,__1)};
        state.Rejoin=SteamJoin.ReturnFor(state.SteamProfile);
        lock (Gate)
        {
            client = __instance;
            source = null;
            sizes.Clear();
            effects.Clear();
            plasma.Clear();
            sight=default;
            remote = null;
            guest = state;
        }
        var writer = NetDataWriter.FromString(__2);
        writer.Put(Wire.Hello(state.Nonce));
        __result = __instance.Connect(__0, __1, writer);
        return false;
    }

    internal static bool Supports(NetDataReader data)
    {
        int position = data.Position;
        try
        {
            if (data.AvailableBytes < 2 + Wire.HelloLength || data.AvailableBytes > 256) return false;
            data.GetString();
            return Wire.Challenge(data.RawData, data.Position, data.AvailableBytes,true) != Guid.Empty;
        }
        catch (Exception) { return false; }
        finally { data.SetPosition(position); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ServerListener), nameof(ServerListener.OnConnectionRequest))]
    private static bool RequireMod(ConnectionRequest request)
    {
        if (Supports(request.Data)) return true;
        if (ModShare.OfferTo(request)) return false;
        request.Reject();
        Notices.Enqueue("A player couldn't sync mods. Check Mods in Below Zero Co-op and make sure you're both on the same launcher version.");
        return false;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ConnectionRequest), nameof(ConnectionRequest.Accept))]
    private static void Accepted(ConnectionRequest __instance, NetPeer __result)
    {
        if (__result == null || !ReferenceEquals(__result.NetManager, Server.Instance?.GetNetworkServer())) return;
        var data = __instance.Data; // the original server consumed only the version
        var nonce = Wire.Challenge(data.RawData, data.Position, data.AvailableBytes,true);
        if (nonce == Guid.Empty) return;
        var ticket=Tickets.GetValue(__result, _ => new Ticket());
        var id=new byte[32];
        Buffer.BlockCopy(data.RawData,data.Position+54,id,0,id.Length);
        ticket.ProfileId=id;
        ticket.Nonce=nonce;
    }

    // BZ MP 3.0.5 calls this once for every successful join, including a
    // returning player. Publish before inventory so item sizes already match.
    [HarmonyPrefix, HarmonyPatch(typeof(JoiningProcessor), "SendFirstConnectionPacket")]
    private static void First(AuthorizationProfile profile) => Subscribe(profile);

    private static void Subscribe(AuthorizationProfile profile)
    {
        var peer = profile.NetPeer;
        if (peer == null || !profile.IsAuthorized ||
            !ReferenceEquals(peer.NetManager, Server.Instance?.GetNetworkServer()) ||
            !Tickets.TryGetValue(peer, out var ticket) || ticket.Nonce == Guid.Empty)
        {
            peer?.Disconnect();
            return;
        }
        lock (Gate)
        {
            subscribers.RemoveAll(s => ReferenceEquals(s.Peer, peer));
            var subscriber = new Subscriber { Peer = peer, Profile = profile, Nonce = ticket.Nonce };
            subscribers.Add(subscriber);
            Send(subscriber);
        }
    }

    private static void Send(Subscriber target)
    {
        if (target.Peer.ConnectionState != ConnectionState.Connected ||
            !ReferenceEquals(target.Profile.NetPeer, target.Peer) || !target.Profile.IsAuthorized ||
            !ReferenceEquals(target.Peer.NetManager, Server.Instance?.GetNetworkServer())) return;
        var data=Wire.Snapshot(target.Nonce,revision,published,plugins);
        if(Tickets.TryGetValue(target.Peer,out var ticket)) ticket.ProfileId?.CopyTo(data,54);
        target.Peer.Send(data, 0, DeliveryMethod.ReliableOrdered);
    }

    internal static void PublishPlugins(byte[] values)
    {
        lock (Gate)
        {
            plugins = values;
            Publish(published);
        }
    }

    internal static void Publish(Rules rules)
    {
        lock (Gate)
        {
            published = rules;
            ++revision;
            subscribers.RemoveAll(s => s.Peer.ConnectionState != ConnectionState.Connected ||
                !ReferenceEquals(s.Peer.NetManager, Server.Instance?.GetNetworkServer()));
            if (IsHost)
                foreach (var target in subscribers) Send(target);
        }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ServerListener), nameof(ServerListener.OnNetworkReceive))]
    private static bool ServerReceive(NetPeer peer,NetPacketReader reader,byte channelNumber,DeliveryMethod deliveryMethod)
    {
        if(ModShare.HostPacket(peer,reader,channelNumber,deliveryMethod)) return false;
        if(!Wire.Reserved(reader.RawData,reader.Position,reader.AvailableBytes))
            return Tickets.TryGetValue(peer,out var ticket) && ticket.Nonce!=Guid.Empty;
        int pos=reader.Position;
        if(channelNumber!=0 || deliveryMethod!=DeliveryMethod.ReliableOrdered ||
            reader.AvailableBytes!=39 || reader.RawData[pos+5]!=PistolKind) return false;
        lock(Gate)
        {
            var target=subscribers.Find(s=>ReferenceEquals(s.Peer,peer));
            if(!Authorized(target) || shots.Count>=32) return false;
            var nonce=target.Nonce.ToByteArray();
            for(int i=0;i<16;++i) if(reader.RawData[pos+6+i]!=nonce[i]) return false;
            uint next=BitConverter.ToUInt32(reader.RawData,pos+22);
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            byte action=reader.RawData[pos+26];
            // Press and release can share one delivery on a quick tap. Accept
            // the matching release once. Charge, ammo and cooldown stay on the host.
            if(!AcceptTrigger(target.Sequence,next,now<target.Next,target.LastAction,action)) return false;
            target.Sequence=next;
            target.LastAction=action;
            target.Next=now+System.Diagnostics.Stopwatch.Frequency/25;
            var bytes=new byte[13];
            Buffer.BlockCopy(reader.RawData,pos+26,bytes,0,13);
            shots.Enqueue((target,bytes));
        }
        return false;
    }

    internal static bool AcceptTrigger(uint previous,uint next,bool early,byte last,byte action) =>
        next>previous && (!early || (last==TechPistol.StartCharge && action==TechPistol.Cannon && next==previous+1));

    private static bool Authorized(Subscriber s) => s!=null && s.Peer.ConnectionState==ConnectionState.Connected &&
        s.Profile.IsAuthorized && ReferenceEquals(s.Peer,s.Profile.NetPeer) &&
        ReferenceEquals(s.Peer.NetManager,Server.Instance?.GetNetworkServer()) && IsHost;

    [HarmonyPostfix,HarmonyPatch(typeof(UpdatedProcessor),nameof(UpdatedProcessor.OnExecute))]
    private static void ObserveFins(AuthorizationProfile profile,Subnautica.Network.Models.Core.NetworkPacket networkPacket,bool __result)
    {
        if(!__result || !VortexPolicy.Available(Key.SwimCharge) ||
            networkPacket is not Subnautica.Network.Models.Server.PlayerUpdatedArgs update)return;
        lock(Gate)
        {
            if(published[Key.SwimCharge]!=1)return;
            var target=subscribers.Find(s=>ReferenceEquals(s.Profile,profile));
            if(!Authorized(target))return;
            ushort ms=target.Swim.Observe(profile,update,SwimAuthority.Now);
            if(ms!=0)target.Peer.Send(SwimAuthority.Frame(target.Nonce,++target.Swim.Sequence,ms),0,DeliveryMethod.ReliableOrdered);
        }
    }

    internal static float ChargeTime(float seconds)
    {
        lock(Gate)
        {
            if(!VortexPolicy.On(Key.SwimCharge))return 0;
            if(IsHost)return seconds;
            if(source==null || !ReferenceEquals(client,NetworkClient.Client) || source.ConnectionState!=ConnectionState.Connected)return 0;
            return fins.Take(seconds,SwimAuthority.Now);
        }
    }

    internal static bool SendPistol(byte[] payload)
    {
        lock(Gate)
        {
            if(payload?.Length!=13 || source==null || guest?.Value==null || guest.Value[Key.Pistol]!=1 ||
                !ReferenceEquals(client,NetworkClient.Client) || source.ConnectionState!=ConnectionState.Connected) return false;
            var bytes=new byte[39];
            Wire.Prefix(bytes,PistolKind,guest.Nonce);
            BitConverter.GetBytes(++sequence).CopyTo(bytes,22);
            payload.CopyTo(bytes,26);
            source.Send(bytes,0,DeliveryMethod.ReliableOrdered);
            return true;
        }
    }

    internal static byte[] SightFrame(Guid nonce,ushort id,float hp,float max)
    {
        var frame=new byte[32];
        Wire.Prefix(frame,SightKind,nonce);
        BitConverter.GetBytes(id).CopyTo(frame,22);
        BitConverter.GetBytes(hp).CopyTo(frame,24);
        BitConverter.GetBytes(max).CopyTo(frame,28);
        return frame;
    }

    internal static bool ReadSight(byte[] bytes,int at,int length,Guid nonce,out ushort id,out float hp,out float max)
    {
        id=0;hp=max=0;
        if(nonce==Guid.Empty || length!=32 || !Wire.Reserved(bytes,at,length) || bytes[at+5]!=SightKind)return false;
        var expected=nonce.ToByteArray();
        for(int i=0;i<16;++i)if(bytes[at+6+i]!=expected[i])return false;
        id=BitConverter.ToUInt16(bytes,at+22);
        hp=BitConverter.ToSingle(bytes,at+24);
        max=BitConverter.ToSingle(bytes,at+28);
        return hp>0 && hp<=max && max<float.PositiveInfinity;
    }

    internal static bool TrySight(ushort id,out float hp,out float max)
    {
        lock(Gate)
        {
            hp=sight.HP;max=sight.Max;
            return source!=null && remote?[Key.Pistol]==1 && sight.Id==id && Stopwatch.GetTimestamp()<sight.Until;
        }
    }

    // Host cosmetics have a separate kind. No client can submit a player ID,
    // target point or strength through the shot request path.
    internal static byte[] EffectFrame(Guid nonce,byte player,byte mode,float strength,UnityEngine.Vector3 point)
    {
        var frame=new byte[40];
        Wire.Prefix(frame,EffectKind,nonce);
        frame[22]=player;
        frame[23]=mode;
        BitConverter.GetBytes(strength).CopyTo(frame,24);
        BitConverter.GetBytes(point.x).CopyTo(frame,28);
        BitConverter.GetBytes(point.y).CopyTo(frame,32);
        BitConverter.GetBytes(point.z).CopyTo(frame,36);
        return frame;
    }

    internal static bool ReadEffect(byte[] data,int at,int length,Guid nonce,out byte player,out byte mode,
        out float strength,out UnityEngine.Vector3 point)
    {
        player=mode=0;
        strength=0;
        point=default;
        if(nonce==Guid.Empty || length!=40 || !Wire.Reserved(data,at,length) || data[at+5]!=EffectKind) return false;
        var expected=nonce.ToByteArray();
        for(int i=0;i<16;++i) if(data[at+6+i]!=expected[i]) return false;
        player=data[at+22];
        mode=data[at+23];
        strength=BitConverter.ToSingle(data,at+24);
        point=new UnityEngine.Vector3(BitConverter.ToSingle(data,at+28),BitConverter.ToSingle(data,at+32),BitConverter.ToSingle(data,at+36));
        return (mode==0 || TechPistol.IsBeam(mode)) && strength>=0 && strength<=1 && point.sqrMagnitude<1e10f;
    }

    internal static void BroadcastEffect(byte player,byte mode,float strength,UnityEngine.Vector3 point)
    {
        lock(Gate)
        {
            if(!IsHost || published[Key.Pistol]!=1) return;
            foreach(var s in subscribers)
                if(Authorized(s) && s.Profile.IsFullConnected && !s.Profile.IsHost && s.Profile.PlayerId!=player)
                    s.Peer.Send(EffectFrame(s.Nonce,player,mode,strength,point),0,DeliveryMethod.ReliableOrdered);
        }
    }

    internal static byte[] ScaleFrame(Guid nonce,ushort id,byte mode)
    {
        var frame=new byte[25];
        Wire.Prefix(frame,ScaleKind,nonce);
        frame[22]=(byte)id;
        frame[23]=(byte)(id>>8);
        frame[24]=mode;
        return frame;
    }

    internal static bool ReadScale(byte[] bytes,int at,int length,Guid nonce,out ushort id,out byte mode)
    {
        id=0; mode=0;
        if (nonce==Guid.Empty || length!=25 || !Wire.Reserved(bytes,at,length) || bytes[at+5]!=ScaleKind) return false;
        var expected=nonce.ToByteArray();
        for(int i=0;i<16;++i) if(bytes[at+6+i]!=expected[i]) return false;
        id=BitConverter.ToUInt16(bytes,at+22);
        mode=bytes[at+24];
        return mode is 0 or 3 or 4;
    }

    internal static void BroadcastScale(ushort creatureId,byte mode)
    {
        lock(Gate)
        {
            if (!IsHost || mode is not (0 or 3 or 4) || (mode!=0 && published[Key.Pistol]!=1)) return;
            foreach(var s in subscribers)
                if(Authorized(s) && s.Profile.IsFullConnected && !s.Profile.IsHost)
                    s.Peer.Send(ScaleFrame(s.Nonce,creatureId,mode),0,DeliveryMethod.ReliableOrdered);
        }
    }

    private static void SendJoinedUpdates()
    {
        // All calls into Unity and the creature registry run on the main thread.
        List<Subscriber> joined=null;
        List<Subscriber> watching=null;
        long now=Stopwatch.GetTimestamp();
        KeyValuePair<ushort,byte>[] pending=null;
        lock(Gate)
        {
            if(IsHost)
                foreach(var s in subscribers)
                {
                    if(!Authorized(s) || !s.Profile.IsFullConnected || s.Profile.IsHost)continue;
                    if(published[Key.Pistol]==1 && now>=s.NextSight)
                    {
                        s.NextSight=now+Stopwatch.Frequency/4;
                        (watching??=new List<Subscriber>()).Add(s);
                    }
                    if(ModShare.Icons!=null)
                    {
                        var block=s.Icons.Next(ModShare.Icons,s.Nonce,System.Diagnostics.Stopwatch.GetTimestamp());
                        if(block!=null)s.Peer.Send(block,0,DeliveryMethod.ReliableOrdered);
                    }
                    if(s.NeedsScaleSnapshot)
                    {
                        s.NeedsScaleSnapshot=false;
                        (joined??=new List<Subscriber>()).Add(s);
                    }
                }
            if(sizes.Count>0)
            {
                if(!IsHost && remote!=null) pending=new List<KeyValuePair<ushort,byte>>(sizes).ToArray();
                sizes.Clear();
            }
        }
        if(watching!=null)
            foreach(var s in watching)
            {
                try
                {
                    var data=TechPistol.Sight(s.Profile,s.Nonce,published[Key.PistolRange]);
                    if(data!=null && Authorized(s))s.Peer.Send(data,0,DeliveryMethod.ReliableOrdered);
                }
                catch(Exception e)
                {
                    // A disappearing target or peer must not stop settings or gameplay updates.
                    s.NextSight=now+5*Stopwatch.Frequency;
                    UnityEngine.Debug.LogWarning("[BZ Mods] Pistol sight update skipped. "+e.Message);
                }
            }
        if(joined!=null)
            foreach(var scale in TechPistol.ActiveScales())
                foreach(var s in joined)
                    if(Authorized(s)) s.Peer.Send(ScaleFrame(s.Nonce,scale.Id,scale.Mode),0,DeliveryMethod.ReliableOrdered);
        if(pending!=null)
            foreach(var pair in pending) TechPistol.ReceiveScale(pair.Key,pair.Value);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ClientListener), nameof(ClientListener.OnNetworkReceive))]
    private static bool ClientReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod deliveryMethod)
    {
        if (!Wire.Reserved(reader.RawData, reader.Position, reader.AvailableBytes)) return true;
        lock (Gate)
        {
            if (guest == null || client == null || channelNumber != 0 || deliveryMethod != DeliveryMethod.ReliableOrdered ||
                !ReferenceEquals(client, NetworkClient.Client) || !ReferenceEquals(client, peer.NetManager) ||
                !ReferenceEquals(peer, client.FirstPeer) || peer.ConnectionState != ConnectionState.Connected ||
                (source != null && !ReferenceEquals(peer, source))) return false;
            if (ModShare.GuestPacket(peer,reader,guest,source!=null)) return false;
            if(reader.AvailableBytes>=6 && reader.RawData[reader.Position+5]==IconStream.Kind)
            {
                if(source!=null && remote!=null && !IsHost)
                    guest.Icons.Receive(reader.RawData,reader.Position,reader.AvailableBytes,guest.Nonce,
                        VortexPolicy.Available(Key.MonitorScreens));
                return false;
            }
            if(source!=null && !IsHost && remote?[Key.SwimCharge]==1 && VortexPolicy.Available(Key.SwimCharge) &&
                fins.Receive(reader.RawData,reader.Position,reader.AvailableBytes,guest.Nonce,SwimAuthority.Now))return false;
            if(source!=null && !IsHost && remote?[Key.Pistol]==1 &&
                ReadSight(reader.RawData,reader.Position,reader.AvailableBytes,guest.Nonce,out var seen,out var hp,out var max))
            {
                sight=(seen,hp,max,Stopwatch.GetTimestamp()+Stopwatch.Frequency);
                return false;
            }
            if(source!=null && !IsHost && remote?[Key.Pistol]==1 &&
                PlasmaEvent.Read(reader.RawData,reader.Position,reader.AvailableBytes,guest.Nonce,out var orb))
            {
                if(plasma.Count<128) plasma.Enqueue((orb,guest,Stopwatch.GetTimestamp()));
                return false;
            }
            if(source!=null && !IsHost && remote?[Key.Pistol]==1 &&
                ReadEffect(reader.RawData,reader.Position,reader.AvailableBytes,guest.Nonce,
                    out var shooter,out var action,out var strength,out var point))
            {
                if(effects.Count<32) effects.Enqueue((shooter,action,strength,point,Stopwatch.GetTimestamp()));
                return false;
            }
            if(source!=null && !IsHost && ReadScale(reader.RawData,reader.Position,reader.AvailableBytes,
                guest.Nonce,out var id,out var mode))
            {
                if ((mode==0 || remote?[Key.Pistol]==1) && (sizes.Count<256 || sizes.ContainsKey(id))) sizes[id]=mode;
                return false;
            }
            if (guest.Receive(true, reader.RawData, reader.Position, reader.AvailableBytes))
            {
                source = peer;
                remote = guest.Value;
                if(remote?[Key.Pistol]!=1)sight=default;
                if(remote?[Key.SwimCharge]!=1)fins.Revoke();
            }
        }
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ClientListener), nameof(ClientListener.OnPeerDisconnected))]
    private static void ClientLeft(NetPeer peer)
    {
        ModShare.Left(peer);
        lock (Gate)
        {
            if (!ReferenceEquals(source, peer) && !(source==null && ReferenceEquals(client,peer.NetManager))) return;
            ClearClient();
        }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ServerListener), nameof(ServerListener.OnPeerDisconnected))]
    private static void ServerLeft(NetPeer peer)
    {
        ModShare.Left(peer);
        lock (Gate)
        {
            subscribers.RemoveAll(s => ReferenceEquals(s.Peer, peer));
            Tickets.Remove(peer);
        }
    }

    private static void ClearClient()
    {
        remote = null;
        fins=new SwimAuthority.Credit();
        source = null;
        sizes.Clear();
        effects.Clear();
        plasma.Clear();
        sight=default;
        client = null;
        guest = null;
    }

    internal static void Tick()
    {
        byte[] snapshot;
        lock (Gate)
        {
            if (client != null && (!ReferenceEquals(client, NetworkClient.Client) || !client.IsRunning)) ClearClient();
            if (subscribers.Count != 0 && !IsHost) subscribers.Clear();
            snapshot = !IsHost ? guest?.Plugins : null;
        }
        // The socket thread never touches a plugin object or its config callbacks.
        ManagedSync.Tick(snapshot);
        ModShare.Tick();
        SendJoinedUpdates();
        for(int i=0;i<32;i++)
        {
            (PlasmaEvent Message, GuestState Session, long At) entry;
            lock(Gate)
            {
                if(plasma.Count==0) break;
                entry=plasma.Dequeue();
                if(Stopwatch.GetTimestamp()-entry.At>Stopwatch.Frequency) continue;
            }
            TechPistol.PresentPlasma(entry.Message,entry.Session);
        }
        for(int i=0;i<16;i++)
        {
            (byte Player,byte Mode,float Strength,UnityEngine.Vector3 Target,long At) effect;
            lock(Gate)
            {
                if(effects.Count==0) break;
                effect=effects.Dequeue();
                if(IsHost || remote?[Key.Pistol]!=1 || Stopwatch.GetTimestamp()-effect.At>Stopwatch.Frequency) continue;
            }
            TechPistol.Present(effect.Player,effect.Mode,effect.Strength,effect.Target);
        }
        for(int i=0;i<8;i++)
        {
            (Subscriber Target,byte[] Data) shot;
            lock(Gate)
            {
                if(shots.Count==0) break;
                shot=shots.Dequeue();
                if(!subscribers.Contains(shot.Target) || !Authorized(shot.Target) || published[Key.Pistol]!=1) continue;
            }
            try { TechPistol.Receive(shot.Target.Profile,shot.Data); }
            catch(Exception e) { UnityEngine.Debug.LogWarning("[BZ Mods] Pistol request stopped. "+e.Message); }
        }
    }
}
