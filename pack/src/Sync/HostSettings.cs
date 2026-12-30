using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;

namespace BelowZeroMods;

internal static partial class GuestSetup
{
    private static string RulesFile => Path.Combine(Directory.GetParent(Storage).FullName,"Coop.cfg");
    private static string Revision(string stamp) =>
        stamp+"/"+(GuestOffer.ReadPointer(Storage,"Current.txt")??"local");

    public static string SettingsRevision()
    {
        HostRuleFile.Read(RulesFile,out var stamp);
        return Revision(stamp);
    }

    public static string SettingsAccess()
    {
        var games=Process.GetProcessesByName("SubnauticaZero");
        try
        {
            if(games.Length==0)return "local";
            return games.Length==1 && HostRuleFile.IsHosting(RulesFile,games[0].Id)?"hosting":"locked";
        }
        finally {foreach(var game in games)game.Dispose();}
    }

    public static string[] ReadHostSettings()
    {
        var current=HostRuleFile.Read(RulesFile,out var stamp);
        var rows=new List<string>{Revision(stamp),SettingsAccess()};
        var allowed=SelectedFeatures();
        foreach(var section in Rules.Sections)
        foreach(var key in section.Keys)
        {
            if(key>=Key.ScannerBoost && !allowed.Contains(key))continue;
            var option=Rules.Options[(int)key];
            rows.Add(FormattableString.Invariant($"{key}|{section.Title}|{option.Label}|{option.Min}|{option.Max}|{option.Step}|{current[key]}|{option.Default}|{option.Description}"));
        }
        return rows.ToArray();
    }

    private static HashSet<Key> SelectedFeatures()
    {
        if(!File.Exists(Path.Combine(Storage,"Sync","Current.txt")))return new();
        var set=ModSet.Inspect(Storage,ModSet.Active(Storage),out _);
        return new HashSet<Key>(VortexPolicy.Read(set).SelectMany(name=>VortexPolicy.Features[name]));
    }

    public static string[] SaveHostSettings(string expected,string[] changes)
    {
        if(changes==null || changes.Length==0 || changes.Length>Rules.Options.Length)
            throw new IOException("Choose at least one setting to change.");
        string file=RulesFile;
        using(var guard=HostRuleFile.Lock(file))
        {
            Rules next=HostRuleFile.Read(file,out var stamp);
            if(Revision(stamp)!=expected)throw new IOException("Your settings or mod profile changed. Reload before saving.");
            var allowed=SelectedFeatures();
            var seen=new HashSet<Key>();
            foreach(string item in changes)
            {
                var parts=item?.Split('=');
                if(parts?.Length!=2 || !Enum.TryParse(parts[0],out Key key) || key.ToString()!=parts[0] ||
                    !Enum.IsDefined(typeof(Key),key) || !seen.Add(key) || key>=Key.ScannerBoost && !allowed.Contains(key) ||
                    !int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out int value) ||
                    !Rules.Options[(int)key].Accepts(value))throw new IOException("Check your setting and try again.");
                next=next.With(key,value);
            }
            if(SettingsAccess()=="locked")throw new IOException("Only the host can change settings while playing.");
            HostRuleFile.Write(file,next);
        }
        return ReadHostSettings();
    }
}
