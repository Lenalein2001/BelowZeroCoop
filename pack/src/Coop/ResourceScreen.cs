using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Subnautica.Client.Core;
using Network=Subnautica.API.Features.Network;

namespace BelowZeroMods;

// World-space item grid on the original screen plane. BZ's normal hand
// targeting owns input, so it also works with the mapped controller action.
internal sealed class ResourceScreen : MonoBehaviour
{
    [SerializeField] internal Transform Face;
    private const int Prev=-2,Next=-3,Sort=-4,None=-1;
    private const float Width=840,Height=450;
    private const float GridTop=83,GridEnd=375;
    private static readonly object Gate=new();
    private sealed class Reply
    {
        internal string Token,Id;
        internal MonitorHost.Result Result;
        internal Dictionary<TechType,int> Rows;
    }
    private static string waiting;
    private static Reply response;
    // The host throttles all of a player's screens together. A quick turn to
    // the next screen must not steal a pending reply or reuse its ticket.
    private static float lastSend=float.NegativeInfinity;
    private static string ticketScreen;
    internal static void Accept(string id,string token,MonitorHost.Result result,Dictionary<TechType,int> counts)
    {
        lock(Gate)
        {
            if(string.IsNullOrEmpty(id) || id!=waiting)return;
            response=new Reply{Id=id,Token=token,Result=result,Rows=counts};
            waiting=null;
        }
    }

    private sealed class Cell
    {
        internal Image Back,Icon;
        internal TextMeshProUGUI Label,Amount;
        internal TechType Type;
    }
    private RectTransform panel;
    private TextMeshProUGUI footer,ordering,pageLabel,total,sleep;
    private readonly List<Cell> cells=new();
    private Image back,forward,sort;
    private Constructable body;
    private bool large,byCount,asleep,online;
    private int page,highlight=None;
    private string identity,token,notice;
    private float lastFocus,refresh,check,noticeUntil,received,requested;
    private bool inFlight,taking;
    private TechType queued;
    private float queueUntil;
    private Dictionary<TechType,int> items=new();
    private int Count=>large?12:6;
    private int Pages=>Math.Max(1,(items.Count+Count-1)/Count);
    private static readonly Color Ink=LockerUI.RGB("071E35"), Tile=LockerUI.RGB("113F61"),
        Active=LockerUI.RGB("126F93"), Cyan=LockerUI.RGB("6CE6F1"), Muted=LockerUI.RGB("B1D7EA");

    internal static int Hit(float x,float y,bool big)
    {
        if(!(x>=0 && x<Width && y>=0 && y<Height))return None;
        if(y<70 && x>=616 && x<818)return Sort;
        if(y>=388 && y<=438)
        {
            if(x>=592 && x<652)return Prev;
            if(x>=756 && x<818)return Next;
        }
        if(x<22 || x>=818 || y<GridTop || y>=GridEnd)return None;
        int cols=big?4:3,rows=big?3:2;
        float w=796f/cols,h=(GridEnd-GridTop)/rows;
        int c=(int)((x-22)/w),r=(int)((y-GridTop)/h);
        if(c>=cols || r>=rows || x-22-c*w>=w-8 || y-GridTop-r*h>=h-8)return None;
        return r*cols+c;
    }

