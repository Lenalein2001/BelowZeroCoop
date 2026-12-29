using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using System.Threading;
using BelowZeroMods;
using HarmonyLib;
using LiteNetLib;
using Subnautica.Client.Core;
using Subnautica.Server.Core;

internal static partial class Integration
{
    // At the boundary with the live scene record the requests delivered by
    // the real server queue, and the scale notifications delivered to clients.
    // Install the assembly resolver before the harness first needs LiteNetLib.
    private static readonly HashSet<object> aimRequests=new();
    private static int receivedMode=-1;

    private static bool CaptureShot(AuthorizationProfile profile,byte[] payload)
    {
        if(profile.IsAuthorized && profile.IsFullConnected && TechPistol.ValidAim(payload,out _) &&
            payload[0]==TechPistol.Laser) aimRequests.Add(profile.NetPeer);
        return false;
    }

    private static bool CaptureResize(ushort creatureId,byte mode)
    {
        if(creatureId==1234) receivedMode=mode;
        return false;
    }

    private static void SetTestScale()
    {
        var sizes=(System.Collections.IDictionary)AccessTools.Field(typeof(TechPistol),"sizes").GetValue(null);
        var type=AccessTools.Inner(typeof(TechPistol),"Resize");
        var active=Activator.CreateInstance(type,true);
        AccessTools.Field(type,"Mode").SetValue(active,TechPistol.Small);
        sizes.Add((ushort)1234,active);
    }

