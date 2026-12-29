using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
#if COOP
using Client=Subnautica.Client.Synchronizations.Processors.Metadata;
using Metadata=Subnautica.Network.Models.Metadata;
using Subnautica.Network.Models.Server;
using Network=Subnautica.API.Features.Network;
#endif

namespace BelowZeroMods;

[HarmonyPatch]
internal static class LockerCapacity
{
    internal const int Width=8,Height=10;
    internal const string Title="BZSortingStorage";
    // Only dedicated sorting storage receives this tag. Sorting can be disabled or
    // the sign renamed without changing how much storage an existing save has.
    internal static void ExpandLocker(StorageContainer storage) => SetGrid(storage,Width,Height);

    private static void SetGrid(StorageContainer storage,int columns,int rows)
    {
        storage.storageLabel=Title;
        storage.width=columns;
        storage.height=rows;
        if(storage.container!=null)
        {
            if(storage.container.sizeX!=columns || storage.container.sizeY!=rows) storage.Resize(columns,rows);
            AccessTools.Field(typeof(ItemsContainer),"_label").SetValue(storage.container,Title);
        }
    }

    [HarmonyPrefix,HarmonyPatch(typeof(StorageContainer),nameof(StorageContainer.Awake))]
    private static void NewLocker(StorageContainer __instance)
    {
        if(__instance.storageLabel!=Title || !__instance.TryGetComponent<LockerDisplay>(out var display) ||
            LockerProfile.View(display.Data) is not {Revision:0} initial) return;
        var p=LockerProfile.Create(initial.Recipe,Runtime.Current);
        display.Data=p.Encode();
        SetGrid(__instance,p.Columns,p.Rows);
    }

#if COOP
    internal static bool Expanded(Metadata.StorageContainer bin) =>
        bin!=null && (LockerProfile.View(bin.Sign?.Text) is { } p ? p.Size==bin.Size :
            bin.GetSizeX()==Width && bin.GetSizeY()==Height);

    private static StorageContainer Restore(string id,string data)
    {
        var storage=Network.Identifier.GetComponentByGameObject<StorageContainer>(id);
        if(!storage) return null;
        var unit=storage.GetComponentInParent<Constructable>();
        if(!unit || !Workshop.NativeLocker(unit.techType)) return null;
        var profile=LockerProfile.View(data);
        if(profile!=null && Workshop.Lookup(profile.Recipe).Model!=unit.techType) return null;
        int x=profile?.Columns??Width,y=profile?.Rows??Height;
        if(storage.storageLabel!=Title || storage.width!=x || storage.height!=y)
            SetGrid(storage,x,y);
        return storage;
    }

    // Match the server dimensions before MP queues any saved items.
    [HarmonyPrefix,HarmonyPatch(typeof(Client.StorageProcessor),"OnDataReceived")]
    private static void Snapshot(TechType techType,MetadataComponentArgs packet,bool isSilence)
    {
        if(isSilence && Workshop.NativeLocker(techType) && packet?.Component is Metadata.StorageContainer bin && Expanded(bin))
        {
            var storage=Restore(packet.UniqueId,bin.Sign?.Text);
            if(storage) LockerDisplay.Apply(storage,bin.Sign?.Text);
        }
    }

    // An unfinished locker can be loaded as a native locker. On completion
    // the host sends the usual sign with a size marker in its secondary type.
    [HarmonyPrefix,HarmonyPatch(typeof(Client.SignProcessor),"OnDataReceived")]
    private static bool Completed(string uniqueId,MetadataComponentArgs packet,ref bool __result)
    {
        if(packet?.Component is not Metadata.Sign sign) return true;
        bool marker=packet.SecretTechType==Workshop.Sorter;
        if(!marker && !LockerProfile.Tagged(sign.Text)) return true;
        var storage=marker ? Restore(uniqueId,sign.Text) : Network.Identifier.GetComponentByGameObject<StorageContainer>(uniqueId,true);
        if(!storage || storage.storageLabel!=Title || !LockerProfile.Tagged(sign.Text)) return true;
        __result=LockerDisplay.Apply(storage,sign.Text);
        return false;
    }
#else
    // The vanilla serializer persists the storage format but omits dimensions.
    // Mark only our own new containers and restore native v3 before the game's
    // legacy migration or the first transfer of saved items.
    internal const int Format=0x425A0503;
    [HarmonyPostfix,HarmonyPatch(typeof(StorageContainer),nameof(StorageContainer.OnProtoSerializeObjectTree))]
    private static void Saving(StorageContainer __instance)
    {
        if(__instance.version!=3 || __instance.storageLabel!=Title) return;
        __instance.version=Format;
        if(__instance.container!=null) LockerSave.Capture(__instance);
    }

    [HarmonyPrefix,HarmonyPatch(typeof(StorageContainer),nameof(StorageContainer.OnProtoDeserializeObjectTree))]
    private static void Loading(StorageContainer __instance)
    {
        int version=__instance.version;
        if(version!=Format && !LockerSave.Marked(version)) return;
        __instance.version=3;
        if(version==Format) ExpandLocker(__instance);
        else
        {
            var data=LockerSave.ReadProfile(__instance,version);
            var p=LockerProfile.View(data);
            SetGrid(__instance,p.Columns,p.Rows);
            LockerDisplay.Apply(__instance,data);
        }
    }
#endif

    // Fit the 8x10 grid into the space used by the stock 6x8 locker. Preserve
    // the original transform when the PDA reuses this view for another grid.
    private sealed class Layout { internal Vector3 Scale; }
    private static readonly ConditionalWeakTable<uGUI_ItemsContainer,Layout> layouts=new();

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_ItemsContainer),nameof(uGUI_ItemsContainer.Init))]
    private static void Fit(uGUI_ItemsContainer __instance,ItemsContainer __0)
    {
        if((__0 as IItemsContainer)?.label!=Title || !__instance.rectTransform) return;
        float factor=Mathf.Min(1f,Mathf.Min(6f/__0.sizeX,8f/__0.sizeY));
        if(factor>=1) return;
        var rect=__instance.rectTransform;
        var scale=rect.localScale;
        layouts.Add(__instance,new Layout{Scale=scale});
        rect.localScale=new Vector3(scale.x*factor,scale.y*factor,scale.z);
    }

    [HarmonyPrefix,HarmonyPatch(typeof(uGUI_ItemsContainer),nameof(uGUI_ItemsContainer.Uninit))]
    private static void Undo(uGUI_ItemsContainer __instance)
    {
        if(!layouts.TryGetValue(__instance,out var layout)) return;
        if(__instance.rectTransform) __instance.rectTransform.localScale=layout.Scale;
        layouts.Remove(__instance);
    }
}
