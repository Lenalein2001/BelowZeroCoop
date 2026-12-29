using System;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Threading;
using HarmonyLib;
using LiteNetLib;
using System.Runtime.CompilerServices;
using Subnautica.Client.Core;
using Subnautica.Server.Core;
using BelowZeroMods;

internal static partial class Integration
{
    private static object Call(string method, params object[] args) =>
        AccessTools.Method(typeof(Transport), method).Invoke(null,args);

    // In-memory stand-ins for authorized profiles and two loopback-only peers.
    // No MP game server, Steam, platform services, Unity or loaded world.
    private static void Loopback()
    {
        new Harmony("bz.network.tests").CreateClassProcessor(typeof(Transport)).Patch();
        RunConnection();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunConnection()
    {
        var folder = Path.Combine(Environment.GetEnvironmentVariable("BZ_TEST_SCRATCH"), "settings", Guid.NewGuid().ToString("N"));
        var config = Path.Combine(folder, "test.cfg");
        AccessTools.Field(typeof(Runtime), "ConfigPath").SetValue(null, config);
        Check((string)AccessTools.Field(typeof(Runtime), "ConfigPath").GetValue(null) == config, "isolated path");
        var load = AccessTools.Method(typeof(Runtime), "Load");
        load.Invoke(null, null);
        Check(File.Exists(config) && File.ReadAllText(config) == Rules.Default.Serialize(), "first run");
        var se = new EventBasedNetListener();
        var ce = new EventBasedNetListener();
        var server = new NetManager(se) { IPv6Enabled=false, AutoRecycle=true, UnsyncedEvents=true, UnsyncedReceiveEvent=true, UpdateTime=1 };
        var client = new NetManager(ce) { IPv6Enabled=false, AutoRecycle=true, UnsyncedEvents=true, UnsyncedReceiveEvent=true, UpdateTime=1 };
        var owner = (Server)FormatterServices.GetUninitializedObject(typeof(Server));
        AccessTools.Property(typeof(Server), "NetworkServer").SetValue(owner, server);
        Server.Instance = owner;
        owner.IsConnected = true;
        owner.Players = new System.Collections.Generic.Dictionary<string, AuthorizationProfile>();
        NetworkClient.Client = client;
        int rejected = 0, ordinary = 0;
        NetPeer accepted = null;
        se.ConnectionRequestEvent += request =>
        {
            if (!(bool)Call("RequireMod", request)) return;
            if (request.Data.GetString() != "3.0.5") { request.Reject(); return; }
            Volatile.Write(ref accepted, request.Accept());
        };
        void Authorize(NetPeer peer)
        {
            var profile = (AuthorizationProfile)FormatterServices.GetUninitializedObject(typeof(AuthorizationProfile));
            profile.NetPeer = peer;
            profile.IsAuthorized = true;
            profile.IpPortAddress = peer.ToString();
            owner.Players[profile.IpPortAddress] = profile;
            Call("First", profile);
        }
        ce.NetworkReceiveEvent += (peer,reader,channel,delivery) =>
        {
            if ((bool)Call("ClientReceive",peer,reader,channel,delivery)) Interlocked.Increment(ref ordinary);
        };
        se.NetworkReceiveEvent += (peer,reader,channel,delivery) =>
        {
            if (!(bool)Call("ServerReceive",peer,reader,channel,delivery)) Interlocked.Increment(ref rejected);
        };
        ce.PeerDisconnectedEvent += (peer,_) => Call("ClientLeft", peer);
        se.PeerDisconnectedEvent += (peer,_) => Call("ServerLeft",peer);
        void Until(Func<bool> done, string reason)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!done() && watch.ElapsedMilliseconds < 3000)
            {
                server.PollEvents();
                client.PollEvents();
                Thread.Sleep(2);
            }
            Check(done(),reason);
        }

        try
        {
            Check(server.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, 0), "loopback host");
            Check(client.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, 0), "loopback peer");
            for (int pass = 0; pass < 2; pass++)
            {
                Volatile.Write(ref accepted, null);
                var connection = client.Connect("127.0.0.1", server.LocalPort, "3.0.5");
                Until(() => Volatile.Read(ref accepted) != null && connection.ConnectionState == ConnectionState.Connected, "real patched connect and accept");
                Authorize(accepted);
                Until(() => Transport.Remote != null, "full snapshot");
                Check(Transport.Remote[Key.Drive2] == (pass == 0 ? 200 : 235), "join value");
                if (pass == 0)
                {
                    var changed = Rules.Default.With(Key.Drive2,235).With(Key.Range,0).With(Key.Pickup,0)
                        .With(Key.Coordinates,1).With(Key.Fog,0).With(Key.Radius,120).With(Key.Cruise,150).With(Key.FogTransparency,35);
                    File.WriteAllText(config, changed.Serialize());
                    File.SetLastWriteTimeUtc(config,DateTime.UtcNow.AddSeconds(5));
                    load.Invoke(null,null);
                    Until(() => Transport.Remote[Key.Drive2] == 235, "live file reload");
                    Check(Transport.Remote.Serialize() == changed.Serialize(), "complete guest snapshot");
                    File.WriteAllText(config, "Drive2=9000");
                    File.SetLastWriteTimeUtc(config,DateTime.UtcNow.AddSeconds(10));
                    load.Invoke(null,null);
                    Check(Runtime.Current.Serialize() == changed.Serialize(), "invalid reload retains good host state");
                    owner.IsConnected = false;
                    Runtime.Change(Key.Drive2, 175);
                    Check(Runtime.Current[Key.Drive2] == 235, "guest UI cannot override host");
                    owner.IsConnected = true;
                    Check(Runtime.Current[Key.Drive2] == 235, "guest edits never stored locally");
                    AccessTools.Method(typeof(Runtime), "Save").Invoke(null, null);
                    Check(File.ReadAllText(config) == changed.Serialize(), "atomic settings replacement");
                    client.FirstPeer.Send(Wire.Snapshot(Guid.NewGuid(),999,Rules.Default),0,DeliveryMethod.ReliableOrdered);
                    server.FirstPeer.Send(new byte[]{1,2,3},0,DeliveryMethod.ReliableOrdered);
                    Until(() => rejected == 1 && ordinary == 1, "reject guest, pass ordinary packets");
                    Check(Transport.Remote[Key.Drive2] == 235, "host unchanged");
                }
                client.FirstPeer.Disconnect();
                Until(() => Transport.Remote == null && server.ConnectedPeersCount == 0 && client.ConnectedPeersCount == 0,"disconnect cleanup");
            }
        }
        finally
        {
            client.Stop();
            server.Stop();
            NetworkClient.Client = null;
            Server.Instance = null;
        }
    }
}
