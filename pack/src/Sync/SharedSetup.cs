using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace BelowZeroMods;

// Called in process by the same portable launcher on both PCs. Only its
// embedded resources supply the core, setup scripts and standard profile.
// A server can offer a ModSet, never a replacement launcher or runtime.
internal static partial class GuestSetup
{
    private static readonly Dictionary<string,string> ReadoutVersions=new()
    {
        ["A1C85598EB0704DCCDD727F707962FCD1E4C9C5747935E9E6D7403C931082684"]="0.3.0",
        ["98153F41DF65AD7BE696CE8D4EF5BED6754605ECD65C3E2048F8E8E3AB50C486"]="0.4.0",
        ["F06DFB7AC4D6FCC1E0E550EB8576B92776599AC282900186C72E52D2F19962DE"]="0.5.0",
        ["BE7B89B0D60326185E8EEF97D043EA1DE1CD5A5EFB5CEFA2D0B665785CDE95FB"]="0.6.0",
        ["35D13F7A62C3F928321C254B341296929ECBEFF79D446CCA6A61794056E3006F"]="0.6.1",
        ["4BC5E34AC7B6F02034A954BD321DB62663E7CE5A8FEB9D77E91932D7B0B1A3BA"]="0.7.0",
        ["7EE4AADEB0607D0B2CC1353C735395633487F149EA9AF673212C18031C8D6608"]="0.8.0",
        ["94305AAE7797370880616DE10DE08DD12C47F394C9DD3F2FE28BF225E57A85F7"]="0.9.0",
        ["FBD80C7BCA507E0E7F31442B2511D00641AB524DB10BC6B818C9EA3FA56CEED9"]="0.10.0",
        ["327242AA22779D970FCAECEF314D5AD1BF0141C40026B186F9E28B4E49346827"]="0.11.0",
        ["F8727D91340E9F335BE20C1CB6DE722D8B8DA009F236578C7599A5847EBF1F83"]="0.12.0",
        ["1B4CE20FE6701B258557D43991855A94A62875AF67020AA5D6E1D75495F7A683"]="0.13.0"
    };

    private static string Storage => Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BelowZeroCoopMods","BepInEx");

    private static byte[] FileBytes(ModSet set,ModSet.Entry entry)
    {
        byte[] data=new byte[entry.Size];
        Buffer.BlockCopy(set.Bytes,entry.Start,data,0,data.Length);
        return data;
    }

    private static void Backup(string home,string name,byte[] before,byte[] after,Dictionary<string,string> versions)
    {
        if(before==null || before.SequenceEqual(after)) return;
        GuestBundle.PutOnce(Path.Combine(home,"Backups",versions[ModSet.Hex(ModSet.Hash(before))],name),before);
    }

    // Use the same switch as the standalone pack. It pins the manifest and
    // both game assemblies, preserves the solo loader and rolls back on error.
    private static void SwitchToCoop(string dir,string game)
    {
        string script=Path.Combine(dir,"Switch-BZ.ps1");
        var expected=GuestBundle.Resource("Guest.Switch-BZ.ps1");
        if(!GuestBundle.ReadFile(script,expected.Length).SequenceEqual(expected))
            throw new InvalidDataException("The profile switch changed during setup.");
        string shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        var info=new ProcessStartInfo(shell,"-NoProfile -NonInteractive -File \""+script+"\" Coop -Root \""+game+"\"")
        {
            UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=dir,
            RedirectStandardOutput=true, RedirectStandardError=true
        };
        info.EnvironmentVariables["PSModulePath"]=Path.Combine(Path.GetDirectoryName(shell),"Modules");
        using var child=Process.Start(info);
        var stdout=child.StandardOutput.ReadToEndAsync();
        var stderr=child.StandardError.ReadToEndAsync();
        child.WaitForExit();
        if(child.ExitCode!=0)
            throw new IOException((stdout.Result+Environment.NewLine+stderr.Result).Trim());
    }

    private static void VerifyActive(string storage,string game)
    {
        if(!GuestOffer.Shared(storage)) throw new IOException("Set up co-op first.");
        var runtime=GuestOffer.Runtime(storage,game);
        GuestLibraries.Verify(runtime,true);
        GuestOffer.VerifyMap(runtime);
        var active=ModSet.Inspect(storage,ModSet.Active(storage),out _);
        if(active?.RequiresPistol==true && ModSet.FindPistol(storage,game,true,out _)==null)
            throw new InvalidDataException("Open Below Zero Co-op to restore the Tech Pistol.");
    }

    private static string GameLocation => Path.Combine(Storage,"Sync","GameFolder.txt");

