using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static BelowZeroMods.LockerUI;
using Object=UnityEngine.Object;

namespace BelowZeroMods;

// The editor lives only as long as the PDA storage interaction. The preview
// is a detached draft. In MP even the host client waits for the server echo.
[HarmonyPatch]
internal static class LockerEditor
{
    private static StorageContainer current;
    private static GameObject root;
    private static GraphicRaycaster caster;
    private static RectTransform sheet,choices,selected,colors,source;
    private static TextMeshProUGUI message;
    private static Button launch,saveButton,groupButton,itemButton;
    private static Rules displayed;
    private static LockerProfile draft;
    private static string original,query="",pending;
    private static float deadline;
    private static bool groups=true,editable,showAll;
    private static int page,color;
    private static int iconRevision;
    private static readonly List<KeyValuePair<int,string>> itemNames=new();
    private static readonly string[] Fields={"Label","Icon","Details","Buttons","Locker"};
    private static readonly string[] Palette={"F4FAFF","A2D8F3","50EEFF","40EACA","B9F174","FFD660",
        "FFA34F","FF7170","FB96D2","BCADFF","5678B9","334B62"};
    private static Color White=>RGB("F1FCFF");
    private static Color Ice=>RGB("91D8F4");
    private static Color Surface=>RGB("174465");
    private static Color Bright=>RGB("126785");
    private static Color Accent=>draft!=null && LockerProfile.GoodColor(draft.Colors[3]) ? RGB(draft.Colors[3]) : Ice;
    private static Color Contrast(Color c)=>c.grayscale>.56f ? RGB("062738") : White;
    internal static bool Visible=>sheet && sheet.gameObject.activeInHierarchy;
    private static bool Allowed
    {
        get
        {
#if COOP
            return LockerAuthority.MayEdit(Runtime.Current,Transport.IsHost);
#else
            return Runtime.Current?[Key.AutoSort]==1;
#endif
        }
    }

    internal static void Select(StorageContainer locker)
    {
        Close();
        current=locker;
    }

    private static void Close()
    {
        if(root) { root.SetActive(false); Object.Destroy(root); }
        root=null;
        launch=null;
        sheet=null;
        caster=null;
        current=null;
        draft=null;
        pending=null;
        itemNames.Clear();
    }

    private static void Hide()
    {
        if(launch) launch.gameObject.SetActive(true);
        if(sheet) { sheet.gameObject.SetActive(false); Object.Destroy(sheet.gameObject); }
        sheet=null;
        draft=null;
        pending=null;
    }

    internal static void Received(StorageContainer locker,string data)
    {
        if(!Visible || locker!=current) return;
        if(pending!=null)
        {
            bool accepted=string.Equals(data,pending,StringComparison.Ordinal);
            Hide();
            Notices.Enqueue(accepted ? "Locker settings saved." : "Settings changed. Reopen the locker settings to try again.");
        }
        else if(data!=original)
        {
            Hide();
            Notices.Enqueue("The host changed this locker. Open its settings again.");
        }
    }

    // FPSInputModule asks the focused PDA to raycast only its own canvas.
    // Send hits on our button or modal here first, including the backdrop.
    [HarmonyPrefix,HarmonyPatch(typeof(uGUI_PDA),nameof(uGUI_PDA.Raycast))]
    private static bool Raycast(PointerEventData __0,List<RaycastResult> __1,ref bool __result)
    {
        if(!caster || !caster.isActiveAndEnabled) return true;
        int n=__1.Count;
        caster.Raycast(__0,__1);
        if(__1.Count==n && !Visible) return true;
        __result=true;
        return false;
    }

    [HarmonyPrefix,HarmonyPatch(typeof(uGUI_InventoryTab),nameof(uGUI_InventoryTab.OnUpdate))]
    private static bool InventoryInput()=>!Visible;

