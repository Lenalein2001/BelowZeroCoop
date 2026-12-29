using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Reflection;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.Serialization;
using BelowZeroMods;
using HarmonyLib;
using LiteNetLib;
using Subnautica.Client.Core;
using Subnautica.Server.Core;

internal static partial class Integration
{
    // Both protocol endpoints use the released SteamSessions implementation.
    // Only the Steam friends/socket layer and the lobby endpoint are stand-ins.
    // Run after the host has loaded its real launcher profile, before starting
    // the separate LiteNetLib guest processes. Never touch the Steam client.
    private static void PrepareSteamReceipt(string pool)
    {
        const ulong host=76561198000000001, friend=host+1;
        const string example="Test09";
        var a=new FriendLink();
        var b=new FriendLink();
        a.Friends.Add(friend);
        b.Friends.Add(host);
        a.Other=b;
        b.Other=a;
        byte[] receipt=null;
        using var owner=new SteamSessions(a,host,_=>{},(_,_,_)=>throw new Exception("unexpected host join"));
        using var guest=new SteamSessions(b,friend,_=>{},(id,code,received)=>{
            Check(id==host && code==example && receipt==null,"one friend-bound invitation");
            receipt=received;
        });
        owner.Tick(1,example,false,true);
        Check(owner.Listening && !a.Advertised.Contains(example),"private host invitation");
        Check(SteamTarget.Parse(a.Advertised,out var target),"parse advertised Steam target");
        guest.Request(target,host,2,false);
        guest.Tick(3,null,true,false);
        owner.Incoming(17,4,friend,3);
        owner.Connected(4,friend);
        guest.Connected(b.Current,host);
        guest.Tick(3.1,null,true,false);
        owner.Tick(3.2,example,false,true);
        guest.Tick(3.3,null,true,false);
        Check(receipt!=null && receipt.SequenceEqual(ModShare.Id) && b.Messages==1 && a.Messages==1,
            "Steam protocol delivered the active host profile before mod transfer");
        string captured=Environment.GetEnvironmentVariable("BZ_TEST_STEAM_PROFILE");
        if(captured!=null) Check(ModSet.Hex(receipt)==captured,"in-game socket reply matches simulated handshake");
        Check(guest.Accepted.Account==host && guest.Accepted.Session==target.Session,"transfer bound to accepted Steam session");
        // Pass the authenticated target to the isolated client as part of the
        // simulated lobby lookup. Only the guest owns its restart files.
        File.WriteAllText(Path.Combine(pool,"host.target"),guest.Accepted.Argument);
        File.WriteAllText(Path.Combine(pool,"host.sha"),ModSet.Hex(receipt));
    }

    private static void SyncTest(string role)
    {
        new Harmony("bz.sync.test").CreateClassProcessor(typeof(Transport)).Patch();
        RunSync(role);
    }

