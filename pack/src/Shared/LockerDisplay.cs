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
    private Image stripe,icon;
    private string rendered;
    private float nextPoll;
    private int count=-1,filterIndex=-1;
    private bool enabledLast;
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
        panel.sizeDelta=new Vector2(480,174);
        panel.localRotation=Quaternion.Euler(0,180,0);
        panel.localPosition=standing ? new Vector3(.302f,1.30f,.251f) : new Vector3(.041f,.033f,.395f);
        panel.localScale=Vector3.one*(standing ? .00104f : .00091f);
        panel.SetParent(door,true);
        var canvas=go.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.WorldSpace;
        canvas.worldCamera=MainCamera.camera;
        LockerUI.Paint(panel,LockerUI.RGB("071D31"));
        stripe=LockerUI.Paint(LockerUI.Box(panel,"Status bar",0,0,9,174),Color.white);
        icon=LockerUI.Paint(LockerUI.Box(panel,"Role",19,12,80,80),Color.white);
        icon.preserveAspect=true;
        nameText=LockerUI.Label(panel,"",111,10,351,53,40,Color.white);
        status=LockerUI.Label(panel,"",111,63,350,39,29,Color.white);
        details=LockerUI.Label(panel,"",25,112,433,46,32,Color.white,TextAlignmentOptions.Center);
    }

    private void Paint()
    {
        bool standing=unit.techType==TechType.Locker;
        Transform door=null;
        foreach(var r in unit.GetComponentsInChildren<MeshRenderer>(true))
        {
            if(standing ? !r.name.StartsWith("submarine_Storage_locker_big_01_door_",StringComparison.Ordinal)
                        : r.name!="submarine_locker_02_door") continue;
            if(!standing || r.name.EndsWith("_R",StringComparison.Ordinal)) door=r.transform;
            var block=new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetColor("_Color",LockerUI.RGB(profile.Colors[4]));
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
        if(!panel) Build(standing,door);
        nameText.text=profile.Name;
        nameText.color=LockerUI.RGB(profile.Colors[0]);
        icon.color=LockerUI.RGB(profile.Colors[1]);
        status.color=details.color=LockerUI.RGB(profile.Colors[2]);
        stripe.color=LockerUI.RGB(profile.Colors[3]);
        if(WorkshopIcons.TryGet(Workshop.Lookup(profile.Recipe).Name,out var sprite)) icon.sprite=sprite;
        rendered=Data;
        count=filterIndex=-1;
    }

    private void LateUpdate()
    {
        if(failed) return;
        if(icon && pulseUntil>0)
        {
            float left=Mathf.Clamp01((pulseUntil-Time.unscaledTime)/.4f);
            icon.rectTransform.localScale=Vector3.one*(1f+.13f*Mathf.Sin(left*Mathf.PI));
            if(left==0) pulseUntil=0;
        }
        if(Time.unscaledTime<nextPoll) return;
        nextPoll=Time.unscaledTime+.25f;
        if(!storage) storage=GetComponent<StorageContainer>();
        if(!unit) unit=GetComponentInParent<Constructable>();
        if(!storage || !unit || !unit.constructed || !storage.isActiveAndEnabled || !Player.main ||
            storage.container==null || Runtime.Current is not { } rules)
        {
            if(panel && panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
            return;
        }
        try
        {
            if(Data!=rendered || !panel)
            {
                profile=LockerProfile.View(Data);
                if(profile==null) return;
                Paint();
            }
            int range=rules[Key.LockerDisplay];
            bool near=(Player.main.transform.position-transform.position).sqrMagnitude<=range*range;
            if(panel.gameObject.activeSelf!=near) panel.gameObject.SetActive(near);
            if(!near) return;
            bool dock=profile.Recipe==Workshop.Unloader;
            bool active=profile.Active && rules[Key.AutoSort]!=0 && (!dock || rules[Key.Unload]!=0);
            int i=profile.Filters.Count==0 ? 0 : (int)(Time.unscaledTime/2.5f)%profile.Filters.Count;
            if(count==storage.container.count && enabledLast==active && filterIndex==i) return;
            enabledLast=active;
            filterIndex=i;
            if(count>=0 && count!=storage.container.count) pulseUntil=Time.unscaledTime+.4f;
            count=storage.container.count;
            string state=profile.Private ? "Private" : !active ? "Paused" : dock ? "Unloading" : profile.Target ? "Receiving" : "Sorting";
            status.text=state+"  /  "+count+(count==1?" item":" items");
            details.text=dock ? LockerUI.SourceName(profile.Sources) : !profile.Target ? "Auto sorter" :
                profile.Filters.Count==0 ? "No filters" : (profile.Filters.Count>1 ? (i+1)+"/"+profile.Filters.Count+"   " : "")+
                LockerUI.FilterName(profile.Filters[i]);
        }
        catch(Exception ex)
        {
            failed=true;
            if(panel) panel.gameObject.SetActive(false);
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
