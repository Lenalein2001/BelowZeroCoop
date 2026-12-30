using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

// Query the current destination's own slot and item rules. This is a visual
// hint only. The game and BZ MP still handle the actual transfer.
[HarmonyPatch]
internal static class StorageHints
{
    private static readonly AccessTools.FieldRef<uGUI_ItemsContainer,Dictionary<InventoryItem,uGUI_ItemIcon>> Icons=
        AccessTools.FieldRefAccess<uGUI_ItemsContainer,Dictionary<InventoryItem,uGUI_ItemIcon>>("items");
    private static readonly AccessTools.FieldRef<uGUI_ItemIcon,float> Foreground=
        AccessTools.FieldRefAccess<uGUI_ItemIcon,float>("foregroundChroma");
    private const float Muted=.18f;
    private static readonly ConditionalWeakTable<uGUI_InventoryTab,View> Views=new();
    private sealed class View
    {
        internal float Next;
        internal readonly HashSet<uGUI_ItemIcon> Changed=new();

        internal void Restore()
        {
            foreach(var icon in Changed)
                if(icon && Foreground(icon)==Muted)icon.SetForegroundChroma(1f);
            Changed.Clear();
            Next=0;
        }
    }

    internal static bool Dim(bool enabled,float chroma,bool allowed,bool fits)=>
        enabled && chroma==1 && (!allowed || !fits);

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_InventoryTab),nameof(uGUI_InventoryTab.OnUpdate))]
    private static void Draw(uGUI_InventoryTab __instance,bool __0)
    {
        if(!__0 || !VortexPolicy.On(Key.StorageHints) || !Inventory.main || !__instance.inventory ||
            Inventory.main.GetUsedStorageCount()!=1 || Inventory.main.GetUsedStorage(0) is not IItemsContainer target)
        {
            Clear(__instance);
            return;
        }
        var view=Views.GetOrCreateValue(__instance);
        float now=Time.unscaledTime;
        if(now<view.Next)return;
        view.Next=now+.25f;
        view.Changed.RemoveWhere(icon=>!icon);
        foreach(var pair in Icons(__instance.inventory))
        {
            var item=pair.Key;
            var icon=pair.Value;
            if(item?.item==null || !icon)continue;
            bool owned=view.Changed.Contains(icon) && Foreground(icon)==Muted;
            bool can=item.isEnabled && target.AllowedToAdd(item.item,false);
            if(Dim(item.isEnabled,owned?1:Foreground(icon),can,can && target.HasRoomFor(item.item,null)))
            {
                if(!owned){view.Changed.Add(icon);icon.SetForegroundChroma(Muted);}
            }
            else if(view.Changed.Remove(icon) && owned)icon.SetForegroundChroma(item.isEnabled?1:0);
        }
    }

    [HarmonyPrefix,HarmonyPatch(typeof(uGUI_InventoryTab),nameof(uGUI_InventoryTab.OnClosePDA))]
    private static void Clear(uGUI_InventoryTab __instance)
    {
        if(Views.TryGetValue(__instance,out var view))
        {
            view.Restore();
            Views.Remove(__instance);
        }
    }
}
