using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;

namespace BelowZeroMods;

// This file is shared by the standalone helper and the game. A launcher edit is
// a local config change. Only the server can publish it to the game session.
internal static class HostRuleFile
{
    internal static FileStream Lock(string path)
    {
        ModSet.Plain(path);
        string guard=path+".guard";
        ModSet.Plain(guard);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        return new FileStream(guard,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }

    internal static Rules Read(string path,out string stamp)
    {
        ModSet.Plain(path);
        stamp="missing";
        if(!File.Exists(path))return Rules.Default;
        if(new FileInfo(path).Length>4096)throw new IOException("Coop.cfg is too large. Check the file before editing.");
        byte[] raw=File.ReadAllBytes(path);
        stamp=ModSet.Hex(ModSet.Hash(raw));
        string text=Encoding.UTF8.GetString(raw).TrimStart('\uFEFF');
        return Rules.Parse(text)??throw new IOException("Check Coop.cfg for missing or invalid values. Your file was left alone.");
    }

    internal static Rules Merge(Rules disk,Rules edited,IEnumerable<Key> changed)
    {
        foreach(var key in changed)disk=disk.With(key,edited[key]);
        return disk;
    }

    internal static void Write(string path,Rules value) => ModSet.Write(path,Encoding.UTF8.GetBytes(value.Serialize()));

    // Scoped to the game process lifetime. Stale files from a crash do not
    // grant editing rights. No usernames, addresses or lobby IDs are written.
    internal static bool IsHosting(string config,int id)
    {
        string path=config+".hosting";
        try
        {
            ModSet.Plain(path);
            if(!File.Exists(path) || new FileInfo(path).Length>16)return false;
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
            using var reader=new StreamReader(stream);
            if(reader.ReadToEnd()!=id.ToString(CultureInfo.InvariantCulture))return false;
        }
        catch(Exception) {return false;}
        try
        {
            using var unused=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None);
            return false;
        }
        catch(IOException e){return (e.HResult&65535)==32;}
        catch(UnauthorizedAccessException){return false;}
    }

#if COOP
    private static FileStream lease;
    private static bool failed;
    internal static void Announce(string config,bool hosting)
    {
        if(!hosting)
        {
            if(lease!=null){lease.Dispose();lease=null;}
            failed=false;
            return;
        }
        if(lease!=null || failed)return;
        try
        {
            string path=config+".hosting";
            using var process=Process.GetCurrentProcess();
            ModSet.Write(path,Encoding.ASCII.GetBytes(process.Id.ToString(CultureInfo.InvariantCulture)));
            lease=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        }
        catch(Exception) { failed=true; Notices.Enqueue("Use BZ Mods in the game to change host settings."); }
    }
#endif
}
