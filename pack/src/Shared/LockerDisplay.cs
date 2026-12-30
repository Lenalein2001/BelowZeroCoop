using System;
using System.Globalization;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BelowZeroMods;

internal static class LockerUI
{
    internal static Color RGB(string hex)
    {
        int n=int.Parse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        return new Color32((byte)(n>>16),(byte)(n>>8),(byte)n,255);
    }

    // Keep dark custom lettering legible on a navy panel without editing the saved swatch.
    internal static Color Readable(string hex)
    {
        var c=RGB(hex);
        float light=c.grayscale;
        return light>=.65f ? c : Color.Lerp(c,Color.white,(.65f-light)/(1f-light));
    }

    internal static RectTransform Box(Transform parent,string name,float x,float y,float width,float height)
    {
        var node=new GameObject(name,typeof(RectTransform));
        node.layer=parent.gameObject.layer;
        var rect=(RectTransform)node.transform;
        rect.SetParent(parent,false);
        rect.anchorMin=rect.anchorMax=new Vector2(0,1);
        rect.pivot=new Vector2(0,1);
        rect.sizeDelta=new Vector2(width,height);
        rect.anchoredPosition=new Vector2(x,-y);
        return rect;
    }

    internal static Image Paint(RectTransform rect,Color color,bool hit=false)
    {
        var image=rect.gameObject.AddComponent<Image>();
        image.color=color;
        image.raycastTarget=hit;
        return image;
    }

    // A single nine-slice for PDA controls and monitor tiles at either size.
    private static Sprite corner;
    internal static Image Tile(RectTransform rect,Color color,bool hit=false)
    {
        if(!corner)
        {
            const int d=24;
            var tex=new Texture2D(d,d,TextureFormat.RGBA32,false)
                {name="Terminal edge",wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave};
            var pixels=new Color32[d*d];
            for(int y=0;y<d;y++)for(int x=0;x<d;x++)
            {
                float u=Mathf.Max(0,Mathf.Abs(x-11.5f)-3);
                float v=Mathf.Max(0,Mathf.Abs(y-11.5f)-3);
                pixels[x+y*d]=new Color(1,1,1,Mathf.Clamp01(9.2f-Mathf.Sqrt(u*u+v*v)));
            }
            tex.SetPixels32(pixels);
            tex.Apply(false,true);
            corner=Sprite.Create(tex,new Rect(0,0,d,d),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect,
                new Vector4(10,10,10,10));
            corner.hideFlags=HideFlags.HideAndDontSave;
        }
        var image=Paint(rect,color,hit);
        image.sprite=corner;
        image.type=Image.Type.Sliced;
        return image;
    }

    internal static TextMeshProUGUI Label(Transform parent,string text,float x,float y,float w,float h,float size,
        Color color,TextAlignmentOptions align=TextAlignmentOptions.MidlineLeft)
    {
        var t=Box(parent,"Text",x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();
        if(TMP_Settings.defaultFontAsset) t.font=TMP_Settings.defaultFontAsset;
        t.richText=false;
        t.raycastTarget=false;
        t.enableWordWrapping=false;
        t.alignment=align;
        t.fontSize=size;
        t.enableAutoSizing=true;
        t.fontSizeMax=size;
        t.fontSizeMin=size*.62f;
        t.overflowMode=TextOverflowModes.Ellipsis;
        t.color=color;
        t.text=text;
        return t;
    }

    internal static string FilterName(int key)
    {
        if(key<0) return SortCatalog.Groups[-key-1];
        var type=(TechType)key;
        var mod=Modules.Lookup(type)??Workshop.Lookup(type);
        if(mod!=null) return mod.Title;
        return Language.main!=null && Language.main.TryGet(type.AsString(),out var value) ? value : type.ToString();
    }

    internal static string SourceName(int source) => source switch {
        1=>"Prawn",2=>"Seatruck",_=>"Prawn and Seatruck"
    };
}

[HarmonyPatch]
internal sealed class LockerDisplay : MonoBehaviour
{
    [SerializeField] internal string Data;
    private StorageContainer storage;
    private Constructable unit;
    private LockerProfile profile;
    private RectTransform panel;
    private TextMeshProUGUI nameText,status,details;
    private Image stripe,icon,fill;
    private MeshRenderer trim;
    private Image sorterIcon;
    private TextMeshProUGUI sorterTitle;
    private Color signal;
    private ItemsContainer watched;
    private int used,capacity;
    private Rules lastRules;
    private string rendered;
    private float nextPoll;
    private int count=-1,filterIndex=-1;
    private bool dirty;
    private float pulseUntil;
    private bool failed;

