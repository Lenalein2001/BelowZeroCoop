using System;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

// Reuse the wall locker's sign editor. Its onValueChanged event and MP's
// normal sign messages carry the chosen filter, including its private flag.
[HarmonyPatch]
internal static class LockerFilters
{
    internal static readonly string[] Groups={ "Ore","Metal","Gem","Parts","Plants","All" };
    internal static readonly string[] Items={
        "Ti","Copper","Gold","Silver","Lead","Lithium","Nickel","Scrap","Quartz","Diamond","Magnet","Salt","Sulfur",
        "Kyanite","Ruby","Uranium","TiBar","Plas","Wire","Wiring","AdvKit","Chip","Glass","EGlass","Gel","Poly",
        "Aramid","Fur","Lube","Mesh","Silicon","Benzene","Pustule"
    };

    internal static string Step(string label,bool specific,int direction)
    {
        if(string.IsNullOrEmpty(label) || label[0]!='+' || direction==0) return label;
        var choices=specific ? Items : Groups;
        var text=label.TrimEnd(' ','\u200B');
        bool exclude=text.EndsWith("*",StringComparison.Ordinal);
        string current=text.Substring(1,text.Length-(exclude?2:1));
        int index=Array.FindIndex(choices,s=>string.Equals(s,current,StringComparison.OrdinalIgnoreCase));
        if(index<0) index=direction>0 ? 0 : choices.Length-1;
        else index=(index+Math.Sign(direction)+choices.Length)%choices.Length;
        return "+"+choices[index]+(exclude?"*":"");
    }

    private static bool Editing(uGUI_SignInput input)
    {
        if(Runtime.Current?[Key.AutoSort]!=1 || !input || !input.focused || !input.inputField ||
            input.text?.StartsWith("+",StringComparison.Ordinal)!=true) return false;
        var unit=input.GetComponentInParent<Constructable>();
        return unit && unit.constructed && unit.techType==TechType.SmallLocker;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_SignInput),nameof(uGUI_SignInput.OnSelect))]
    private static void Hint(uGUI_SignInput __instance)
    {
        if(Editing(__instance)) Notices.Enqueue("Page Up / Down changes the group. Hold Shift to choose one material.");
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_SignInput),"Update")]
    private static void Pick(uGUI_SignInput __instance)
    {
        if(!__instance.focused || !__instance.selected) return;
        int direction=Input.GetKeyDown(KeyCode.PageDown) ? 1 : Input.GetKeyDown(KeyCode.PageUp) ? -1 : 0;
        if(direction==0 || !Editing(__instance)) return;
        string next=Step(__instance.text,Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift),direction);
        int limit=__instance.inputField.characterLimit;
        if(limit>0 && next.Length>limit) { Notices.Enqueue("That filter is too long. Use a short label."); return; }
        __instance.text=next;
        __instance.inputField.caretPosition=next.Length;
    }
}
