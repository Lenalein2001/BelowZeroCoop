using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BelowZeroMods;
using Steamworks;

internal static partial class Integration
{
    private sealed class FriendLink : IFriendLink
    {
        internal readonly HashSet<ulong> Friends=new();
        internal readonly List<uint> Closed=new();
        internal readonly Queue<byte[]> Inbox=new();
        internal FriendLink Other;
        internal string Advertised="";
        internal int Listens,Connections,Accepted,Messages;
        internal uint Current=100;
        internal bool CanPublish=true, FailedSend;
        public bool IsFriend(ulong id) => Friends.Contains(id);
        public bool HasPresence(string value) => Advertised==value;
        public uint Listen() { Listens++; return 17; }
        public void StopListening(uint value) => Check(value==17,"close existing listener");
        public uint Dial(ulong id) { Connections++; return ++Current; }
        public bool Accept(uint handle) { Accepted++; return true; }
        public void Close(uint handle) => Closed.Add(handle);
        public bool SetPresence(string value)
        {
            if(!CanPublish) return false;
            Advertised=value;
            return true;
        }
        public bool Send(uint handle,byte[] data)
        {
            if(FailedSend) return false;
            Other.Inbox.Enqueue(data);
            Messages++;
            return true;
        }
        public byte[] Read(uint handle) => Inbox.Count==0 ? null : Inbox.Dequeue();
    }

    private static void RejoinTests(ulong self, SteamTarget target, string profile)
    {
        long now=DateTime.UtcNow.Ticks;
        var plan=new SteamReturn(self,target,profile,now);
        string text=plan.Encode();
        long expiry=now+TimeSpan.FromMinutes(5).Ticks;
        Check(SteamReturn.Parse(text,expiry-1)?.Matches(self,target,profile,now)==true &&
            SteamReturn.Parse(text,expiry)==null && SteamReturn.Parse(text,now-1)==null,
            "rejoin lifetime is bounded in both directions");
        Check(!plan.Matches(self+1,target,profile,now) && !plan.Matches(self,target,new string('A',64),now) &&
            !plan.Matches(self,new SteamTarget(target.Account,Guid.NewGuid()),profile,now) &&
            !plan.Matches(self,new SteamTarget(target.Account+2,target.Session),profile,now),
            "rejoin requires the same player, profile, host and session");
        foreach(var bad in new[]{null,"",text+"|argument",text+"\n",text.Replace("|+bzfriend ","|+bzfriend -extra "),
            text.Replace("|+bzfriend ","|steam://run/848450/ "),text.Replace(profile,profile.Substring(1)),
            text.Replace(profile,new string('z',64)),new SteamReturn(target.Account,target,profile,now).Encode(),
            new SteamReturn(0,target,profile,now).Encode(),new SteamReturn(self,new SteamTarget(target.Account,Guid.Empty),profile,now).Encode()})
            Check(SteamReturn.Parse(bad,now)==null,"invalid rejoin record refused");

        string root=Path.Combine(Scratch,"return",Guid.NewGuid().ToString("N"),"BepInEx");
        plan.Write(root,SteamReturn.Request);
        Check(SteamReturn.Take(root,SteamReturn.Ready)==null,"unprocessed request cannot trigger a join");
        var requested=SteamReturn.Take(root,SteamReturn.Request);
        Check(requested?.Encode()==text && SteamReturn.Take(root,SteamReturn.Request)==null,"launcher consumes request once");
        requested.Write(root,SteamReturn.Ready);
        Check(SteamReturn.Take(root,SteamReturn.Ready)?.Encode()==text && SteamReturn.Take(root,SteamReturn.Ready)==null,
            "game consumes launch approval once");
        string path=Path.Combine(root,"Sync",SteamReturn.Ready);
        File.WriteAllText(path,new string('x',193));
        Check(SteamReturn.Take(root,SteamReturn.Ready)==null && !File.Exists(path),"discard oversized handoff");
        try { plan.Write(root,"../bad"); throw new Exception("accepted arbitrary handoff path"); }
        catch(ArgumentException) {Check(true,"only fixed handoff paths");}

        string launcher=SteamReturn.Launcher(root);
        Directory.CreateDirectory(Path.GetDirectoryName(launcher));
        var data=new byte[]{3,1,4,1,5};
        File.WriteAllBytes(launcher,data);
        try { using var unexpected=SteamReturn.OpenLauncher(root); throw new Exception("accepted unpinned launcher"); }
        catch(IOException) { Check(true,"launcher needs local pin"); }
        File.WriteAllText(Path.Combine(root,"Sync","Launcher.sha256"),ModSet.Hex(ModSet.Hash(data)));
        using(var allowed=SteamReturn.OpenLauncher(root)) Check(allowed.Length==data.Length,"exact pinned launcher accepted");
        File.AppendAllText(launcher,"x");
        try { using var unexpected=SteamReturn.OpenLauncher(root); throw new Exception("accepted modified launcher"); }
        catch(IOException) { Check(true,"modified launcher blocked before restart"); }
    }