    internal static bool Apply(StorageContainer storage,string data)
    {
        var p=LockerProfile.View(data);
        if(p==null || !storage || storage.storageLabel!=LockerCapacity.Title) return false;
        var unit=storage.GetComponentInParent<Constructable>();
        if(!unit || Workshop.Lookup(p.Recipe).Model!=unit.techType) return false;
        var display=storage.GetComponent<LockerDisplay>() ?? storage.gameObject.AddComponent<LockerDisplay>();
        if(LockerProfile.View(display.Data) is { } old && old.Revision>p.Revision) return false;
        display.Data=data;
        display.nextPoll=0;
        LockerEditor.Received(storage,data);
        return true;
    }

    // One world-space canvas per finished locker. Keep it on a single door,
    // with no collider or raycaster, so opening the locker still uses BZ MP.
    private void Build(bool standing,Transform door)
    {
        var go=new GameObject("Sorter display",typeof(RectTransform),typeof(Canvas));
        go.layer=door.gameObject.layer;
        panel=(RectTransform)go.transform;
        panel.SetParent(unit.transform,false);
        panel.sizeDelta=new Vector2(570,1205);
        panel.localRotation=Quaternion.Euler(0,180,0);
        panel.localPosition=LockerTrim.DisplayPosition(standing);
        panel.localScale=Vector3.one*.001f;
        panel.SetParent(door,true);
        var canvas=go.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.WorldSpace;
        canvas.worldCamera=MainCamera.camera;
        if(!trim) LockerUI.Tile(panel,Color.black);
        bool dock=profile.Recipe==Workshop.Unloader;
        bool sorter=!profile.Target && !dock;
        // The sorter has its title and state above its routing mark. Receiving
        // lockers put the tray first. The dock has a separate row for each job.
        Image Mark(string label,int y,int size)
        {
            var image=LockerUI.Paint(LockerUI.Box(panel,label,(570-size)/2,y,size,size),Color.white);
            image.preserveAspect=true;
            return image;
        }
        TextMeshProUGUI Caption(string text,int y,int height,int size) =>
            LockerUI.Label(panel,text,16,y,538,height,size,Color.white,TextAlignmentOptions.Center);

        if(dock)
        {
            sorterIcon=Mark("Outbound",67,190);
            sorterIcon.sprite=LockerTrim.Symbol(Workshop.Sorter);
            sorterTitle=Caption("Autosorter",269,95,82);
        }
        icon=Mark("Role",dock ? 640 : sorter ? 777 : 150,dock ? 190 : 208);
        nameText=Caption("",dock ? 834 : sorter ? 477 : 396,116,96);
        status=Caption("",dock ? 374 : sorter ? 615 : 834,92,66);
        details=Caption("",dock ? 962 : sorter ? 1007 : 593,105,66);
        stripe=LockerUI.Tile(LockerUI.Box(panel,"Capacity",65,1120,440,13),LockerUI.RGB("292E32"));
        fill=LockerUI.Tile(LockerUI.Box(panel,"Occupied space",65,1120,0,13),Color.white);
    }

    // Existing saves used the factory swatch to paint an extra badge. Map
    // just that swatch to the role's door finish and honour custom paint.
    internal static string DoorColor(LockerProfile p)
    {
        string paint=p.Colors[4];
        if(p.Target) return paint=="61E2D6" ? "4D4D4D" : paint;
        if(p.Recipe==Workshop.Unloader) return paint=="78B1FF" ? "0000FF" : paint;
        return paint=="FFB151" ? "FF0000" : paint;
    }

