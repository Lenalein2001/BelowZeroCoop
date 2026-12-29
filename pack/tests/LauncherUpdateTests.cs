using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using BelowZeroMods;

internal static partial class Integration
{
    // Use the exact signed release built by Package.ps1. The simulated guest
    // reports an older version. No test-only trust anchor or network is needed.
    private static void LauncherUpdates()
    {
        const ulong host=76561198000000001, friend=host+1;
        const string example="Bx1PZ9";
        var image=File.ReadAllBytes(Environment.GetEnvironmentVariable("BZ_TEST_SIGNED_LAUNCHER"));
        var release=LauncherRelease.Inspect(image);
        Check(release!=null && release.Version==LauncherRelease.Current,"publisher signature on release bytes");
        int current=release.Version;
        Check(LauncherRelease.Name(current)==typeof(SteamSessions).Assembly.GetName().Version.ToString(3),"version bound to plugin");
        Check(LauncherRelease.Inspect(null)==null && LauncherRelease.Inspect(new byte[64])==null,"empty and short downloads");
        foreach(int i in new[]{0,image.Length/2,release.Size-1,release.Size,release.Size+16,release.Size+20,
            release.Size+24,release.Size+56,image.Length-1})
        {
            image[i]^=1;
            Check(LauncherRelease.Inspect(image)==null,"signed statement, signature and payload tamper check "+i);
            image[i]^=1;
        }
        var dir=Path.Combine(Scratch,"updates",Guid.NewGuid().ToString("N"));
        var source=Path.Combine(dir,"host","BepInEx");
        string path=SteamReturn.Launcher(source);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Directory.CreateDirectory(Path.Combine(source,"Sync"));
        File.WriteAllBytes(path,image);
        string launcherPin=Path.Combine(source,"Sync","Launcher.sha256");
        File.WriteAllText(launcherPin,ModSet.Hex(ModSet.Hash(image)));
        Check(LauncherRelease.Local(source)?.Length==image.Length,"local host publisher validation");
        Check(!LauncherRelease.Stage(source,image,current) && !LauncherRelease.Stage(source,image,current+1) &&
            !File.Exists(LauncherRelease.Staged(source)),"no same-version or older staging");
        Check(!SteamSessions.ValidLength(SteamSessions.RequestLength-1) &&
            !SteamSessions.ValidLength(SteamSessions.RequestLength+SteamSessions.BlockSize+1),"native read bounds");
        foreach(string variant in new[]{"valid","downgrade","corrupt","signature","offset","session","unfriend","interrupt","bad-source"})
        {
            bool good=variant=="valid";
            string guestRoot=Path.Combine(dir,variant,"BepInEx");
            var a=new FriendLink();
            var b=new FriendLink();
            a.Other=b; b.Other=a;
            a.Friends.Add(friend); b.Friends.Add(host);
            var notices=new List<string>();
            SteamReturn plan=null;
            void RejectJoin(ulong _,string code,byte[] profile)=>throw new Exception("world admission during a release mismatch");
            using var owner=new SteamSessions(a,host,notices.Add,RejectJoin,source);
            using var guest=new SteamSessions(b,friend,notices.Add,RejectJoin,guestRoot,
                request=>{Check(plan==null,"update prompt sent once");plan=request;},variant=="downgrade"?current+1:current-1);
            if(variant=="bad-source")File.WriteAllText(launcherPin,new string('0',64));
            owner.Tick(1,example,false,true);
            Check(SteamTarget.Parse(a.Advertised,out var target),"host presence");
            guest.Request(target,host,2,false);
            guest.Tick(2,null,true,false);
            owner.Incoming(17,4,friend,2);
            owner.Connected(4,friend);
            guest.Connected(b.Current,host);
            int blocks=0;
            bool injected=false;
            var clock=System.Diagnostics.Stopwatch.StartNew();
            double now=2;
            while(guest.Connecting && clock.Elapsed.TotalSeconds<25)
            {
                now+=0.002;
                owner.Tick(now,example,false,true);
                if(b.Inbox.Count!=0)
                {
                    var bytes=b.Inbox.Peek();
                    if(bytes[3]==3 && variant=="signature"){bytes[bytes.Length-33]^=1;injected=true;}
                    if(bytes[3]==5)
                    {
                        blocks++;
                        if(blocks==2)
                        {
                            injected=true;
                            switch(variant)
                            {
                                case "offset": bytes[20]^=1; break;
                                case "session": bytes[4]^=1; break;
                                case "corrupt": bytes[bytes.Length-1]^=1; break;
                                case "unfriend": b.Friends.Clear();break;
                                case "interrupt": guest.Left(b.Current); break;
                            }
                        }
                    }
                }
                guest.Tick(now,null,true,false);
                if(guest.Connecting && a.Inbox.Count==0 && b.Inbox.Count==0)Thread.Sleep(2);
            }
            Check(!guest.Connecting && guest.Accepted.Account==0 && !notices.Any(s=>s.Contains(example)),"bounded release-only connection "+variant);
            if(good)
            {
                Check(blocks==(release.Size+SteamSessions.BlockSize-1)/SteamSessions.BlockSize,
                    "block count "+blocks+" sent "+a.Messages+" requests "+b.Messages+" "+string.Join(" / ",notices));
                Check(LauncherRelease.Pending(guestRoot,out var saved)?.Version==current && saved.SequenceEqual(image),"identical release staged");
                Check(plan!=null && plan.Target.Account==host && plan.Target.Session==target.Session && plan.Self==friend &&
                    plan.Digest==ModSet.Hex(ModShare.Id) && plan.Update==release.Digest,"return bound to account, host, session, profile and update");
                Check(SteamReturn.Parse(plan.Encode(),DateTime.UtcNow.Ticks)?.Update==release.Digest &&
                    SteamReturn.Parse(plan.Encode()+"|more",DateTime.UtcNow.Ticks)==null,"strict update handoff");
                Check(!File.Exists(SteamReturn.Launcher(guestRoot)) && !File.Exists(LauncherRelease.Active(guestRoot)),
                    "the game never installs an executable");
                Console.WriteLine("Signed update transferred "+image.Length+" bytes in "+blocks+" blocks");
            }
            else
            {
                Check(injected || variant=="bad-source" || variant=="downgrade","fault delivered "+variant);
                Check(plan==null && !File.Exists(LauncherRelease.Staged(guestRoot)),"no pending download "+variant);
            }
        }
    }
}