    internal static void Tick()
    {
        if(!current || !current.GetOpen())
        {
            if(root) Close();
            return;
        }
        if(!SmallPorts.LockerOpen(Inventory.main,current,true) || Runtime.Current==null)
        {
            if(root) root.SetActive(false);
            if(Visible || sheet) Hide();
            return;
        }
        if(!root) Create();
        if(!root.activeSelf) root.SetActive(true);
        if(Visible && (Allowed!=editable || (Runtime.Current[Key.ShowAllFilters]==1)!=showAll))
        {
            Hide();
            Notices.Enqueue("Host settings changed. Reopen locker settings.");
        }
        bool refreshIcons=iconRevision!=WorkshopIcons.Revision;
        iconRevision=WorkshopIcons.Revision;
        if(refreshIcons && Visible && colors)Preview(colors);
        if(Visible && !draft.Target && (displayed!=Runtime.Current || refreshIcons))
        {
            displayed=Runtime.Current;
            Clear(source);
            Intake();
        }
        if(pending!=null && Time.unscaledTime>=deadline)
        {
            Hide();
            Notices.Enqueue("No reply from the host. Check the locker before trying again.");
        }
        if(Input.GetKeyDown(KeyCode.F4))
        {
            if(Visible) Hide();
            else Show();
        }
    }

    private static void Create()
    {
        root=new GameObject("BZ locker settings",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
        var canvas=root.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=30000;
        var scaler=root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1280,800);
        scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
        caster=root.GetComponent<GraphicRaycaster>();
        launch=ButtonAt(root.transform,"Locker settings    F4",-132,-94,264,46,Show,RGB("61E4F6"),true,RGB("062738"));
        var r=(RectTransform)launch.transform;
        r.anchorMin=r.anchorMax=new Vector2(.5f,0);
    }

    private static Button ButtonAt(Transform parent,string title,float x,float y,float w,float h,Action click,
        Color? fill=null,bool active=true,Color? ink=null)
    {
        var rect=Box(parent,title,x,y,w,h);
        var image=Tile(rect,fill??Surface,true);
        var b=rect.gameObject.AddComponent<Button>();
        b.targetGraphic=image;
        var states=b.colors;
        states.highlightedColor=new Color(.69f,.93f,1);
        states.pressedColor=new Color(.54f,.79f,.95f);
        states.disabledColor=new Color(.68f,.78f,.86f,.8f);
        b.colors=states;
        b.interactable=active;
        if(!string.IsNullOrEmpty(title)) Label(rect,title,7,0,w-14,h,20,ink??White,TextAlignmentOptions.Center);
        b.onClick.AddListener(()=>click());
        return b;
    }

    private static TMP_InputField Field(Transform parent,string value,float x,float y,float w,int limit,Action<string> changed,bool active)
    {
        var rect=Box(parent,"Input",x,y,w,42);
        rect.gameObject.SetActive(false);
        var image=Tile(rect,RGB("071F34"),true);
        var viewport=Box(rect,"Viewport",10,2,w-20,38);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text=Label(viewport,"",0,0,w-20,38,21,White);
        text.enableAutoSizing=false;
        text.overflowMode=TextOverflowModes.Overflow;
        var input=rect.gameObject.AddComponent<TMP_InputField>();
        input.targetGraphic=image;
        input.textViewport=viewport;
        input.textComponent=text;
        input.lineType=TMP_InputField.LineType.SingleLine;
        input.characterLimit=limit;
        input.richText=false;
        input.interactable=active;
        input.SetTextWithoutNotify(value);
        input.onValueChanged.AddListener(v=>changed(v));
        rect.gameObject.SetActive(true);
        return input;
    }

    private static void Show()
    {
        if(Visible || !current || !SmallPorts.LockerOpen(Inventory.main,current,true) || Runtime.Current==null) return;
        original=AutoSort.Label(current);
        draft=LockerProfile.Draft(original);
        if(draft==null) { Notices.Enqueue("Couldn't read the locker settings."); return; }
        editable=Allowed;
        displayed=Runtime.Current;
        showAll=Runtime.Current[Key.ShowAllFilters]==1;
        query="";
        groups=true;
        page=color=0;
        Build();
    }

