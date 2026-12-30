using System;
using System.Reflection;
using LiteNetLib;
using Subnautica.API.Features;
using Subnautica.Client.Core;

namespace BelowZeroMods;

// The offer travels from the receive thread to the main menu. Only the exact
// offer still held by ModShare can issue the first request.
internal sealed class GuestDownload
{
    internal readonly NetPeer Peer;
    internal readonly int Size;
    internal GuestDownload(NetPeer peer,int size) { Peer=peer; Size=size; }
    internal string Message => "Your mods differ from the host's. Download their pack ("+
        (Size<1024*1024?Math.Ceiling(Size/1024d)+" KB":(Size/1048576d).ToString("0.##")+" MB")+
        ")? New plugins need your approval. Restart to join.";

    private static NetPeer session;
    private static uGUI_SceneConfirmation dialog;
    private static uGUI_SceneConfirmation.ConfirmationFinishedDelegate answer;

    // BZ MP keeps the menu covered during a join. This peer is only serving
    // files. End its loading overlay and avoid a spurious connection error
    // on completion. BZ MP resets IsSafeDisconnecting on the next Connect.
    internal static void Tick()
    {
        var question=ModShare.PendingQuestion;
        try
        {
            if(session!=null && session.ConnectionState!=ConnectionState.Connected)
            {
                var old=session;
                session=null;
                if(ReferenceEquals(NetworkClient.Client,old.NetManager) &&
                    (old.NetManager.FirstPeer==null || ReferenceEquals(old.NetManager.FirstPeer,old)) &&
                    !NetworkClient.IsConnectingToServer && !Network.IsHost)
                    NetworkClient.Disconnect();
            }
            if(answer!=null)
            {
                if(dialog && dialog.gameObject.activeSelf &&
                    ReferenceEquals(typeof(uGUI_SceneConfirmation).GetField("OnConfirmationFinished",
                        BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(dialog),answer))
                {
                    if(question!=null && ReferenceEquals(session,question.Peer) &&
                        ReferenceEquals(question.Peer.NetManager,NetworkClient.Client))return;
                    dialog.OnNo();
                }
                dialog=null;
                answer=null;
            }
            if(question==null || Network.IsHost || Player.main || !uGUI.isInitialized || !uGUI.main ||
                !uGUI.main.loading || !uGUI.main.confirmation || uGUI.main.confirmation.gameObject.activeSelf ||
                !ReferenceEquals(question.Peer.NetManager,NetworkClient.Client) ||
                question.Peer.ConnectionState!=ConnectionState.Connected)return;
            session=question.Peer;
            NetworkClient.IsSafeDisconnecting=true;
            ZeroGame.StopLoadingScreen();
            dialog=uGUI.main.confirmation;
            answer=accepted=>{
                if(!ReferenceEquals(question,ModShare.PendingQuestion))return;
                answer=null;
                dialog=null;
                ModShare.Answer(question,accepted);
            };
            dialog.Show(question.Message,answer,null);
        }
        catch(Exception)
        {
            dialog=null;
            answer=null;
            if(question!=null)ModShare.Answer(question,false);
            Notices.Enqueue("Couldn't show the mod download. Join your host again to retry.");
        }
    }
}