    private static void RunSync(string role)
    {
        bool bootstrap=role=="bootstrap";
        bool steam=role.StartsWith("steam",StringComparison.Ordinal);
        const ulong friend=76561198000000002;
        bool hosting=role=="steamhost" || role=="host" || role=="arthost" || bootstrap;
        bool art=hosting ? steam || role=="arthost" || bootstrap : Environment.GetEnvironmentVariable("BZ_TEST_ART")=="1";
        bool online=!steam && art && Environment.GetEnvironmentVariable("BZ_TEST_ART_DOWNLOAD")=="1";
        string pool=hosting ? Path.Combine(Scratch,"sync",Guid.NewGuid().ToString("N").Substring(0,10)) : Environment.GetEnvironmentVariable("BZ_TEST_POOL");
        string home=Path.Combine(pool,hosting?"host":role=="steammismatch"?"mismatch":"guest");
        string storage=Path.Combine(home,"BelowZeroCoopMods","BepInEx");
        string local=Path.Combine(storage,"plugins");
        string sync=Path.Combine(storage,"Sync");
        string pending=Path.Combine(sync,"Pending.bin");
        string game=bootstrap?Directory.GetParent(PackPlugins).Parent.FullName:Path.Combine(home,"common","SubnauticaZero");
        string cachedArt=ModSet.PistolCache(storage);
        string donor=PistolArtwork.Paths(game,Directory.GetParent(storage).FullName)[0];
        Directory.CreateDirectory(local);
        CreateManagedProfile(storage);
        string Cli(string command,string input,int expected)
        {
            var psi=new ProcessStartInfo(Path.Combine(Scratch,"fixtures","BZModSync.exe"),command+" \""+game+"\"")
            { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true,RedirectStandardInput=true,RedirectStandardError=true };
            psi.EnvironmentVariables["LOCALAPPDATA"]=home;
            if(bootstrap) psi.EnvironmentVariables["APPDATA"]=Path.Combine(home,"roam");
            using var tool=Process.Start(psi);
            tool.StandardInput.WriteLine(input);
            tool.StandardInput.Close();
            var text=tool.StandardOutput.ReadToEnd()+tool.StandardError.ReadToEnd();
            Check(tool.WaitForExit(6000) && tool.ExitCode==expected,command+" expected "+expected+" "+text);
            return text;
        }
        if(steam && role!="steamrestart")
        {
            // Copy only the launcher's public pins and verified asset. The guest
            // starts without the host DLL, profile, approval or selection.
            string fixture=Environment.GetEnvironmentVariable("BZ_TEST_LAUNCHER");
            Directory.CreateDirectory(Path.GetDirectoryName(cachedArt));
            foreach(string name in new[]{"Standard.txt","SharedRuntime.txt"})
                File.Copy(Path.Combine(fixture,"Sync",name),Path.Combine(sync,name));
            File.Copy(ModSet.PistolCache(fixture),cachedArt);
            Check(PistolArtwork.Read(cachedArt)!=null,"verified offline artwork");
            if(hosting)
            {
                string dll=Path.Combine("BelowZeroReadouts","BelowZeroReadouts.dll");
                Directory.CreateDirectory(Path.Combine(local,"BelowZeroReadouts"));
                File.Copy(Path.Combine(fixture,"plugins",dll),Path.Combine(local,dll));
                var standard=ModSet.Capture(local).IncludePistol();
                Check(ModSet.Approved(storage,"Standard.txt",standard.Digest),"launcher release digest");
            }
            else Check(!Directory.EnumerateFiles(local).Any(),"empty guest plugins");
        }
        else if(bootstrap)
        {
            BootstrapHost(home,storage,game);
            var profile=ModSet.Capture(local).IncludePistol();
            Check(Cli("host","share "+profile.Digest.Substring(0,8),0).Contains("BZ Guest.zip"),"host prepared the approved guest pack");
            Check(GuestOffer.Active(storage,profile)!=null,"host binds guest pack to this assembly");
        }
        else if(hosting)
        {
            foreach(var bad in new[]{"","../x.dll","D:/x.dll","x.cfg","p/../a.dll","test.exe","G/CON.dll","a\\b.dll",
                "x.dll:foo.dll","c/aux.txt","z/Config.json","logs/debug.txt","./x.dll","trailing./a.dll","a//z.dll","X /f.dll",
                "a/secret.cfg","nul.png","config/set.json","C:/users/b/x.dll","mods/xx.ps1","a/b.lnk","sub/.hidden.dll"})
                Check(!ModSet.ValidName(bad),"invalid path "+bad);
            Populate(storage);
            File.Copy(Path.Combine(Scratch,"fixtures","BelowZeroReadouts.dll"),Path.Combine(local,"BelowZeroReadouts.dll"));
            var data=new byte[ModShare.Chunk*5+1234];
            new Random(5555).NextBytes(data);
            File.WriteAllBytes(Path.Combine(local,"Ordinary","Atlas.bundle"),data);
            File.WriteAllText(Path.Combine(local,"Ordinary","config.json"),"local");
            string oversized=Path.Combine(local,"Huge.bundle");
            using (var file=File.Create(oversized)) file.SetLength(ModSet.Limit+1);
            Check(ModSet.Inspect(storage,local,out var a)==null && a.Length==32,"large install remains local only");
            using (var file=File.OpenWrite(oversized)) file.WriteByte(1);
            Check(ModSet.Inspect(storage,local,out var b)==null && !a.SequenceEqual(b),"large profile still matches assets");
            Check(Cli("share","",2).Contains("32 MiB"),"oversized sharing refused");
            File.Delete(oversized);
            var set=ModSet.Capture(local);
            Check(set.Files.Count==4 && !set.Files.Any(x=>x.Path.Contains("config")),"no private config");
            if (art)
            {
                var original=PistolArtwork.Read(Environment.GetEnvironmentVariable("BZ_LOCAL_PISTOL_BUNDLE"));
                Check(original!=null,"expected host bundle fixture");
                Cli("share","share "+set.Digest.Substring(0,8),0);
                Directory.CreateDirectory(Path.GetDirectoryName(donor));
                File.WriteAllBytes(donor,original);
                Check(!ModSet.Inspect(storage,local,out _).RequiresPistol,"old approval does not opt in");
                var extended=set.IncludePistol();
                Check(extended.RequiresPistol && extended.Bytes.Length==set.Bytes.Length+64 &&
                    extended.Digest!=set.Digest && extended.Files.Count==set.Files.Count,"only the dependency ID crosses the game port");
                var badDigest=(byte[])extended.Bytes.Clone();
                badDigest[4]^=1;
                try { new ModSet(badDigest); throw new Exception("accepted different artwork"); }
                catch (InvalidDataException) { Check(true,"unknown artwork hash blocked"); }
                Cli("unshare","",0);
                set=extended;
            }
            foreach(int n in new[]{0,2,7,9,13,set.Bytes.Length-1})
            {
                try { new ModSet(set.Bytes.Take(n).ToArray()); throw new Exception("accepted truncated set"); }
                catch(IOException) { Check(true,"truncated set"); }
                catch(InvalidDataException) { Check(true,"invalid set"); }
            }
            var invalid=(byte[])set.Bytes.Clone();
            invalid[12+(art?64:0)]=(byte)'/';
            try { new ModSet(invalid); throw new Exception("accepted unsafe name"); }
            catch(InvalidDataException) { Check(true,"unsafe remote name"); }
            Check(Cli("share","",1).Contains("share ") && !File.Exists(Path.Combine(sync,"Share.txt")),"sharing needs consent");
            var display=Cli("share","share "+set.Digest.Substring(0,8),0);
            Check(display.Contains(PistolArtwork.Digest)==art,"host sees the exact dependency before sharing");
            Check(ModSet.Approved(storage,"Share.txt",set.Digest),"exact host approval");
            data[0]^=1;
            File.WriteAllBytes(Path.Combine(local,"Ordinary","Atlas.bundle"),data);
            var changed=ModSet.Inspect(storage,local,out _);
            Check(!ModSet.Approved(storage,"Share.txt",changed.Digest) && !changed.RequiresPistol,"asset change invalidates approval");
            data[0]^=1;
            File.WriteAllBytes(Path.Combine(local,"Ordinary","Atlas.bundle"),data);
            File.WriteAllText(Path.Combine(pool,"host.sha"),set.Digest);
        }
        var events=new EventBasedNetListener();
        var net=new NetManager(events){IPv6Enabled=false,UnsyncedEvents=true,UnsyncedReceiveEvent=true,AutoRecycle=true,UpdateTime=2};
        void WaitFor(Func<bool> done,string reason)
        {
            var timer=Stopwatch.StartNew();
            while(!done() && timer.ElapsedMilliseconds<12000){Transport.Tick();Thread.Sleep(10);}
            Check(done(),reason);
        }
        if(!hosting && role!="rejoin" && role!="steamrestart")
        {
            File.WriteAllText(Path.Combine(local,"local.txt"),"keep this");
            ModShare.Prepare(storage,game);
        }
        else ManagedSync.Start(storage,PackPlugins,null,Component,game);
        if (art && (hosting || role=="rejoin" || role=="steamrestart"))
        {
            Check(ModShare.Pistol!=null && ModSet.Hex(ModSet.Hash(ModShare.Pistol))==PistolArtwork.Digest,
                "game loader received the exact verified original artwork");
            Check(hosting ? steam || !File.Exists(cachedArt) : !File.Exists(donor),"host uses its own bundle and guest has no Sub 1");
        }

        if(!hosting)
        {
            NetworkClient.Client=net;
            int blocks=0,offers=0;
            events.NetworkReceiveEvent+=(peer,reader,channel,delivery)=>{
                bool offer=reader.AvailableBytes==58 && reader.RawData[reader.Position+5]==0xa1;
                if(reader.AvailableBytes>26 && reader.RawData[reader.Position+5]==0xa3)
                {
                    if(Interlocked.Increment(ref blocks)==1)
                    {
                        if(role=="interrupt"){peer.Disconnect();return;}
                        if(role=="damaged") reader.RawData[reader.Position+reader.AvailableBytes-1]^=1;
                    }
                }
                Call("ClientReceive",peer,reader,channel,delivery);
                if(offer) Interlocked.Increment(ref offers);
            };
            events.PeerDisconnectedEvent+=(peer,_)=>Call("ClientLeft",peer);
            try
            {
                Check(net.Start(IPAddress.Loopback,IPAddress.IPv6Loopback,0),"guest socket");
                if(role=="steamrestart")
                {
                    var plan=SteamReturn.Take(storage,SteamReturn.Ready);
                    Check(plan!=null && plan.Target.Argument==File.ReadAllText(Path.Combine(pool,"host.target")) &&
                        plan.Matches(friend,ModSet.Hex(ModShare.Id),DateTime.UtcNow.Ticks) &&
                        SteamReturn.Take(storage,SteamReturn.Ready)==null,"one-use approval matches the newly loaded guest profile before reconnect");
                }
                if(art && (role=="download" || role=="steamdownload" || role=="steammismatch"))
                {
                    // The Steam callback supplies this digest before BZ MP
                    // opens the LiteNetLib connection. Exercise the real offer.
                    string digest=File.ReadAllText(Path.Combine(pool,"host.sha"));
                    var expected=Enumerable.Range(0,32).Select(n=>Convert.ToByte(digest.Substring(n*2,2),16)).ToArray();
                    if(role=="steammismatch") expected[31]^=1;
                    AccessTools.Field(typeof(SteamJoin),"expectedProfile").SetValue(null,expected);
                    if(steam)
                    {
                        Check(SteamTarget.Parse(File.ReadAllText(Path.Combine(pool,"host.target")),out var target),"authenticated target fixture");
                        var plan=new SteamReturn(friend,target,ModSet.Hex(expected),DateTime.UtcNow.Ticks);
                        AccessTools.Field(typeof(SteamJoin),"negotiated").SetValue(null,plan);
                        Check(SteamJoin.ReturnFor(expected)==plan && SteamJoin.ReturnFor((byte[])expected.Clone())==null &&
                            SteamJoin.ReturnFor(null)==null,"only this connection inherits the authenticated rejoin plan");
                    }
                    AccessTools.Field(typeof(SteamJoin),"expectedAddress").SetValue(null,"127.0.0.1");
                    AccessTools.Field(typeof(SteamJoin),"expectedPort").SetValue(null,int.Parse(Environment.GetEnvironmentVariable("BZ_TEST_PORT")));
                    AccessTools.Field(typeof(SteamJoin),"expectedUntil").SetValue(null,SteamJoin.Now+30);
                    Check(SteamJoin.ExpectedProfile("127.0.0.2",int.Parse(Environment.GetEnvironmentVariable("BZ_TEST_PORT")))==null,
                        "another endpoint cannot inherit the Steam profile");
                    if(!steam) Directory.CreateDirectory(sync);
                    if(!steam) File.WriteAllText(Path.Combine(sync,"SharedRuntime.txt"),GuestOffer.RuntimeId(true,true));
                }
                var peer=net.Connect("127.0.0.1",int.Parse(Environment.GetEnvironmentVariable("BZ_TEST_PORT")),"3.0.5");
                if(role=="steammismatch")
                {
                    WaitFor(()=>Volatile.Read(ref offers)>0,"server offered active profile");
                    var until=Stopwatch.StartNew();
                    while(until.ElapsedMilliseconds<500) { Transport.Tick(); Thread.Sleep(10); }
                    Check(Volatile.Read(ref blocks)==0 && !File.Exists(pending) &&
                        !File.Exists(Path.Combine(sync,"SteamPending.txt")) && !File.Exists(Path.Combine(sync,"Current.txt")) &&
                        Transport.Remote==null && activated.Count==0,"wrong Steam profile rejected before transfer or admission");
                    Check(AccessTools.Field(typeof(SteamJoin),"offer").GetValue(null)==null &&
                        SteamReturn.Take(storage,SteamReturn.Request)==null,"mismatched Steam offer cannot prompt or schedule a restart");
                    peer.Disconnect();
                    WaitFor(()=>net.ConnectedPeersCount==0,"mismatch test finished");
                }
                else if(role=="interrupt" || role=="damaged")
                {
                    WaitFor(()=>Volatile.Read(ref blocks)>0 && net.ConnectedPeersCount==0,"invalid transfer disconnected");
                    Check(!File.Exists(pending) && !Directory.Exists(Path.Combine(sync,"Profiles")) &&
                        Transport.Remote==null && activated.Count==0,"failed transfer discarded");
                    Check(role=="interrupt" ? blocks==1 : blocks>5,"deliberate transfer fault");
                }
                else if(role=="download" || role=="steamdownload")
                {
                    WaitFor(()=>peer.ConnectionState==ConnectionState.Connected || File.Exists(pending),"transfer started");
                    if(peer.ConnectionState==ConnectionState.Connected) peer.Send(new byte[]{1,2,3},0,DeliveryMethod.ReliableOrdered);
                    WaitFor(()=>File.Exists(pending) && net.ConnectedPeersCount==0,"finished download");
                    Check(Transport.Remote==null && activated.Count==0 && !Directory.Exists(Path.Combine(sync,"Profiles")),
                        "no automatic execution or player authorization");
                    var set=new ModSet(File.ReadAllBytes(pending));
                    Check(set.Digest==File.ReadAllText(Path.Combine(pool,"host.sha")),"host file hash");
                    if(art)
                    {
                        Check(GuestOffer.ReadPointer(storage,"SteamPending.txt")==set.Digest,"Steam receipt tied to the completed transfer");
                        if(steam)
                        {
                            Check(set.RequiresPistol && set.Files.Count==1 && ModSet.Active(storage)==local &&
                                !ModSet.Approved(storage,Path.Combine("Approved",set.Digest+".txt"),set.Digest),
                                "fresh Steam transfer has no prior approval");
                            var offer=AccessTools.Field(typeof(SteamJoin),"offer").GetValue(null);
                            Check(offer!=null && (bool)AccessTools.Field(offer.GetType(),"Trusted").GetValue(offer),
                                "completed standard download offers a trusted restart");
                            var plan=(SteamReturn)AccessTools.Field(offer.GetType(),"Plan").GetValue(offer);
                            Check(plan.Target.Argument==File.ReadAllText(Path.Combine(pool,"host.target")) &&
                                plan.Matches(friend,set.Digest,DateTime.UtcNow.Ticks),"offer keeps the negotiated session and verified profile");
                            Check(SteamReturn.Take(storage,SteamReturn.Request)==null && SteamReturn.Take(storage,SteamReturn.Ready)==null,
                                "transfer alone does not consent to restart");
                            // Stand in for accepting the menu prompt. The launcher
                            // approval path is covered in its own clean fixture.
                            plan.Write(storage,SteamReturn.Request);
                            Console.WriteLine("Steam transfer complete "+set.Digest);
                            return;
                        }
                        File.Delete(Path.Combine(sync,"SharedRuntime.txt"));
                    }
                    string declined=Cli("review","",1);
                    Check(declined.Contains("trust ") && ModSet.Active(storage)==local && !File.Exists(cachedArt),"decline keeps local");
                    string consent="trust "+set.Digest.Substring(0,8);
                    if (art)
                    {
                        Check(set.RequiresPistol && declined.Contains(PistolArtwork.Digest) && !File.Exists(donor),
                            "guest sees the pinned artwork before approval");
                        try { set.Select(storage,game); throw new Exception("accepted missing art"); }
                        catch (InvalidDataException) { Check(true,"no activation before artwork verification"); }
                        Directory.CreateDirectory(Path.GetDirectoryName(cachedArt));
                        using (File.Open(cachedArt,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            Cli("review",consent,2);
                        Check(File.Exists(pending) && ModSet.Active(storage)==local &&
                            !File.Exists(Path.Combine(sync,"Approved",set.Digest+".txt")),"failed art preparation keeps prior profile and pending data");
                        if (!online) File.Copy(Environment.GetEnvironmentVariable("BZ_LOCAL_PISTOL_BUNDLE"),cachedArt,true);
                    }
                    string reviewed=Cli("review",consent,0);
                    Check(!File.Exists(pending) && ModSet.Inspect(storage,ModSet.Active(storage),out _).Digest==set.Digest,
                        "verified offline selection");
                    if (art)
                    {
                        Check(PistolArtwork.Read(cachedArt)!=null && !File.Exists(donor),"guest has the original bundle without a Sub 1 install");
                        Check(reviewed.Contains("Verified the original Tech Pistol")==online,"download only when missing");
                        if (online) Check(File.ReadAllText(Path.Combine(sync,"Assets","TechPistol-NOTICE.txt")).Contains("MrPurple6411"),
                            "cache includes publisher notice");
                        string blocked=Path.Combine(sync,"Assets","TechPistol.bundle");
                        byte[] bytes=File.ReadAllBytes(blocked);
                        bytes[0]^=1;
                        File.WriteAllBytes(blocked,bytes);
                        Check(Cli("check","",2).Contains("damaged") && File.ReadAllBytes(blocked)[0]==bytes[0],"check is read-only on a damaged cache");
                        try { ModShare.Prepare(storage,game); throw new Exception("accepted damaged art"); }
                        catch (InvalidDataException) { Check(ModShare.Pistol==null && ModShare.Id.All(b=>b==0),"game blocks damaged artwork"); }
                        bytes[0]^=1;
                        if(!online) File.WriteAllBytes(blocked,bytes);
                        Check(Cli("prepare","",0).Contains("Getting the original")==online && File.ReadAllBytes(blocked).SequenceEqual(bytes),
                            "approved profile can repair its cache");
                        Check(!Cli("prepare","",0).Contains("Getting the original"),"verified cache works offline");
                    }
                    Check(File.ReadAllText(Path.Combine(local,"local.txt"))=="keep this","guest files retained");
                    set.Stage(storage);
                    Check(!Cli("review","",0).Contains("Getting the original"),"cached approval needs no network");
                    Check(!File.Exists(pending),"returning trusted set");
                    string cache=Path.Combine(ModSet.Active(storage),"Ordinary","Atlas.bundle");
                    byte[] content=File.ReadAllBytes(cache);
                    File.WriteAllText(cache,"changed");
                    Check(Cli("check","",2).Contains("profile changed"),"changed cache blocked");
                    File.WriteAllBytes(cache,content);
                    Check(Cli("check","",0).Contains(set.Digest),"trusted cache matches");
                }
                else
                {
                    if(steam)
                    {
                        string digest=File.ReadAllText(Path.Combine(pool,"host.sha"));
                        Check(ModSet.Active(storage)!=local && !File.Exists(pending) &&
                            !File.Exists(Path.Combine(sync,"SteamPending.txt")) && ModSet.Hex(ModShare.Id)==digest &&
                            activated.SequenceEqual(new[]{"com.snmodding.nautilus","lena.bz.readouts"}),"standard selected on restart");
                        WaitFor(()=>Transport.Remote!=null && !Clock(),"host clock setting applied");
                        Check(!(bool)readouts.GetType().GetField("Numbers").GetValue(readouts),"guest numbers default");
                        File.WriteAllText(Path.Combine(pool,"guest.ready"),"ready");
                        WaitFor(()=>Transport.Remote?[Key.Pistol]==0 && !Clock() && (bool)readouts.GetType().GetField("Numbers").GetValue(readouts),"live host settings");
                        // Direct field writes bypass Nautilus controls. They must be
                        // corrected by the guest's next managed settings poll.
                        Clock(true);
                        readouts.GetType().GetField("Numbers").SetValue(readouts,false);
                        WaitFor(()=>!Clock() && (bool)readouts.GetType().GetField("Numbers").GetValue(readouts),
                            "host settings reasserted after local field changes");
                        Check(Transport.Remote?[Key.Pistol]==0,"guest did not change the host's built-in rule");
                        peer.Disconnect();
                        WaitFor(()=>Transport.Remote==null,"disconnect");
                        Transport.Tick();
                        Check(Clock() && !(bool)readouts.GetType().GetField("Numbers").GetValue(readouts),"private clock and numbers restored");
                        string dll=Path.Combine(ModSet.Active(storage),"BelowZeroReadouts","BelowZeroReadouts.dll");
                        File.AppendAllText(dll,"changed");
                        try { ModShare.Prepare(storage,game); throw new Exception("accepted tampered profile"); }
                        catch(InvalidDataException) { Check(true,"changed DLL rejected"); }
                        File.Delete(Path.Combine(sync,"Current.txt"));
                        Check(ModShare.Prepare(storage,game)==local && File.ReadAllText(Path.Combine(local,"local.txt"))=="keep this",
                            "local files restored");
                        Console.WriteLine("Steam restart, live settings, restoration and DLL rejection passed");
                        return;
                    }
                    WaitFor(()=>Transport.Remote!=null && (int)Value("Capacity")==41 && !Clock(),"real new profile gets host settings");
                    Check(activated.Count==4,"restarted guest loaded staged plugins");
                    Value("Capacity",11);
                    Check((int)Value("Capacity")==41,"guest write blocked after sync");
                    if (art)
                    {
                        File.WriteAllText(Path.Combine(pool,"guest.ready"),"ready");
                        WaitFor(()=>Transport.Remote?[Key.Pistol]==0 && (int)Value("Capacity")==43,
                            "host can change the pistol rule and a managed setting on the same connection");
                        Value("Capacity",12);
                        Check((int)Value("Capacity")==43 && ModShare.Pistol!=null,"live settings stay authoritative with original artwork");
                    }
                    peer.Disconnect();
                    WaitFor(()=>Transport.Remote==null,"disconnected");
                    Transport.Tick();
                    Check(Clock() && (int)Value("Capacity")==10,"private settings restored");
                    Cli("local","",0);
                    Check(ModSet.Active(storage)==local && File.Exists(Path.Combine(local,"local.txt")),"local selection restored");
                    if (art)
                    {
                        ModShare.Prepare(storage,game);
                        Check(ModShare.Pistol==null && File.Exists(cachedArt) && Cli("check","",0).Contains("built-in"),
                            "local profile ignores previous host artwork");
                    }
                }
            }
            finally {net.Stop();NetworkClient.Client=null;}
            return;
        }

        var server=(Server)FormatterServices.GetUninitializedObject(typeof(Server));
        AccessTools.Property(typeof(Server),"NetworkServer").SetValue(server,net);
        Server.Instance=server;
        server.IsConnected=true;
        server.MaxPlayer=4;
        server.Version="3.0.5";
        server.Players=new Dictionary<string,AuthorizationProfile>();
        int joins=0,passed=0;
        events.ConnectionRequestEvent+=request=>{
            if(!(bool)Call("RequireMod",request)) return;
            if(request.Data.GetString()!="3.0.5"){request.Reject();return;}
            var peer=request.Accept();
            var player=(AuthorizationProfile)FormatterServices.GetUninitializedObject(typeof(AuthorizationProfile));
            player.NetPeer=peer;
            player.IsAuthorized=true;
            player.IsFullConnected=true;
            Interlocked.Increment(ref joins);
            Call("First",player);
        };
        events.NetworkReceiveEvent+=(peer,reader,channel,delivery)=>{
            if((bool)Call("ServerReceive",peer,reader,channel,delivery)) Interlocked.Increment(ref passed);
        };
        events.PeerDisconnectedEvent+=(peer,_)=>Call("ServerLeft",peer);
        try
        {
            if(!steam) Value("Capacity",41);
            Clock(false);
            Transport.Tick();
            Check(net.Start(IPAddress.Loopback,IPAddress.IPv6Loopback,0),"mod host socket");
            if(steam) PrepareSteamReceipt(pool);
            if(bootstrap)
            {
                BootstrapClient(pool,storage,game,net.LocalPort);
                WaitFor(()=>net.ConnectedPeersCount==0,"portable helper left");
                Check(joins==0 && passed==0,"setup peers never join or deliver native messages");
                var approved=ModShare.Id;
                Cli("unshare","",0);
                ModShare.Prepare(storage,game);
                Check(!ModShare.Id.SequenceEqual(approved) && ModShare.LocalArtworkId.SequenceEqual(approved),
                    "guest ZIP matches verified local artwork with sharing off");
                byte[] hello=Wire.Hello(Guid.NewGuid());
                approved.CopyTo(hello,54);
                Check(Wire.Challenge(hello,0,hello.Length,true)!=Guid.Empty &&
                    Wire.Challenge(hello,0,hello.Length)==Guid.Empty,"only the host negotiates the verified artwork profile");
                hello[54]^=1;
                Check(Wire.Challenge(hello,0,hello.Length,true)==Guid.Empty,"a changed plugin profile stays blocked");
            }
            foreach(string stage in steam?new[]{"steammismatch","steamdownload","steamrestart"}:bootstrap?new[]{"rejoin"}:new[]{"interrupt","damaged","download","rejoin"})
            {
                var dirs=Environment.GetCommandLineArgs().Skip(2).ToArray();
                if (bootstrap)
                {
                    var guest=Path.Combine(pool,"guest");
                    var guestStorage=Path.Combine(guest,"BelowZeroCoopMods","BepInEx");
                    var runtime=GuestOffer.Runtime(guestStorage,Path.Combine(guest,"common","SubnauticaZero"));
                    dirs[0]=Path.Combine(GuestMP(guest),"Plugins");
                    dirs[dirs.Length-1]=Path.Combine(runtime,"plugins","SubnauticaMap_BZ");
                }
                var args=dirs.Select(a=>"\""+a.TrimEnd('\\')+"\"");
                var psi=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,stage+" "+string.Join(" ",args))
                { UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=pool,RedirectStandardOutput=true,RedirectStandardError=true };
                psi.EnvironmentVariables["BZ_TEST_POOL"]=pool;
                psi.EnvironmentVariables["BZ_TEST_ART"]=art?"1":"0";
                if (online) psi.EnvironmentVariables.Remove("BZ_LOCAL_PISTOL_BUNDLE");
                psi.EnvironmentVariables["BZ_TEST_PORT"]=net.LocalPort.ToString();
                using var child=Process.Start(psi);
                var timer=Stopwatch.StartNew();
                bool changed=false;
                while(!child.WaitForExit(10) && timer.ElapsedMilliseconds<(online?115000:22000))
                {
                    if(art && (stage=="rejoin" || stage=="steamrestart") && !changed && File.Exists(Path.Combine(pool,"guest.ready")))
                    {
                        Transport.Publish(Rules.Default.With(Key.Pistol,0));
                        if(steam) readouts.GetType().GetField("Numbers").SetValue(readouts,true); else Value("Capacity",43);
                        changed=true;
                    }
                    Transport.Tick();
                }
                if(!child.HasExited) {child.Kill();child.WaitForExit();throw new TimeoutException(stage);}
                Console.Write(child.StandardOutput.ReadToEnd());
                Check(child.ExitCode==0,stage+" "+child.StandardError.ReadToEnd());
                if(stage=="steamdownload")
                {
                    // This test double performs only the local handoff for a
                    // verified standard set. The production launcher runs in
                    // the isolated Windows launcher suite.
                    string root=Path.Combine(pool,"guest","BelowZeroCoopMods","BepInEx");
                    var request=SteamReturn.Take(root,SteamReturn.Request);
                    Check(request!=null && request.Target.Argument==File.ReadAllText(Path.Combine(pool,"host.target")) &&
                        request.Matches(friend,ModSet.Hex(ModShare.Id),DateTime.UtcNow.Ticks) &&
                        SteamReturn.Take(root,SteamReturn.Request)==null,"one-use request survived the guest process boundary");
                    Check(ModSet.Pending(root).Digest==request.Digest && GuestOffer.ReadPointer(root,"SteamPending.txt")==request.Digest &&
                        ModSet.Approved(root,"Standard.txt",request.Digest),"standard handoff tied to complete trusted guest download");
                    request.Write(root,SteamReturn.Ready);
                }
                if (art && (stage=="rejoin" || stage=="steamrestart")) Check(changed && (steam ? (bool)readouts.GetType().GetField("Numbers").GetValue(readouts) : (int)Value("Capacity")==43),"host retained live changes");
                WaitFor(()=>net.ConnectedPeersCount==0,"peer disconnected");
                Check(Volatile.Read(ref joins)==((stage=="rejoin" || stage=="steamrestart")?1:0) && Volatile.Read(ref passed)==0,
                    "only approved set enters the world");
            }
            if(steam) return;
            Cli("unshare","",0);
            Check(!File.Exists(Path.Combine(sync,"Share.txt")),"stop sharing");
            if (art) Check(!ModSet.Inspect(storage,local,out _).RequiresPistol,"revocation clears advertised dependency");
        }
        finally {net.Stop();Server.Instance=null;}
    }
}
