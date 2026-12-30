using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using HarmonyLib;
using Steamworks;
using Subnautica.API.Features;
using Subnautica.Client.Core;
using Subnautica.Client.Modules;
using Subnautica.Server.Core;
using UnityEngine.SceneManagement;
using UWE;
using Debug = UnityEngine.Debug;
using Network = Subnautica.API.Features.Network;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class SteamJoin
{
    private static SteamGateway gateway;
    private static bool readLaunch, closing, failed, advertised, warned;
    private static double next, deadline, retry;
    private static double waitingSince=-1;
    private static string lastStatus;
    private static int joining, generation;
    private static string expectedAddress;
    private static int expectedPort;
    private static double expectedUntil;
    private static byte[] expectedProfile;
    private static SteamReturn negotiated, resuming;
    private static bool waitingForNetwork, prompting;
    private static RestartOffer offer, awaitingLauncher;
    private sealed class RestartOffer
    {
        internal SteamReturn Plan;
        internal bool Trusted;
        internal double Deadline;
    }

    internal static SteamReturn ReturnFor(byte[] profile) =>
        profile!=null && ReferenceEquals(profile,expectedProfile) ? negotiated : null;

    // Called on the transfer worker. The menu and all Steam calls stay on Unity's thread.
    internal static void OfferReturn(SteamReturn plan,bool trusted) =>
        Interlocked.Exchange(ref offer,new RestartOffer{Plan=plan,Trusted=trusted,Deadline=Now+90});

    private static void Fallback(RestartOffer restart) => Notices.Enqueue(restart.Plan.Update!=null
        ? "Close Below Zero and open Below Zero Co-op to finish the update."
        : restart.Trusted
        ? "Close Below Zero and choose Join Game again in Steam."
        : "Close the game and open Below Zero Co-op to review the download.");

    private static void CheckRestart()
    {
        if(awaitingLauncher!=null)
        {
            CheckLauncher();
            return;
        }
        var current=Volatile.Read(ref offer);
        if(current==null || prompting) return;
        if(Now>=current.Deadline || Network.IsHost || Player.main || manualLookup!=null || gateway==null ||
            gateway.Self!=current.Plan.Self || gateway.Sessions.Connecting)
        {
            Interlocked.CompareExchange(ref offer,null,current);
            Fallback(current);
            return;
        }
        if(Busy || !Ready() || !uGUI.main.confirmation || uGUI.main.confirmation.gameObject.activeSelf) return;
        if(Interlocked.CompareExchange(ref offer,null,current)!=current) return;
        var plan=current.Plan;
        string root=ModShare.Storage;
        try
        {
            if(!plan.PendingMatches(root) || !File.Exists(SteamReturn.Launcher(root)))
            { Fallback(current); return; }
            prompting=true;
            uGUI.main.confirmation.Show(plan.Update!=null
                ? "A verified Below Zero Co-op update is ready. Restart to install it and rejoin your friend?"
                : current.Trusted
                ? "Your host's mods are ready. Restart Below Zero and rejoin your friend?"
                : "Close Below Zero to review your host's new mods? You'll rejoin only if you approve them.",
                accepted=>{
                    prompting=false;
                    if(!accepted)
                    {
                        if(plan.Update!=null)Notices.Enqueue("The update will install next time you open Below Zero Co-op.");
                        else Fallback(current);
                        return;
                    }
                    try
                    {
                        if(closing || Busy || !Ready() || gateway==null || gateway.Self!=plan.Self ||
                            gateway.Sessions.Connecting || !gateway.IsFriend(plan.Target.Account) ||
                            !plan.PendingMatches(root))
                        { Fallback(current); return; }
                        // Only the pinned local launcher can receive the fixed switch.
                        plan=new SteamReturn(plan.Self,plan.Target,plan.Digest,DateTime.UtcNow.Ticks,plan.Update);
                        SteamReturn.Clear(root,SteamReturn.Ack);
                        using(var file=SteamReturn.OpenLauncher(root))
                        {
                            plan.Write(root,SteamReturn.Request);
                            try
                            {
                                using var process=Process.Start(new ProcessStartInfo(file.Name,"--resume")
                                    {UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file.Name)});
                                if(process==null) throw new IOException();
                            }
                            catch { SteamReturn.Clear(root,SteamReturn.Request); throw; }
                        }
                        awaitingLauncher=new RestartOffer{Plan=plan,Trusted=current.Trusted,Deadline=Now+20};
                        Notices.Enqueue("Opening Below Zero Co-op…");
                    }
                    catch(Exception) { Fallback(current); }
                },null);
        }
        catch(Exception) { prompting=false; Fallback(current); }
    }

    private static void CheckLauncher()
    {
        var waiting=awaitingLauncher;
        var root=ModShare.Storage;
        try
        {
            if(Now<waiting.Deadline && !closing && gateway!=null && !Busy && Ready() &&
                gateway.Self==waiting.Plan.Self && !gateway.Sessions.Connecting &&
                gateway.IsFriend(waiting.Plan.Target.Account))
            {
                var answer=SteamReturn.Take(root,SteamReturn.Ack);
                if(answer==null) return;
                if(answer.Encode()==waiting.Plan.Encode() && waiting.Plan.PendingMatches(root))
                {
                    awaitingLauncher=null;
                    UnityEngine.Application.Quit();
                    return;
                }
            }
        }
        catch(Exception) { }
        awaitingLauncher=null;
        try { SteamReturn.Clear(root,SteamReturn.Request); } catch(Exception) { }
        Fallback(waiting);
    }

    // A newer explicit Steam join takes priority, even if it is later refused.
    internal static void Resume(SteamGateway link,bool explicitJoin)
    {
        if(ModShare.Storage==null) return;
        try
        {
            var plan=SteamReturn.Take(ModShare.Storage,SteamReturn.Ready);
            if(plan==null || explicitJoin) return;
            // After a launcher upgrade the host may also have extra mods.
            // Check the host profile in Begin, then run normal mod admission.
            if(Busy || (plan.Update!=null
                ? plan.Self!=link.Self || !plan.UpdateInstalled(ModShare.Storage)
                : !plan.Matches(link.Self,ModSet.Hex(ModShare.Id),DateTime.UtcNow.Ticks)))
            { Notices.Enqueue("Choose Join Game again in Steam."); return; }
            resuming=plan;
            link.Sessions.Request(plan.Target,0,Now,false);
        }
        catch(Exception) { Notices.Enqueue("Couldn't resume. Choose Join Game in Steam."); }
    }

    private static bool NetworkReady()
    {
        try
        {
            var api=NetBirdApi.Instance;
            return api!=null && !api.IsConnectingToNetwork() && !api.IsCommandRunning() &&
                api.IsReady() && !api.IsAnyError() && !string.IsNullOrEmpty(api.GetPeerIp());
        }
        catch(Exception) { return false; }
    }

    // BZ MP retries the same endpoint while starting the network client.
    // Direct joins and later manual lookups never inherit a Steam receipt.
    internal static byte[] ExpectedProfile(string address,int port) =>
        address==expectedAddress && port==expectedPort && Now<expectedUntil ? expectedProfile : null;
    internal static double Now => (double)Stopwatch.GetTimestamp()/Stopwatch.Frequency;
    internal static bool Available => gateway!=null;
    internal static bool CanCancel => gateway?.Sessions.CanCancel==true;
    internal static bool WaitingForNetwork => waitingForNetwork;
    internal static void CancelSearch()
    {
        if(!CanCancel)return;
        gateway.Sessions.CancelGuest();
        resuming=null;
        waitingForNetwork=false;
    }
    internal static bool Joining => joining!=0 || gateway?.Sessions.Connecting==true ||
        resuming!=null || awaitingLauncher!=null || prompting || Volatile.Read(ref offer)!=null;
    internal static void ListFriends(Action<string,Action> add)
        => ListFriends((_,name,join)=>add(name,join));
    internal static void ListFriends(Action<SteamTarget,string,Action> add)
    {
        if(gateway==null || Busy || !Ready())return;
        try { gateway.FindFriends(add); }
        catch(Exception ex) { Debug.LogWarning("[BZ Mods] Steam friends unavailable. "+ex.GetType().Name); }
    }
    internal static bool Busy => joining!=0 || Network.IsMultiplayerActive || Network.IsHost ||
        MultiplayerMainMenu.IsClicked || NetworkClient.IsConnectedToServer || NetworkClient.IsConnectingToServer ||
        NetworkServer.IsConnecting() || NetworkServer.IsConnected() || Player.main || ManagedSync.Failed ||
        manualLookup!=null || prompting;

    // The normal six-character menu lookup begins before NetworkClient sets any
    // flags. Let a manual join take priority over a pending Steam request.
    private static IEnumerator manualLookup;
    private static double manualDeadline;
    [HarmonyPostfix, HarmonyPatch(typeof(InviteCode),nameof(InviteCode.JoinServerAsync))]
    private static void TrackMenuJoin(InviteCode __instance,ref IEnumerator __result)
    {
        if(!ReferenceEquals(__instance,Network.InviteCode) || __result==null) return;
        expectedProfile=null;
        negotiated=resuming=null;
        Cancel(false);
        manualLookup=__result;
        manualDeadline=Now+90;
        __result=WatchLookup(__result);
    }

    private static IEnumerator WatchLookup(IEnumerator request)
    {
        try { while(request.MoveNext()) yield return request.Current; }
        finally
        {
            if(ReferenceEquals(manualLookup,request)) manualLookup=null;
            (request as IDisposable)?.Dispose();
        }
    }

    // Avoid joining from the title scene, a running solo save or an incomplete MP menu.
    internal static bool Ready()
    {
        if(!SceneManager.GetSceneByName("XMenu").isLoaded || !uGUI.isInitialized || !uGUI.main ||
            !uGUI.main.loading || !uGUI_MainMenu.main || !MainMenuRightSide.main || Settings.IsBepinexInstalled)
            return false;
        var groups=MainMenuRightSide.main.groups;
        return groups!=null && groups.Exists(g=>g && g.name==MultiplayerMainMenu.MULTIPLAYER_JOIN_GROUP_NAME);
    }

    internal static bool CanOffer(bool host,bool active,bool connected,bool failedBridge,
        int players,int limit,Rules rules) =>
        host && active && connected && !failedBridge && players>=0 && players<limit && rules?[Key.SteamJoin]==1;

    private static string HostCode()
    {
        var host=Server.Instance;
        if(host==null || !Network.IsHost || host.GetNetworkServer()==null) return null;
        return CanOffer(true,Network.IsMultiplayerActive,NetworkClient.IsConnected(),ManagedSync.Failed,
            host.GetConnectedPeerCount(),host.MaxPlayer,Runtime.Current) ? Network.InviteCode.GetInviteCode() : null;
    }

    internal static void Tick()
    {
        if(closing || Now<next) return;
        double now=Now;
        next=now+0.1;
        // Direct invite codes use the same flow even when Steam is offline.
        GuestDownload.Tick();
        try
        {
            if(failed) { Reset(); failed=false; retry=now+10; return; }
            if(manualLookup!=null && now>=manualDeadline) manualLookup=null;
            if(joining!=0 && now>deadline) Cancel(true);
            if(now<retry) return;
            if(PlatformUtils.main?.GetServices() is not PlatformServicesSteam ||
                SteamUtils.GetAppID().m_AppId!=848450 || !SteamUser.BLoggedOn())
            {
                if(gateway!=null) Reset();
                next=now+1;
                return;
            }
            ulong account=(ulong)SteamUser.GetSteamID();
            if(gateway!=null && gateway.Self!=account) Reset();
            if(gateway==null && account!=0)
            {
                gateway=new SteamGateway(account);
                Debug.Log("[BZ Mods] Steam friend joins ready.");
                if(!readLaunch) { readLaunch=true; gateway.Launch(true); }
            }
            if(gateway==null) return;

            var sessions=gateway.Sessions;
            CheckRestart();
            string code=HostCode()?.Trim();
            bool busy=Busy;
            bool menu=!busy && sessions.Connecting && Ready();
            if(menu && sessions.WaitingForMenu && !NetworkReady())
            {
                if(!waitingForNetwork) Notices.Enqueue("Waiting for BZ MP to connect to NetBird…");
                waitingForNetwork=true;
                menu=false;
            }
            else waitingForNetwork=false;
            sessions.Tick(now,code,menu,busy);
            if(!sessions.Connecting && joining==0) resuming=null;
            bool valid=SteamSessions.ValidCode(code);
            string status=string.IsNullOrEmpty(code)?"idle":!valid?"waiting for a supported BZ MP lobby":
                !sessions.SocketOpen?"opening relay socket":!sessions.Listening?"publishing friend session":
                gateway.JoinButton?"Join Game published":"available in Multiplayer";
            if(status!=lastStatus)
            {
                Debug.Log("[BZ Mods] Steam hosting: "+status+".");
                lastStatus=status;
            }
            if(sessions.Listening!=advertised)
            {
                advertised=sessions.Listening;
                if(advertised) Notices.Enqueue(gateway.JoinButton ? "Steam friends can now join your game." :
                    "Friends can join from Multiplayer on the main menu.");
            }
            if(string.IsNullOrEmpty(code) || advertised) { warned=false;waitingSince=-1; }
            else if(waitingSince<0) waitingSince=now;
            else if(!warned && now-waitingSince>=15)
            {
                warned=true;
                Notices.Enqueue(!valid ? "Waiting for a valid BZ MP lobby. Steam will retry automatically." :
                    !sessions.SocketOpen ? "Steam's relay is still connecting. We'll keep trying." :
                    "Steam hasn't published your session yet. Check your Steam connection. We'll keep trying.");
            }
        }
        catch(Exception ex)
        {
            CallbackError(ex);
            Reset();
            retry=now+10;
        }
    }

    internal static void CallbackError(Exception ex)
    {
        // Steam's callback dispatcher is shared with the game. Never throw
        // through it or write lobby credentials, launch text or account IDs.
        if(!failed) Debug.LogWarning("[BZ Mods] Steam join unavailable. "+ex.GetType().Name);
        failed=true;
    }

    internal static void Begin(ulong friend,string code,byte[] profile)
    {
        if(profile?.Length!=32 || Busy || !Ready() || !SteamSessions.ValidCode(code) || gateway==null || !gateway.IsFriend(friend)) return;
        var accepted=gateway.Sessions.Accepted;
        if(accepted.Account!=friend) return;
        string digest=ModSet.Hex(profile);
        if(resuming!=null && !resuming.Matches(gateway.Self,accepted,digest,DateTime.UtcNow.Ticks))
        {
            resuming=null;
            Notices.Enqueue("Your friend's session or mods changed. Choose Join Game again in Steam.");
            return;
        }
        resuming=null;
        negotiated=new SteamReturn(gateway.Self,accepted,digest,DateTime.UtcNow.Ticks);
        expectedProfile=null;
        joining=++generation;
        deadline=Now+90;
        try { CoroutineHost.StartCoroutine(Resolve(joining,friend,code,profile)); }
        catch { Cancel(true); throw; }
    }

    private static IEnumerator Resolve(int attempt,ulong friend,string code,byte[] profile)
    {
        // A fresh object keeps a failed API response from reusing a previous result.
        var request=new InviteCode().JoinServerAsync(code,response=>
        {
            if(joining!=attempt) return;
            joining=0;
            if(Now>=deadline || Busy || !Ready() || gateway==null || !gateway.IsFriend(friend) ||
                response==null || response.IsError || response.ServerPort<1 || response.ServerPort>65535 ||
                !IPAddress.TryParse(response.ServerIp,out _))
            {
                FailedJoin();
                return;
            }
            expectedAddress=response.ServerIp;
            expectedPort=response.ServerPort;
            expectedProfile=profile;
            expectedUntil=Now+45;
            NetworkClient.Connect(response.ServerIp,response.ServerPort);
        });
        try
        {
            while(joining==attempt && request.MoveNext()) yield return request.Current;
        }
        finally
        {
            (request as IDisposable)?.Dispose();
            if(joining==attempt) Cancel(true);
        }
    }

    private static void FailedJoin()
    {
        if(Network.IsMultiplayerActive || NetworkClient.IsConnectingToServer || NetworkClient.IsConnectedToServer) return;
        if(uGUI.isInitialized && uGUI.main && uGUI.main.loading) ZeroGame.StopLoadingScreen();
        Notices.Enqueue("Couldn't join the host. Check BZ MP and try Join Game again.");
    }

    private static void Cancel(bool notify)
    {
        if(joining==0) return;
        joining=0;
        if(notify) FailedJoin();
    }

    private static void Reset()
    {
        var old=gateway;
        expectedProfile=null;
        negotiated=resuming=null;
        waitingForNetwork=false;
        gateway=null;
        advertised=false;
        lastStatus=null;
        warned=false;
        waitingSince=-1;
        try { old?.Dispose(); }
        catch(Exception ex) { Debug.LogWarning("[BZ Mods] Steam cleanup failed. "+ex.GetType().Name); }
        Cancel(!closing);
    }

    // Drop the presence key and only our own callbacks before the game stops Steam.
    [HarmonyPrefix, HarmonyPatch(typeof(PlatformServicesSteam),nameof(PlatformServicesSteam.Shutdown))]
    internal static void Stop()
    {
        closing=true;
        Reset();
    }
}
