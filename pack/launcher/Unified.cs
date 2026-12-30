using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyProduct("Below Zero Co-op")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.2")]
[assembly: AssemblyDescription("Prepare Below Zero Multiplayer 3.0.5 for Steam friends")]

internal static class Unified
{
    static byte[] sync;
    static Type setup;
    internal static string Game, Storage, Standard;
    internal static bool ReviewFailed, ShortcutStart, ResumeStart;
    internal static FileStream Forward;
    internal static string[] ForwardArgs;
    internal static string CacheWarning, UpdateNotice, StartupStatus;
    internal static DateTime LastCheck;
    internal static EventWaitHandle PlayRequest, ResumeRequest;
    internal static EventWaitHandle HostRequest, FriendsRequest;
    internal static string ShortcutMenu;

    internal static string MenuArgument(string[] args)
    {
        if(args.Length!=1)return null;
        return args[0]=="--play"?"multiplayer":args[0]=="--friends"?"friends":args[0]=="--host"?"host":null;
    }
    static byte[] Resource(string name)
    {
        using(var stream=typeof(Unified).Assembly.GetManifestResourceStream(name))
        using(var buffer=new MemoryStream())
        {
            if(stream==null)throw new IOException("This copy of Below Zero Co-op is incomplete.");
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    static void LoadSetup()
    {
        if(setup==null)
        {
            sync=Resource("Sync");
            setup=Assembly.Load(sync).GetType("BelowZeroMods.GuestSetup",true);
        }
    }

    static object Call(string method,params object[] args)
    {
        LoadSetup();
        try { return setup.GetMethod(method,BindingFlags.Static|BindingFlags.Public).Invoke(null,args); }
        catch(TargetInvocationException ex){throw ex.InnerException??ex;}
    }

    internal static string[] Status() { return (string[])Call("SharedStatus"); }
    internal static string[] HostSettings() {return (string[])Call("ReadHostSettings");}
    internal static string SettingsAccess() {return (string)Call("SettingsAccess");}
    internal static string SettingsRevision() {return (string)Call("SettingsRevision");}
    internal static string[] SaveSettings(string stamp,string[] changes) {return (string[])Call("SaveHostSettings",stamp,changes);}
    internal static string[] ScanVortex() { return (string[])Call("VortexStatus",Game); }
    internal static bool ShareVortex(Func<string,string,string,bool> confirm) { return (bool)Call("ShareVortex",Game,confirm); }
    internal static bool PreviousLauncher(string path) {return (bool)Call("PreviousLauncher",path);}
    internal static FileStream Next(bool check)
    {
        if(String.IsNullOrEmpty(typeof(Unified).Assembly.Location))return null;
        if(!check)Call("RestoreReceipt",typeof(Unified).Assembly.Location);
        return (FileStream)Call("NextLauncher",typeof(Unified).Assembly.GetName().Version,check);
    }

    internal static string QueryRelease(Action<string> progress,bool retry)
    {
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.SystemDefault;
        return (string)Call("StartupUpdate",typeof(Unified).Assembly.GetName().Version,progress,retry);
    }

    internal static void CheckStartup(Action<string> progress,bool retry)
    {
        StartupStatus=QueryRelease(progress,retry);
        if(StartupStatus!="local") LastCheck=DateTime.Now;
        if(StartupStatus=="staged")
        {
            progress("Starting the updated launcher…");
            Forward=Next(false);
            if(Forward==null)StartupStatus="unavailable";
        }
    }

    internal static string StartupNotice()
    {
        switch(StartupStatus)
        {
            case "current": return "Your launcher is up to date.";
            case "ahead": return "Your launcher is newer than the public release.";
            case "invalid": return "Couldn't verify the update. You're still on "+Release+". Try again in Setup.";
            case "tried": return "The last update didn't finish. Retry in Setup or play with "+Release+".";
            case "unavailable": return "Couldn't check for updates. You can play with "+Release+" or retry in Setup.";
            default: return null;
        }
    }

    static int RunNext(FileStream next,string[] args,bool interactive)
    {
        using(next)
        {
            string switches=args.Length>0?args[0]:"";
            if(args.Length==2)
            {
                string path=Path.GetFullPath(args[1]).TrimEnd('\\');
                if(path.Length==0 || path.IndexOfAny(new[]{'"','\r','\n','\0'})>=0)throw new IOException("Invalid game folder.");
                switches+=" \""+path+"\"";
            }
            var start=new ProcessStartInfo(next.Name,switches){UseShellExecute=false,
                RedirectStandardOutput=!interactive,RedirectStandardError=!interactive,
                WorkingDirectory=Path.GetDirectoryName(next.Name),CreateNoWindow=!interactive};
            using(var child=Process.Start(start))
            {
                if(child==null)throw new IOException("Couldn't start the updated launcher.");
                if(interactive)return 0;
                var output=child.StandardOutput.ReadToEndAsync();
                var errors=child.StandardError.ReadToEndAsync();
                child.WaitForExit();
                Console.Write(output.GetAwaiter().GetResult());
                Console.Error.Write(errors.GetAwaiter().GetResult());
                return child.ExitCode;
            }
        }
    }
    internal static string TakeRejoin() { return (string)Call("TakeRejoin"); }
    internal static bool AcknowledgeRejoin() { return (bool)Call("AcknowledgeRejoin"); }
    internal static void ArmRejoin(string plan) { Call("ArmRejoin",plan); }
    internal static void ChooseStartMenu(string menu) { Call("ChooseStartMenu",menu); }
    internal static readonly string Release=typeof(Unified).Assembly.GetName().Version.ToString(3);
    internal static string CachedLauncher {get{return Path.Combine(Directory.GetParent(Storage).FullName,"Shared",Release,"BelowZeroCoop.exe");}}

    internal static void Prepare(string game,bool check,Action<string> progress)
    {
        System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.SystemDefault;
        LoadSetup();
        if(!string.IsNullOrEmpty(typeof(Unified).Assembly.Location))
            Call("VerifyLauncher",typeof(Unified).Assembly.Location);
        var result=(string[])Call("PrepareShared",Resource("Standard"),sync,game,check,progress,typeof(Unified).Assembly.Location);
        Game=result[0];
        Storage=result[1];
        Standard=result[2];
        UpdateNotice=result[3];
        ReviewFailed=false;
        CacheWarning=null;
        if(!check)
        {
            string path=typeof(Unified).Assembly.Location;
            try
            {
                if(game!=null)Call("RememberGame",Game);
            }
            catch(Exception e)
            {
                CacheWarning="Couldn't remember the game folder. "+e.Message;
                Console.Error.WriteLine(CacheWarning);
            }
            // A redirected setup (including a test profile) must never look
            // at the signed-in user's desktop.
            if(CacheWarning==null && !string.IsNullOrEmpty(path) &&
                string.Equals(Storage,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BelowZeroCoopMods","BepInEx"),StringComparison.OrdinalIgnoreCase))
            {
                try {CoopWindow.UpdateShortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));}
                catch(Exception)
                {
                    UpdateNotice="Couldn't update your desktop shortcut. Open this launcher to play.";
                    Console.Error.WriteLine(UpdateNotice);
                }
            }
        }
        if(!check && Status()[3]=="pending")
        {
            try { Manage("review",null); }
            catch(IOException) { ReviewFailed=true; } // Leave Use my mods available for recovery.
        }
    }

    internal static void Manage(string mode,Func<string,string,string,bool> confirm)
    {
        var log=new StringWriter();
        var original=Console.Error;
        try
        {
            Console.SetError(log);
            int result=(int)Call("ManageShared",mode,Game,Standard,confirm);
            if(result>1)throw new IOException(log.ToString().Trim());
        }
        finally {Console.SetError(original);}
    }

    [STAThread]
    static int Main(string[] args)
    {
        // Elevated path intentionally never loads the mod helper or starts Steam.
        if(args.Length==3 && args[0]=="--apply")return NetworkSetup.Command(args);
        if(args.Length==1 && args[0]=="--network-check")return NetworkSetup.Command(new[]{"--check"});
        ShortcutMenu=MenuArgument(args);
        ShortcutStart=ShortcutMenu!=null;
        ResumeStart=args.Length==1 && args[0]=="--resume";
        bool interactive=args.Length==0 || ShortcutStart || ResumeStart;
        if(!interactive && (args.Length>2 || (args[0]!="--prepare" && args[0]!="--check" && args[0]!="--update")))return 2;
        using(var mutex=new Mutex(false,@"Local\BelowZeroCoopLauncher-09"))
        using(PlayRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\BelowZeroCoop-Update1-Play"))
        using(HostRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\BelowZeroCoop-Update1-Host"))
        using(FriendsRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\BelowZeroCoop-Update1-Friends"))
        using(ResumeRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\BelowZeroCoop-Update1-Resume"))
        {
            try
            {
                if(!mutex.WaitOne(0))
                {
                    if(ResumeStart) {ResumeRequest.Set();return 0;}
                    if(ShortcutStart)
                    {
                        (ShortcutMenu=="host"?HostRequest:ShortcutMenu=="friends"?FriendsRequest:PlayRequest).Set();
                        return 0;
                    }
                    return 3;
                }
            }
            catch(AbandonedMutexException) {}
            try
            {
                try
                {
                    // A running game still needs its original launcher to
                    // acknowledge the restart. Switch builds only after exit.
                    bool check=!interactive && args[0]=="--check";
                    ForwardArgs=args;
                    if(check || !CoopWindow.Running())Forward=Next(check);
                    if(Forward==null && !interactive && args[0]=="--update")
                    {
                        CheckStartup(Console.WriteLine,false);
                        string notice=StartupNotice();
                        if(notice!=null)Console.WriteLine(notice);
                    }
                    if(Forward==null)
                    {
                        if(!interactive)
                        {
                            Prepare(args.Length==2?args[1]:null,check,Console.WriteLine);
                            if(UpdateNotice!=null)Console.WriteLine(UpdateNotice);
                            Console.WriteLine("Verified Below Zero Co-op "+Release+". Profile "+Status()[0]);
                            return 0;
                        }
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        Application.Run(new CoopWindow());
                    }
                }
                finally {mutex.ReleaseMutex();}
                return Forward==null?0:RunNext(Forward,ForwardArgs,interactive);
            }
            catch(Exception e)
            {
                if(Forward!=null)Forward.Dispose();
                if(interactive)MessageBox.Show(e.Message,"Below Zero Co-op",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                else Console.Error.WriteLine(e.Message);
                return 1;
            }
        }
    }
}

internal sealed partial class CoopWindow : Form
{
    readonly Label state=new Label(), detail=new Label(), profile=new Label(), network=new Label();
    readonly Button play=new Button(), repair=new Button(), share=new Button(), local=new Button(), review=new Button();
    readonly System.Windows.Forms.Timer monitor=new System.Windows.Forms.Timer();
    readonly Button files=new Button(), shortcut=new Button(), refresh=new Button();
    bool busy, ready, selected, sharing, pending, wasRunning, starting, queued, preparing, checkResume, acknowledged, setupPlay;
    string plan;
    bool waitingForCheck;
    string queuedMenu;
    DateTime startDeadline;
    int net=-1;
    string folder;

    internal static bool Running() {return Process.GetProcessesByName("SubnauticaZero").Length!=0;}
    void Add(Control control,string label,int x,int y,int w,int h)
    {
        control.Text=label;
        control.SetBounds(x,y,w,h);
        Controls.Add(control);
    }
    void Emphasis(Label label,float size)
    {
        label.Font=new Font(Font.FontFamily,size,FontStyle.Bold);
        label.ForeColor=Color.FromArgb(17,58,79);
    }
    public CoopWindow()
    {
        Text="Below Zero Co-op";
        Font=new Font("Segoe UI",11F);
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        BuildDashboard();
        AcceptButton=play;
        play.Click+=delegate
        {
            if(preparing) {QueuePlay(!queued);return;}
            if(busy || Running() || starting) return;
            if(ready && net==10)
            {
                if(ApproveNetwork()) {queued=setupPlay; RefreshSetup(true);}
                return;
            }
            if(!ready || net!=0) { RefreshSetup(false); return; }
            LaunchGame("multiplayer");
        };
        files.Click+=delegate
        {
            if(!ready){ChooseFolder();return;}
            try
            {
                string path=Path.Combine(Unified.Storage,"plugins");
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            }
            catch(Exception e){Error(e.Message);}
        };
        shortcut.Click+=delegate
        {
            try {CreateShortcut();}
            catch(Exception e){Error("Couldn't create the shortcut. "+e.Message);}
        };
        refresh.Click+=delegate {RefreshSetup(false,true,true);};
        repair.Click+=delegate
        {
            if(ApproveNetwork()) {queued=setupPlay && !pending;RefreshSetup(true);}
        };
        share.Click+=delegate {Change(sharing?"unshare":AutomaticPack?"resume":"share");};
        local.Click+=delegate
        {
            if(!pending || MessageBox.Show(this,"Discard the pending download and use your own mods?",
                Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK)Change("local");
        };
        review.Click+=delegate {Change("review");};
        Shown+=delegate
        {
            queued=Unified.ShortcutStart;
            queuedMenu=Unified.ShortcutMenu;
            checkResume=Unified.ResumeStart;
            if(Running()) {waitingForCheck=!checkResume;ShowRunning();}
            else RefreshSetup(false,true);
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e)
        {
            if((busy || (starting && !Running())) && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
            if(!e.Cancel && Changed && e.CloseReason==CloseReason.UserClosing &&
                MessageBox.Show(this,"Discard your unsaved host settings?",Text,MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK)e.Cancel=true;
        };
        monitor.Interval=1000;
        monitor.Tick+=delegate {Poll();};
        monitor.Start();
    }

    string PickGameFolder()
    {
        using(var dialog=new FolderBrowserDialog{Description="Choose your SubnauticaZero folder in your Steam library.",ShowNewFolderButton=false})
            return dialog.ShowDialog(this)==DialogResult.OK?dialog.SelectedPath:null;
    }
    void ChooseFolder()
    {
        string selectedPath=PickGameFolder();
        if(selectedPath==null)return;
        folder=selectedPath;
        BeginInvoke((Action)(()=>RefreshSetup(false)));
    }

    bool ApproveNetwork()
    {
        string title=net==12?"Repair NetBird":"Set up NetBird";
        return MessageBox.Show(this,title+" for BZ MP? Windows may ask for administrator approval. Setup won't join a network or change the firewall."+
            ((setupPlay || plan!=null) && !pending?" Below Zero will start when setup finishes.":""),
            title,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK;
    }

    void QueuePlay(bool value)
    {
        if(!value) {DiscardDuplicatePlay();queuedMenu=null;}
        queued=value;
        play.Text=queued?"&Cancel automatic start":"&Play when ready";
        UpdatePlay(page==0);
    }

    void ShowRunning()
    {
        Record("Below Zero is running.");
        if(checkResume && !acknowledged)
        {
            try {acknowledged=Unified.AcknowledgeRejoin();}
            catch(Exception) {acknowledged=false;}
            if(!acknowledged)checkResume=false;
        }
        wasRunning=true;
        queuedMenu=null;
        starting=false;
        queued=false;
        state.Text=checkResume?"Waiting for Below Zero to close…":"Below Zero is running";
        detail.Text=checkResume?"Co-op will check the download before restarting.":"Hosts can change the rules while playing. Guests follow those changes automatically. You can close the launcher and keep playing.";
        play.Text=checkResume?"Waiting for the game to close":"Game running";
        Buttons(false);
    }

    void Poll()
    {
        PollRole();
        if(Unified.ResumeRequest!=null && Unified.ResumeRequest.WaitOne(0)) checkResume=true;
        bool shortcutRequest=ReadPlayRequest();
        if(busy)
        {
            if(shortcutRequest && preparing && !queued && !checkResume)QueuePlay(true);
            return;
        }
        bool running=Running();
        if(running)
        {
            if(starting && (Unified.ShortcutStart || Unified.ResumeStart)) {starting=false;Close();return;}
            if(!wasRunning || (checkResume && !acknowledged))ShowRunning();
            return;
        }
        if(wasRunning || checkResume)
        {
            if(!checkResume && Changed)
            {
                if(page!=3){page=3;UpdatePage();}
                editing.Text="Save your changes or reload to finish setup.";
                return;
            }
            acknowledged=false;
            wasRunning=false;
            starting=false;
            queued=false;
            bool deferred=waitingForCheck && !checkResume;
            waitingForCheck=false;
            RefreshSetup(false,deferred);
        }
        else if(starting && DateTime.UtcNow>=startDeadline)
        {
            starting=false;
            try {Unified.ArmRejoin(null);} catch(Exception) {}
            Display();
            detail.Text="Steam hasn't started Below Zero yet. Sign in to Steam, check your connection and try again.";
            UpdatePlay(page==0);
        }
        else if(shortcutRequest && !starting && !pending && plan==null)
        {
            queued=true;
            RefreshSetup(false,true);
        }
    }

    void LaunchGame(string menu=null)
    {
        if(!ready || pending || VortexChanged || net!=0 || starting || Running())return;
        if(Changed){page=3;UpdatePage();editing.Text="Save your changes or reload before playing.";return;}
        bool resume=plan!=null;
        try
        {
            // Validate the selected profile again after review. Ordinary Play
            // also invalidates a prior handoff if Steam failed to launch.
            Unified.ArmRejoin(plan);
            if(!resume && menu!=null)Unified.ChooseStartMenu(menu);
            plan=null;
            Process.Start(new ProcessStartInfo("steam://rungameid/848450"){UseShellExecute=true});
            Record(resume?"Asked Steam to rejoin your friend.":menu=="host"?"Opening your multiplayer worlds.":
                menu=="friends"?"Opening Steam friends in Below Zero.":"Opening Multiplayer in Below Zero.");
            starting=true;
            startDeadline=DateTime.UtcNow.AddSeconds(60);
            state.Text=resume?"Rejoining your Steam friend…":menu=="host"?"Opening multiplayer worlds…":
                menu=="friends"?"Finding friends in Below Zero…":"Opening Multiplayer…";
            detail.Text="Sign in to Steam if prompted. Steam may take a moment to start Below Zero.";
            Buttons(false);
        }
        catch(Exception e)
        {
            plan=null;
            try {Unified.ArmRejoin(null);} catch(Exception) {}
            Display();
            Error(e.Message);
        }
    }

    const string PlayDescription="Check Below Zero co-op and play through Steam";
    internal static void UpdateShortcut(string desktop)
    {
        if(string.IsNullOrEmpty(desktop))return;
        string path=Path.Combine(desktop,"Play Below Zero Co-op.lnk");
        if(!File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return;
        if(!File.Exists(Unified.CachedLauncher))return;
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic link=shell.CreateShortcut(path);
        string old=link.TargetPath;
        string shared=Path.Combine(Directory.GetParent(Unified.Storage).FullName,"Shared");
        if(string.IsNullOrEmpty(old) || !old.StartsWith(shared+"\\",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(old,Unified.CachedLauncher,StringComparison.OrdinalIgnoreCase) ||
            !string.Equals((string)link.WorkingDirectory,Path.GetDirectoryName(old),StringComparison.OrdinalIgnoreCase) ||
            !string.Equals((string)link.IconLocation,Path.Combine(Unified.Game,"SubnauticaZero.exe")+",0",StringComparison.OrdinalIgnoreCase) ||
            link.Description!=PlayDescription || link.Arguments!="--play" || link.WindowStyle!=1 ||
            !string.IsNullOrEmpty((string)link.Hotkey))return;
        string prior=old==Path.Combine(shared,"0.10.0","BelowZeroCoop.exe")?
            "81B2E051D995F998AE83BC0D18C500A3524257850840333A35885DC5780918C5":
            old==Path.Combine(shared,"0.11.0","BelowZeroCoop.exe")?
            "BF55674E1718B8344FF675F39B4AA9E0DF2929ECB5870DEF3E650D77601D6B54":null;
        if(prior!=null)
        {
            if(!File.Exists(old))return;
            using(var file=File.OpenRead(old))
            using(var hash=System.Security.Cryptography.SHA256.Create())
                if(file.Length>32*1024*1024 || BitConverter.ToString(hash.ComputeHash(file)).Replace("-","")!=prior)return;
        }
        else if(!Unified.PreviousLauncher(old))return;
        link.TargetPath=Unified.CachedLauncher;
        link.WorkingDirectory=Path.GetDirectoryName(Unified.CachedLauncher);
        link.Save();
    }

    internal static string ShortcutPath(string desktop)
    {
        string path=Path.Combine(desktop,"Play Below Zero Co-op.lnk");
        if(File.Exists(path) || Directory.Exists(path))
            throw new IOException("A shortcut with this name already exists. Your original was left in place.");
        return path;
    }

    void CreateShortcut()
    {
        string desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        WriteShortcut(desktop);
        shortcut.Enabled=false;
        detail.Text="Use Play Below Zero Co-op on your desktop to check your setup and play in one step.";
        UpdatePage();
    }

    internal static string WriteShortcut(string desktop)
    {
        if(string.IsNullOrEmpty(desktop)) throw new IOException("Windows couldn't find your desktop.");
        string path=ShortcutPath(desktop);
        string launcher=Unified.CachedLauncher;
        if(!File.Exists(launcher))throw new IOException("Run the original launcher to repair the local copy.");
        // Only on an explicit press. No startup entries or changes to Steam.
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic link=shell.CreateShortcut(path);
        link.TargetPath=launcher;
        link.WorkingDirectory=Path.GetDirectoryName(launcher);
        link.Arguments="--play";
        link.Description=PlayDescription;
        link.IconLocation=Path.Combine(Unified.Game,"SubnauticaZero.exe")+",0";
        link.Save();
        if(!File.Exists(path))throw new IOException("Windows couldn't save the shortcut.");
        return path;
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing)monitor.Dispose();
        base.Dispose(disposing);
    }
    void Error(string reason)
    {
        MessageBox.Show(this,reason,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    void Buttons(bool active)
    {
        play.Enabled=active && (!ready || !VortexChanged);
        share.Enabled=active && ready && !pending && (sharing || AutomaticPack || (!standard && !VortexSelected));
        local.Enabled=active && ready && (selected || pending);
        review.Enabled=active && ready && pending;
        useMine.Enabled=active && ready && !pending && !VortexChanged && net==0;
        repair.Enabled=active;
        files.Enabled=refresh.Enabled=active && ready;
        shortcut.Enabled=active && ready && Unified.CacheWarning==null;
        UpdatePage();
    }

    bool standard;
    static string NetworkMessage(int code)
    {
        switch(code)
        {
            case 0: return "NetBird ready";
            case 10: return "NetBird needs to be set up or started.";
            case 12: return "BZ MP requires NetBird 0.85.1.";
            case 11: return "NetBird is still running.";
            case 16: return "Windows already has another NetBird service.";
            case 5: case 17: return "Windows denied access to NetBird.";
            case 14: return "Windows couldn't start the NetBird service.";
            case 18: return "Check BZ MP's NetBird files.";
            case 21: return "BZ MP couldn't reach the NetBird 0.85.1 service.";
            case 22: return "The older BZ MP service is still running.";
            default: return "Check NetBird in BZ MP. Setup code "+code+".";
        }
    }
    async void RefreshSetup(bool fix,bool startup=false,bool retry=false,bool showMods=false)
    {
        if(busy)return;
        // A signed update can restart the window. Keep unsaved rules in
        // this process until the host decides what to do with them.
        if(startup && Changed && !checkResume)
        {
            queued=false;
            queuedMenu=null;
            page=3;
            UpdatePage();
            editing.Text="Save your changes or reload before checking for updates.";
            return;
        }
        busy=true;
        page=0;
        Record(fix?"Checking the NetBird repair.":startup?"Checking for updates and preparing co-op.":"Checking co-op files.");
        ready=false;
        starting=false;
        Buttons(false);
        bool attempt=checkResume;
        checkResume=false;
        preparing=!attempt && !fix && plan==null;
        files.Text="&Open mods folder";
        UpdatePage();
        if(preparing) {QueuePlay(queued);play.Enabled=true;}
        else play.Text=attempt?"Checking the download…":"Checking setup…";
        state.Text=fix?"Setting up NetBird…":"Preparing co-op…";
        detail.Text="The first setup downloads BZ MP and any missing co-op files from their publishers.";
        network.Text=profile.Text="";
        try
        {
            Action<string> progress=message=>BeginInvoke((Action)(()=>{
                if(!busy)return;
                detail.Text=message;
                RecordSetup(message);
            }));
            await Task.Run(delegate
            {
                Unified.Forward=Unified.Next(false);
                if(Unified.Forward==null && startup && !attempt && plan==null && !fix)
                    Unified.CheckStartup(progress,retry);
                if(Unified.Forward!=null)return;
                if(attempt)
                {
                    try {plan=Unified.TakeRejoin();}
                    catch(Exception) {plan=null;}
                }
                Unified.Prepare(folder,false,progress);
                ReadProfiles();
                net=NetworkSetup.Command(new[]{fix?"--repair":"--check"});
                if(net==1223)net=NetworkSetup.Command(new[]{"--check"});
            });
            // A second --play can land between the last timer tick and the
            // completion callback. Carry it across a launcher update too.
            if(preparing && !checkResume && ReadPlayRequest())
                queued=true;
            if(Unified.Forward!=null)
            {
                Unified.ForwardArgs=attempt?new[]{"--resume"}:queued?new[]{queuedMenu=="host"?"--host":queuedMenu=="friends"?"--friends":"--play"}:new string[0];
                monitor.Stop();
                BeginInvoke((Action)Close);
                return;
            }
            ready=true;
            if(!Changed)stamp=null;
            if(startup && Unified.StartupStatus!=null)Record(Unified.StartupNotice()??"Finished the update check.");
            preparing=false;
            setupPlay=queued && (net==10 || net==12) && plan==null;
            if(showMods)page=1;
            Display();
            if(plan!=null && !Unified.ReviewFailed && net==0 && !Running())
            {
                if(pending) BeginInvoke((Action)(()=>Change("review")));
                else LaunchGame();
            }
            else if(!attempt && queued && !pending && !VortexChanged && net==0 && !Running())
            {
                if(queuedMenu=="host" && RestoreBeforeHosting && !Changed)BeginInvoke((Action)(()=>Change("restoreHost",true)));
                else LaunchGame(queuedMenu??"multiplayer");
            }
            else if(attempt && plan==null && !pending && net==0)
            {
                detail.Text="The rejoin request is no longer available. Choose Join Game in Steam.";
                UpdatePlay(page==0);
            }
        }
        catch(Exception ex)
        {
            ready=false;
            plan=null;
            state.Text="Couldn't prepare co-op";
            Record("Setup failed. Open Play for details.");
            detail.Text=ex.Message;
            play.Text="&Try again";
            Buttons(true);
            if(ex.Message.Length>220)Error(ex.Message);
            files.Text="Choose game &folder";
            files.Enabled=true;
            UpdatePage();
            if(folder==null && ex.Message.StartsWith("Choose your SubnauticaZero folder"))ChooseFolder();
        }
        finally {DiscardDuplicatePlay();busy=false;preparing=false;queued=false;if(!setupPlay)queuedMenu=null;if(page==3)ToolPage();}
    }
    bool ReadPlayRequest()
    {
        bool host=Unified.HostRequest!=null && Unified.HostRequest.WaitOne(0);
        bool friendsMenu=Unified.FriendsRequest!=null && Unified.FriendsRequest.WaitOne(0);
        bool plain=Unified.PlayRequest!=null && Unified.PlayRequest.WaitOne(0);
        if(!host && !friendsMenu && !plain)return false;
        if(!queued || host || friendsMenu)queuedMenu=friendsMenu?"friends":host?"host":"multiplayer";
        return true;
    }
    static void DiscardDuplicatePlay()
    {
        if(Unified.HostRequest!=null)Unified.HostRequest.WaitOne(0);
        if(Unified.FriendsRequest!=null)Unified.FriendsRequest.WaitOne(0);
        if(Unified.PlayRequest!=null) Unified.PlayRequest.WaitOne(0);
    }
    void Display()
    {
        var status=profiles??Unified.Status();
        selected=status[1]=="selected";
        sharing=status[2]=="shared";
        pending=status[3]=="pending";
        if(VortexChanged)page=1;
        if(pending) {setupPlay=false;page=1;}
        standard=status[0]==Unified.Standard;
        state.Text=pending?"Your host's mods are ready to review":net==0?"Ready for Steam":"Check your network";
        detail.Text=pending?"Review the new files before you join again. Only run mods from someone you trust.":
            net==0?"":
            "Finish setting up NetBird before you play. If you already use another NetBird connection, leave it in place and check BZ MP.";
        if(net==22)
        {
            state.Text="Finish updating NetBird";
            detail.Text="When everyone has finished using the VPN, stop NetBird in Windows Services. Choose Check again, then Repair network.";
        }
        else if(net==12)
        {
            state.Text="Update NetBird for co-op";
            detail.Text="Choose Repair network to update NetBird for BZ MP. Windows may ask for administrator approval.";
        }
        else if(net==11)
            detail.Text="Close BZ MP and wait for the NetBird service to stop. When everyone finishes using the VPN, choose Check again.";
        else if(net==16)
            detail.Text="Your existing NetBird service is still in place. Check its configuration with whoever manages it before using BZ MP.";
        else if(net==17 || net==5)
            detail.Text="Ask a Windows administrator to check access to the NetBird service. Choose Check again once you have access.";
        else if(net==18)
            detail.Text="Close BZ MP. Open Setup and choose Check for updates to verify the multiplayer files.";
        else if(net==21 || net==14)
            detail.Text="Check that the NetBird service is running in Windows Services. Once it starts, choose Check again.";
        else if(pending && Unified.ReviewFailed)
        {
            state.Text="Couldn't verify the download";
            detail.Text="Choose Use my mods to discard the download, then join your friend again.";
        }
        else if(net==0 && Unified.CacheWarning!=null)detail.Text=Unified.CacheWarning;
        else if(net==0 && !pending && Unified.StartupStatus=="tried")detail.Text=Unified.StartupNotice();
        else if(net==0 && !pending && Unified.UpdateNotice!=null)detail.Text=Unified.UpdateNotice;
        else if(net==0 && !pending && (Unified.StartupStatus=="unavailable" || Unified.StartupStatus=="invalid"))
            detail.Text=Unified.StartupNotice();
        else if(net==10 && !pending)
        {
            state.Text="Finish setting up BZ MP";
            detail.Text="Select Set up NetBird and approve the Windows prompt.";
        }
        network.Text=NetworkMessage(net);
        if(net==0 && Unified.StartupStatus=="current")network.Text+="  ·  Launcher up to date";
        profile.Text=(standard?"Standard pack":VortexSelected?"Vortex mods":selected?"Host's mods":"Your mods")+
            (sharing?"    ·    Sharing with guests":"");
        share.Text=sharing?"&Stop sharing":AutomaticPack?"&Resume sharing":"&Share extra mods";
        play.Text=net==10?(setupPlay && !pending?"&Set up NetBird and play":"&Set up NetBird"):
            net!=0?"&Check again":pending?"Review the download first":plan!=null?"&Rejoin in Steam":
            "&Play multiplayer";
        if(VortexChanged && !pending)
        {
            state.Text="Check your Vortex mods";
            detail.Text="Check the changes before sharing with friends, or switch back to your own pack.";
        }
        Buttons(!Running());
        RecordStatus();
        if(pending && net==0)play.Enabled=false;
    }

    bool Confirm(string kind,string digest,string files)
    {
        if(InvokeRequired)return (bool)Invoke(new Func<string,string,string,bool>(Confirm),kind,digest,files);
        bool host=kind=="share" || kind=="vortex";
        using(var dialog=new Form{Text=host?"Share these mods?":"Trust these mods?",Font=Font,StartPosition=FormStartPosition.CenterParent,
            MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,ClientSize=new Size(560,386)})
        {
            var prompt=new Label{Text=host?"Anyone who can reach your server can request the mod profile. Original locker and monitor icons go only to joined players. Share only files you have permission to send.":
                "These plugins run code on your PC. Check the SHA-256 with a host you trust before enabling them."};
            prompt.SetBounds(18,16,520,66);
            var list=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Text="SHA-256\r\n"+digest+"\r\n\r\n"+files};
            list.SetBounds(18,86,524,228);
            var accept=new Button{Text=host?"Share these files":plan!=null && net==0?"Trust and rejoin":"Trust and use",DialogResult=DialogResult.OK};
            var cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel};
            accept.SetBounds(229,331,163,36);
            cancel.SetBounds(402,331,140,36);
            dialog.Controls.AddRange(new Control[]{prompt,list,cancel,accept});
            dialog.AcceptButton=dialog.CancelButton=cancel;
            return dialog.ShowDialog(this)==DialogResult.OK;
        }
    }
    async void Change(string action,bool openHost=false)
    {
        if(busy)return;
        busy=true;
        Buttons(false);
        if(action!="review")plan=null;
        try
        {
            bool sharedVortex=false;
            await Task.Run(delegate {
                if(action=="vortex")sharedVortex=Unified.ShareVortex(Confirm);
                else
                {
                    // Restoring this player’s pack cancels a stale Steam rejoin.
                    if(action=="restoreHost")Unified.ArmRejoin(null);
                    Unified.Manage(action,Confirm);
                }
                ReadProfiles();
            });
            if(!Changed)stamp=null;
            Display();
            if(sharedVortex){modStatus.Text="Guests can download this pack when they join.";Record("Vortex profile ready for guests.");}
            if(action=="resume")Record("Automatic mod sharing is on.");
            if(action=="unshare")Record("Mod sharing is off.");
            if(action=="review")Record(pending?"Download left inactive.":"Selected the reviewed download.");
            if(action=="local")Record("Restored your local mod profile.");
            if(action=="restoreHost")
            {
                Record("Switched back to your own mods.");
                if(openHost && !pending && !VortexChanged && net==0)LaunchGame("host");
                return;
            }
            if(pending) plan=null;
            else if(plan!=null && net==0) LaunchGame();
        }
        catch(Exception ex){plan=null;Error(ex.Message);Display();}
        finally {DiscardDuplicatePlay();busy=false;if(page==3)ToolPage();}
    }
}
