using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace BelowZeroMods;

// BZ serializes the native locker and its inventory. The standing prefab has
// no sign, so write one small profile table into the active temporary save.
// SaveLoadManager includes it when copying that world to the chosen slot.
[HarmonyPatch]
internal static class LockerSave
{
    private const int BaseMarker=0x425A0600;
    private static readonly Dictionary<string,string> entries=new(StringComparer.Ordinal);
    private static bool loaded,dirty,readFailed;

    internal static bool Marked(int version) =>
        (version & ~255)==BaseMarker && Workshop.IsLocker(Workshop.Sorter+(version&255));

    [HarmonyPrefix,HarmonyPatch(typeof(SaveLoadManager),"ClearTemporarySave")]
    internal static void Reset()
    {
        entries.Clear();
        loaded=dirty=readFailed=false;
    }

    private static string PathForSlot()
    {
        var root=SaveLoadManager.GetTemporarySavePath();
        return string.IsNullOrEmpty(root) ? null : Path.Combine(root,"BZSortingLockers.txt");
    }

    private static void Warn(Exception e)
    {
        Debug.LogWarning("[BZ Mods] Locker settings file. "+e.Message);
        Notices.Enqueue("Couldn't save or load locker settings. Your items are still in storage.");
    }

    internal static void Load(string file)
    {
        if(loaded || file==null) return;
        loaded=true;
        try
        {
            if(!File.Exists(file)) return;
            foreach(string line in File.ReadLines(file))
            {
                int split=line.IndexOf('\t');
                if(split<=0 || split>128) continue;
                string data=line.Substring(split+1);
                if(LockerProfile.Decode(data)!=null) entries[line.Substring(0,split)]=data;
            }
        }
        catch(Exception e) { readFailed=true; Warn(e); }
    }

    internal static bool Put(string id,string data)
    {
        if(!loaded || readFailed || string.IsNullOrEmpty(id) || id.Length>128 ||
            id.IndexOfAny(new[]{'\t','\r','\n'})>=0 || LockerProfile.Decode(data)==null) return false;
        if(!entries.TryGetValue(id,out var previous) || previous!=data)
        {
            entries[id]=data;
            dirty=true;
        }
        return true;
    }

    internal static string Get(string id,TechType recipe)
    {
        if(id!=null && entries.TryGetValue(id,out var data) && LockerProfile.View(data)?.Recipe==recipe) return data;
        // Never start routing items from an unknown buffer after a failed read.
        var fallback=LockerProfile.New(recipe);
        fallback.Enabled=false;
        return fallback.Encode();
    }

    internal static void Capture(StorageContainer storage)
    {
        if(!storage.TryGetComponent<LockerDisplay>(out var display) || LockerProfile.View(display.Data) is not { } p) return;
        var uid=storage.GetComponentInParent<PrefabIdentifier>();
        if(!uid) return;
        Load(PathForSlot());
        storage.version=BaseMarker+(p.Recipe-Workshop.Sorter);
        if(!Put(uid.Id,display.Data)) Notices.Enqueue("Couldn't store the settings for "+p.Name+".");
    }

    internal static string ReadProfile(StorageContainer storage,int version)
    {
        Load(PathForSlot());
        var uid=storage.GetComponentInParent<PrefabIdentifier>();
        return Get(uid ? uid.Id : null,Workshop.Sorter+(version&255));
    }

    [HarmonyPrefix,HarmonyPatch(typeof(SaveLoadManager),"SaveToDeepStorageAsync",new Type[0])]
    private static void BeforeCopy() => Flush(PathForSlot());

    internal static void Flush(string file)
    {
        if(!dirty || readFailed || file==null) return;
        try
        {
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            using(var output=new StreamWriter(temp,false))
                foreach(var pair in entries) output.WriteLine(pair.Key+"\t"+pair.Value);
            if(File.Exists(file)) File.Replace(temp,file,null);
            else File.Move(temp,file);
            dirty=false;
        }
        catch(Exception e) { Warn(e); }
    }
}
