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
    internal static EventWaitHandle PlayRequest, ResumeRequest;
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
    internal static bool PreviousLauncher(string path) {return (bool)Call("PreviousLauncher",path);}
    internal static FileStream Next(bool check)
    {
        if(String.IsNullOrEmpty(typeof(Unified).Assembly.Location))return null;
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
            case "invalid": return "Couldn't verify the update. You're still on "+Release+". Choose Check setup to try again.";
            case "tried": return "The last update didn't finish. Choose Check setup to retry or play with "+Release+".";
            case "unavailable": return "Couldn't check for updates. You can play with "+Release+" or choose Check setup to try again.";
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
                WorkingDirectory=Path.GetDirectoryName(next.Name),CreateNoWindow=!interactive};
            using(var child=Process.Start(start))
            {
                if(child==null)throw new IOException("Couldn't start the updated launcher.");
                if(interactive)return 0;
                child.WaitForExit();
                return child.ExitCode;
            }
        }
    }
    internal static string TakeRejoin() { return (string)Call("TakeRejoin"); }
    internal static bool AcknowledgeRejoin() { return (bool)Call("AcknowledgeRejoin"); }
    internal static void ArmRejoin(string plan) { Call("ArmRejoin",plan); }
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
        ShortcutStart=args.Length==1 && args[0]=="--play";
        ResumeStart=args.Length==1 && args[0]=="--resume";
        bool interactive=args.Length==0 || ShortcutStart || ResumeStart;
        if(!interactive && (args.Length>2 || (args[0]!="--prepare" && args[0]!="--check" && args[0]!="--update")))return 2;
        using(var mutex=new Mutex(false,@"Local\BelowZeroCoopLauncher-09"))
        using(PlayRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\BelowZeroCoop-Update1-Play"))
        using(ResumeRequest=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\BelowZeroCoop-Update1-Resume"))
        {
            try
            {
                if(!mutex.WaitOne(0))
                {
                    if(ResumeStart) {ResumeRequest.Set();return 0;}
                    if(ShortcutStart) {PlayRequest.Set();return 0;}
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

internal sealed class CoopWindow : Form
{
    readonly Label state=new Label(), detail=new Label(), profile=new Label(), network=new Label();
    readonly Button play=new Button(), repair=new Button(), share=new Button(), local=new Button(), review=new Button();
    readonly System.Windows.Forms.Timer monitor=new System.Windows.Forms.Timer();
    readonly Button files=new Button(), shortcut=new Button(), refresh=new Button();
    bool busy, ready, selected, sharing, pending, wasRunning, starting, queued, preparing, checkResume, acknowledged, setupPlay;
    string plan;
    bool waitingForCheck;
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
        Font=new Font("Segoe UI",10F);
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(572,420);
        BackColor=Color.FromArgb(246,250,252);
        ForeColor=Color.FromArgb(35,62,81);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;
        var title=new Label();
        Add(title,"Below Zero Co-op",24,16,318,44);
        Emphasis(title,20);
        var version=new Label{TextAlign=ContentAlignment.MiddleRight};
        Add(version,"BZ MP 3.0.5    /    "+Unified.Release,348,23,198,28);
        Add(state,"Checking your installation…",26,78,520,30);
        Emphasis(state,13);
        Add(detail,"",26,112,520,67);
        Add(network,"",26,182,344,35);
        Add(repair,"&Repair network",380,176,166,35);
        Add(profile,"",26,230,520,28);
        Add(share,"&Share extra mods",26,262,166,35);
        Add(local,"Use &my mods",203,262,156,35);
        Add(review,"Re&view download",370,262,176,35);
        Add(files,"&Open mods folder",26,304,166,35);
        Add(refresh,"&Check setup",203,304,156,35);
        Add(shortcut,"Create &shortcut",370,304,176,35);
        shortcut.AccessibleDescription="Create a desktop shortcut that checks co-op and starts the game in Steam.";
        Add(play,"&Play Below Zero",26,356,520,42);
        play.FlatStyle=FlatStyle.Flat;
        play.BackColor=Color.FromArgb(0,93,123);
        play.ForeColor=Color.White;
        play.Font=new Font(Font,FontStyle.Bold);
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
            LaunchGame();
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
        repair.Click+=delegate {if(ApproveNetwork())RefreshSetup(true);};
        share.Click+=delegate {Change(sharing?"unshare":"share");};
        local.Click+=delegate
        {
            if(!pending || MessageBox.Show(this,"Discard the pending download and use your own mods?",
                Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK)Change("local");
        };
        review.Click+=delegate {Change("review");};
        Shown+=delegate
        {
            queued=Unified.ShortcutStart;
            checkResume=Unified.ResumeStart;
            if(Running()) {waitingForCheck=!checkResume;ShowRunning();}
            else RefreshSetup(false,true);
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e)
        {
            if((busy || (starting && !Running())) && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;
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
        return MessageBox.Show(this,"Set up NetBird for BZ MP? Windows may ask for administrator approval. Setup won't join a network or change the firewall."+
            ((setupPlay || plan!=null) && !pending?" Below Zero will start when setup finishes.":""),
            "Set up NetBird",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK;
    }

    void QueuePlay(bool value)
    {
        if(!value && Unified.PlayRequest!=null)Unified.PlayRequest.WaitOne(0);
        queued=value;
        play.Text=queued?"&Cancel automatic start":"&Play when ready";
    }

    void ShowRunning()
    {
        if(checkResume && !acknowledged)
        {
            try {acknowledged=Unified.AcknowledgeRejoin();}
            catch(Exception) {acknowledged=false;}
            if(!acknowledged)checkResume=false;
        }
        wasRunning=true;
        starting=false;
        queued=false;
        state.Text=checkResume?"Waiting for Below Zero to close…":"Below Zero is running";
        detail.Text=checkResume?"Co-op will check the download before restarting.":"You can close the launcher. Mod controls return when you leave the game.";
        play.Text=checkResume?"Waiting for the game to close":"Game running";
        Buttons(false);
    }

    void Poll()
    {
        if(Unified.ResumeRequest!=null && Unified.ResumeRequest.WaitOne(0)) checkResume=true;
        bool shortcutRequest=Unified.PlayRequest!=null && Unified.PlayRequest.WaitOne(0);
        if(busy)return;
        bool running=Running();
        if(running)
        {
            if(starting && (Unified.ShortcutStart || Unified.ResumeStart)) {starting=false;Close();return;}
            if(!wasRunning || (checkResume && !acknowledged))ShowRunning();
            return;
        }
        if(wasRunning || checkResume)
        {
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
            detail.Text="Steam hasn't started Below Zero yet. Check Steam before trying again.";
        }
        else if(shortcutRequest && !starting && !pending && plan==null)
        {
            queued=true;
            RefreshSetup(false,true);
        }
    }

    void LaunchGame()
    {
        if(!ready || pending || net!=0 || starting || Running())return;
        bool resume=plan!=null;
        try
        {
            // Validate the selected profile again after review. Ordinary Play
            // also invalidates a prior handoff if Steam failed to launch.
            Unified.ArmRejoin(plan);
            plan=null;
            Process.Start(new ProcessStartInfo("steam://rungameid/848450"){UseShellExecute=true});
            starting=true;
            startDeadline=DateTime.UtcNow.AddSeconds(60);
            state.Text=resume?"Rejoining your Steam friend…":"Starting Below Zero in Steam…";
            detail.Text="Steam may take a moment to start the game.";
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
        play.Enabled=active;
        share.Enabled=active && ready && !pending && (sharing || !standard);
        local.Enabled=active && ready && (selected || pending);
        review.Enabled=active && ready && pending;
        repair.Visible=ready && net==12;
        repair.Enabled=active;
        files.Enabled=refresh.Enabled=active && ready;
        shortcut.Enabled=active && ready && Unified.CacheWarning==null;
        AcceptButton=pending && review.Enabled ? review : play;
    }

    bool standard;
    static string NetworkMessage(int code)
    {
        switch(code)
        {
            case 0: return "NetBird is ready.";
            case 10: return "NetBird needs to be set up or started.";
            case 12: return "BZ MP needs its NetBird update.";
            case 11: return "Close BZ MP and check the running NetBird service.";
            case 16: return "A separate NetBird service is installed. It was left alone.";
            case 17: return "Windows denied access. Check NetBird permissions.";
            case 18: return "Check BZ MP's NetBird files.";
            case 21: return "BZ MP couldn't reach the NetBird 0.85.1 service.";
            case 22: return "The older BZ MP service is still running.";
            default: return "Check NetBird in BZ MP. Setup code "+code+".";
        }
    }
    async void RefreshSetup(bool fix,bool startup=false,bool retry=false)
    {
        if(busy)return;
        busy=true;
        ready=false;
        starting=false;
        Buttons(false);
        bool attempt=checkResume;
        checkResume=false;
        preparing=!attempt && !fix && plan==null;
        files.Text="&Open mods folder";
        if(preparing) {QueuePlay(queued);play.Enabled=true;}
        else play.Text=attempt?"Checking the download…":"Checking setup…";
        state.Text=fix?"Setting up NetBird…":"Preparing co-op…";
        detail.Text="The first setup downloads BZ MP and any missing co-op files from their publishers.";
        network.Text=profile.Text="";
        try
        {
            Action<string> progress=message=>BeginInvoke((Action)(()=>{if(busy)detail.Text=message;}));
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
                net=NetworkSetup.Command(new[]{fix?"--repair":"--check"});
                if(net==1223)net=NetworkSetup.Command(new[]{"--check"});
            });
            if(Unified.Forward!=null)
            {
                Unified.ForwardArgs=attempt?new[]{"--resume"}:queued?new[]{"--play"}:new string[0];
                monitor.Stop();
                BeginInvoke((Action)Close);
                return;
            }
            ready=true;
            preparing=false;
            setupPlay=queued && net==10 && !pending && plan==null;
            Display();
            if(plan!=null && !Unified.ReviewFailed && net==0 && !Running())
            {
                if(pending) BeginInvoke((Action)(()=>Change("review")));
                else LaunchGame();
            }
            else if(!attempt && queued && !pending && net==0 && !Running()) LaunchGame();
            else if(attempt && plan==null && !pending && net==0)
                detail.Text="The rejoin request is no longer available. Choose Join Game in Steam.";
        }
        catch(Exception ex)
        {
            ready=false;
            plan=null;
            state.Text="Couldn't prepare co-op";
            detail.Text=ex.Message;
            play.Text="&Try again";
            Buttons(true);
            if(ex.Message.Length>165)Error(ex.Message);
            files.Text="Choose game &folder";
            files.Enabled=true;
            if(folder==null && ex.Message.StartsWith("Choose your SubnauticaZero folder"))ChooseFolder();
        }
        finally {DiscardDuplicatePlay();busy=false;preparing=false;queued=false;}
    }
    static void DiscardDuplicatePlay()
    {
        if(Unified.PlayRequest!=null) Unified.PlayRequest.WaitOne(0);
    }
    void Display()
    {
        var status=Unified.Status();
        selected=status[1]=="selected";
        sharing=status[2]=="shared";
        pending=status[3]=="pending";
        standard=status[0]==Unified.Standard;
        state.Text=pending?"Your host's mods are ready to review":net==0?"Ready for Steam":"Check your network";
        detail.Text=pending?"Review the new files before you join again. Only run mods from someone you trust.":
            net==0?"To host, click Play Below Zero and open a multiplayer world. To join, right-click your friend in Steam and choose Join Game.":
            "Finish setting up NetBird before you play. If you already use another NetBird connection, leave it in place and check BZ MP.";
        if(net==22)
        {
            state.Text="Finish updating NetBird";
            detail.Text="When no one is using the VPN, stop Netbird in Windows Services. Click Check again, then Repair network. Your current connection was left alone.";
        }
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
            detail.Text="Select Set up NetBird and approve the Windows prompt. BZ MP will connect when you start the game.";
        }
        network.Text=NetworkMessage(net);
        if(net==0 && Unified.StartupStatus=="current")network.Text+="  ·  Launcher up to date";
        profile.Text=(standard?"Standard pack":selected?"Host's mods":"Your mods")+
            (sharing?"   /   Sharing this set":"")+"    ·    "+status[0].Substring(0,8);
        share.Text=sharing?"&Stop sharing":"&Share extra mods";
        play.Text=net==10?(setupPlay && !pending?"&Set up NetBird and play":"&Set up NetBird"):
            net!=0?"&Check again":pending?"Review the download first":plan!=null?"&Rejoin in Steam":"&Play Below Zero";
        Buttons(!Running());
        if(pending && net==0)play.Enabled=false;
    }

    bool Confirm(string kind,string digest,string files)
    {
        if(InvokeRequired)return (bool)Invoke(new Func<string,string,string,bool>(Confirm),kind,digest,files);
        bool host=kind=="share";
        using(var dialog=new Form{Text=host?"Share these mods?":"Trust these mods?",Font=Font,StartPosition=FormStartPosition.CenterParent,
            MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,ClientSize=new Size(560,386)})
        {
            var prompt=new Label{Text=host?"Anyone who can reach your BZ MP server can download these files. Check for private data and only share files you have permission to distribute.":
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
    async void Change(string action)
    {
        if(busy)return;
        busy=true;
        Buttons(false);
        if(action!="review")plan=null;
        try
        {
            await Task.Run(()=>Unified.Manage(action,Confirm));
            Display();
            if(pending) plan=null;
            else if(plan!=null && net==0) LaunchGame();
        }
        catch(Exception ex){plan=null;Error(ex.Message);Display();}
        finally {DiscardDuplicatePlay();busy=false;}
    }
}
