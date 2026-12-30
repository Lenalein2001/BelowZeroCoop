using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace BelowZeroMods;

internal static partial class GuestSetup
{
    private const string Deployment = "vortex.deployment.bepinex-plugin.json";
    private const string RadialPath = "RadialTabs/RadialTabs.dll";
    private const string RadialPin = "6319C1ACC3823D52F9E5B008162A793341C3F7A21E77227072F952360F9DDF2F";
    private const string RadialCredit = "Radial Tabs (BepInEx) 2.0.0 by PVD and MrPurple6411.\r\n"+
        "https://www.nexusmods.com/subnauticabelowzero/mods/406\r\n";

    [DataContract]
    private sealed class DeploymentData
    {
        [DataMember(Name="gameId",IsRequired=true)] internal string GameId {get;set;}
        [DataMember(Name="deploymentTime")] internal long Deployed {get;set;}
        [DataMember(Name="version",IsRequired=true)] internal int Version {get;set;}
        [DataMember(Name="files",IsRequired=true)] internal DeployedFile[] Files {get;set;}
    }

    [DataContract]
    private sealed class DeployedFile
    {
        [DataMember(Name="relPath",IsRequired=true)] internal string Relative {get;set;}
        [DataMember(Name="target")] internal string Target {get;set;}
    }

    // Only fixed subdirectories of this installation. Vortex's targetPath,
    // stagingPath, source and archive names are never used as filesystem paths.
    private static string PluginsManifest(string game)
    {
        string Manifest(string dir) => Path.Combine(dir,"plugins",Deployment);
        string live=Manifest(Path.Combine(game,"BepInEx"));
        ModSet.Plain(live);
        if(File.Exists(live)) return live;
        string backups=Path.Combine(game,"BelowZeroCoop.Backups","Vortex");
        ModSet.Plain(backups);
        if(Directory.Exists(backups))
        {
            var dirs=new DirectoryInfo(backups).EnumerateDirectories().Take(513).ToArray();
            if(dirs.Length>512) throw new InvalidDataException("Too many Vortex backups to review.");
            foreach(var dir in dirs.Where(d=>Regex.IsMatch(d.Name,@"\A[0-9]{8}-(?:[0-9]{4}|[0-9]{6}-[a-fA-F0-9]{8})\z"))
                .OrderByDescending(d=>d.Name,StringComparer.Ordinal))
            {
                string saved=Manifest(Path.Combine(dir.FullName,"BepInEx"));
                ModSet.Plain(saved);
                if(!File.Exists(saved)) continue;
                string parked=Manifest(Path.Combine(game,"BepInEx.solo"));
                ModSet.Plain(parked);
                if(!File.Exists(parked)) return saved;
                long newer=VortexData(parked).Deployed, old=VortexData(saved).Deployed;
                return newer>0 && old>0 && newer>old ? parked : saved;
            }
        }
        string solo=Manifest(Path.Combine(game,"BepInEx.solo"));
        ModSet.Plain(solo);
        return File.Exists(solo)?solo:null;
    }

    private static DeploymentData VortexData(string file)
    {
        var serializer=new DataContractJsonSerializer(typeof(DeploymentData),
            new DataContractJsonSerializerSettings { MaxItemsInObjectGraph=16384 });
        using var buffer=new MemoryStream(GuestBundle.ReadFile(file,1024*1024),false);
        var data=(DeploymentData)serializer.ReadObject(buffer);
        if(data?.GameId!="subnauticabelowzero" || data.Version!=1 || data.Files==null || data.Files.Length>4096)
            throw new InvalidDataException("Expected a Below Zero Vortex deployment with up to 4,096 entries.");
        return data;
    }