    private static void SteamLauncherPins(ulong host,ulong friend,string code)
    {
        foreach(string variant in new[]{"match","different","missing","invalid","legacy"})
        {
            string dir=Path.Combine(Scratch,"steam-pins",variant);
            string source=Path.Combine(dir,"host");
            string destination=Path.Combine(dir,"guest");
            string pin=new string('A',64);
            Directory.CreateDirectory(Path.Combine(source,"Sync"));
            Directory.CreateDirectory(Path.Combine(destination,"Sync"));
            File.WriteAllText(Path.Combine(source,"Sync","Launcher.sha256"),pin);
            if(variant!="missing")
                File.WriteAllText(Path.Combine(destination,"Sync","Launcher.sha256"),
                    variant=="different"?new string('B',64):variant=="invalid"?"bad":pin);
            var a=new FriendLink();
            var b=new FriendLink();
            a.Other=b; b.Other=a;
            a.Friends.Add(friend); b.Friends.Add(host);
            var notices=new List<string>();
            int joins=0;
            using var owner=new SteamSessions(a,host,_=>{},(_,_,_)=>throw new Exception("host joined"),source);
            using var guest=new SteamSessions(b,friend,notices.Add,(_,received,_)=>{
                Check(received==code,"matching launcher lobby");
                joins++;
            },variant=="legacy"?null:destination);
            owner.Tick(1,code,false,true);
            Check(SteamTarget.Parse(a.Advertised,out var target),"pin test presence");
            guest.Request(target,host,2,false);
            guest.Tick(2,null,true,false);
            owner.Incoming(17,4,friend,2);
            owner.Connected(4,friend);
            guest.Connected(b.Current,host);
            guest.Tick(3,null,true,false);
            owner.Tick(4,code,false,true);
            bool match=variant=="match";
            Check(b.Inbox.Single().Length== (match?SteamSessions.ResponseLength:SteamSessions.RequestLength),
                "only matching launchers receive lobby details "+variant);
            guest.Tick(5,null,true,false);
            Check(!guest.Connecting && joins==(match?1:0) && guest.Accepted.Account==(match?host:0UL) &&
                (match || notices.Any(s=>s.Contains("same Below Zero Co-op launcher"))),"launcher comparison "+variant);
        }
    }

