using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace BelowZeroMods;

// One index per original file. Both sorter intakes use the same picture.
// The launcher, co-op and solo all verify against the same allowlist.
internal static class WorkshopArt
{
    internal static readonly string[] Names={"BZAutoSorter","BZSortTarget","BZStandingTarget",
        "BZDockUnloader","BZResourceMonitor","BZResourceMonitorLarge"};
    internal const int FirstScreen=4;
    internal static int Slot(string name)=>Array.IndexOf(Names,name=="BZStandingSorter"?"BZAutoSorter":name);

    internal static bool Verified(string name,byte[] data)
    {
        var spec=Asset(name);
        if(spec.File==null || data?.Length!=spec.Length)return false;
        using var sha=SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","")==spec.Digest;
    }

    internal static (string File,int Length,string Digest) Asset(string name) => name switch
    {
        "BZAutoSorter" or "BZStandingSorter" => ("AutosortLocker.png",109992,"D4677FB5CCB408A52F1A8089910233095F7EB8A511D53A77290547289D957834"),
        "BZSortTarget" => ("AutosortTarget.png",110501,"3EB8A27C8B1CE54FEF5B6DA2DD20286C84F4D1AEBA6D1BCE8F6F86F2ACEC8024"),
        "BZStandingTarget" => ("AutosortTargetStanding.png",79799,"FA49B73700199E01BECC08471099697A16BEA03D35AF0F56EE4794214B8A5B23"),
        "BZDockUnloader" => ("AutosortExUnload.png",32637,"9E5E670427B864BCF3DA2BCF69BFF2164986B85126C0A4D786FBAB7A1BE2F264"),
        "BZResourceMonitor" => ("ResourceMonitorBuildableSmall.png",26163,"0A035BC46F3C7BC671246D72E032A29ACC478E80A622F544E02BD24EFBAD356C"),
        "BZResourceMonitorLarge" => ("ResourceMonitorBuildableLarge.png",26807,"6805953600B1A0C87EB7A3B5BB090CE41AAEF1DE6F37F8ACC3C6A8CEEAA25B2E"),
        _=>default
    };

    private static IEnumerable<string> Locations(string game,string home,bool screen)
    {
        string mod=screen?"ResourceMonitor":"AutosortLockers";
        if(!string.IsNullOrEmpty(home))yield return Path.Combine(home,"Assets",mod);
        if(string.IsNullOrEmpty(game))yield break;
        if(!screen)
        {
            yield return Path.GetFullPath(Path.Combine(game,"..","Subnautica","BepInEx","plugins",mod,"Assets"));
            yield break;
        }
        foreach(string loader in new[]{"BepInEx","BepInEx.solo"})
            yield return Path.Combine(game,loader,"plugins",mod,"Assets");
        string backup=Path.Combine(game,"BelowZeroCoop.Backups","Vortex");
        if(!Directory.Exists(backup))yield break;
        var dirs=Directory.GetDirectories(backup);
        Array.Sort(dirs,StringComparer.Ordinal);
        for(int i=dirs.Length-1;i>=0 && i>=dirs.Length-20;i--)
            yield return Path.Combine(dirs[i],"BepInEx","plugins",mod,"Assets");
    }

    internal static byte[] Supplied(string name,string game,string home,Action<string> plain=null)
    {
        var spec=Asset(name);
        if(spec.File==null)return null;
        try
        {
            foreach(var folder in Locations(game,home,spec.File.StartsWith("Resource",StringComparison.Ordinal)))
            {
                try
                {
                    string path=Path.Combine(folder,spec.File);
                    if(!File.Exists(path))continue;
                    if(plain!=null)plain(path);
                    using var reader=new BinaryReader(File.OpenRead(path));
                    if(reader.BaseStream.Length!=spec.Length)continue;
                    var bytes=reader.ReadBytes(spec.Length);
                    if(Verified(name,bytes))return bytes;
                }
                catch(IOException){}
                catch(UnauthorizedAccessException){}
            }
        }
        catch(IOException){}
        catch(UnauthorizedAccessException){}
        return null;
    }
}