    private void Paint()
    {
        bool standing=unit.techType==TechType.Locker;
        Transform door=null;
        Color accent=LockerUI.RGB(DoorColor(profile));
        foreach(var r in unit.GetComponentsInChildren<MeshRenderer>(true))
        {
            if(standing ? !r.name.StartsWith("submarine_Storage_locker_big_01_door_",StringComparison.Ordinal)
                        : r.name!="submarine_locker_02_door") continue;
            if(!standing || r.name.EndsWith("_R",StringComparison.Ordinal)) door=r.transform;
            var block=new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetColor("_Color",accent);
            block.SetColor("_GlowColor",LockerUI.RGB(profile.Colors[1]));
            r.SetPropertyBlock(block);
        }
        if(!door) throw new InvalidOperationException("Locker door not found.");
        if(!standing)
        {
            var label=unit.GetComponentInChildren<ColoredLabel>(true);
            if(label && label.signInput && label.signInput.inputField)
            {
                // Keep the ordinary save label and EasyCraft's private suffix
                // readable without invoking the native sign change handlers.
                var input=label.signInput.inputField;
                input.characterLimit=LockerProfile.NameLimit+1;
                input.SetTextWithoutNotify(profile.Name+(profile.Private || !profile.Target ? "*" : ""));
                if(input.textComponent) input.textComponent.enabled=false;
            }
        }
        if(!trim) trim=LockerTrim.Mount(unit.transform,door,standing);
        if(!panel) Build(standing,door);
        nameText.text=profile.Name;
        nameText.color=LockerUI.Readable(profile.Colors[0]);
        icon.color=LockerUI.RGB(profile.Colors[1]);
        status.color=details.color=LockerUI.Readable(profile.Colors[2]);
        signal=LockerUI.Readable(profile.Colors[3]);
        icon.sprite=LockerTrim.Symbol(profile.Recipe);
        if(sorterIcon) sorterIcon.color=icon.color;
        if(sorterTitle) sorterTitle.color=nameText.color;
        rendered=Data;
        count=filterIndex=-1;
    }

    // Only recalculate occupancy on inventory changes. A large item can be
    // replaced by a small one without changing the item count between polls.
    private void Changed(InventoryItem ignored) => dirty=true;

    private void Watch(ItemsContainer bin)
    {
        if(watched==bin) return;
        if(watched!=null)
        {
            watched.onAddItem-=Changed;
            watched.onRemoveItem-=Changed;
        }
        watched=bin;
        if(bin==null)return;
        bin.onAddItem+=Changed;
        bin.onRemoveItem+=Changed;
        dirty=true;
    }

    private void OnDestroy()
    {
        Watch(null);
        if(trim) Destroy(trim.gameObject);
        if(panel) Destroy(panel.gameObject);
    }

    private void Show(bool visible)
    {
        if(panel && panel.gameObject.activeSelf!=visible) panel.gameObject.SetActive(visible);
    }

    internal static string State(LockerProfile p,Rules rules,int cells,int capacity)
    {
        if(p.Private)return "Private";
        if(!p.Enabled || rules[Key.AutoSort]==0 || (p.Recipe==Workshop.Unloader && rules[Key.Unload]==0))
            return "Paused";
        if(capacity>0 && cells>=capacity)return "Full";
        if(p.Target && p.Filters.Count==0)return "No filters";
        return p.Recipe==Workshop.Unloader && rules[Key.RouteCargo]==0 ? "Store here" : "Ready";
    }

    internal static string Summary(LockerProfile p,string state,int items)
    {
        if(state=="Ready" && p.Recipe is Workshop.Sorter or Workshop.StandingSorter)
            return items==0 ? "Ready to sort" : "Unsorted items: "+items;
        return state+"   "+items+(items==1?" item":" items");
    }