    private static void MenuTests()
    {
        string root=Path.Combine(Scratch,"start-menu");
        long now=DateTime.UtcNow.Ticks;
        var ticks=now.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var role in new[]{LaunchMenu.Multiplayer,LaunchMenu.Host,LaunchMenu.Friends})
        {
            LaunchMenu.Set(root,role);
            Check(LaunchMenu.Take(root)==role && LaunchMenu.Take(root)==null,"menu selection consumed once");
            Check(LaunchMenu.Parse(role+"|"+ticks,now+TimeSpan.TicksPerSecond*90)==null &&
                LaunchMenu.Parse(role+"|"+ticks,now-1)==null,"expired and future menu selection");
        }
        foreach(string value in new[]{"","friends|0","game|"+ticks,"host|"+ticks+"|save","friends|"+ticks+"\n",
            "multiplayer|"+ticks+"|guest","multiplayer|"+ticks+"|host","multiplayer|"+ticks+"|code"})
            Check(LaunchMenu.Parse(value,now)==null,"reject invalid menu selection");
        LaunchMenu.Set(root,LaunchMenu.Host);
        LaunchMenu.Set(root,null);
        Check(LaunchMenu.Take(root)==null,"normal startup clears the menu");
        Check(SteamMenu.Pages(0)==1 && SteamMenu.Pages(3)==1 && SteamMenu.Pages(4)==2 &&
            SteamMenu.Pages(19)==7,"friend picker pagination");
        Check(SteamMenu.ValidPage(1,4)==1 && SteamMenu.ValidPage(1,3)==0 &&
            SteamMenu.ValidPage(-1,5)==0 && SteamMenu.ValidPage(8,0)==0,"page resets when friends leave");
        for(int i=0;i<3;i++)
        {
            var row=SteamMenu.FriendSlot(i);
            Check(row.xMin>=13 && row.xMax<=387 && row.yMin>=144 && row.yMax<=308 &&
                row.height>=44 && (i==0 || SteamMenu.FriendSlot(i-1).yMax<row.yMin),
                "friend fits the visible list and leaves host and code actions clear");
        }
        Check(SteamMenu.FriendName(null)=="Steam friend" && SteamMenu.FriendName("\u202E   \t")=="Steam friend" &&
            SteamMenu.FriendName("Foo\n  Bar")=="Foo Bar" && !SteamMenu.FriendName("<b>test</b>").Contains("<") &&
            SteamMenu.FriendName(new string('F',25)).EndsWith("…"),"friend name fits one plain label");
    }

    private static void SteamTests()
    {
        MenuTests();
        const ulong host=76561198000000001, friend=host+1, other=host+2;
        const string example="Bx1PZ9";
        SteamLauncherPins(host,friend,example);
        var token=new SteamTarget(host,Guid.NewGuid());
        Check(SteamTarget.Parse(token.Argument,out var parsed) && parsed.Account==host && parsed.Session==token.Session,
            "Steam launch text round trip");
        Check(SteamTarget.Parse(new[]{"SubnauticaZero.exe","-windowed",SteamTarget.Switch,token.Argument.Split(' ')[1]},out _),
            "cold Steam command");
        foreach(var bad in new[]{null,"","steam://join","+bzfriend 0.0000",new string('a',1025),token.Argument+"!",
            token.Argument+" "+token.Argument,token.Argument.Replace(host.ToString(), "76561197960265728"),
            token.Argument.Replace(host.ToString(),"18446744073709551615"),new SteamTarget(host,Guid.Empty).Argument})
            Check(!SteamTarget.Parse(bad,out _),"bad launch text");
        foreach(var bad in new[]{null,"","12345"," abc12","abc12?","1234567","abcd\n0","ABCé12"})
            Check(!SteamSessions.ValidCode(bad),"invalid lobby code");
        Check(SteamSessions.ValidCode(example),"mixed-case lobby");
        Check(SteamGateway.MayWrite(token.Argument,null,host) && !SteamGateway.MayWrite(token.Argument,null,friend) &&
            !SteamGateway.MayWrite("another application",null,host),"reclaim only our own stale join field");
        Check(SteamGateway.FriendTarget(host,"unrelated",token.Argument,out var fallback) &&
            fallback.Session==token.Session && !SteamGateway.FriendTarget(friend,token.Argument,null,out _),
            "in-game friend fallback still requires the matching Steam identity");
        Check(GameRichPresenceJoinRequested_t.k_iCallback==337 && SteamGateway.Port<1000 &&
            typeof(SteamFriends).Assembly.GetName().Name=="com.rlabrecque.steamworks.net","installed Steam wrapper");
        Check(SteamJoin.CanOffer(true,true,true,false,1,8,Rules.Default),"host can publish");
        Check(!SteamJoin.CanOffer(false,true,true,false,1,8,Rules.Default) &&
            !SteamJoin.CanOffer(true,false,true,false,1,8,Rules.Default) &&
            !SteamJoin.CanOffer(true,true,false,false,1,8,Rules.Default) &&
            !SteamJoin.CanOffer(true,true,true,true,1,8,Rules.Default) &&
            !SteamJoin.CanOffer(true,true,true,false,8,8,Rules.Default) &&
            !SteamJoin.CanOffer(true,true,true,false,1,8,Rules.Default.With(Key.SteamJoin,0)),
            "no guest, inactive, disconnected, failed, full or disabled host");
        var a=new FriendLink();
        var b=new FriendLink();
        a.Other=b; b.Other=a;
        var notices=new List<string>();
        var joins=new List<string>();
        using var owner=new SteamSessions(a,host,notices.Add,(_,_,_)=>throw new Exception("owner joined"));
        using var guest=new SteamSessions(b,friend,notices.Add,(id,code,profile)=>{
            Check(id==host,"selected friend only");
            Check(profile.Length==32 && profile.SequenceEqual(ModShare.Id),"private Steam profile matches");
            var state=new GuestState(Guid.NewGuid()){SteamProfile=profile};
            Check(state.AcceptsOffer(ModShare.Id),"accept matching Steam download");
            var otherId=(byte[])profile.Clone();
            otherId[31]^=1;
            Check(!state.AcceptsOffer(otherId),"reject an offer different from the Steam response");
            Check(new GuestState(Guid.NewGuid()).AcceptsOffer(otherId),"direct join unaffected");
            joins.Add(code);
        });
        a.Friends.Add(friend);
        b.Friends.Add(host);
        owner.Tick(1,null,false,false);
        Check(a.Listens==0 && a.Advertised=="","no presence before hosting");
        a.CanPublish=false;
        owner.Tick(2,example,false,true);
        owner.Incoming(17,1,friend,2);
        Check(!owner.Listening && a.Accepted==0 && a.Closed.Contains(1),"failed publication denies requests");
        a.CanPublish=true;
        owner.Tick(3,example,false,true);
        Check(!owner.Listening,"back off after failed publication");
        owner.Tick(12,example,false,true);
        Check(owner.Listening && a.Listens==1 && SteamTarget.Parse(a.Advertised,out _),"ready and retry");
        var text=a.Advertised;
        a.Advertised="";
        owner.Tick(17,"  "+example+" ",false,true);
        Check(a.Advertised==text && a.Listens==1,"lost Steam presence returns on the same socket and session");
        Check(!text.Contains(example) && !text.Contains("127.0.0.1") && text.Length<256,"no invite or address in presence");
        SteamTarget.Parse(text,out var target);
        owner.Tick(13,example,false,true);
        Check(a.Advertised==text && a.Listens==1,"idempotent host");
        owner.Incoming(17,2,other,13);
        owner.Incoming(19,3,friend,13);
        Check(a.Accepted==0 && a.Closed.Contains(2) && !a.Closed.Contains(3),"stranger rejected, foreign listener untouched");
        guest.Request(target,other,13,false);
        guest.Request(target,host,13,true);
        guest.Request(new SteamTarget(friend,Guid.NewGuid()),0,13,false);
        Check(!guest.Connecting,"mismatch, self and busy rejected");
        guest.Request(target,0,13,false);
        Check(guest.CanCancel,"cancel while waiting for NetBird");
        guest.CancelGuest();
        guest.Tick(13.5,null,true,false);
        Check(!guest.Connecting && !guest.CanCancel && b.Connections==0,"cancel does not dial later");
        guest.Request(target,0,14,false);
        guest.Tick(15,null,false,false);
        Check(guest.Connecting && b.Connections==0,"wait for menu");
        guest.Request(target,host,16,false);
        guest.Tick(17,null,true,false);
        guest.Request(target,host,17,false);
        Check(b.Connections==1 && guest.Connecting,"a single outgoing connection");
        owner.Incoming(17,4,friend,17);
        owner.Incoming(17,5,friend,17);
        Check(a.Accepted==1 && a.Closed.Contains(5),"single channel per friend");
        owner.Connected(4,friend);
        guest.Connected(b.Current,host);
        guest.Tick(17.1,null,true,false);
        byte[] first=a.Inbox.Peek();
        Check(first.Length==SteamSessions.RequestLength && b.Messages==1,"one session request");
        owner.Tick(17.2,example,false,true);
        var answer=b.Inbox.Peek();
        Check(answer.Length==SteamSessions.ResponseLength && a.Messages==1 && joins.Count==0,"private response");
        guest.Tick(17.3,null,true,false);
        Check(joins.SequenceEqual(new[]{example}) && b.Closed.Contains(b.Current) && !guest.Connecting,"join host exactly once");
        guest.Request(target,host,17.4,false);
        Check(!guest.Connecting && notices.All(line=>!line.Contains(example)),"suppress callback echoes and keep code private");
        owner.Left(4);
        Check(guest.Accepted.Account==host && guest.Accepted.Session==target.Session,
            "completed handshake retains the authenticated Steam target");
        RejoinTests(friend,guest.Accepted,ModSet.Hex(ModShare.Id));
        a.CanPublish=false;
        owner.Tick(18,null,false,true);
        Check(!owner.Listening && a.Advertised==text,"failed removal still closes listener");
        a.CanPublish=true;
        owner.Tick(18.5,null,false,true);
        Check(!owner.Listening && a.Advertised=="","presence withdrawn");
        owner.Tick(19,example,false,true);
        Check(SteamTarget.Parse(a.Advertised,out var next) && next.Session!=target.Session,"fresh session after full or disabled");
        owner.Incoming(17,6,friend,19);
        owner.Connected(6,friend);
        a.Inbox.Enqueue(first);
        owner.Tick(19.2,example,false,true);
        Check(a.Closed.Contains(6) && a.Messages==1,"stale session cannot get the current code");
        owner.Incoming(17,7,friend,20);
        owner.Connected(7,other);
        Check(a.Closed.Contains(7),"different accepted identity");
        owner.Incoming(17,8,friend,21);
        owner.Connected(8,friend);
        owner.Tick(42,example,false,true);
        Check(a.Closed.Contains(8),"timeout releases host slot");
        owner.Incoming(17,9,friend,43);
        owner.Connected(9,friend);
        a.Friends.Clear();
        var current=(byte[])first.Clone();
        next.Session.ToByteArray().CopyTo(current,4);
        a.Inbox.Enqueue(current);
        owner.Tick(43.1,example,false,true);
        Check(a.Closed.Contains(9) && a.Messages==1,"unfriended before answer");
        guest.Request(target,host,44,false);
        guest.Tick(44,null,true,false);
        guest.Connected(b.Current,other);
        Check(!guest.Connecting,"unexpected host identity");
        guest.Request(target,host,48,false);
        guest.Tick(48,null,true,false);
        guest.Tick(69,null,true,false);
        Check(!guest.Connecting,"dial timeout");
        guest.Request(target,host,70,false);
        guest.Tick(251,null,true,false);
        Check(!guest.Connecting && b.Connections==3,"expired startup join");
        guest.Request(target,host,255,false);
        guest.Tick(255,null,true,false);
        guest.Connected(b.Current,host);
        guest.Tick(256,null,false,true);
        Check(!guest.Connecting && b.Messages==1,"menu departure cancels join");
        int tick=260;
        var invalid=(byte[])answer.Clone();
        invalid[SteamSessions.RequestLength]=0;
        foreach(var bad in new[]{Array.Empty<byte>(),first,answer.Take(25).ToArray(),answer.Concat(new byte[]{1}).ToArray(),
            invalid,new byte[26],new byte[4096]})
        {
            guest.Request(target,host,tick,false);
            guest.Tick(tick,null,true,false);
            guest.Connected(b.Current,host);
            b.Inbox.Enqueue(bad);
            guest.Tick(tick+0.2,null,true,false);
            Check(!guest.Connecting && b.Inbox.Count==0 && joins.Count==1,"malformed response fails closed");
            tick+=5;
        }
        b.FailedSend=true;
        guest.Request(target,host,tick,false);
        guest.Tick(tick,null,true,false);
        guest.Connected(b.Current,host);
        guest.Tick(tick+0.2,null,true,false);
        Check(!guest.Connecting && joins.Count==1,"failed send closes socket");
        b.Friends.Clear();
        guest.Request(target,host,tick+4,false);
        guest.Tick(tick+4,null,true,false);
        Check(!guest.Connecting && joins.Count==1,"removed friend cannot trigger join");
        // A restarted guest has no cached code. Reauthenticate with the host's
        // current presence, then prove a rotated session refuses the old target.
        a.Friends.Add(friend);
        // The fake link uses one queue across handles. Drop requests from the
        // deliberately malformed-response tests on the previous guest socket.
        a.Inbox.Clear();
        var fresh=new FriendLink { Other=a };
        fresh.Friends.Add(host);
        a.Other=fresh;
        var rejoin=new SteamReturn(friend,next,ModSet.Hex(ModShare.Id),DateTime.UtcNow.Ticks);
        var replies=new List<string>();
        using var restarted=new SteamSessions(fresh,friend,notices.Add,(id,code,profile)=>{
            Check(id==host && code==example,"fresh reply from the requested friend");
            replies.Add(ModSet.Hex(profile));
        });
        void Retry(SteamTarget destination,double start,uint handle)
        {
            restarted.Request(destination,0,start,false);
            restarted.Tick(start,null,false,false);
            Check(restarted.WaitingForMenu,"hold rejoin until BZ MP is ready");
            restarted.Tick(start+1,null,true,false);
            owner.Incoming(17,handle,friend,start+1);
            owner.Connected(handle,friend);
            restarted.Connected(fresh.Current,host);
            restarted.Tick(start+1.1,null,true,false);
            owner.Tick(start+1.2,example,false,true);
            if(a.Closed.Contains(handle)) restarted.Left(fresh.Current);
            else restarted.Tick(start+1.3,null,true,false);
            owner.Left(handle);
        }
        Retry(rejoin.Target,tick+10,10);
        Check(replies.Count==1 && rejoin.Matches(friend,restarted.Accepted,replies[0],DateTime.UtcNow.Ticks) &&
            fresh.Messages==1 && fresh.Inbox.Count==0,"restart needs a fresh authenticated reply from the same friend");
        owner.Tick(tick+12,null,false,true);
        owner.Tick(tick+13,example,false,true);
        Retry(rejoin.Target,tick+16,11);
        Check(a.Closed.Contains(11) && replies.Count==1 && fresh.Messages==2 && !restarted.Connecting,
            "restarted host with identical invite cannot reuse the previous session");
        owner.Dispose();
        Check(a.Advertised=="" && !owner.Listening,"shutdown clears presence");
    }
}
