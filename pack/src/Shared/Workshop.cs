using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class Workshop
{
    // Recipe IDs must not fall through to the vehicle module code. The built
    // furniture keeps the native class ID, cost and storage for the chosen shape.
    internal const TechType Pistol=(TechType)28506, Sorter=(TechType)28507, Target=(TechType)28508,
        StandingSorter=(TechType)28509, StandingTarget=(TechType)28510, Unloader=(TechType)28511;
    internal static readonly Module[] Entries={
        new(Pistol,"TechPistol","Tech Pistol","A rechargeable laser, explosive cannon and resizing tool for creatures. Use Alternate Tool to change modes.",
            TechType.PropulsionCannon,TechType.PropulsionCannon,EquipmentType.Hand,false,
            new Ingredient(TechType.TitaniumIngot,1),new Ingredient(TechType.Lubricant,1),
            new Ingredient(TechType.AdvancedWiringKit,1),new Ingredient(TechType.EnameledGlass,1)),
        new(Sorter,"AutoSorter","Auto sorter","Sends deposits to matching lockers in this base. Open it and press F4 for settings.",
            TechType.SmallLocker,TechType.SmallLocker,EquipmentType.None,false,new Ingredient(TechType.Titanium,2)),
        new(Target,"SortTarget","Sorting locker","Receives ores by default. Open it and press F4 to change filters.",
            TechType.SmallLocker,TechType.SmallLocker,EquipmentType.None,false,new Ingredient(TechType.Titanium,2)),
        new(StandingSorter,"StandingSorter","Standing auto sorter","A freestanding intake that sends deposits to matching lockers in this base.",
            TechType.Locker,TechType.Locker,EquipmentType.None,false,new Ingredient(TechType.Quartz,1),new Ingredient(TechType.Titanium,2)),
        new(StandingTarget,"StandingTarget","Standing sorting locker","A freestanding receiver with room for seven filters. Open it and press F4 to customize it.",
            TechType.Locker,TechType.Locker,EquipmentType.None,false,new Ingredient(TechType.Quartz,1),new Ingredient(TechType.Titanium,2)),
        new(Unloader,"DockUnloader","Dock unloader","Collects materials from docked Prawn suits and attached Seatruck storage. Routes them to matching lockers.",
            TechType.SmallLocker,TechType.SmallLocker,EquipmentType.None,false,new Ingredient(TechType.Titanium,2))
    };

    internal static Module Lookup(TechType type) => type switch {
        Pistol=>Entries[0],Sorter=>Entries[1],Target=>Entries[2],StandingSorter=>Entries[3],
        StandingTarget=>Entries[4],Unloader=>Entries[5],_=>null
    };

    internal static bool IsLocker(TechType type) => type is Sorter or Target or StandingSorter or StandingTarget or Unloader;
    internal static bool NativeLocker(TechType type) => type is TechType.Locker or TechType.SmallLocker;
    internal static string Label(TechType type) => LockerProfile.New(type)?.Encode();

    internal static bool Unlocked(Module item,Rules rules,Func<TechType,bool> known) =>
        rules!=null && (item.Id!=Pistol || rules[Key.Pistol]==1) &&
        (!IsLocker(item.Id) || rules[Key.AutoSort]==1) && (item.Id!=Unloader || rules[Key.Unload]==1) &&
        (IsLocker(item.Id) && rules[Key.SorterStart]==1 || known(item.Unlock));

    internal static void RegisterBuilders(Dictionary<string,string> text)
    {
        text["BZSorterLabel"]="Auto sorter";
        text["BZTargetLabel"]="Sorting locker";
        text["BZDockLabel"]="Dock unloader";
        text[LockerCapacity.Title]="Sorting storage";
        var groups=(Dictionary<TechGroup,Dictionary<TechCategory,List<TechType>>>)
            AccessTools.Field(typeof(CraftData),"groups").GetValue(null);
        Install(groups[TechGroup.InteriorModules][TechCategory.InteriorModule]);
    }

    internal static void Install(List<TechType> list)
    {
        int position=list.IndexOf(TechType.SmallLocker);
        if (position<0) return;
        foreach(var item in Entries)
        {
            if(!IsLocker(item.Id)) continue;
            if(!list.Contains(item.Id)) list.Insert(position+1,item.Id);
            position=list.IndexOf(item.Id);
        }
#if COOP
        MonitorItems.Install(list,position+1);
#endif
    }

    [HarmonyPostfix,HarmonyPriority(Priority.Last),HarmonyPatch(typeof(CraftData),nameof(CraftData.GetBuilderGroupTech))]
    private static void BuilderList(TechGroup __0,List<TechType> __1)
    {
        if(__0==TechGroup.InteriorModules) Install(__1);
    }

    internal static void Populate(CraftTree.Type type,CraftNode root)
    {
        if (type!=CraftTree.Type.Fabricator || root==null) return;
        var tools=root.FindNodeById("Tools") as CraftNode;
        if (tools!=null && tools.FindNodeById(Entries[0].Name)==null)
            tools.AddNode(new CraftNode(Entries[0].Name,TreeAction.Craft,Pistol));
    }

    internal static void PrepareLocker(GameObject prefab,TechType id)
    {
        var sign=prefab.GetComponentInChildren<uGUI_SignInput>(true);
        var body=prefab.GetComponent<Constructable>();
        var storage=prefab.GetComponentInChildren<StorageContainer>(true);
        if(!body || body.techType!=Lookup(id).Model || !storage || (body.techType==TechType.SmallLocker && !sign))
            throw new InvalidOperationException("The locker prefab is missing required storage components.");
        if(sign) sign.stringDefaultLabel=id==Sorter ? "BZSorterLabel" : id==Unloader ? "BZDockLabel" : "BZTargetLabel";
        LockerCapacity.ExpandLocker(storage);
        // Unity copies serialized fields from the inactive template. No UI or
        // live renderer changes are made until a real locker is constructed.
        storage.gameObject.AddComponent<LockerDisplay>().Data=Label(id);
    }

    internal static void PrepareTool(GameObject prefab)
    {
        var power=prefab.GetComponentInChildren<EnergyMixin>(true);
        if(power)
        {
            power.allowBatteryReplacement=false;
            power.defaultBattery=TechType.None;
        }
        PistolModel.Apply(prefab);
    }

    private static void Tint(Renderer renderer,Color shell,Color lens)
    {
        var block=new MaterialPropertyBlock();
        renderer.GetPropertyBlock(block);
        block.SetColor("_Color",shell);
        block.SetColor("_GlowColor",lens);
        renderer.SetPropertyBlock(block);
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_SignInput),"set_text")]
    private static void Restored(uGUI_SignInput __instance) => Repaint(__instance);

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_SignInput),"OnDeselect")]
    private static void Edited(uGUI_SignInput __instance) => Repaint(__instance);

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_SignInput),"Awake")]
    private static void Repaint(uGUI_SignInput __instance)
    {
        var locker=__instance.GetComponentInParent<Constructable>();
        if (!locker || locker.techType!=TechType.SmallLocker || !__instance.inputField) return;
        if(locker.GetComponentInChildren<LockerDisplay>(true)) return;
        string label=__instance.text;
        bool input=AutoSort.IsInput(label),target=label?.StartsWith("+",StringComparison.Ordinal)==true;
        foreach(var r in locker.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (r.name!="submarine_locker_02_door") continue;
            var mark=r.GetComponent<SorterPaint>();
            if (!input && !target)
            {
                if(mark) mark.Restore(r);
                continue;
            }
            if (!mark) mark=r.gameObject.AddComponent<SorterPaint>();
            mark.Remember(r);
            if(input) Tint(r,new Color(1f,.68f,.28f),new Color(1f,.56f,.09f));
            else Tint(r,new Color(.37f,.90f,.83f),new Color(.20f,1f,.82f));
        }
    }
}

internal sealed class SorterPaint : MonoBehaviour
{
    private MaterialPropertyBlock saved;
    internal void Remember(Renderer renderer)
    {
        if(saved!=null) return;
        saved=new MaterialPropertyBlock();
        renderer.GetPropertyBlock(saved);
    }
    internal void Restore(Renderer renderer)
    {
        if(saved!=null) renderer.SetPropertyBlock(saved);
        saved=null;
    }
}
