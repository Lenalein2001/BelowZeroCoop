using System;
using TMPro;
using UnityEngine;

namespace BelowZeroMods;

// Original TargetDisplay inner opening measures 85.6 x 45 mm. Render only
// to the local first-person shell. Reuse the HUD's trace and charge sample.
internal sealed class PistolSight : MonoBehaviour
{
    internal const float Width=.082f, Height=.041f;
    internal static Vector3 Centre => PistolModel.LocalSocket+new Vector3(-.0003f,.2117f,.075f);
    private RectTransform screen;
    private TextMeshProUGUI mode,nameLine,health;
    private float next;
    private bool failed;

    private void Build()
    {
        var go=new GameObject("Target readout",typeof(RectTransform),typeof(Canvas));
        go.layer=gameObject.layer;
        screen=(RectTransform)go.transform;
        screen.SetParent(transform,false);
        screen.sizeDelta=new Vector2(410,205);
        screen.localScale=Vector3.one*(Width/410f);
        screen.localPosition=Centre;
        screen.localRotation=Quaternion.Euler(90f,0,0);
        var canvas=go.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.WorldSpace;
        canvas.worldCamera=MainCamera.camera;
        LockerUI.Paint(screen,new Color(.016f,.085f,.14f,.92f));
        mode=LockerUI.Label(screen,"",8,5,394,60,50,LockerUI.RGB("91FAFE"),TextAlignmentOptions.Center);
        nameLine=LockerUI.Label(screen,"",8,66,394,62,54,Color.white,TextAlignmentOptions.Center);
        health=LockerUI.Label(screen,"",8,130,394,67,51,LockerUI.RGB("FFCF66"),TextAlignmentOptions.Center);
    }

    internal static string[] Lines(string mode,float charge,string target,string hp,float firing) =>
        new[]{mode+"   "+Math.Round(charge)+"%",firing>=0 ? "Cannon charge" : target??"",
            firing>=0 ? Math.Round(firing*100)+"%" : hp??""};

    internal void Show(string label,float charge,string creature,string hp,float firing)
    {
        if(failed || Time.unscaledTime<next) return;
        next=Time.unscaledTime+.1f;
        try
        {
            if(!screen) Build();
            if(!screen.gameObject.activeSelf) screen.gameObject.SetActive(true);
            var lines=Lines(label,charge,creature,hp,firing);
            mode.text=lines[0];
            nameLine.text=lines[1];
            health.text=lines[2];
        }
        catch(Exception ex)
        {
            failed=true;
            Sleep();
            Debug.LogWarning("[BZ Mods] Pistol sight unavailable. "+ex.Message);
        }
    }

    internal void Sleep()
    {
        if(screen) screen.gameObject.SetActive(false);
    }
}
