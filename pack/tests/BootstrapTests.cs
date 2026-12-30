using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Linq;
using BelowZeroMods;

internal static partial class Integration
{
    private static string GuestMP(string home) =>
        Path.Combine(home,"roam",".botbenson","Subnautica Below Zero","Game");

    private static void GuestCopy(string path,string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        File.Copy(path,to);
    }

    private static void BootstrapHost(string home,string storage,string game)
    {
        string main=typeof(Transport).Assembly.Location;
        GuestCopy(main,Path.Combine(GuestMP(home),"Plugins","BelowZeroCoopMods.dll"));
        Populate(storage);
        GuestCopy(Path.Combine(Scratch,"fixtures","BelowZeroReadouts.dll"),
            Path.Combine(storage,"plugins","BelowZeroReadouts.dll"));
        Check(ModSet.FindPistol(storage,game,false,out _)!=null,"real host artwork present");
    }

    private static void BootstrapClient(string pool,string hostStorage,string game,int port)
    {
        string home=Path.Combine(pool,"guest");
        string storage=Path.Combine(home,"BelowZeroCoopMods","BepInEx");
        string sync=Path.Combine(storage,"Sync");
        string guestGame=Path.Combine(home,"common","SubnauticaZero");
        string mp=GuestMP(home);
        string direct=Path.Combine(home,"direct","Join BZ Mods.exe");
        string file=Path.Combine(home,"invite","Join BZ Mods.exe");
        string digest=GuestOffer.ReadPointer(hostStorage,"GuestShare.txt");
        string folder=Path.GetDirectoryName(GuestOffer.Distribution(hostStorage,digest));
        string assembly=Path.Combine(mp,"Plugins","BelowZeroCoopMods.dll");
        string gameAssembly="SubnauticaZero_Data/Managed/Assembly-CSharp.dll";
        var source=Environment.GetCommandLineArgs().Reverse().Skip(1).First();
        foreach(string name in new[]{"Subnautica.Loader.dll","Core/Assembly-CSharp.dll",
            "Dependencies/LiteNetLib.dll","Dependencies/0Harmony.dll","Dependencies/Subnautica.API.dll",
            "Dependencies/Subnautica.Server.dll","Dependencies/Subnautica.Network.dll","Plugins/Subnautica.Client.dll",
            "Plugins/Subnautica.Events.dll"})
            GuestCopy(Path.Combine(source,name),Path.Combine(mp,name));
        GuestCopy(Path.Combine(game,gameAssembly),Path.Combine(guestGame,gameAssembly));
        GuestCopy(Path.Combine(game,"..","..","appmanifest_848450.acf"),Path.Combine(home,"appmanifest_848450.acf"));
        GuestCopy(Path.Combine(folder,"Join BZ Mods.exe"),direct);
        ZipFile.ExtractToDirectory(Path.Combine(folder,"BZ Guest.zip"),Path.GetDirectoryName(file));
        Check(!Directory.Exists(storage) && !File.Exists(assembly) &&
            !Directory.Exists(Path.Combine(guestGame,"BepInEx.solo")) && !Directory.Exists(Path.Combine(guestGame,"BepInEx")),
            "starts with only stock MP and game files");
        string Run(string exe,string input,int expected,string command="join",string testHost=null)
        {
            var psi=new ProcessStartInfo(exe,command+" \""+(testHost==null ? guestGame : game)+"\"")
            {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=home,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true
            };
            psi.EnvironmentVariables["LOCALAPPDATA"]=testHost??home;
            psi.EnvironmentVariables["APPDATA"]=Path.Combine(testHost??home,"roam");
            if(testHost==null) psi.EnvironmentVariables.Remove("BZ_LOCAL_PISTOL_BUNDLE");
            using var child=Process.Start(psi);
            var stdout=child.StandardOutput.ReadToEndAsync();
            var stderr=child.StandardError.ReadToEndAsync();
            child.StandardInput.WriteLine(input);
            child.StandardInput.Close();
            var timer=Stopwatch.StartNew();
            while(!child.WaitForExit(10) && timer.ElapsedMilliseconds<180000) Transport.Tick();
            if(!child.HasExited) { child.Kill(); child.WaitForExit(); throw new TimeoutException(command); }
            string text=stdout.Result+stderr.Result;
            Check(child.ExitCode==expected,"bootstrap "+command+" "+child.ExitCode+" expected "+expected+" "+text);
            return text;
        }
        string endpoint="127.0.0.1:"+port+"\n";
        string accept=digest+"\ntrust "+digest.Substring(0,8);
        // Generate real host invitations using the matching helper and an
        // isolated profile. No files ever enter the installed host directory.
        var sourceHome=Path.Combine(pool,"stock");
        var sourceRoot=Path.Combine(sourceHome,"BelowZeroCoopMods","BepInEx");
        var sourcePlugins=Path.Combine(sourceRoot,"plugins");
        var stock=Path.Combine(home,"standard","Join BZ Mods.exe");
        var stockFile=Path.Combine(home,"standard","Host.bzpack");
        GuestCopy(typeof(Transport).Assembly.Location,Path.Combine(GuestMP(sourceHome),"Plugins","BelowZeroCoopMods.dll"));
        Directory.CreateDirectory(sourcePlugins);
        string ExportStock()
        {
            var profile=ModSet.Capture(sourcePlugins).IncludePistol();
            var result=Run(direct,"share "+profile.Digest.Substring(0,8),0,"host",sourceHome);
            var id=GuestOffer.ReadPointer(sourceRoot,"GuestShare.txt");
            var path=GuestOffer.Distribution(sourceRoot,id);
            if(!File.Exists(stock)) GuestCopy(Path.Combine(Path.GetDirectoryName(path),"Join BZ Mods.exe"),stock);
            File.Copy(path,stockFile,true);
            return result;
        }
        bool OffersInstall(string report) => report.Contains("Type install") && !report.Contains("Paste the 64-character");
        Check(ExportStock().Contains("without a setup code") && OffersInstall(Run(stock,"",1)),"no custom files require local consent only");
        var readouts=Path.Combine(sourcePlugins,"BelowZeroReadouts","BelowZeroReadouts.dll");
        GuestCopy(Path.Combine(Scratch,"fixtures","BelowZeroReadouts.dll"),readouts);
        var exact=File.ReadAllBytes(readouts);
        using(var modified=File.OpenWrite(readouts)) modified.WriteByte((byte)(exact[0]^1));
        Check(!ExportStock().Contains("without a setup code") && Run(stock,"install",2).Contains("Copy the full setup code"),
            "changed readouts with the same name requires a setup code");
        File.WriteAllBytes(readouts,exact);
        Check(ExportStock().Contains("without a setup code") && OffersInstall(Run(stock,"",1)),"pinned readouts need first-use consent");
        Check(Run(stock,new string('0',64),2).Contains("doesn't match"),"optional manual code must match stock ZIP");
        long length=new FileInfo(stockFile).Length;
        using(var stream=File.Open(stockFile,FileMode.Append)) stream.WriteByte(0x61);
        Check(Run(stock,"install",2).Contains("doesn't match"),"no approval for trailing compressed data");
        using(var stream=File.OpenWrite(stockFile)) stream.SetLength(length);
        Check(Run(file,"install",2).Contains("Copy the full setup code"),"custom ZIP still requires the host digest");
        Check(Run(file,new string('0',64),2).Contains("doesn't match"),"reject wrong file digest");
        Check(Run(file,digest+"\n",1).Contains("Trust and install"),"declined approval");
        Check(!Directory.Exists(storage) && !File.Exists(assembly),"decline left guest untouched");
        File.WriteAllText(assembly,"unknown");
        Check(Run(file,accept,2).Contains("unrecognized") && File.ReadAllText(assembly)=="unknown","unknown base preserved");
        File.Move(assembly,Path.Combine(home,"unknown"));
        Check(Run(direct,endpoint+new string('F',64),2).Contains("host"),"host refused other digest");
        var downloaded=Run(direct,endpoint+accept,0);
        Check(downloaded.Contains("Guest setup complete") && downloaded.Contains("Verified the original Tech Pistol"),
            "clean guest gets host files, original artwork and required libraries");
        Check(File.Exists(assembly) && File.ReadAllBytes(assembly).SequenceEqual(File.ReadAllBytes(typeof(Transport).Assembly.Location)),
            "base pack copied from the server");
        string runtime=GuestOffer.Runtime(storage,guestGame);
        Check(runtime.StartsWith(sync,StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(runtime,"plugins","Nautilus","Nautilus.dll")),
            "private framework");
        GuestOffer.VerifyMap(runtime);
        Check(!Directory.Exists(Path.Combine(guestGame,"BepInEx")) && !Directory.Exists(Path.Combine(guestGame,"BepInEx.solo"))
            && !File.Exists(Path.Combine(guestGame,"winhttp.dll")) && !File.Exists(Path.Combine(guestGame,"doorstop_config.ini")),
            "game folder stays free of solo loader");
        Check(ModSet.Inspect(storage,ModSet.Active(storage),out _)?.Digest==ModSet.Hex(ModShare.Id),"same plugin profile");
        string tools=Path.Combine(home,"BelowZeroCoopMods","Guest","0.14.0");
        Check(File.Exists(Path.Combine(tools,"BZ Coop.cmd")) && File.Exists(Path.Combine(tools,"BZ Solo.cmd")),
            "guest has both Steam profile shortcuts");
        Check(File.Exists(Path.Combine(tools,"Open BZ MP.cmd")) && Run(Path.Combine(tools,"BZModSync.exe"),"",0,"check")
            .Contains("requires the original"),"guest preflight");
        var ps=new ProcessStartInfo("powershell.exe","-NoProfile -File \""+Path.Combine(tools,"Open-BZMP.ps1")+
            "\" -GameDir \""+guestGame+"\" -CheckOnly") { UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=home,
                RedirectStandardOutput=true,RedirectStandardError=true };
        ps.EnvironmentVariables["LOCALAPPDATA"]=home;
        ps.EnvironmentVariables["APPDATA"]=Path.Combine(home,"roam");
        using(var preflight=Process.Start(ps))
        {
            string report=preflight.StandardOutput.ReadToEnd()+preflight.StandardError.ReadToEnd();
            Check(preflight.WaitForExit(15000) && preflight.ExitCode==0 && report.Contains("Nautilus BZ") &&
                report.Contains("Solo loader entries active 0, parked 0") && report.Contains("PASS launcher"),"stock guest check "+report);
        }
        // Exercise rollback after a successful base write by blocking the runtime pointer.
        var pointer=Path.Combine(sync,"GuestRuntime.txt");
        var original=File.ReadAllText(pointer);
        File.Move(assembly,Path.Combine(home,"verified.dll"));
        File.Move(pointer,Path.Combine(home,"runtime.saved"));
        Directory.CreateDirectory(pointer);
        Run(file,digest,2);
        Check(!File.Exists(assembly) && File.Exists(Path.Combine(sync,"Current.txt")),"activation rolled back");
        Directory.Move(pointer,Path.Combine(home,"blocker"));
        File.Move(Path.Combine(home,"runtime.saved"),pointer);
        var repeat=Run(file,digest,0);
        Check(repeat.Contains("Guest setup complete") && !repeat.Contains("Trust and install") &&
            !repeat.Contains("Getting the original") && File.ReadAllText(pointer)==original && File.Exists(assembly),
            "invite repairs missing base and reuses approved runtime");
        var palette=Path.Combine(runtime,"plugins","SubnauticaMap_BZ","maps","default","palette.dds");
        File.WriteAllText(palette,"retained on repair");
        Check(Run(Path.Combine(tools,"BZModSync.exe"),"",2,"check").Contains("palette.dds"),"bad map cache detected");
        Check(Run(file,digest,0).Contains("Preparing the co-op libraries") &&
            File.ReadAllText(Directory.GetFiles(Path.GetDirectoryName(runtime),"palette.dds",SearchOption.AllDirectories)
                .Single(p=>p.Contains("previous-")))=="retained on repair","cache repaired with previous files preserved");
        GuestOffer.VerifyMap(runtime);
        string approved=Run(stock,"install",0);
        Check(OffersInstall(approved) && approved.Contains("Join Game") && approved.Contains("Steam profile") &&
            approved.Contains("network setup") && approved.Contains("select Play") && approved.Contains("BZ Coop.cmd") &&
            approved.Contains("Open BZ MP.cmd") && approved.Contains("Guest setup complete"),"setup with typed approval and no host code");
        Check(!Run(stock,"",0).Contains("Trust and install"),"previously approved standard pack recognized");
        Check(Run(file,digest,0).Contains("Guest setup complete") && File.ReadAllText(pointer)==original &&
            ModSet.Inspect(storage,ModSet.Active(storage),out _)?.Digest==ModSet.Hex(ModShare.Id),"restore the original host profile");
        var untrusted=Path.Combine(home,"invite","Host.bzpack");
        using (var stream=File.Open(untrusted,FileMode.Open,FileAccess.ReadWrite))
        {stream.Position=stream.Length-1; int last=stream.ReadByte(); --stream.Position; stream.WriteByte((byte)(last^1));}
        Check(!Run(file,digest,2).Contains("Trust and install") && File.ReadAllText(pointer)==original,"tamper refused");
        Directory.CreateDirectory(Path.Combine(storage,"plugins"));
        File.WriteAllText(Path.Combine(storage,"plugins","local.txt"),"keep this");
        Console.WriteLine("PASS portable helper, clean stock MP guest, direct host transfer, invite, runtime, map, artwork, rollback and tamper");
    }
}