    private void LateUpdate()
    {
        if(failed) return;
        if(icon && pulseUntil>0)
        {
            float left=Mathf.Clamp01((pulseUntil-Time.unscaledTime)/.4f);
            icon.rectTransform.localScale=Vector3.one*(1f+.10f*Mathf.Sin(left*Mathf.PI));
            if(left==0) pulseUntil=0;
        }
        if(Time.unscaledTime<nextPoll) return;
        nextPoll=Time.unscaledTime+.25f;
        if(!storage) storage=GetComponent<StorageContainer>();
        if(!unit) unit=GetComponentInParent<Constructable>();
        if(!storage || !unit || !unit.constructed || !storage.isActiveAndEnabled || !Player.main ||
            storage.container==null || Runtime.Current is not { } rules)
        {
            Show(false);
            if(trim && trim.enabled)trim.enabled=false;
            return;
        }
        try
        {
            if(Data!=rendered || !panel)
            {
                var next=LockerProfile.View(Data);
                if(next==null) return;
                if(panel && profile!=null && next.Recipe!=profile.Recipe)
                {
                    Show(false);
                    Destroy(panel.gameObject);
                    panel=null;
                }
                profile=next;
                Paint();
            }
            if(trim && !trim.enabled)trim.enabled=true;
            int range=rules[Key.LockerDisplay];
            // Keep the text behind the translucent inventory out of the way.
            bool near=(Player.main.transform.position-transform.position).sqrMagnitude<=range*range &&
                Player.main.GetPDA()?.isInUse!=true;
            Show(near);
            if(!near) return;
            bool dock=profile.Recipe==Workshop.Unloader;
            int i=profile.Filters.Count==0 ? 0 : (int)(Time.unscaledTime/3.5f)%profile.Filters.Count;
            var bin=storage.container;
            Watch(bin);
            int slots=bin.sizeX*bin.sizeY;
            if(!dirty && count==bin.count && slots==capacity && lastRules==rules && filterIndex==i)return;
            if(dirty || count!=bin.count || capacity!=slots)
            {
                used=0;
                foreach(var item in bin)
                    if(item!=null)used+=item.width*item.height;
                capacity=slots;
                dirty=false;
                fill.rectTransform.sizeDelta=new Vector2(440f*Mathf.Clamp01(used/(float)Mathf.Max(1,slots)),13);
            }
            lastRules=rules;
            filterIndex=i;
            if(count>=0 && count!=bin.count)pulseUntil=Time.unscaledTime+.4f;
            count=bin.count;
            string state=State(profile,rules,used,capacity);
            fill.color=state=="Ready" || state=="Store here" ? signal : LockerUI.RGB("FFAC4E");
            stripe.color=Color.Lerp(Color.black,fill.color,.22f);
            status.text=Summary(profile,state,count);
            details.text=dock ? LockerUI.SourceName(profile.Sources) : !profile.Target ? "Sends to lockers" :
                profile.Filters.Count==0 ? "Choose filters" : (profile.Filters.Count>1 ? (i+1)+"/"+profile.Filters.Count+"   " : "")+
                LockerUI.FilterName(profile.Filters[i]);
        }
        catch(Exception ex)
        {
            failed=true;
            Show(false);
            Debug.LogWarning("[BZ Mods] Could not draw a locker display. "+ex.Message);
        }
    }

    [HarmonyPostfix,HarmonyPatch(typeof(StorageContainer),nameof(StorageContainer.OnHandHover))]
    private static void Hover(StorageContainer __instance)
    {
        if(__instance.storageLabel!=LockerCapacity.Title || !__instance.TryGetComponent<LockerDisplay>(out var display) ||
            LockerProfile.View(display.Data) is not { } p || __instance.container==null) return;
        HandReticle.main.SetText(HandReticle.TextType.HandSubscript,p.Name+"  /  "+__instance.container.count+
            (__instance.container.count==1 ? " item" : " items"),false);
    }
}