    private void Build()
    {
        large=body.techType==MonitorItems.Large;
        var go=new GameObject("Base resource monitor",typeof(RectTransform),typeof(Canvas));
        go.layer=Face.gameObject.layer;
        panel=(RectTransform)go.transform;
        panel.SetParent(Face.parent,false);
        panel.sizeDelta=new Vector2(Width,Height);
        panel.localRotation=Face.localRotation;
        panel.localPosition=Face.localPosition-Face.localRotation*Vector3.forward*.004f;
        panel.localScale=new Vector3(Face.localScale.x/Width,Face.localScale.y/Height,.0015f);
        var canvas=go.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.WorldSpace;
        canvas.worldCamera=MainCamera.camera;
        LockerUI.Paint(panel,Ink);
        LockerUI.Paint(LockerUI.Box(panel,"Heading",0,0,840,72),LockerUI.RGB("0C324A"));
        LockerUI.Tile(LockerUI.Box(panel,"Accent",22,20,7,40),Cyan);
        LockerUI.Label(panel,"Resources",44,5,275,62,43,Color.white);
        total=LockerUI.Label(panel,"",316,9,278,54,29,Muted,TextAlignmentOptions.MidlineRight);
        sort=LockerUI.Tile(LockerUI.Box(panel,"Sort",616,12,202,48),Tile);
        ordering=LockerUI.Label(panel,"",616,12,202,48,27,Cyan,TextAlignmentOptions.Center);
        int cols=large?4:3;
        float w=796f/cols,h=(GridEnd-GridTop)/(large?3:2);
        for(int i=0;i<Count;i++)
        {
            var box=LockerUI.Box(panel,"Slot",22+i%cols*w,GridTop+i/cols*h,w-8,h-8);
            float icon=large?50:78;
            var cell=new Cell{Back=LockerUI.Tile(box,Tile)};
            cell.Icon=LockerUI.Paint(LockerUI.Box(box,"Item",7,4,icon,icon),Color.white);
            cell.Icon.preserveAspect=true;
            cell.Amount=LockerUI.Label(box,"",icon+9,4,w-icon-29,icon,large?37:48,Color.white,TextAlignmentOptions.MidlineRight);
            cell.Label=LockerUI.Label(box,"",9,icon+3,w-26,h-icon-14,large?26:32,Muted,TextAlignmentOptions.Center);
            cells.Add(cell);
        }
        LockerUI.Paint(LockerUI.Box(panel,"Controls",0,380,840,70),LockerUI.RGB("0C324A"));
        footer=LockerUI.Label(panel,"",22,385,550,55,28,Muted);
        back=LockerUI.Tile(LockerUI.Box(panel,"Previous",592,388,60,50),Tile);
        forward=LockerUI.Tile(LockerUI.Box(panel,"Next",756,388,62,50),Tile);
        LockerUI.Label(panel,"<",592,386,60,50,35,Cyan,TextAlignmentOptions.Center);
        LockerUI.Label(panel,">",756,386,62,50,35,Cyan,TextAlignmentOptions.Center);
        pageLabel=LockerUI.Label(panel,"",652,388,104,50,28,Color.white,TextAlignmentOptions.Center);
        var cover=LockerUI.Box(panel,"Standby",0,75,840,375);
        LockerUI.Paint(cover,Ink);
        sleep=LockerUI.Label(cover,"",40,13,760,160,36,Cyan,TextAlignmentOptions.Center);
        lastFocus=Time.unscaledTime;
    }