    private static IEnumerable<string> VortexPaths(string file)
    {
        if(file==null) yield break;
        var data=VortexData(file);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in data.Files)
        {
            string path=entry?.Relative?.Replace('\\','/');
            if(string.IsNullOrEmpty(path) || path.Length>220 || !string.IsNullOrEmpty(entry.Target) ||
                path.Split('/').Any(s=>s.Length==0 || s=="." || s==".." || s.Trim()!=s || s.EndsWith(".") ||
                    s.Any(c=>c<' ' || c==':' || c=='\u007f' || c=='\u202e')) || !seen.Add(path))
                throw new InvalidDataException("Vortex listed a duplicate or unsafe file. Check the deployment.");
            if(!path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) || !ModSet.ValidName(path)) continue;
            yield return path;
        }
    }

    // Only the primary, Vortex-listed DLL is fingerprinted. No configuration,
    // support library, old loader or third-party gameplay code is imported.
    private static readonly (string Name,bool Legacy,string File,string Hash,string Description)[] Reviewed={
        ("BetterScannerRoom",false,"BetterScannerRoom/BetterScannerRoom.dll",
            "7EF134A3942366A6277328F3C62C70158694080785C40C84047817D97A64F6AB","Scan range, speed, module bonuses and hologram pulse"),
        ("NoShinyForYou",false,"NoShinyForYou/NoShinyForYou.dll",
            "3FCEA8FADE5E122B7D98F8C36B952D41E360C4AFDE7BA86175CFF319328A2024","Sea Monkey behavior"),
        ("ResourceMonitor",false,"ResourceMonitor/ResourceMonitor.dll",
            "56C29444366DDEFBC9A4B138AD6068638E2D4A670B806BA7CA2480CB8594AD18","Two buildable screens, item retrieval and locker totals"),
        ("SnapBuilder",false,"Tobey/SnapBuilder/Tobey.SnapBuilder.dll",
            "FFB0315C1E08B55A35A9394FA7294C11D97FD9119F7671F071EA93A18BF11518","Furniture grid and locked rotation"),
        ("TweaksAndFixes",false,"TweaksAndFixes/Tweaks and Fixes.dll",
            "6D4FC7591793371465C35654737FCD65D53493E712384FA8D20D62B74BB8E129","Cold, flares, storage hints and survival settings"),
        ("AeyosQoL",true,"AeyosQoL_BZ/aeyosqol.dll",
            "DB19C5780E35B393234552E1437DF090C4477EC867964D7F850DC70A2EC26C58","Furniture placement shortcut"),
        ("BetterScannerBlipsBZ",true,"BetterScannerBlipsBZ/BetterScannerBlipsBZ.dll",
            "A65808EFA89BB401D91B85530C800BC4AEA921ADD794903E1A1F8E15CC3647F2","Scanner blip display"),
        ("PrawnSuitGrapplingArmUpgrade",true,"PrawnSuitGrapplingArmUpgrade/PrawnSuitGrapplingArmUpgrade.dll",
            "172FA78C2DA57F171732CC55EE41A0B2426B780640D9A7CCC0B9C8AE9DB0149F","Improved Prawn grapple"),
        ("SwimChargeInventory",true,"SwimChargeInventory/SwimChargeInventory.dll",
            "1A33D2A17A78F772D96E5A8B4903CD466205AB2AD5B85B72161D5D2186D08BF9","Backpack charging"),
        ("UITweaks",true,"UITweaks/UITweaks.dll",
            "70379B37C4D98E8B3FFA71F91DA564E430AE7304A09FA29BF208013DD2539516","PDA and builder shortcuts"),
    };

    private sealed class VortexReview
    {
        internal readonly List<string> Covered=new(), SkippedLines=new();
        internal byte[] Radial;
        internal readonly List<string> Enabled=new(), Implementations=new(), Replacements=new();
        internal bool CanShare => Radial!=null || Enabled.Count>0;
        internal bool Identify(string manifest,IEnumerable<string> group,bool legacy)
        {
            foreach(var mod in Reviewed)
            {
                if(mod.Legacy!=legacy || !group.Contains(mod.File,StringComparer.OrdinalIgnoreCase))continue;
                string path=Path.Combine(Path.GetDirectoryName(manifest),mod.File);
                ModSet.Plain(path);
                if(!File.Exists(path) || new FileInfo(path).Length is 0 or >2097152 ||
                    ModSet.Hex(ModSet.Hash(GuestBundle.ReadFile(path,2097152)))!=mod.Hash)
                {
                    Skip(mod.Name,"This version has not been reviewed. Check the deployment in Vortex.");
                    return true;
                }
                Enabled.Add(mod.Name);
                Implementations.Add(mod.Name+" - "+mod.Description);
                return true;
            }
            return false;
        }
        internal int BuiltIn,Skipped;
        internal void Skip(string name,string reason)
        {
            ++Skipped;
            SkippedLines.Add(name+" - "+reason);
        }

        internal string Summary()
        {
            var blocks=new List<string>();
            if(Radial!=null) blocks.Add("Verified plugin\r\nRadial Tabs 2.0.0 - crafting menu layout, pending in-game testing");
            if(Enabled.Count>0) blocks.Add("Synced features in this pack\r\n"+string.Join("\r\n",Implementations));
            if(Replacements.Count>0) blocks.Add("Handled by co-op\r\n"+string.Join("\r\n",Replacements));
            if(Covered.Count>0) blocks.Add("Similar features in co-op\r\n"+string.Join(", ",Covered));
            if(SkippedLines.Count>0) blocks.Add("Skipped\r\n"+string.Join("\r\n",SkippedLines));
            return string.Join("\r\n\r\n",blocks);
        }

        internal void Check(string name)
        {
            switch(name.ToLowerInvariant())
            {
                case "allitems1x1": case "easycraft_bz": case "seatruckspeedmodifier_bz":
                case "slotextenderzero": case "nautilus": case "subnauticamap_bz":
                    ++BuiltIn;
                    Covered.Add(name);
                    break;
                case "betterscannerroom": Skip(name,"Changes scanner range, scan timing and resource tracking."); break;
                case "noshinyforyou": Skip(name,"Changes Sea Monkey stealing and gift decisions."); break;
                case "tobey": case "snapbuilder": Skip("SnapBuilder","Changes placement, rotation and collider checks."); break;
                case "terraformingbz": Skip(name,"Changes terrain outside co-op sync."); break;
                case "resourcemonitor": Skip(name,"Adds buildable objects and needs extra assets."); break;
                case "tweaksandfixes": Skip(name,"Changes game rules that co-op already controls."); break;
                case "qmodmanager": Replacements.Add("QModManager - the launcher starts co-op directly."); break;
                case "configurationmanager": Replacements.Add("Configuration Manager - use Settings in this launcher."); break;
                default: Skip(name,"This build has no reviewed co-op and sharing rules."); break;
            }
        }
    }

    private static VortexReview ScanVortex(string game)
    {
        if(string.IsNullOrWhiteSpace(game) || !Path.IsPathRooted(game)) throw new IOException("Choose the Below Zero game folder.");
        game=Path.GetFullPath(game);
        ModSet.Plain(game);
        var review=new VortexReview();
        string manifest=PluginsManifest(game);
        foreach(var group in VortexPaths(manifest).GroupBy(p=>p.Split('/')[0],StringComparer.OrdinalIgnoreCase))
        {
            if(!group.Key.Equals("RadialTabs",StringComparison.OrdinalIgnoreCase))
            {
                if(!review.Identify(manifest,group,false))review.Check(Path.GetFileNameWithoutExtension(group.Key));
                continue;
            }
            if(group.Count()!=1 || !group.First().Equals(RadialPath,StringComparison.OrdinalIgnoreCase))
            {
                review.Skip("Radial Tabs","Unexpected plugin files.");
                continue;
            }
            string path=Path.Combine(Path.GetDirectoryName(manifest),RadialPath);
            ModSet.Plain(path);
            if(!File.Exists(path) || new FileInfo(path).Length!=66560)
            {
                review.Skip("Radial Tabs","The reviewed DLL is missing or changed.");
                continue;
            }
            var bytes=GuestBundle.ReadFile(path,66560);
            if(ModSet.Hex(ModSet.Hash(bytes))!=RadialPin)
            {
                review.Skip("Radial Tabs","The DLL differs from the reviewed version.");
                continue;
            }
            review.Radial=bytes;
        }
        if(manifest!=null)
        {
            string loader=Path.Combine(Path.GetDirectoryName(manifest),"QModManager");
            foreach(string file in new[]{"QModManager.dll","QModInstaller.dll"})
            {
                string legacy=Path.Combine(loader,file);
                ModSet.Plain(legacy);
                if(!File.Exists(legacy)) continue;
                if(!review.Replacements.Any(line=>line.StartsWith("QModManager ",StringComparison.OrdinalIgnoreCase)))
                    review.Check("QModManager");
                break;
            }
        }
        string qmods=Path.Combine(game,"QMods","vortex.deployment.qmodmanager-mod.json");
        ModSet.Plain(qmods);
        if(File.Exists(qmods))
            foreach(var group in VortexPaths(qmods).GroupBy(p=>p.Split('/')[0],StringComparer.OrdinalIgnoreCase))
            {
                if(review.Identify(qmods,group,true))continue;
                switch(group.Key.ToLowerInvariant())
                {
                    case "smlhelper_bz": review.Replacements.Add("SMLHelper - co-op uses Nautilus and its own integrations."); break;
                    case "versionchecker": review.Replacements.Add("VersionChecker - startup checks the co-op release and BZ MP."); break;
                    default: review.Skip(group.Key,"No matching co-op feature for this QMod."); break;
                }
            }
        return review;
    }

    private static string VortexRole(string storage)
    {
        string current=GuestOffer.ReadPointer(storage,"Current.txt");
        return current==null ? "local" : ModSet.Approved(storage,"Vortex.txt",current) ? "vortex" : "other";
    }

    private static ModSet VortexProfile(VortexReview review,ModSet standard=null)
    {
        var local=standard??ModSet.Capture(Path.Combine(Storage,"plugins"));
        if(!local.Files.Any(e=>e.Path=="BelowZeroReadouts/BelowZeroReadouts.dll"))
            throw new IOException("Open Below Zero Co-op to restore the readouts plugin first.");
        // A manually copied solo plugin would run alongside its co-op implementation.
        // Do not pick it up as an unrelated local plugin, even if it was renamed.
        using(var sha=System.Security.Cryptography.SHA256.Create())
        foreach(var dll in local.Files.Where(e=>e.Path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)))
        {
            string name=Path.GetFileName(dll.Path);
            string hash=ModSet.Hex(sha.ComputeHash(local.Bytes,dll.Start,dll.Size));
            if(Reviewed.Any(m=>m.Hash==hash || Path.GetFileName(m.File).Equals(name,StringComparison.OrdinalIgnoreCase)) ||
                hash=="664BE6D60030C4A7F088E490EC85F52BC6C6426C3DA7C3164DA8E54AD0781F03" ||
                new[]{"TerraformingBZ.dll","QModManager.dll","QModInstaller.dll","SMLHelper.dll","VersionChecker.dll","ConfigurationManager.dll"}
                    .Contains(name,StringComparer.OrdinalIgnoreCase))
                throw new IOException("Move "+name+" out of the local co-op plugins folder. Keep the original in Vortex.");
        }
        if(review.Radial!=null && local.Files.Any(e=>Path.GetFileName(e.Path).Equals("RadialTabs.dll",StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Radial Tabs is already in your local co-op plugins. Review that copy first.");
        var files=new Dictionary<string,byte[]>();
        if(review.Radial!=null)
        {
            files.Add(RadialPath,review.Radial);
            files.Add("RadialTabs/Credits.txt",Encoding.UTF8.GetBytes(RadialCredit));
        }
        if(review.Enabled.Count>0)files.Add(VortexPolicy.Path,VortexPolicy.Encode(review.Enabled));
        if(local.Files.Any(f=>string.Equals(f.Path,VortexPolicy.Path,StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Remove the extra Features.txt from the local co-op plugins folder first.");
        return local.WithFiles(files).IncludePistol();
    }

    // Build from the signed launcher's own profile in memory. No extra local
    // file can enter this set, even if it changes while we review Vortex.
    private static string PrepareAutomatic(Activation tx,string root,string game,ModSet standard)
    {
        string sync=Path.Combine(root,"Sync");
        if(AutoShare.Stopped(root) || File.Exists(Path.Combine(sync,AutoShare.LocalOnly)) ||
            File.Exists(Path.Combine(sync,"GuestRuntime.txt")) || File.Exists(Path.Combine(sync,"Pending.bin")) ||
            File.Exists(Path.Combine(sync,"Rejoin.ready")) || File.Exists(Path.Combine(sync,"GuestShare.txt")))return null;
        string current=GuestOffer.ReadPointer(root,"Current.txt");
        if(current!=null && (!ModSet.Approved(root,AutoShare.Receipt,current) ||
            !ModSet.Approved(root,"Vortex.txt",current)))return null;
        // A reviewed custom share, or local additions such as extra DLLs and
        // JSON, belong to the user. Leave the entire selection alone.
        if(File.Exists(Path.Combine(sync,"Share.txt")))return null;
        try
        {
            if(ModSet.Capture(Path.Combine(root,"plugins")).IncludePistol().Digest!=standard.Digest)return null;
        }
        catch(InvalidDataException) { return null; } // Large local-only profiles stay private.
        VortexReview scan;
        try { scan=ScanVortex(game); }
        catch(Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or SerializationException)
        {
            return "Couldn't check Vortex. Open Mods to see which files need attention.";
        }
        if(!scan.CanShare)
        {
            if(current!=null)
            {
                tx.RemovePointer(Path.Combine(sync,"Current.txt"),current);
                tx.RemovePointer(Path.Combine(sync,"Vortex.txt"),current);
                tx.RemovePointer(Path.Combine(sync,AutoShare.Receipt),current);
            }
            return null;
        }
        var profile=VortexProfile(scan,standard);
        profile.PrepareFiles(root,game);
        tx.Pointer(Path.Combine(sync,"Approved",profile.Digest+".txt"),profile.Digest);
        tx.Pointer(Path.Combine(sync,AutoShare.Receipt),profile.Digest);
        tx.Pointer(Path.Combine(sync,"Vortex.txt"),profile.Digest);
        tx.Pointer(Path.Combine(sync,"Current.txt"),profile.Digest);
        return null;
    }

    // The setup scripts can refresh an existing launcher installation without
    // switching loaders. The only allowed baseline is this helper's pinned DLL.
    public static bool PrepareAutomaticProfile(string game)
    {
        Program.CheckClosed();
        string root=Storage;
        if(!GuestOffer.Shared(root))return false;
        var standard=ModSet.Capture(Path.Combine(root,"plugins")).IncludePistol();
        if(standard.Files.Count!=1 || !GuestBundle.StandardProfile(standard,true) ||
            !ModSet.Approved(root,"Standard.txt",standard.Digest))return false;
        using var tx=new Activation();
        string message=PrepareAutomatic(tx,root,game,standard);
        if(message!=null)throw new IOException(message);
        tx.Commit();
        return AutoShare.Enabled(root,ModSet.Inspect(root,ModSet.Active(root),out _));
    }

    public static string[] VortexStatus(string game)
    {
        string role=VortexRole(Storage);
        var review=ScanVortex(game);
        string state=review.CanShare?"ready":"none";
        ModSet active=null;
        if(role=="vortex")
        {
            string current=GuestOffer.ReadPointer(Storage,"Current.txt");
            if(review.CanShare && VortexProfile(review).Digest==current)
                active=ModSet.Inspect(Storage,ModSet.Active(Storage),out _);
            state=active?.Digest==current?"active":"changed";
        }
        var icons=new IconApproval(Storage,game,active,review.Enabled.Contains("ResourceMonitor"));
        bool update=active!=null && icons.Count!=0 && !icons.Approved(Storage) && !AutoShare.Automatic(Storage,active);
        string info=review.Summary();
        if(icons.Count!=0 && role!="other")
            info=(update?"Review the original icons to share them with guests.\r\n":"")+icons.Description+info;
        string summary=$"{(review.Radial==null?0:1)} plugin  ·  {review.Enabled.Count} synced features  ·  {review.Replacements.Count} tools  ·  {review.BuiltIn} built in  ·  {review.Skipped} skipped";
        return new[]{summary,info,state,role,update?"review":
            Enumerable.Range(0,WorkshopArt.FirstScreen).Any(i=>icons[i]!=null)?"sorters":""};
    }

    public static bool ShareVortex(string game,Func<string,string,string,bool> confirm)
    {
        Program.CheckClosed();
        string storage=Storage, sync=Path.Combine(storage,"Sync");
        ModSet.Plain(sync);
        void CheckRole()
        {
            if(VortexRole(storage)=="other" || GuestOffer.ReadPointer(storage,"GuestRuntime.txt")!=null ||
                File.Exists(Path.Combine(sync,"Pending.bin")))
                throw new IOException("Choose Use local mods before sharing your Vortex profile.");
        }
        CheckRole();
        var review=ScanVortex(game);
        if(!review.CanShare) throw new IOException("No supported Vortex mods are ready to share.");
        var profile=VortexProfile(review);
        var icons=IconApproval.Review(storage,game,profile);
        string text=icons.Description+(review.Radial==null?"":RadialCredit)+
            (review.Enabled.Count==0?"":"Built into co-op — "+string.Join(", ",review.Enabled)+"\r\n\r\n")+"Anyone who can reach your host can request the profile below. Only share files you have permission to distribute."+
            Environment.NewLine+string.Join(Environment.NewLine,profile.Files.Select(f=>f.Path+"  ("+f.Size.ToString("N0")+" bytes)"));
        if(confirm?.Invoke("vortex",profile.Digest,text)!=true) return false;
        Program.CheckClosed();
        CheckRole();
        var fresh=ScanVortex(game);
        if(!fresh.CanShare || VortexProfile(fresh).Digest!=profile.Digest ||
            IconApproval.Review(storage,game,profile).Pin!=icons.Pin)
            throw new IOException("Your mods changed during review. Check them again.");
        string guest=GuestOffer.ReadPointer(storage,"GuestShare.txt");
        using var tx=new Activation();
        ResumeSharing(tx,storage);
        tx.RemovePointer(Path.Combine(sync,AutoShare.LocalOnly),GuestOffer.ReadPointer(storage,AutoShare.LocalOnly));
        tx.RemovePointer(Path.Combine(sync,AutoShare.Receipt),GuestOffer.ReadPointer(storage,AutoShare.Receipt));
        tx.RemovePointer(Path.Combine(sync,"GuestShare.txt"),guest);
        profile.PrepareFiles(storage,game);
        tx.Pointer(Path.Combine(sync,"Vortex.txt"),profile.Digest);
        ApproveIcons(tx,storage,icons);
        tx.Pointer(Path.Combine(sync,"Share.txt"),profile.Digest);
        tx.Pointer(Path.Combine(sync,"Approved",profile.Digest+".txt"),profile.Digest);
        tx.Pointer(Path.Combine(sync,"Current.txt"),profile.Digest);
        profile.Select(storage,game);
        if(ModSet.Inspect(storage,ModSet.Active(storage),out _)?.Digest!=profile.Digest)
            throw new IOException("The selected Vortex profile changed during review.");
        tx.Commit();
        return true;
    }
}