    public static void RememberGame(string folder)
    {
        string path=Path.GetFullPath(folder);
        if(!File.Exists(Path.Combine(path,"SubnauticaZero.exe"))) return;
        CheckInstallation(path);
        ModSet.Write(GameLocation,Encoding.UTF8.GetBytes(path));
    }

    private static string Discover()
    {
        try { return Game(false); }
        catch(IOException)
        {
            // Only fall back to a previously selected, still valid, local install.
            try
            {
                string path=Encoding.UTF8.GetString(GuestBundle.ReadFile(GameLocation,2048));
                if(Regex.IsMatch(path,@"\A[A-Za-z]:\\") && Path.GetFullPath(path)==path &&
                    File.Exists(Path.Combine(path,"SubnauticaZero.exe")))
                {
                    return path;
                }
            }
            catch(Exception) { }
            throw;
        }
    }

    // The game waits for a live UI to acknowledge the handoff. A CLI check
    // or a launcher that failed to start must never cause the game to exit.
    public static bool AcknowledgeRejoin()
    {
        var root=Storage;
        var plan=SteamReturn.PeekRequest(root);
        if(plan==null || !GuestOffer.Shared(root) || !plan.PendingMatches(root))
            return false;
        plan.Write(root,SteamReturn.Ack);
        return true;
    }

    public static string TakeRejoin()
    {
        Program.CheckClosed();
        var root=Storage;
        SteamReturn.Clear(root,SteamReturn.Ack);
        var plan=SteamReturn.Take(root,SteamReturn.Request);
        if(plan?.Update!=null)
        {
            var pending=LauncherRelease.Pending(root,out _);
            return GuestOffer.Shared(root) && pending?.Digest==plan.Update && pending.Version==LauncherRelease.Current &&
                !File.Exists(Path.Combine(root,"Sync","Pending.bin")) ? plan.Encode() : null;
        }
        if(plan==null || !GuestOffer.Shared(root) ||
            GuestOffer.ReadPointer(root,"SteamPending.txt")!=plan.Digest ||
            !File.Exists(Path.Combine(root,"Sync","Pending.bin")) || ModSet.Pending(root).Digest!=plan.Digest)
            return null;
        return plan.Encode();
    }

    public static void ChooseStartMenu(string menu)
    {
        Program.CheckClosed();
        LaunchMenu.Set(Storage,menu);
    }

    public static void ArmRejoin(string request)
    {
        Program.CheckClosed();
        string root=Storage;
        LaunchMenu.Set(root,null);
        SteamReturn.Clear(root,SteamReturn.Ready);
        if(request==null) return;
        var plan=SteamReturn.Parse(request,DateTime.UtcNow.Ticks);
        if(plan==null || !GuestOffer.Shared(root) || File.Exists(Path.Combine(root,"Sync","Pending.bin")) ||
            (plan.Update!=null ? !plan.UpdateInstalled(root) :
            GuestOffer.ReadPointer(root,"Current.txt")!=plan.Digest ||
            !ModSet.Approved(root,Path.Combine("Approved",plan.Digest+".txt"),plan.Digest) ||
            ModSet.Inspect(root,ModSet.Active(root),out _)?.Digest!=plan.Digest))
            throw new IOException("The join request expired or your mods changed. Choose Join Game in Steam.");
        plan.Write(root,SteamReturn.Ready);
    }