    private static void Build()
    {
        if(sheet) { sheet.gameObject.SetActive(false); Object.Destroy(sheet.gameObject); }
        launch.gameObject.SetActive(false);
        sheet=Box(root.transform,"Locker settings",0,0,0,0);
        sheet.anchorMax=Vector2.one;
        sheet.anchorMin=Vector2.zero;
        sheet.offsetMin=sheet.offsetMax=Vector2.zero;
        Paint(sheet,new Color(0,.035f,.09f,.82f),true);
        var body=Box(sheet,"Panel",-506,-345,1012,690);
        body.anchorMin=body.anchorMax=new Vector2(.5f,.5f);
        Paint(body,RGB("0C2F4A"),true);
        Paint(Box(body,"Header",0,0,1012,66),RGB("0E4962"));
        Tile(Box(body,"Marker",18,16,6,34),RGB("65EFFB"));
        Label(body,Workshop.Lookup(draft.Recipe).Title,39,5,615,56,31,White);
        Label(body,draft.Columns+" × "+draft.Rows,675,5,164,56,25,Ice,TextAlignmentOptions.MidlineRight);
        ButtonAt(body,"Close",869,11,119,44,Hide);
        Paint(Box(body,"Divider",418,86,2,507),RGB("246183"));
        Label(body,"Name",28,78,352,32,20,Ice);
        saveButton=null;
        Field(body,draft.Name,28,113,362,LockerProfile.NameLimit,v=>{draft.Name=v;if(colors) Preview(colors);},editable);
        ButtonAt(body,!draft.Enabled ? "Paused" : draft.Recipe==Workshop.Unloader ? "Unloading on" : draft.Target ? "Receiving on" : "Sorting on",28,170,174,42,()=>{ draft.Enabled=!draft.Enabled; Build(); },
            draft.Enabled ? Bright : Surface,editable);
        ButtonAt(body,draft.Private ? "Private" : "Shared",214,170,176,42,()=>{ draft.Private=!draft.Private; Build(); },
            draft.Private ? Bright : Surface,editable);
        Label(body,draft.Private || !draft.Enabled ? "Automatic transfers are paused." :
            draft.Recipe==Workshop.Unloader ? "Accepts cargo from the vehicles you choose." :
            draft.Target ? "Accepts items that match any filter." : "Close the locker to send matching items.",28,216,362,30,17,Ice);
        Label(body,"Colors",28,256,180,35,23,White);
        ButtonAt(body,"Reset colors",241,254,149,36,()=>{
            Array.Copy(LockerProfile.New(draft.Recipe).Colors,draft.Colors,5);
            Colors(body);
        },Surface,editable);
        colors=null;
        Colors(body);
        source=Box(body,"Routing",446,85,540,505);
        if(draft.Target) Filters();
        else Intake();
        Paint(Box(body,"Footer",0,609,1012,81),RGB("08253C"));
        message=Label(body,"",28,624,536,47,19,Ice);
        if(editable)
        {
            message.text=LockerProfile.Tagged(original) ? "Changes apply when you save." : "Saving replaces this locker’s old label filters.";
            ButtonAt(body,"Reset locker",583,625,181,48,()=>{
                var prior=draft;
                draft=LockerProfile.New(prior.Recipe);
                draft.Revision=prior.Revision;
                draft.Columns=prior.Columns;
                draft.Rows=prior.Rows;
                color=page=0; query=""; groups=true;
                Build();
            });
            saveButton=ButtonAt(body,"Save changes",779,625,207,48,Save,Accent,true,Contrast(Accent));
        }
        else message.text=Runtime.Current?[Key.AutoSort]==1 ? "Only the host can edit lockers." : "Automatic sorting is off.";
    }

    private static void Save()
    {
        if(!current || pending!=null || !Allowed || !SmallPorts.LockerOpen(Inventory.main,current,true)) return;
        draft.Name=draft.Name.Trim();
        if(!LockerProfile.GoodName(draft.Name)) { message.text="Enter a name using letters, numbers or simple punctuation."; return; }
        string data=draft.Encode();
        if(data==null) { message.text="Check the six-digit color codes."; return; }
        var body=current.GetComponentInParent<Constructable>();
        if(!body || AutoSort.Label(current)!=original) { Hide(); Notices.Enqueue("The locker has changed. Open its settings again."); return; }
        var approved=LockerProfile.Approve(original,data,body.techType);
        if(approved==null) { message.text="Couldn't validate the locker settings."; return; }
        pending=approved;
        deadline=Time.unscaledTime+6f;
        if(saveButton) saveButton.interactable=false;
#if COOP
        message.text="Waiting for the host…";
        if(!LockerAuthority.Request(current,data)) { pending=null; saveButton.interactable=true; message.text="Couldn't send changes. Reopen this locker."; }
#else
        if(!LockerDisplay.Apply(current,approved)) { pending=null; saveButton.interactable=true; message.text="Couldn't update this locker."; }
#endif
    }

    private static void Clear(Transform parent)
    {
        foreach(Transform c in parent) { c.gameObject.SetActive(false); Object.Destroy(c.gameObject); }
    }

