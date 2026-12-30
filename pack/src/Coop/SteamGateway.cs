using System;
using System.Runtime.InteropServices;
using Steamworks;
using State = Steamworks.ESteamNetworkingConnectionState;

// Keep all native Steam operations on the existing Unity callback thread.
namespace BelowZeroMods;

internal sealed class SteamGateway : IFriendLink, IDisposable
{
    internal const int Port=417;
    private static readonly SteamNetworkingConfigValue_t[] RelayOnly={
        new()
        {
            m_eValue=ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_P2P_Transport_ICE_Enable,
            m_eDataType=ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32,
            m_val=new SteamNetworkingConfigValue_t.OptionValue { m_int32=0 }
        }
    };
    private readonly IntPtr[] inbox=new IntPtr[1];
    private Callback<GameRichPresenceJoinRequested_t> requested;
    private Callback<NewUrlLaunchParameters_t> launch;
    private Callback<SteamNetConnectionStatusChangedCallback_t> changed;
    internal readonly SteamSessions Sessions;
    internal readonly ulong Self;
    private string owned;
    private bool closed;

    internal SteamGateway(ulong account)
    {
        Self=account;
        SteamNetworkingUtils.InitRelayNetworkAccess();
        Sessions=new SteamSessions(this,account,Notices.Enqueue,SteamJoin.Begin,ModShare.Storage,
            plan=>SteamJoin.OfferReturn(plan,true));
        try
        {
            requested=Callback<GameRichPresenceJoinRequested_t>.Create(Request);
            launch=Callback<NewUrlLaunchParameters_t>.Create(_=>Launch(false));
            changed=Callback<SteamNetConnectionStatusChangedCallback_t>.Create(Change);
        }
        catch { Dispose(); throw; }
    }

    private void Request(GameRichPresenceJoinRequested_t info)
    {
        if(closed) return;
        try
        {
            if(SteamTarget.Parse(info.m_rgchConnect,out var target))
                Sessions.Request(target,(ulong)info.m_steamIDFriend,SteamJoin.Now,SteamJoin.Busy);
        }
        catch(Exception ex) { SteamJoin.CallbackError(ex); }
    }

    internal void Launch(bool cold)
    {
        if(closed) return;
        try
        {
            SteamApps.GetLaunchCommandLine(out var command,2048);
            bool explicitJoin=SteamTarget.Parse(command,out var target) ||
                (cold && SteamTarget.Parse(Environment.GetCommandLineArgs(),out target));
            if(cold) SteamJoin.Resume(this,explicitJoin);
            if(explicitJoin) Sessions.Request(target,0,SteamJoin.Now,SteamJoin.Busy);
        }
        catch(Exception ex) { SteamJoin.CallbackError(ex); }
    }

    private void Change(SteamNetConnectionStatusChangedCallback_t info)
    {
        if(closed) return;
        uint socket=(uint)info.m_info.m_hListenSocket;
        uint handle=(uint)info.m_hConn;
        if(!Sessions.Owns(socket,handle)) return;
        try
        {
            var identity=info.m_info.m_identityRemote;
            ulong account=identity.m_eType==ESteamNetworkingIdentityType.k_ESteamNetworkingIdentityType_SteamID ?
                identity.GetSteamID64() : 0;
            switch(info.m_info.m_eState)
            {
                case State.k_ESteamNetworkingConnectionState_Connecting:
                    Sessions.Incoming(socket,handle,account,SteamJoin.Now);
                    break;
                case State.k_ESteamNetworkingConnectionState_Connected:
                    Sessions.Connected(handle,account);
                    break;
                case State.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case State.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    Sessions.Left(handle);
                    break;
            }
        }
        catch(Exception ex) { SteamJoin.CallbackError(ex); }
    }

    public bool IsFriend(ulong account) => account!=Self &&
        SteamFriends.GetFriendRelationship(new CSteamID(account))==EFriendRelationship.k_EFriendRelationshipFriend;
    public uint Listen()
    {
        SteamNetworkingUtils.InitRelayNetworkAccess();
        return (uint)SteamNetworkingSockets.CreateListenSocketP2P(Port,RelayOnly.Length,RelayOnly);
    }
    public void StopListening(uint listener) => SteamNetworkingSockets.CloseListenSocket((HSteamListenSocket)listener);
    public uint Dial(ulong account)
    {
        SteamNetworkingUtils.InitRelayNetworkAccess();
        SteamNetworkingIdentity identity=default;
        identity.SetSteamID64(account);
        return (uint)SteamNetworkingSockets.ConnectP2P(ref identity,Port,RelayOnly.Length,RelayOnly);
    }
    public bool Accept(uint handle) =>
        SteamNetworkingSockets.AcceptConnection((HSteamNetConnection)handle)==EResult.k_EResultOK;
    public void Close(uint handle) =>
        SteamNetworkingSockets.CloseConnection((HSteamNetConnection)handle,1000,"",false);