    internal static TechType[] Ordered(Dictionary<TechType,int> values,bool amount,Func<TechType,string> name)
        => values.Keys.OrderByDescending(t=>amount?values[t]:0).ThenBy(name,StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(t=>(int)t).ToArray();

    private void Draw()
    {
        page=Math.Max(0,Math.Min(page,Pages-1));
        string NameOf(TechType t)=>Language.main.Get(t);
        var keys=Ordered(items,byCount,NameOf);
        ordering.text=byCount?"Sort by name":"Sort by count";
        total.text=token==null?"":items.Count+(items.Count==1?" type":" types");
        pageLabel.text=(page+1)+" / "+Pages;
        for(int i=0;i<cells.Count;i++)
        {
            var c=cells[i];
            int at=page*Count+i;
            c.Type=at<keys.Length?keys[at]:TechType.None;
            bool present=c.Type!=TechType.None;
            c.Icon.enabled=present;
            c.Icon.sprite=present?SpriteManager.Get(c.Type):null;
            c.Amount.text=present?items[c.Type].ToString("N0"):"";
            c.Label.text=present?NameOf(c.Type):"";
        }
        Highlight(None);
    }

    private void Highlight(int hit)
    {
        highlight=hit;
        for(int i=0;i<cells.Count;i++)
            cells[i].Back.color=cells[i].Type==TechType.None?Ink:i==hit?Active:Tile;
        back.color=page==0?Ink:hit==Prev?Active:Tile;
        forward.color=page+1>=Pages?Ink:hit==Next?Active:Tile;
        sort.color=hit==Sort?Active:Tile;
    }

    private bool Request(TechType type)
    {
        float now=Time.unscaledTime;
        if(inFlight || string.IsNullOrEmpty(identity) || !online || now-lastSend<.2f)return false;
        bool take=type!=TechType.None;
        if(take && (token==null || ticketScreen!=identity || !VortexPolicy.On(Key.MonitorTake)))return false;
        var arg=take?token+"|"+((int)type).ToString(CultureInfo.InvariantCulture):"list";
        lock(Gate)
        {
            if(waiting!=null || response!=null)return false;
            waiting=identity;
        }
        lastSend=requested=now;
        ticketScreen=identity;
        taking=take;
        inFlight=true;
        refresh=now+1.35f;
        NetworkClient.SendPacket(MonitorHost.Packet(identity,body.techType,arg));
        return true;
    }

    private void Release()
    {
        lock(Gate)
        {
            if(waiting==identity)waiting=null;
            if(response!=null && identity==response.Id)response=null;
        }
    }

    private void Clear()
    {
        Release();
        token=null;notice=null;inFlight=false;taking=false;items.Clear();queued=TechType.None;
        page=0;refresh=received=noticeUntil=0;
        if(panel)panel.gameObject.SetActive(false);
    }
    private void OnDisable(){Clear();online=false;}

    private void Update()
    {
        float now=Time.unscaledTime;
        if(!inFlight && now<check)return;
        check=now+.2f;
        if(!body)body=GetComponent<Constructable>();
        if(!body || !body.constructed || !Face || !Player.main || !MainCamera.camera || !Language.main ||
            (Player.main.transform.position-transform.position).sqrMagnitude>36f)
        {
            if(online || panel && panel.gameObject.activeSelf)Clear();
            online=false;return;
        }
        if(!panel){Build();Draw();}
        if(!VortexPolicy.On(Key.MonitorScreens))
        {
            if(online)Clear();
            online=false;
            panel.gameObject.SetActive(true);
            total.text="";
            sleep.transform.parent.gameObject.SetActive(true);
            sleep.text="Monitor offline";
            return;
        }
        if(!online)
        {
            identity=Network.Identifier.GetIdentityId(body.gameObject,false);
            if(string.IsNullOrEmpty(identity))return;
            lastFocus=now;refresh=0;
            online=true;
            panel.gameObject.SetActive(true);
            Draw();
        }
        if(inFlight)
        {
            Reply reply=null;
            lock(Gate)
            {
                if(response!=null && response.Id==identity){reply=response;response=null;}
            }
            if(reply!=null)
            {
                token=reply.Token;
                items=reply.Rows;
                received=now;inFlight=false;taking=false;
                if(reply.Result!=MonitorHost.Result.Ready)
                {
                    noticeUntil=now+2.2f;
                    notice=reply.Result switch {
                        MonitorHost.Result.Taken=>"Moved to your inventory",
                        MonitorHost.Result.Full=>"Inventory full",
                        MonitorHost.Result.ReadOnly=>"Withdrawals are off",
                        MonitorHost.Result.Busy=>"Locker in use",
                        MonitorHost.Result.TooFar=>"Move closer to the monitor",
                        MonitorHost.Result.Overflow=>"Too many item types to list",
                        _=>"Stock changed. Try again."
                    };
                }
                Draw();
            }
            else if(now-requested>2.5f)
            {
                Release();
                inFlight=false;taking=false;token=null;queued=TechType.None;items.Clear();notice="Waiting for host";noticeUntil=now+2;
                Draw();
            }
        }
        if(!inFlight && token!=null && ticketScreen!=identity){token=null;refresh=0;queued=TechType.None;}
        int delay=Runtime.Current?[Key.MonitorIdle]??20;
        asleep=delay>0 && now-lastFocus>delay;
        if(queued!=TechType.None)
        {
            // A refresh can be in flight as the button is pressed. Keep the
            // selected type, never the grid index, and never retry a transfer.
            if(now>queueUntil || asleep || !VortexPolicy.On(Key.MonitorTake) || !items.ContainsKey(queued))
                queued=TechType.None;
            else if(!inFlight && Request(queued))queued=TechType.None;
        }
        if(!inFlight && now>=refresh && now-lastFocus>.35f && LookingAtDisplay())
        {
            lastFocus=now;
            asleep=false;
            Request(TechType.None);
        }
        if(token!=null && asleep){items.Clear();token=null;Draw();}
        bool standby=asleep || token==null || items.Count==0;
        sleep.transform.parent.gameObject.SetActive(standby);
        if(standby)sleep.text=asleep?"Look at the screen to wake it":now<noticeUntil?notice:
            token==null?(inFlight?"Checking storage…":"Look at the screen to check storage"):"No items in shared lockers";
        footer.text=now<noticeUntil?notice:taking?"Taking item…":
            VortexPolicy.On(Key.MonitorTake)?"Select an item to take one":"View only";
        if(now-lastFocus>.35f && highlight!=None)Highlight(None);
    }

    private int Aim()
    {
        var eye=MainCamera.camera.transform;
        var ray=new Ray(eye.position,eye.forward);
        if(!new Plane(panel.forward,panel.position).Raycast(ray,out var distance))return None;
        var local=panel.InverseTransformPoint(ray.GetPoint(distance));
        return Hit(local.x+Width/2,Height/2-local.y,large);
    }

    // The hand's interaction ray is shorter than the viewing distance. A
    // visible screen can refresh from across the room, never through a wall.
    private bool LookingAtDisplay()
    {
        var eye=MainCamera.camera.transform;
        if((eye.position-panel.position).sqrMagnitude>25f ||
            Vector3.Dot(eye.forward,panel.forward)<.1f || !Physics.Raycast(eye.position,eye.forward,out var hit,5,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))return false;
        return hit.collider && hit.collider.transform.IsChildOf(transform);
    }

    internal void Interact(bool click)
    {
        if(!online || !body || !body.constructed || !panel || !HandReticle.main || !MainCamera.camera ||
            !VortexPolicy.On(Key.MonitorScreens))return;
        float now=Time.unscaledTime;
        lastFocus=now;check=0;
        int hit=Aim();
        if(hit!=highlight)Highlight(hit);
        var type=hit>=0 && hit<cells.Count?cells[hit].Type:TechType.None;
        string label=hit switch{Prev=>"Previous page",Next=>"Next page",Sort=>byCount?"Sort by name":"Sort by count",
            _=>type==TechType.None?"Resource monitor":Language.main.Get(type)};
        bool take=type!=TechType.None && VortexPolicy.On(Key.MonitorTake);
        if(take)label="Take "+label;
        if(!click)
        {
            // Keep the pointer and action hint clear of adjacent stock rows.
            HandReticle.main.SetTextRaw(HandReticle.TextType.Hand,string.Empty);
            HandReticle.main.SetText(HandReticle.TextType.Use,label,false,
                take || hit is Prev or Next or Sort?GameInput.Button.LeftHand:GameInput.Button.None);
            HandReticle.main.SetIcon(HandReticle.IconType.Default,.55f);
            if(now>=refresh && !inFlight && queued==TechType.None)Request(TechType.None);
            return;
        }
        if(asleep || token==null || ticketScreen!=identity || now-received>=5.5f){Request(TechType.None);return;}
        if(hit==Prev || hit==Next || hit==Sort)
        {
            if(hit==Sort){byCount=!byCount;page=0;}
            else page=(page+Pages+(hit==Next?1:-1))%Pages;
            Draw();
        }
        else if(take && !taking && queued==TechType.None)
        {
            if(!Request(type)){queued=type;queueUntil=now+.65f;}
        }
    }
}

[HarmonyPatch]
internal static class ScreenHand
{
    // BZ MP skips the disabled gallery's callbacks. Handle our screens
    // before that check and leave ordinary photo frames to BZ MP.
    [HarmonyPrefix,HarmonyPriority(Priority.First),HarmonyPatch(typeof(PictureFrame),nameof(PictureFrame.OnHandHover))]
    private static bool Hover(PictureFrame __instance)=>Handle(__instance,false);

    [HarmonyPrefix,HarmonyPriority(Priority.First),HarmonyPatch(typeof(PictureFrame),nameof(PictureFrame.OnHandClick))]
    private static bool Click(PictureFrame __instance)=>Handle(__instance,true);

    private static bool Handle(PictureFrame frame,bool click)
    {
        var display=frame.GetComponentInParent<ResourceScreen>();
        if(!display)return true;
        display.Interact(click);
        return false;
    }
}
