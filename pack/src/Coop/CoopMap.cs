using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Subnautica.API.Features;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace BelowZeroMods;

// Presentation only. Read the positions already replicated by BZ MP. Never
// request additional state or send player identifiers to another service.
internal static class CoopMap
{
    private static FieldInfo container, original, playerIcon, scale;
    private static MethodInfo open;
    private static Object attached;
    private static Text position;
    private static readonly Dictionary<byte,Text> team=new();
    private static readonly HashSet<byte> visible=new();
    private static readonly List<byte> expired=new();
    private static float next;
    private static bool reported;

    internal static void Bind(Type type)
    {
        open=AccessTools.Method(type,"MapIsOpened");
        container=AccessTools.Field(type,"mapContainer");
        original=AccessTools.Field(type,"coord");
        playerIcon=AccessTools.Field(type,"playerImage");
        scale=AccessTools.Field(type,"mapScale");
        if(open==null || original==null || container==null || playerIcon==null || scale==null)
            open=null;
    }

    internal static string Name(string input)
    {
        if(string.IsNullOrWhiteSpace(input))return "Unknown biome";
        var text=new StringBuilder();
        char last=' ';
        foreach(char c in input)
        {
            if(text.Length>=36)break;
            if(c=='_' || c=='-' || char.IsWhiteSpace(c)) {last=' ';continue;}
            if(!char.IsLetterOrDigit(c))continue;
            if(text.Length>0 && (last==' ' || char.IsLower(last) && char.IsUpper(c)))text.Append(' ');
            text.Append(last==' '?char.ToUpperInvariant(c):c);
            last=c;
        }
        return text.Length==0?"Unknown biome":text.ToString();
    }

    internal static string Location(Vector3 p,string biome) => string.Format(CultureInfo.InvariantCulture,
        "X {0:0}     Y {1:0}     Z {2:0}     ·     {3:0} m deep     ·     {4}",p.x,p.y,p.z,Math.Max(0,-p.y),Name(biome));

    internal static bool Project(Vector3 p,float unit,out Vector2 point)
    {
        point=default;
        if(!(unit>0 && unit<10000) || !(Math.Abs(p.x)<100000 && Math.Abs(p.z)<100000 && Math.Abs(p.y)<100000))return false;
        point=new Vector2(p.x/unit,p.z/unit);
        return true;
    }

    internal static void Clear()
    {
        if(position)Object.Destroy(position.transform.parent.gameObject);
        foreach(var label in team.Values) if(label)Object.Destroy(label.transform.parent.gameObject);
        team.Clear();
        attached=null;
        position=null;
        next=0;
    }

    private static Text Label(Transform parent,Font font,bool marker)
    {
        var block=new GameObject(marker?"Co-op teammate":"Co-op navigation",typeof(RectTransform),typeof(Image));
        block.transform.SetParent(parent,false);
        var image=block.GetComponent<Image>();
        image.raycastTarget=false;
        image.color=marker?new Color(.97f,.75f,.2f):new Color(.015f,.1f,.16f,.92f);
        image.rectTransform.sizeDelta=marker?new Vector2(26,26):new Vector2(690,38);
        var line=new GameObject("Label",typeof(RectTransform),typeof(Text),typeof(Outline));
        line.transform.SetParent(block.transform,false);
        var label=line.GetComponent<Text>();
        label.font=font;
        label.color=Color.white;
        label.fontSize=marker?15:18;
        label.supportRichText=false;
        label.raycastTarget=false;
        label.resizeTextForBestFit=true;
        label.resizeTextMinSize=12;
        label.resizeTextMaxSize=label.fontSize;
        label.alignment=TextAnchor.MiddleCenter;
        label.rectTransform.sizeDelta=marker?new Vector2(165,24):new Vector2(674,32);
        if(marker)label.rectTransform.anchoredPosition=new Vector2(0,23);
        else image.rectTransform.anchoredPosition=new Vector2(0,251);
        return label;
    }

    internal static void Tick(Object controller,Rules rules,bool force=false)
    {
        if(open==null || !Player.main)return;
        if(!ReferenceEquals(attached,controller)) { Clear(); attached=controller; reported=false; }
        float now=Time.unscaledTime;
        if(!force && now<next)return;
        next=now+0.2f;
        try
        {
            if(!(bool)open.Invoke(controller,null))return;
            var panel=container.GetValue(controller) as GameObject;
            var source=original.GetValue(controller) as Text;
            var icon=playerIcon.GetValue(controller) as Image;
            if(!panel || !source || !icon)return;
            if(rules[Key.MapReadout]!=0)
            {
                if(!position)position=Label(panel.transform,source.font,false);
                position.transform.parent.gameObject.SetActive(true);
                position.text=Location(Player.main.transform.position,Player.main.GetBiomeString());
            }
            else if(position)position.transform.parent.gameObject.SetActive(false);

            visible.Clear();
            if(rules[Key.MapFriends]!=0 && Network.IsMultiplayerActive)
            {
                float unit=(float)scale.GetValue(controller);
                foreach(var other in ZeroPlayer.GetPlayers())
                {
                    if(other==null || other.IsMine || other.IsDestroyed || !other.IsCreatedModel)continue;
                    var world=other.PlayerObject ? other.PlayerObject.transform.position : other.Position;
                    if(!Project(world,unit,out var point)) continue;
                    visible.Add(other.PlayerId);
                    if(!team.TryGetValue(other.PlayerId,out var label) || !label)
                    {
                        team[other.PlayerId]=label=Label(icon.transform.parent,source.font,true);
                        label.transform.parent.GetComponent<Image>().sprite=icon.sprite;
                    }
                    label.transform.parent.localPosition=point;
                    label.transform.parent.localScale=Vector3.one*(rules[Key.IconSize]/100f);
                    string name=string.IsNullOrWhiteSpace(other.NickName)?"Teammate":other.NickName.Trim();
                    label.text=name.Substring(0,Math.Min(22,name.Length)).Replace('\n',' ').Replace('\r',' ');
                }
            }
            expired.Clear();
            foreach(var pair in team)if(!visible.Contains(pair.Key))expired.Add(pair.Key);
            foreach(byte key in expired)
            {
                if(team[key])Object.Destroy(team[key].transform.parent.gameObject);
                team.Remove(key);
            }
        }
        catch(Exception e)
        {
            if(!reported)Debug.LogWarning("[BZ Mods] Map overlay unavailable. "+e.GetBaseException().GetType().Name);
            reported=true;
            next=now+5f;
        }
    }
}