    // Display the actual finish for legacy profiles as well. Merely opening
    // settings must never rewrite the saved swatch or increment its revision.
    internal static string Swatch(LockerProfile profile,int index) =>
        index==4 ? LockerDisplay.DoorColor(profile) : profile.Colors[index];

    private static void Colors(Transform body)
    {
        if(colors) { colors.gameObject.SetActive(false); Object.Destroy(colors.gameObject); }
        colors=Box(body,"Color options",28,302,362,292);
        Image sample=null;
        for(int i=0;i<5;i++)
        {
            int k=i;
            var button=ButtonAt(colors,Fields[i],0,46*i,144,40,()=>{color=k; Colors(body);},color==i?Bright:Surface);
            string value=Swatch(draft,i);
            var chip=Paint(Box(button.transform,"Swatch",8,12,16,16),LockerProfile.GoodColor(value)?RGB(value):Color.gray);
            if(color==i) sample=chip;
        }
        Label(colors,Fields[color]+" color",166,0,190,35,19,White);
        for(int i=0;i<Palette.Length;i++)
        {
            string code=Palette[i];
            var swatch=ButtonAt(colors,"",166+i%4*49,42+i/4*48,42,41,
                ()=>{draft.Colors[color]=code; Colors(body);},RGB(code),editable);
            if(code==Swatch(draft,color))Tile(Box(swatch.transform,"Chosen",14,14,14,14),Contrast(RGB(code)));
        }
        Label(colors,"#",166,188,23,42,21,Ice);
        Field(colors,Swatch(draft,color),190,188,169,6,v=>{
            draft.Colors[color]=v.ToUpperInvariant();
            var value=Swatch(draft,color);
            if(sample) sample.color=LockerProfile.GoodColor(value)?RGB(value):Color.gray;
            Preview(colors);
        },editable);
        Preview(colors);
    }

    private static void Preview(Transform parent)
    {
        var old=parent.Find("Preview");
        if(old) { old.gameObject.SetActive(false);Object.Destroy(old.gameObject); }
        var preview=Box(parent,"Preview",0,241,360,45);
        if(!draft.Colors.All(LockerProfile.GoodColor))
        {
            Label(preview,"Enter six hex digits, such as 48ECD5.",0,0,355,42,18,Ice);
            return;
        }
        Paint(preview,RGB("061E32"));
        if(saveButton)
        {
            saveButton.targetGraphic.color=Accent;
            saveButton.GetComponentInChildren<TextMeshProUGUI>().color=Contrast(Accent);
        }
        Paint(Box(preview,"Body",0,0,11,45),RGB(LockerDisplay.DoorColor(draft)));
        Paint(Box(preview,"Light",15,0,5,45),RGB(draft.Colors[3]));
        var sprite=LockerTrim.Symbol(draft.Recipe);
        if(sprite)
        {
            var role=Paint(Box(preview,"Role",25,4,37,37),RGB(draft.Colors[1]));
            role.preserveAspect=true;
            role.sprite=sprite;
        }
        Label(preview,draft.Name,69,0,196,45,20,Readable(draft.Colors[0]));
        Label(preview,current.container.count+(current.container.count==1?" item":" items"),268,0,87,45,17,Readable(draft.Colors[2]));
    }

