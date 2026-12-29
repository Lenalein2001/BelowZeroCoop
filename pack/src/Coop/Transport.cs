using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
    private static readonly Dictionary<ushort,byte> sizes=new();
    private static uint sequence;
    private static readonly Queue<(Subscriber Target,byte[] Data)> shots = new();

    private sealed class Ticket { internal Guid Nonce; internal byte[] ProfileId; }
    private sealed class Subscriber
    {
        internal NetPeer Peer;
        internal AuthorizationProfile Profile;
        internal Guid Nonce;
        internal uint Sequence;
        internal long Next;
        internal bool NeedsScaleSnapshot=true;
    }

    internal static Rules Remote => remote;
    internal static bool IsHost => Server.Instance?.IsConnected == true;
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
        Notices.Enqueue("Mod profiles differ. Close the game and share your mods in Below Zero Co-op.");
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
            if(next<=target.Sequence || now<target.Next) return false;
            target.Sequence=next;
            target.Next=now+System.Diagnostics.Stopwatch.Frequency/25;
            var bytes=new byte[13];
            Buffer.BlockCopy(reader.RawData,pos+26,bytes,0,13);
            shots.Enqueue((target,bytes));
        }
        return false;
    }

    private static bool Authorized(Subscriber s) => s!=null && s.Peer.ConnectionState==ConnectionState.Connected &&
        s.Profile.IsAuthorized && ReferenceEquals(s.Peer,s.Profile.NetPeer) &&
        ReferenceEquals(s.Peer.NetManager,Server.Instance?.GetNetworkServer()) && IsHost;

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

    private static void ScaleUpdates()
    {
        // All calls into Unity and the creature registry run on the main thread.
        List<Subscriber> joined=null;
        KeyValuePair<ushort,byte>[] pending=null;
        lock(Gate)
        {
            if(IsHost)
                foreach(var s in subscribers)
                    if(s.NeedsScaleSnapshot && Authorized(s) && s.Profile.IsFullConnected && !s.Profile.IsHost)
                    {
                        s.NeedsScaleSnapshot=false;
                        (joined??=new List<Subscriber>()).Add(s);
                    }
            if(sizes.Count>0)
            {
                if(!IsHost && remote!=null) pending=new List<KeyValuePair<ushort,byte>>(sizes).ToArray();
                sizes.Clear();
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
        source = null;
        sizes.Clear();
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
        ScaleUpdates();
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