    public static string[] PrepareShared(byte[] data,byte[] helper,string folder,bool checkOnly,Action<string> progress,string launcher)
    {
        if(!checkOnly) Program.CheckClosed();
        string game=folder==null?Discover():Path.GetFullPath(folder).TrimEnd('\\');
        string storage=Storage, sync=Path.Combine(storage,"Sync");
        string home=Directory.GetParent(storage).FullName;
        ModSet.Plain(sync);
        var pack=new GuestBundle(new GuestOffer(data));
        if(!pack.Map || !pack.Nautilus || !pack.Profile.RequiresPistol || pack.Profile.Files.Count!=1 ||
            !GuestBundle.StandardProfile(pack.Profile,true))
            throw new InvalidDataException("This launcher is missing part of the standard pack.");
        var item=pack.Profile.Files.Single();
        string hud=Path.Combine(storage,"plugins",item.Path);
        ModSet.Plain(hud);
        byte[] readout=FileBytes(pack.Profile,item), previous=ReadPrevious(pack.Core);
        byte[] before=File.Exists(hud)?GuestBundle.ReadFile(hud,4*1024*1024):null;
        if(before!=null && !before.SequenceEqual(readout) && !ReadoutVersions.ContainsKey(ModSet.Hex(ModSet.Hash(before))))
            throw new IOException("An unrecognized PDA and vitals plugin is installed. Back it up first.");
        using var tx=new Activation();
        var multiplayer=new MultiplayerInstall(game,checkOnly,progress);
        string updateNotice=multiplayer.Apply(tx);
        CheckInstallation(game);
        if(checkOnly)
        {
            if(previous==null || !previous.SequenceEqual(pack.Core) || before==null || !before.SequenceEqual(readout))
                throw new IOException("Open Below Zero Co-op to install the current version.");
            if(!ModSet.Approved(storage,"Standard.txt",pack.Profile.Digest))
                throw new IOException("Open Below Zero Co-op to restore the standard profile.");
            if(!string.IsNullOrEmpty(launcher))CheckLauncherCache(launcher,helper);
            VerifyActive(storage,game);
            if(!GuestBundle.ReadFile(Path.Combine(game,@"SubnauticaZero_Data\Managed\Assembly-CSharp.dll"),32*1024*1024)
                .SequenceEqual(GuestBundle.ReadFile(Path.Combine(GuestBundle.MpDir,@"Core\Assembly-CSharp.dll"),32*1024*1024)) ||
                Directory.Exists(Path.Combine(game,"BepInEx")) || new[]{"winhttp.dll","winhttp.dll.solo","doorstop_config.ini"}
                .Any(f=>File.Exists(Path.Combine(game,f)))) throw new IOException("Switch to co-op before joining.");
        }
        else
        {
            string current=GuestOffer.ReadPointer(storage,"Current.txt");
            string guest=GuestOffer.ReadPointer(storage,"GuestRuntime.txt");
            bool upgrade=false;
            if(current!=null)
            {
                var old=ModSet.Inspect(storage,ModSet.Active(storage),out _);
                // Only migrate a recognized unmodified older guest set. Keep
                // custom selections and all their original profile directories.
                upgrade=old.Files.Count==1 && old.Files[0].Path==item.Path &&
                    ReadoutVersions.ContainsKey(ModSet.Hex(ModSet.Hash(FileBytes(old,old.Files[0]))));
            }
            progress?.Invoke("Checking the Tech Pistol model and icon…");
            ArtworkDownload.Ensure(storage,game);
            progress?.Invoke("Checking BepInEx, Nautilus and Map…");
            string runtime=PrepareRuntime(pack,storage,game);
            if(upgrade) pack.Profile.PrepareFiles(storage,game);
            Program.CheckClosed();
            string tools=PrepareTools(home,helper,tx);
            Backup(home,GuestBundle.PluginName,previous,pack.Core,Previous);
            Backup(home,Path.GetFileName(hud),before,readout,ReadoutVersions);
            progress?.Invoke("Preparing Steam joins…");
            tx.Set(GuestBundle.Plugin,pack.Core,previous);
            tx.Set(hud,readout,before);
            tx.DerivedPin(Path.Combine(sync,"SharedRuntime.txt"),runtime);
            tx.DerivedPin(Path.Combine(sync,"Standard.txt"),pack.Profile.Digest);
            if(upgrade)
            {
                tx.Pointer(Path.Combine(sync,"Approved",pack.Profile.Digest+".txt"),pack.Profile.Digest);
                tx.Pointer(Path.Combine(sync,"Current.txt"),pack.Profile.Digest);
            }
            // Selecting a profile now chooses plugins only. Save the original
            // profile on disk but use the same verified libraries for both roles.
            if(guest!=null) tx.RemovePointer(Path.Combine(sync,"GuestRuntime.txt"),guest);
            string autoNotice=PrepareAutomatic(tx,storage,game,pack.Profile);
            if(updateNotice==null)updateNotice=autoNotice;
            VerifyActive(storage,game);
            if(!string.IsNullOrEmpty(launcher))CacheLauncher(tx,launcher);
            SwitchToCoop(tools,game);
            tx.Commit();
            multiplayer.Complete();
            if(!string.IsNullOrEmpty(launcher))updateNotice=FinishUpdate()??updateNotice;
            if(tx.Repairs>0 && updateNotice==null)
                updateNotice="Repaired co-op files. The originals are in the Backups folder.";
        }
        return new[]{game,storage,pack.Profile.Digest,updateNotice};
    }

    private static void ApproveIcons(Activation tx,string storage,IconApproval icons)
    {
        string path=Path.Combine(storage,"Sync",IconApproval.Pointer);
        if(icons.Pin==null)tx.RemovePointer(path,GuestOffer.ReadPointer(storage,IconApproval.Pointer));
        else tx.Pointer(path,icons.Pin);
    }

    private static void ResumeSharing(Activation tx,string storage)
    {
        tx.RemovePointer(Path.Combine(storage,"Sync",AutoShare.Off),GuestOffer.ReadPointer(storage,AutoShare.Off));
    }