    // One CLR per player. Each has its own static settings, client or server,
    // revision counters and network thread. Only test barriers use the filesystem.
    private static void Cluster(int role,bool withPlugins = false)
    {
        if (withPlugins) StartManaged();
        var harmony=new Harmony("bz.network.cluster");
        harmony.CreateClassProcessor(typeof(Transport)).Patch();
        harmony.Patch(AccessTools.Method(typeof(TechPistol),role==0 ? "Receive":"ReceiveScale"),
            prefix:new HarmonyMethod(typeof(Integration),role==0 ? nameof(CaptureShot):nameof(CaptureResize)));
        RunCluster(role,withPlugins);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunCluster(int role,bool withPlugins)
    {
        string folder = role == 0 ? Path.Combine(Environment.GetEnvironmentVariable("BZ_TEST_SCRATCH"),
            "cluster", Guid.NewGuid().ToString("N")) : Environment.GetEnvironmentVariable("BZ_TEST_POOL");
        Directory.CreateDirectory(folder);
        string config = Path.Combine(folder, role + ".cfg");
        AccessTools.Field(typeof(Runtime), "ConfigPath").SetValue(null, config);
        var load = AccessTools.Method(typeof(Runtime), "Load");
        var first = Rules.Default.With(Key.Drive2, 210).With(Key.SteamJoin,1);
        var second = Rules.Create(Rules.Options.Select(o => o.Default == o.Min ? o.Max : o.Min).ToArray());
        var third = Rules.Default.With(Key.Cruise, 165).With(Key.Drive1, 150).With(Key.Coordinates, 1);
        string local = (role == 0 ? first : Rules.Default.With(Key.Drive2, 220 + role * 5)).Serialize();
        File.WriteAllText(config, local);
        load.Invoke(null, null);
        var events = new EventBasedNetListener();
        var net = new NetManager(events) { IPv6Enabled = false, AutoRecycle = true, UnsyncedEvents = true,
            UnsyncedReceiveEvent = true, UnsyncedDeliveryEvent = true, UpdateTime = 2 };
        string Marker(string kind, int index) => Path.Combine(folder, kind + index);
        void Mark(string kind) => File.WriteAllText(Marker(kind, role), "ok");
        bool Both(string kind) => File.Exists(Marker(kind, 1)) && File.Exists(Marker(kind, 2));
        void Await(Func<bool> done, string reason)
        {
            var time = Stopwatch.StartNew();
            while (!done() && time.ElapsedMilliseconds < 12000) { Transport.Tick(); Thread.Sleep(10); }
            Check(done(), reason);
        }

        if (role != 0)
        {
            if (withPlugins) Value("Capacity", 11 + role);
            Check(!Transport.IsHost, "guest did not inherit host state");
            NetworkClient.Client = net;
            events.NetworkReceiveEvent += (peer, reader, channel, delivery) => Call("ClientReceive",peer,reader,channel,delivery);
            events.PeerDisconnectedEvent += (peer, _) => Call("ClientLeft", peer);
            int port = int.Parse(Environment.GetEnvironmentVariable("BZ_TEST_PORT"));
            void Connect() => net.Connect("127.0.0.1", port, "3.0.5");
            void Disconnect()
            {
                net.FirstPeer.Disconnect();
                Await(() => Transport.Remote == null && net.ConnectedPeersCount == 0, "guest clear on leave");
                Transport.Tick();
                if (withPlugins)
                    Check((int)Value("Capacity") == 11 + role && (bool)Option("Lights") && (int)Option("Radius") == 10 && Clock(),
                        "restored guest plugin values");
            }
            void Expect(Rules rules, string stage)
            {
                Await(() => Runtime.Current?.Serialize() == rules.Serialize(), "rules " + stage);
                Check(Runtime.Current[Key.SteamJoin]==(stage=="changed"?0:1),"Steam joining setting " + stage);
                Runtime.Change(Key.Drive2, 250);
                Runtime.Change(Key.SteamJoin,1-rules[Key.SteamJoin]);
                Check(Runtime.Current.Serialize() == rules.Serialize(), "guest menu is read-only");
                Check(File.ReadAllText(config) == local, "host rules leave guest file unchanged");
                if (withPlugins)
                {
                    int wanted = stage == "joined" ? 27 : stage == "changed" ? 34 : 51;
                    Await(() => (int)Value("Capacity") == wanted && (int)Option("Radius") == wanted + 1 &&
                        (bool)Option("Lights") == (stage == "changed") && Clock() == (stage == "changed"), "plugin values " + stage);
                    Value("Capacity",2);
                    Check((int)Value("Capacity") == wanted, "guest plugin edit rejected");
                    Check(File.ReadAllText(managedConfig).Contains("Capacity = " + (11+role)), "guest plugin file unchanged");
                }
                Mark(stage);
            }
            try
            {
                Check(net.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, 0), "guest start");
                Connect();
                Expect(first, "joined");
                net.FirstPeer.Send(Wire.Snapshot(Guid.NewGuid(), 999, third), 0, DeliveryMethod.ReliableOrdered);
                Await(()=>File.Exists(Marker("fire",0)),"host ready to receive aim");
                var shot=new byte[13];
                shot[0]=TechPistol.Laser;
                BitConverter.GetBytes(1f).CopyTo(shot,9);
                Check(Transport.SendPistol(shot),"guest submits aim");
                Await(()=>receivedMode==TechPistol.Big,"host broadcasts resize");
                Mark("hit");
                Await(()=>receivedMode==0,"host resets size");
                Mark("clear");
                Expect(second, "changed");
                Check(!Transport.SendPistol(shot),"live disable prevents guest shots");
                if (role == 1)
                {
                    Disconnect();
                    Mark("away");
                    Await(() => File.Exists(Marker("return",0)), "wait for next host edit");
                    Connect();
                }
                Expect(third, "final");
                Await(()=>receivedMode==TechPistol.Small,"resize available on rejoin");
                Mark("seen");
                Await(() => File.Exists(Marker("close",0)), "host release");
                Disconnect();
                return;
            }
            finally { net.Stop(); NetworkClient.Client = null; }
        }

        var owner = (Server)FormatterServices.GetUninitializedObject(typeof(Server));
        AccessTools.Property(typeof(Server), "NetworkServer").SetValue(owner, net);
        Server.Instance = owner;
        owner.IsConnected = true;
        owner.Players = new Dictionary<string, AuthorizationProfile>();
        void SetPlugin(int size)
        {
            if (!withPlugins) return;
            Value("Capacity",size);
            Option("Radius",size + 1);
            Option("Lights",size == 34);
            Clock(size == 34);
            Transport.Tick();
        }
        SetPlugin(27);
        var requests = new ConcurrentQueue<NetPeer>();
        int rejected = 0;
        events.ConnectionRequestEvent += request =>
        {
            if (!(bool)Call("RequireMod", request)) return;
            if (request.Data.GetString() != "3.0.5") { request.Reject(); return; }
            requests.Enqueue(request.Accept());
        };
        events.PeerDisconnectedEvent += (peer, _) => Call("ServerLeft",peer);
        events.NetworkReceiveEvent += (peer, reader, channel, delivery) =>
        {
            if (!(bool)Call("ServerReceive",peer,reader,channel,delivery)) Interlocked.Increment(ref rejected);
        };
        void AuthorizeNext()
        {
            Await(() => !requests.IsEmpty, "next guest");
            Check(requests.TryDequeue(out var peer) && peer != null, "peer accepted");
            var profile = (AuthorizationProfile)FormatterServices.GetUninitializedObject(typeof(AuthorizationProfile));
            profile.NetPeer = peer;
            profile.IsAuthorized = true;
            profile.IpPortAddress = peer.ToString();
            owner.Players[profile.IpPortAddress] = profile;
            int prior=Transport.Playing;
            Call("First", profile);
            Check(Transport.Playing==prior,"loading profile excluded from resources");
            profile.IsFullConnected=true;
            Check(Transport.Playing==prior+1,"full player counted once");
        }
        void Reload(Rules rules, int delta)
        {
            File.WriteAllText(config, rules.Serialize());
            File.SetLastWriteTimeUtc(config, DateTime.UtcNow.AddSeconds(delta));
            load.Invoke(null, null);
            Check(Runtime.Current.Serialize() == rules.Serialize(), "host live reload");
        }
        var children = new List<Process>();
        try
        {
            Check(net.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, 0), "cluster on loopback only");
            var args = Environment.GetCommandLineArgs().Skip(2).Select(a => "\"" + a.TrimEnd('\\') + "\"");
            for (int i = 1; i <= 2; i++)
            {
                var child = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                    (withPlugins ? "pluginguest" : "guest") + i + " " + string.Join(" ",args)) {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
                    RedirectStandardOutput = true, RedirectStandardError = true };
                child.EnvironmentVariables["BZ_TEST_POOL"] = folder;
                child.EnvironmentVariables["BZ_TEST_PORT"] = net.LocalPort.ToString();
                children.Add(Process.Start(child));
            }
            AuthorizeNext();
            AuthorizeNext();
            Await(() => Both("joined") && Volatile.Read(ref rejected) == 2, "both clients joined, two writes rejected");
            Mark("fire");
            Await(()=>aimRequests.Count==2,"host receives both authenticated aim requests");
            Transport.BroadcastScale(1234,TechPistol.Big);
            Await(()=>Both("hit"),"both guests receive resize");
            Transport.BroadcastScale(1234,0);
            Await(()=>Both("clear"),"both guests receive reset");
            Check(ResourceScaling.Bonus(Runtime.Current,Transport.Playing)==1,"extra award for second active player");
            Check(Runtime.Current.Serialize() == first.Serialize(), "host settings unchanged");
            if (withPlugins) Check((int)Value("Capacity") == 27,"guest packets did not change host plugin");
            SetPlugin(34);
            Reload(second, 5);
            Await(() => Both("changed") && File.Exists(Marker("away",1)) &&
                  net.ConnectedPeersCount == 1, "both changed, one left");
            Await(() => Transport.Playing==1,"resource count drops when a guest leaves");
            SetPlugin(51);
            Reload(third, 10);
            SetTestScale();
            Transport.BroadcastScale(1234,TechPistol.Small);
            Mark("return");
            AuthorizeNext();
            Await(() => Both("final"), "rejoin and uninterrupted guest converge");
            Await(()=>Both("seen"),"resize snapshot for the returning guest");
            Check(Transport.Playing==2,"rejoin counted without duplicate player");
            Mark("close");
            foreach (var child in children)
            {
                Check(child.WaitForExit(5000) && child.ExitCode == 0, "guest completed");
                Console.Write(child.StandardOutput.ReadToEnd());
            }
            Await(() => net.ConnectedPeersCount == 0, "host has no stale peers");
        }
        finally
        {
            foreach (var child in children)
            {
                if (!child.HasExited && !child.WaitForExit(1000)) { child.Kill(); child.WaitForExit(); }
                Console.Error.Write(child.StandardError.ReadToEnd());
                child.Dispose();
            }
            net.Stop();
            Server.Instance = null;
        }
    }
}