    private const string FriendSession="bz_coop";
    internal bool JoinButton { get; private set; }

    internal static bool MayWrite(string existing,string previous,ulong self) =>
        string.IsNullOrEmpty(existing) || existing==previous ||
        (SteamTarget.Parse(existing,out var old) && old.Account==self);

    public bool HasPresence(string value)
    {
        var me=new CSteamID(Self);
        JoinButton=SteamFriends.GetFriendRichPresence(me,"connect")==value;
        // Retry the primary Steam join button even if the private friend
        // listing is still available.
        return JoinButton && SteamFriends.GetFriendRichPresence(me,FriendSession)==value;
    }

    public bool SetPresence(string value)
    {
        var me=new CSteamID(Self);
        string existing=SteamFriends.GetFriendRichPresence(me,"connect");
        string alternate=SteamFriends.GetFriendRichPresence(me,FriendSession);
        bool primaryAllowed=MayWrite(existing,owned,Self);
        bool alternateAllowed=MayWrite(alternate,owned,Self);
        bool clear=string.IsNullOrEmpty(value);
        bool primary=primaryAllowed && (existing==value || SteamFriends.SetRichPresence("connect",value));
        bool listed=alternateAllowed && (alternate==value || SteamFriends.SetRichPresence(FriendSession,value));
        JoinButton=!clear && primary;
        if(clear) return (!primaryAllowed || primary) && (!alternateAllowed || listed);
        if(primary || listed)owned=value;
        return primary || listed;
    }

    internal static bool FriendTarget(ulong id,string primary,string alternate,out SteamTarget target) =>
        (SteamTarget.Parse(primary,out target) && target.Account==id) ||
        (SteamTarget.Parse(alternate,out target) && target.Account==id);

    internal bool Target(CSteamID friend,out SteamTarget target)
    {
        target=default;
        return IsFriend((ulong)friend) && SteamFriends.GetFriendGamePlayed(friend,out var game) &&
            game.m_gameID.AppID().m_AppId==848450 && FriendTarget((ulong)friend,
            SteamFriends.GetFriendRichPresence(friend,"connect"),
            SteamFriends.GetFriendRichPresence(friend,FriendSession),out target);
    }

    internal void FindFriends(Action<SteamTarget,string,Action> add)
    {
        const EFriendFlags flags=EFriendFlags.k_EFriendFlagImmediate;
        int total=SteamFriends.GetFriendCount(flags);
        for(int i=0;i<total;i++)
        {
            var id=SteamFriends.GetFriendByIndex(i,flags);
            if(!Target(id,out var listed))continue;
            string name=SteamMenu.FriendName(SteamFriends.GetFriendPersonaName(id));
            add(listed,"Join "+name,()=>{
                try
                {
                    if(!closed && Target(id,out var current) && current.Session==listed.Session)
                        Sessions.Request(current,(ulong)id,SteamJoin.Now,SteamJoin.Busy);
                    else Notices.Enqueue("Your friend's session changed. Choose them again from Steam friends.");
                }
                catch(Exception e) { SteamJoin.CallbackError(e); }
            });
        }
    }

    public bool Send(uint handle,byte[] bytes)
    {
        var pinned=GCHandle.Alloc(bytes,GCHandleType.Pinned);
        try
        {
            return SteamNetworkingSockets.SendMessageToConnection((HSteamNetConnection)handle,
                pinned.AddrOfPinnedObject(),(uint)bytes.Length,Steamworks.Constants.k_nSteamNetworkingSend_ReliableNoNagle,
                out _)==EResult.k_EResultOK;
        }
        finally { pinned.Free(); }
    }

    public byte[] Read(uint handle)
    {
        int n=SteamNetworkingSockets.ReceiveMessagesOnConnection((HSteamNetConnection)handle,inbox,1);
        if(n==0) return null;
        if(n!=1 || inbox[0]==IntPtr.Zero) return Array.Empty<byte>();
        try
        {
            var msg=SteamNetworkingMessage_t.FromIntPtr(inbox[0]);
            if((uint)msg.m_conn!=handle || msg.m_pData==IntPtr.Zero ||
                !SteamSessions.ValidLength(msg.m_cbSize))
                return Array.Empty<byte>();
            var bytes=new byte[msg.m_cbSize];
            Marshal.Copy(msg.m_pData,bytes,0,bytes.Length);
            return bytes;
        }
        finally { SteamNetworkingMessage_t.Release(inbox[0]); inbox[0]=IntPtr.Zero; }
    }

    public void Dispose()
    {
        if(closed) return;
        closed=true;
        try { Sessions.Dispose(); }
        finally
        {
            requested?.Dispose();
            launch?.Dispose();
            changed?.Dispose();
        }
    }
}