    internal static void ApproveHost(string storage,ModSet profile,IconApproval icons)
    {
        using var tx=new Activation();
        ResumeSharing(tx,storage);
        ApproveIcons(tx,storage,icons);
        tx.Pointer(Path.Combine(storage,"Sync","Share.txt"),profile.Digest);
        tx.Commit();
    }

    // New downloads remain inert until this player approves their exact bytes.
    // Previously trusted sets and the launcher's own standard profile need no prompt.
    // A guest download changes Current, never the owner's Vortex receipt.
    // Switch back only on the explicit Host action. A previous Stop sharing,
    // approval receipts and the downloaded pack must all survive the switch.
    private static void RestoreHostProfile(string root,string game)
    {
        Program.CheckClosed();
        string sync=Path.Combine(root,"Sync");
        if(!GuestOffer.Shared(root) || File.Exists(Path.Combine(sync,"Pending.bin")) ||
            File.Exists(Path.Combine(sync,"GuestRuntime.txt")) || File.Exists(Path.Combine(sync,SteamReturn.Ready)))
            throw new IOException("Finish reviewing your download before hosting.");
        string selected=GuestOffer.ReadPointer(root,"Current.txt");
        string own=GuestOffer.ReadPointer(root,"Vortex.txt");
        if(selected==null || selected==own)return;
        using var tx=new Activation();
        if(own!=null)
        {
            if(!ModSet.Approved(root,Path.Combine("Approved",own+".txt"),own))
                throw new IOException("Open Mods and review your Vortex files before hosting.");
            tx.Set(Path.Combine(sync,"Current.txt"),Encoding.ASCII.GetBytes(own),Encoding.ASCII.GetBytes(selected));
            if(ModSet.Inspect(root,ModSet.Active(root),out _)?.Digest!=own)
                throw new IOException("Your saved Vortex pack changed. Open Mods and check the files.");
        }
        else tx.RemovePointer(Path.Combine(sync,"Current.txt"),selected);
        VerifyActive(root,game);
        Program.CheckClosed();
        tx.Commit();
    }

    public static int ManageShared(string action,string game,string standard,Func<string,string,string,bool> confirm)
    {
        if(action=="restoreHost")
        {
            RestoreHostProfile(Storage,game);
            return 0;
        }
        if(action=="resume")
        {
            Program.CheckClosed();
            var root=Storage;
            if(!AutoShare.Automatic(root,ModSet.Inspect(root,ModSet.Active(root),out _)))
                throw new IOException("Check your custom files before sharing.");
            using var tx=new Activation();
            ResumeSharing(tx,root);
            tx.Commit();
            return 0;
        }
        if(action!="review" && action!="local" && action!="share" && action!="unshare")
            throw new ArgumentException("Unknown profile action.");
        return Program.Run(new[]{action,game},(kind,set,icons)=>{
            if(kind=="trust" && set.Digest==standard) return true;
            if(confirm==null) return false;
            var files=string.Join(Environment.NewLine,set.Files.Select(f=>f.Path+"  ("+f.Size.ToString("N0")+" bytes)"));
            string[] features=VortexPolicy.Read(set);
            if(features.Length!=0)files="Built into co-op — "+string.Join(", ",features)+"\r\n\r\n"+files;
            return confirm(kind,set.Digest,icons+files);
        });
    }

    public static string[] SharedStatus()
    {
        var root=Storage;
        var set=ModSet.Inspect(root,ModSet.Active(root),out var id);
        string download=null;
        if(File.Exists(Path.Combine(root,"Sync","Pending.bin")))
        {
            try
            {
                var pending=ModSet.Pending(root);
                var features=VortexPolicy.Read(pending);
                download=string.Join(Environment.NewLine,pending.Files.Select(f=>f.Path+"  ("+f.Size.ToString("N0")+" bytes)"))+
                    (features.Length==0?"":"\r\n\r\nBuilt into co-op\r\n"+string.Join(", ",features))+
                    "\r\n\r\nSHA-256\r\n"+pending.Digest;
            }
            catch(IOException) { download="Couldn't read the download. Choose Use my mods, then join the host again."; }
            catch(InvalidDataException) { download="Couldn't verify the download. Choose Use my mods, then join the host again."; }
        }
        return new[]{ModSet.Hex(id),File.Exists(Path.Combine(root,"Sync","Current.txt"))?"selected":"local",
            AutoShare.Enabled(root,set)?"shared":"private",
            download!=null?"pending":"ready",VortexRole(root),download??"",
            AutoShare.Automatic(root,set)?"auto":AutoShare.Stopped(root)?"stopped":"manual",
            GuestOffer.ReadPointer(root,"Launcher.sha256")??""};
    }
}