    private static void Intake()
    {
        var dock=draft.Recipe==Workshop.Unloader;
        Label(source,dock?"Unload from":"Auto sorter",0,0,536,46,26,White);
        if(dock)
        {
            for(int i=1;i<=3;i++)
            {
                int k=i;
                bool chosen=draft.Sources==k;
                var option=ButtonAt(source,SourceName(i),0,56+57*(i-1),529,48,
                    ()=>{draft.Sources=k; Build();},chosen ? Bright : Surface,editable);
                Tile(Box(option.transform,"Choice",18,14,20,20),Ice);
                Tile(Box(option.transform,"Ring",21,17,14,14),Surface);
                if(chosen)Tile(Box(option.transform,"Selected",23,19,10,10),White);
            }
            Label(source,"Only crafting materials move. Gear stays on board.",0,242,533,42,20,Ice);
            Label(source,"Use a Seatruck Dock to keep storage modules attached.",0,278,533,42,19,Ice);
            if(Runtime.Current?[Key.Unload]!=1) Label(source,"Vehicle unloading is off.",0,315,500,40,20,White);
            else if(Runtime.Current?[Key.RouteCargo]==0) Label(source,"Cargo stays in this unloader.",0,315,500,40,20,White);
        }
        else
        {
            var sprite=LockerTrim.Symbol(draft.Recipe);
            if(sprite)
            {
                var image=Paint(Box(source,"Intake",145,54,236,236),Color.white);
                image.preserveAspect=true;
                image.sprite=sprite;
            }
        }
        Paint(Box(source,"Rule divider",0,367,526,2),RGB("246183"));
        Label(source,"Sort range",0,377,200,40,20,Ice);
        Label(source,Runtime.Current[Key.SortRange]+" m",300,377,225,40,24,White,TextAlignmentOptions.MidlineRight);
        Label(source,"Move one item every",0,418,290,40,20,Ice);
        Label(source,Runtime.Current[Key.SortDelay]+" s",300,418,225,40,24,White,TextAlignmentOptions.MidlineRight);
        Label(source,dock && Runtime.Current[Key.RouteCargo]==0 ? "Open this locker to collect your cargo." :
            "Items without a matching locker stay here.",0,466,531,36,20,Ice);
    }

    private static void Filters()
    {
        itemNames.Clear();
        foreach(var type in SortCatalog.Items)
            if(showAll || KnownTech.Contains(type))
                itemNames.Add(new KeyValuePair<int,string>((int)type,FilterName((int)type)));
        itemNames.Sort((a,b)=>StringComparer.CurrentCultureIgnoreCase.Compare(a.Value,b.Value));
        selected=Box(source,"Selected",0,0,540,149);
        groupButton=ButtonAt(source,"Groups",0,159,108,42,()=>{ groups=true; page=0; Results(); });
        itemButton=ButtonAt(source,"Items",114,159,94,42,()=>{ groups=false; page=0; Results(); });
        Label(source,"Search",223,159,67,42,18,Ice);
        Field(source,query,294,159,241,34,v=>{query=v;page=0;Results();},true);
        choices=Box(source,"Choices",0,211,540,300);
        Results();
    }

    private static void Results()
    {
        groupButton.targetGraphic.color=groups?Bright:Surface;
        itemButton.targetGraphic.color=groups?Surface:Bright;
        Clear(selected);
        Clear(choices);
        Label(selected,"Filters     "+draft.Filters.Count+" / "+LockerProfile.Limit,0,0,252,31,23,White);
        Label(selected,draft.Filters.Count==0 ? "Nothing will move here." : editable ? "Select a filter to remove it." : "",248,0,286,31,17,Ice,TextAlignmentOptions.MidlineRight);
        for(int i=0;i<draft.Filters.Count;i++)
        {
            int k=draft.Filters[i];
            ButtonAt(selected,FilterName(k)+(editable?"   x":""),i%3*180,37+i/3*39,174,35,
                ()=>{ draft.Filters.Remove(k); Results(); },Bright,editable);
        }
        var results=(groups ? SortCatalog.Groups.Select((s,i)=>new KeyValuePair<int,string>(-i-1,s)) : itemNames.AsEnumerable())
            .Where(x=>x.Value.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0).ToList();
        const int size=12;
        int pages=Math.Max(1,(results.Count+size-1)/size);
        page=Math.Max(0,Math.Min(page,pages-1));
        for(int i=0;i<size && i+page*size<results.Count;i++)
        {
            var pair=results[i+page*size];
            int k=pair.Key;
            bool exists=draft.Filters.Contains(k);
            ButtonAt(choices,pair.Value,i%2*270,i/2*40,264,35,()=>{ draft.Filters.Add(k); Results(); },
                exists?Bright:Surface,editable && !exists && draft.Filters.Count<LockerProfile.Limit);
        }
        if(results.Count==0) Label(choices,groups?"No groups match. Try Items.":"No items match. Try Groups.",0,35,528,45,22,Ice,TextAlignmentOptions.Center);
        ButtonAt(choices,"Previous",0,251,116,39,()=>{page--;Results();},Surface,page>0);
        Label(choices,(groups?"Groups":"Items")+"   "+(page+1)+" / "+pages,125,251,274,39,19,Ice,TextAlignmentOptions.Center);
        ButtonAt(choices,"Next",418,251,116,39,()=>{page++;Results();},Surface,page+1<pages);
    }
}
