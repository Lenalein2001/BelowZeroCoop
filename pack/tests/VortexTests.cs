using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using BelowZeroMods;
using UnityEngine;
using HarmonyLib;

internal static partial class Integration
{
    private static void VortexTests()
    {
        string path=Path.Combine(Scratch,"vx-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        string[] names=VortexPolicy.Features.Keys.OrderBy(n=>n,StringComparer.Ordinal).ToArray();
        byte[] all=VortexPolicy.Encode(names.Reverse());
        var basis=ModSet.Capture(path);
        ModSet Make(byte[] data)=>basis.WithFiles(new Dictionary<string,byte[]>{{VortexPolicy.Path,data}});
        var set=Make(all);
        Check(VortexPolicy.Read(set).SequenceEqual(names),"canonical feature order");
        VortexPolicy.Bind(set);
        Check(VortexPolicy.Available(Key.ScannerBlips) && VortexPolicy.Available(Key.GrappleUpgrade) &&
            VortexPolicy.Available(Key.SnapStep) && !VortexPolicy.On(Key.NoShiny),"no live authority outside a session");
        Check(!VortexPolicy.Available(Key.Pistol),"no unrelated permission from a feature list");
        foreach(var broken in new[]{"","unknown","Below Zero Co-op features v1\nUnknown\n",
            "Below Zero Co-op features v1\nSnapBuilder\nSnapBuilder\n","Below Zero Co-op features v1\nSnapBuilder\nNoShinyForYou\n",
            "Below Zero Co-op features v1\nNoShinyForYou\n\n",new string('z',1025)})
        {
            try{Make(Encoding.ASCII.GetBytes(broken));throw new Exception("invalid list accepted");}
            catch(InvalidDataException){Check(true,"invalid feature list rejected");}
        }
        var rules=Rules.Default.With(Key.Fog,0).With(Key.Bulk,17);
        string old=rules.Serialize().Split(new[]{"ScannerBoost="},StringSplitOptions.None)[0];
        Check(Rules.Parse(old)?.Serialize()==rules.Serialize() && Rules.Parse(old+"ScannerBoost=1\n")==null,
            "migrate complete early 0.14 profile only");
        Check(VortexSurvival.Gain(4,rules.With(Key.ColdRate,25))==1 &&
            VortexSurvival.Gain(-4,rules.With(Key.ColdRate,25))==-4,"cooling only");
        var p=new Vector3(-1.37f,2.38f,3.11f);
        var q=BuildingTweaks.GridPoint(p,new Vector3(1,0,0),25);
        Check(q.x==p.x && q.y==2.5f && q.z==3f,"wall plane preserved");
        q=BuildingTweaks.GridPoint(p,new Vector3(0,1,0),25);
        Check(q.x==-1.25f && q.y==p.y && q.z==3f,"floor plane preserved");
        Check(BuildingTweaks.GridPoint(p,new Vector3(.7f,.7f,0),25).x==p.x &&
            BuildingTweaks.GridPoint(p,new Vector3(0,1,0),0).x==p.x,"slopes and bad steps unchanged");
        Check((BuildingTweaks.Allowed(TechType.Locker,rules)&16)==16 &&
            (BuildingTweaks.Allowed(TechType.Locker,rules.With(Key.SnapGrid,0))&16)==0,"host grid toggle");
        VortexPolicy.Bind(null);
        Check(!VortexPolicy.Available(Key.NoShiny) && (BuildingTweaks.Allowed(TechType.Locker,rules)&16)==0,"profile cleared");
        var merged=HostRuleFile.Merge(rules.With(Key.Bulk,8),rules.With(Key.Cruise,175),new[]{Key.Cruise});
        Check(merged[Key.Bulk]==8 && merged[Key.Cruise]==175 && merged[Key.Fog]==0,"preserve simultaneous unrelated edits");
        var config=Path.Combine(path,"Coop.cfg");
        HostRuleFile.Write(config,merged);
        Check(HostRuleFile.Read(config,out var stamp).Serialize()==merged.Serialize() && stamp.Length==64,"atomic settings file");
        using var owner=Process.GetCurrentProcess();
        HostRuleFile.Announce(config,true);
        try
        {
            Check(HostRuleFile.IsHosting(config,owner.Id) && !HostRuleFile.IsHosting(config,owner.Id+1),"host process owns active lease");
        }
        finally {HostRuleFile.Announce(config,false);}
        Check(!HostRuleFile.IsHosting(config,owner.Id),"stale lease after exit");
        Check(new Harmony("bz.vortex.tests").CreateClassProcessor(typeof(VortexSurvival)).Patch().Count==2,"survival hooks");
    }
}
