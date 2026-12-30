// Separate from the plugin and mod installation path. Only the signed, pinned NetBird
// client and Wintun are copied to the protected service directory. No
// credentials, lobby calls, firewall edits, or user-supplied commands.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

[assembly: AssemblyVersion("0.14.0.0")]
[assembly: AssemblyTitle("Below Zero Co-op")]
internal static class NetworkSetup
{
    internal const string Old="811A25FDB79DC23EA90E6EA4720C7B10F2ED0DFA1C227AE7FC4E4738A3F266CC";
    internal const string Current="8197A4FA1BEBE149217FD62A66CECF05401406B9530CED903CD7EA58E73F1B05";
    const string Tun="E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE";
    const string ServiceKey=@"SYSTEM\CurrentControlSet\Services\Netbird";
    const string Relative=@".botbenson\Subnautica Below Zero\Game\Core\NetBird";
    static string Source { get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),Relative);} }
    static string Root { get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Below Zero Co-op Network");} }
    static string Agent {get {return Path.Combine(Root,"netbird.exe");} }
    static string Client(string source) {return Path.Combine(source,"netbird.exe");}
    static string Staged(string source)
    {
        string update=Path.Combine(source,"netbird_temp.exe");
        return File.Exists(update)?update:Client(source);
    }
    static string Quoted(string path)
    {
        if(path.IndexOfAny(new[]{'"','\r','\n','\0'})>=0) throw new InvalidDataException();
        return "\""+path+"\"";
    }
    static void CheckPath(string path)
    {
        if(path.StartsWith(@"\\") || Path.GetFullPath(path)!=path) throw new InvalidDataException();
        for(string p=path;!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
        {
            try { if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0) throw new IOException("Unexpected link."); }
            catch(FileNotFoundException) {}
            catch(DirectoryNotFoundException) {}
        }
    }
    static string Hash(string path)
    {
        CheckPath(path);
        if(!File.Exists(path))return "";
        using(var file=File.OpenRead(path))
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
    }
    static void Match(string path,string pin)
    {
        if(Hash(path)!=pin)throw new InvalidDataException("Unexpected file. Check BZ Multiplayer 3.0.5.");
    }
    static void CheckSource(string source)
    {
        if(!source.EndsWith(@"\"+Relative,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        Match(Staged(source),Current);
        Match(Path.Combine(source,"wintun.dll"),Tun);
        string client=Hash(Client(source));
        if(client!="" && client!=Old && client!=Current)throw new InvalidDataException("Unrecognized NetBird version.");
    }
    internal static string Image(string sid)
    {
        var user=new SecurityIdentifier(sid);
        if(!user.IsAccountSid() || user.Value!=sid) throw new InvalidDataException("Invalid Windows account.");
        return Quoted(Agent)+" service run --log-level info --daemon-addr npipe://netbird --config "+
            Quoted(Path.Combine(Root,@"State\default.json"))+" --log-file "+Quoted(Path.Combine(Root,@"State\client.log"))+
            " --allow-group "+sid;
    }
    internal static bool Known(string path,string source,string expected)
    {
        if(path==null)return false;
        if(String.Equals(path,expected,StringComparison.OrdinalIgnoreCase))return true;
        foreach(string addr in new[]{"tcp://127.0.0.1:41731","npipe://netbird"})
            if(String.Equals(path,Quoted(Client(source))+@" service run --log-level info --daemon-addr "+addr+
                @" --log-file C:\ProgramData\Netbird\client.log",StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }

    // Only reconfigure this game's stopped service. Never take over an
    // independent NetBird installation or disconnect a running VPN.
    static string Registration(string source,string expected,out int start)
    {
        start=0;
        using(var k=Registry.LocalMachine.OpenSubKey(ServiceKey))
        {
            if(k==null)return null;
            var path=k.GetValue("ImagePath",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            start=(int)k.GetValue("Start",-1);
            if(!Known(path,source,expected) || !String.Equals(k.GetValue("ObjectName") as string,"LocalSystem",StringComparison.OrdinalIgnoreCase) ||
                (int)k.GetValue("Type",0)!=16 || k.GetValue("Environment")!=null || start<2 || start>4)
                throw new InvalidOperationException("This NetBird service isn't managed by BZ MP. Leave it unchanged.");
            return path;
        }
    }
    static ServiceControllerStatus State()
    {
        using(var svc=new ServiceController("Netbird"))return svc.Status;
    }
    static void StageProtected(string source,string destination,string pin)
    {
        CheckPath(destination);
        if(!File.Exists(destination))
        {
            // Write fresh files with inherited Program Files permissions. Do
            // not carry a user-writable source ACL or copy a link.
            using(var src=File.OpenRead(source))
            using(var dest=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                src.CopyTo(dest);
        }
        Match(destination,pin);
    }
    static void SecureArea()
    {
        CheckPath(Root);
        var dir=Directory.CreateDirectory(Root);
        string state=Path.Combine(Root,"State");
        CheckPath(state);
        var admins=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);
        var system=new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null);
        if(!Directory.Exists(state))
        {
            var acl=new DirectorySecurity();
            acl.SetAccessRuleProtection(true,false);
            foreach(var who in new[]{admins,system})
                acl.AddAccessRule(new FileSystemAccessRule(who,FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            Directory.CreateDirectory(state,acl);
        }
        foreach(string path in new[]{dir.FullName,state,Agent,Path.Combine(Root,"wintun.dll")})
        {
            CheckPath(path);
            if(!Directory.Exists(path)&&!File.Exists(path))continue;
            FileSystemSecurity acl=Directory.Exists(path)?(FileSystemSecurity)Directory.GetAccessControl(path):File.GetAccessControl(path);
            foreach(FileSystemAccessRule a in acl.GetAccessRules(true,true,typeof(SecurityIdentifier)))
            {
                if(a.AccessControlType!=AccessControlType.Allow || (a.PropagationFlags & PropagationFlags.InheritOnly)!=0 ||
                    a.IdentityReference.Equals(admins) || a.IdentityReference.Equals(system) ||
                    a.IdentityReference.Value.StartsWith("S-1-5-80-"))continue;
                if((a.FileSystemRights&(FileSystemRights.Write|FileSystemRights.Delete|FileSystemRights.DeleteSubdirectoriesAndFiles|
                    FileSystemRights.ChangePermissions|FileSystemRights.TakeOwnership))!=0 || path==state)
                    throw new IOException("Check the permissions of the NetBird service folder.");
            }
        }
    }
    static int Run(string file,string args)
    {
        var info=new ProcessStartInfo(file,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory};
        using(var proc=Process.Start(info))
        {
            if(!proc.WaitForExit(30000))throw new System.TimeoutException();
            return proc.ExitCode;
        }
    }
    static void Configure(string image,int start,bool create=false)
    {
        var cmd=(create?"create":"config")+" Netbird binPath= \""+image.Replace("\"","\\\"")+"\" start= "+(start==4?"disabled":start==3?"demand":"auto");
        if(Run(Path.Combine(Environment.SystemDirectory,"sc.exe"),cmd)!=0)throw new InvalidOperationException("Windows could not update NetBird.");
    }
    static int Apply(string source,string sid)
    {
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return 5;
        CheckSource(source);
        string expected=Image(sid);
        int start;
        string original=Registration(source,expected,out start);
        if(original!=null && State()!=ServiceControllerStatus.Stopped)return 11;
        SecureArea();
        StageProtected(Staged(source),Agent,Current);
        StageProtected(Path.Combine(source,"wintun.dll"),Path.Combine(Root,"wintun.dll"),Tun);
        SecureArea();
        // Keep the old registration for recovery. No credentials or peer
        // details are copied. This dedicated profile starts disconnected.
        var record=Path.Combine(Root,@"State\previous-service.txt");
        if(!File.Exists(record))
            File.WriteAllText(record,start+Environment.NewLine+(original??""),Encoding.UTF8);
        // Register the exact same named pipe, account and isolated profile
        // on a fresh machine. The CLI installer can otherwise reorder or
        // omit these flags and fall back to the global NetBird profile.
        Configure(expected,2,original==null);
        try
        {
            int after;
            if(Registration(source,expected,out after)!=expected || after!=2)throw new InvalidOperationException();
            using(var service=new ServiceController("Netbird"))
            {
                if(service.Status!=ServiceControllerStatus.Running)service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(20));
                Thread.Sleep(2100);
                service.Refresh();
                if(service.Status!=ServiceControllerStatus.Running)throw new InvalidOperationException();
            }
            return 0;
        }
        catch
        {
            if(original!=null && State()==ServiceControllerStatus.Stopped)Configure(original,start);
            return 14;
        }
    }

    // Called as the logged-in user after the service is ready. This is the
    // only write near the game and only changes a known 3.0.5 CLI binary.
    static void UpdateClient(string source)
    {
        string path=Client(source);
        string old=Hash(path);
        if(old==Current)return;
        if(old!="" && old!=Old)throw new InvalidDataException();
        var copy=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.Copy(Staged(source),copy);
        try
        {
            Match(copy,Current);
            if(old=="")File.Move(copy,path);
            else
            {
                Match(path,Old);
                string previous=path+".previous-"+Guid.NewGuid().ToString("N");
                File.Replace(copy,path,previous);
                Match(previous,Old);
            }
            Match(path,Current);
        }
        finally { if(File.Exists(copy))File.Delete(copy); }
    }
    static int Probe(string source)
    {
        // A running service alone doesn't mean this Windows user can reach
        // its pipe. Read only the version. Never persist status or peer data.
        var info=new ProcessStartInfo(Client(source),"status --json"){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        using(var proc=Process.Start(info))
        {
            var output=proc.StandardOutput.ReadToEndAsync();
            proc.BeginErrorReadLine();
            if(!proc.WaitForExit(10000)) { try {proc.Kill();} catch {} return 21; }
            if(proc.ExitCode!=0)return 21;
            return System.Text.RegularExpressions.Regex.IsMatch(output.Result,
                @"""daemonVersion""\s*:\s*""0\.85\.1""")?0:21;
        }
    }
    // Never ask the player to repair a running service if that repair cannot
    // proceed safely. In particular don't move a live legacy VPN to a different
    // profile, even when a verified update is present on disk.
    internal static int RunningResult(bool managed,bool legacyTcp,bool currentClient,int probe)
    {
        if(!managed && (legacyTcp || !currentClient || probe!=0))return 22;
        if(!currentClient)return 12;
        return probe;
    }

    static int CheckOrRepair(bool repair)
    {
        var source=Source;
        CheckSource(source);
        var sid=WindowsIdentity.GetCurrent().User.Value;
        int start;
        string expected=Image(sid);
        string original=Registration(source,expected,out start);
        if(original!=null && State()==ServiceControllerStatus.Running)
        {
            bool managed=String.Equals(original,expected,StringComparison.OrdinalIgnoreCase);
            bool tcp=original.IndexOf("tcp://",StringComparison.OrdinalIgnoreCase)>=0;
            if(managed)Match(Agent,Current);
            bool current=Hash(Client(source))==Current;
            int decision=RunningResult(managed,tcp,current,current && !tcp?Probe(source):21);
            if(decision==12 && repair)
            {
                UpdateClient(source);
                return Probe(source);
            }
            return decision;
        }
        if(original!=null && State()!=ServiceControllerStatus.Stopped)return 11;
        if(!repair)return 10;
        foreach(var name in new[]{"SubnauticaZero","Subnautica.Multiplayer","BZCoopLauncher"})
            if(Process.GetProcessesByName(name).Length!=0)return 11;
        var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--apply "+Quoted(source)+" "+sid) {
            Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Environment.SystemDirectory
        };
        using(var child=Process.Start(info))
        {
            child.WaitForExit();
            if(child.ExitCode!=0)return child.ExitCode;
        }
        if(State()!=ServiceControllerStatus.Running)return 14;
        Match(Agent,Current);
        UpdateClient(source);
        return Probe(source);
    }
    internal static int Command(string[] args)
    {
        try
        {
            if(args.Length==3 && args[0]=="--apply")return Apply(args[1],args[2]);
            if(args.Length==1 && (args[0]=="--check" || args[0]=="--repair"))return CheckOrRepair(args[0]=="--repair");
            return 2;
        }
        catch(Win32Exception w){return w.NativeErrorCode==1223?1223:15;}
        catch(InvalidOperationException){return 16;}
        catch(UnauthorizedAccessException){return 17;}
        catch(InvalidDataException){return 18;}
        catch(IOException){return 19;}
        catch{return 20;}
    }
}
