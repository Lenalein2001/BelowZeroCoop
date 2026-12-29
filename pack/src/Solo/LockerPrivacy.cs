using System;
using System.Reflection;
using HarmonyLib;

namespace BelowZeroMods;

// EasyCraft_BZ checks the first active TMP label for a trailing asterisk.
// Standing lockers have no native label and the display sleeps at range.
// Filter its cached list as well, so a private locker is excluded immediately.
internal static class LockerPrivacy
{
    internal static bool Attach(Harmony h,Assembly easy)
    {
        var type=easy.GetType("EasyCraft.ClosestItemContainers");
        var getter=type==null ? null : AccessTools.PropertyGetter(type,"containers");
        if(getter==null || getter.ReturnType!=typeof(ItemsContainer[]) || !getter.IsStatic) return false;
        h.Patch(getter,postfix:new HarmonyMethod(typeof(LockerPrivacy),nameof(Filter)));
        return true;
    }

    private static bool Exclude(ItemsContainer bin)
    {
        if((bin as IItemsContainer)?.label!=LockerCapacity.Title || !bin.tr || !bin.tr.parent) return false;
        var storage=bin.tr.parent.GetComponent<StorageContainer>();
        if(!storage) return false;
        string label=AutoSort.Label(storage);
        return LockerProfile.View(label) is {Private:true} or {Target:false} || AutoSort.IsInput(label);
    }

    private static void Filter(ref ItemsContainer[] __result)
    {
        if(__result!=null && Array.Exists(__result,Exclude))
            __result=Array.FindAll(__result,bin=>!Exclude(bin));
    }
}
