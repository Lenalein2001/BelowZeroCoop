using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

namespace BelowZeroMods;

// Persist the same compact, canonical value in the host's storage metadata
// and solo slot. Neither data source supplies UI markup or arbitrary types.
internal sealed class LockerProfile
{
    internal const string Prefix="BZ6|";
    internal const int Limit=7, NameLimit=24;
    private static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    internal TechType Recipe;
    internal int Revision, Sources;
    internal int Columns=LockerCapacity.Width,Rows=LockerCapacity.Height;
    internal int Size => Columns+10*Rows;
    internal bool Enabled=true, Private;
    internal string Name;
    internal readonly List<int> Filters=new();
    internal readonly string[] Colors={"F3FBFF","48ECD5","A4D7F2","55D4FF","61E2D6"};
    internal bool Target => Recipe is Workshop.Target or Workshop.StandingTarget;
    internal bool Active => Enabled && !Private;

    internal static LockerProfile New(TechType recipe)
    {
        if(!Workshop.IsLocker(recipe)) return null;
        var p=new LockerProfile{Recipe=recipe};
        if(p.Target)
        {
            p.Name="Ores";
            p.Filters.Add(-1);
        }
        else if(recipe==Workshop.Unloader)
        {
            p.Name="Dock unloader";
            p.Sources=3;
            p.Colors[1]="86CBFF";
            p.Colors[4]="78B1FF";
        }
        else
        {
            p.Name="Auto sorter";
            p.Colors[1]="FFB441";
            p.Colors[4]="FFB151";
        }
        return p;
    }

    // Dimensions come from the host at construction. Keep existing grids
    // stable when a live default changes or a locker is renamed.
    internal static LockerProfile Create(TechType recipe, Rules rules)
    {
        var p=New(recipe);
        if(rules!=null)
        {
            p.Columns=rules[recipe==Workshop.StandingTarget ? Key.StandingColumns : p.Target ? Key.WallColumns : Key.SorterColumns];
            p.Rows=rules[recipe==Workshop.StandingTarget ? Key.StandingRows : p.Target ? Key.WallRows : Key.SorterRows];
        }
        return p;
    }

    // Only the editor gets a mutable draft. Sorting frequently tests the
    // same metadata string, so avoid reparsing it for each possible item.
    private static readonly ConditionalWeakTable<string,LockerProfile> cache=new();
    internal static bool Tagged(string value) => value!=null && value.StartsWith(Prefix,StringComparison.Ordinal);
    internal static LockerProfile View(string value) => Tagged(value) && value.Length<=144 ?
        cache.GetValue(value,Decode) : null;

    internal static bool GoodName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length<=NameLimit && name.Trim()==name &&
        name.All(c=>char.IsLetterOrDigit(c) || " -_.()'/+&#,!".IndexOf(c)>=0);

    internal static bool GoodColor(string value) => value?.Length==6 &&
        value.All(c=>c>='0' && c<='9' || c>='A' && c<='F');

    internal string Encode()
    {
        if(Columns<5 || Columns>LockerCapacity.Width || Rows<6 || Rows>LockerCapacity.Height ||
            !Workshop.IsLocker(Recipe) || Revision<0 || !GoodName(Name) || !Colors.All(GoodColor) ||
            (Recipe==Workshop.Unloader ? Sources<1 || Sources>3 : Sources!=0) ||
            (!Target && Filters.Count!=0) || Filters.Count>Limit || !Filters.All(SortCatalog.Valid) ||
            Filters.Distinct().Count()!=Filters.Count) return null;
        int flags=(Enabled?1:0) | (Private?2:0) | (Sources<<2);
        return Prefix+((int)Recipe).ToString(Culture)+"|"+Revision.ToString(Culture)+"|"+
            flags.ToString(Culture)+"|"+Name+"|"+string.Concat(Colors)+"|"+
            string.Join(",",Filters.Select(k=>k.ToString(Culture)))+"|"+Size.ToString(Culture);
    }

    internal static LockerProfile Decode(string value)
    {
        if(!Tagged(value) || value.Length>144) return null;
        string[] fields=value.Split('|');
        if(fields.Length!=8 || fields[5].Length!=30 || !int.TryParse(fields[7],NumberStyles.None,Culture,out int size) ||
            !int.TryParse(fields[1],NumberStyles.None,Culture,out int id) ||
            !int.TryParse(fields[2],NumberStyles.None,Culture,out int rev) ||
            !int.TryParse(fields[3],NumberStyles.None,Culture,out int flags) || flags>15) return null;
        var p=new LockerProfile {Recipe=(TechType)id,Revision=rev,Columns=size%10,Rows=size/10,Name=fields[4],Enabled=(flags&1)!=0,
            Private=(flags&2)!=0,Sources=flags>>2};
        for(int i=0;i<5;i++) p.Colors[i]=fields[5].Substring(6*i,6);
        if(fields[6].Length>0)
            foreach(string token in fields[6].Split(','))
            {
                if(!int.TryParse(token,NumberStyles.AllowLeadingSign,Culture,out int key)) return null;
                p.Filters.Add(key);
            }
        return p.Encode()==value ? p : null;
    }

    internal int Rank(TechType type, bool seeded)
    {
        if(!Target || !Active || !SortCatalog.Known(type)) return 0;
        int score=0;
        foreach(int filter in Filters)
        {
            if(filter==(int)type) return 4;
            if(filter<0) score=Math.Max(score,SortCatalog.Score(filter,type,seeded));
        }
        return score;
    }

    // Old 8x10 wall lockers can opt in without changing their role or size.
    // Preserve recognized single and combined signs when opening the editor.
    internal static LockerProfile Draft(string value)
    {
        if(Tagged(value)) return Decode(value);
        if(AutoSort.IsInput(value)) return New(Workshop.Sorter);
        var p=New(Workshop.Target);
        p.Filters.Clear();
        var label=(value??"").TrimEnd(' ','\u200B');
        p.Private=label.EndsWith("*",StringComparison.Ordinal);
        label=label.TrimEnd('*').Trim();
        if(label.StartsWith("+",StringComparison.Ordinal))
        {
            label=label.Substring(1);
            var tokens=label.Split(',');
            foreach(string part in tokens)
            {
                var token=part.Trim().Replace(" ",string.Empty);
                int index=Array.FindIndex(LockerFilters.Groups,t=>string.Equals(t,token,StringComparison.OrdinalIgnoreCase));
                int key=index>=0 ? -1-index : (int)AutoSort.ItemFilter(token);
                if(!SortCatalog.Valid(key)) { if(tokens.Length==1) p.Filters.Add(SortCatalog.Samples); continue; }
                if(!p.Filters.Contains(key) && p.Filters.Count<Limit) p.Filters.Add(key);
            }
        }
        if(GoodName(label)) p.Name=label;
        else p.Name="Sorting locker";
        return p;
    }

    internal static string Approve(string current,string request,TechType model)
    {
        var before=Draft(current);
        var next=Decode(request);
        if(before==null || next==null || before.Recipe!=next.Recipe || before.Revision!=next.Revision ||
            before.Size!=next.Size || before.Revision==int.MaxValue || Workshop.Lookup(next.Recipe).Model!=model) return null;
        next.Revision++;
        return next.Encode();
    }
}
