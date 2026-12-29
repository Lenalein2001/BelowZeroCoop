using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace BelowZeroMods;

// Local, one-use handoff across a normal game exit. Never store an invite,
// address, executable path or arbitrary arguments. The restarted client must
// negotiate the same Steam session again with the same account and profile.
internal sealed class SteamReturn
{
    internal const string Request="Rejoin.request", Ack="Rejoin.ack", Ready="Rejoin.ready";
    private const long Lifetime=TimeSpan.TicksPerMinute*5;
    internal readonly SteamTarget Target;
    internal readonly ulong Self;
    internal readonly string Digest;
    internal readonly string Update;
    private readonly long issued;

    internal SteamReturn(ulong self, SteamTarget target, string digest, long now,string update=null)
    { Self=self; Target=target; Digest=digest; issued=now; Update=update; }

    internal string Encode() => string.Join("|", "BZ1", issued.ToString(CultureInfo.InvariantCulture),
        Self.ToString(CultureInfo.InvariantCulture),Target.Argument,Digest)+(Update==null?"":"|"+Update);

    internal static SteamReturn Parse(string text,long now)
    {
        if(string.IsNullOrEmpty(text) || text.Length>256) return null;
        var fields=text.Split('|');
        if((fields.Length!=5 && fields.Length!=6) || fields[0]!="BZ1" ||
           (fields.Length==6 && !Regex.IsMatch(fields[5],@"\A[A-F0-9]{64}\z")) ||
           !long.TryParse(fields[1],NumberStyles.None,CultureInfo.InvariantCulture,out long time) ||
           time<=0 || time>now || now-time>=Lifetime ||
           !ulong.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out ulong self) ||
           self<=76561197960265728UL || self>76561197960265728UL+uint.MaxValue ||
           !SteamTarget.Parse(fields[3],out var target) || target.Account==self ||
           !Regex.IsMatch(fields[4],@"\A[A-F0-9]{64}\z")) return null;
        var plan=new SteamReturn(self,target,fields[4],time,fields.Length==6?fields[5]:null);
        return plan.Encode()==text ? plan : null;
    }

    internal bool Matches(ulong account,string active,long now) =>
        account==Self && Digest==active && Parse(Encode(),now)!=null;

    internal bool Matches(ulong account,SteamTarget accepted,string active,long now) =>
        Target.Account==accepted.Account && Target.Session==accepted.Session && Matches(account,active,now);

    private static string PathFor(string root,string stage)
    {
        if(stage!=Request && stage!=Ready && stage!=Ack) throw new ArgumentException("Unknown rejoin step.");
        string file=Path.Combine(root,"Sync",stage);
        ModSet.Plain(file);
        return file;
    }

    internal static void Clear(string root,string stage)
    {
        string path=PathFor(root,stage);
        if(File.Exists(path)) File.Delete(path);
    }

    internal void Write(string root,string stage)
    {
        if(Parse(Encode(),DateTime.UtcNow.Ticks)==null) throw new IOException("The join request expired. Choose Join Game in Steam.");
        ModSet.Write(PathFor(root,stage),Encoding.ASCII.GetBytes(Encode()));
    }

    internal static SteamReturn Take(string root,string stage) => Read(root,stage,true);
    internal static SteamReturn PeekRequest(string root) => Read(root,Request,false);

    private static SteamReturn Read(string root,string stage,bool consume)
    {
        string path=PathFor(root,stage);
        if(!File.Exists(path)) return null;
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None,256,
            consume ? FileOptions.DeleteOnClose : FileOptions.None);
        if(stream.Length==0 || stream.Length>256) return null;
        using var reader=new BinaryReader(stream);
        return Parse(Encoding.ASCII.GetString(reader.ReadBytes((int)stream.Length)),DateTime.UtcNow.Ticks);
    }

    internal static string Launcher(string root) => LauncherRelease.FileFor(root,LauncherRelease.Current);

    internal bool PendingMatches(string root)
    {
        if(Update==null)return GuestOffer.ReadPointer(root,"SteamPending.txt")==Digest;
        if(File.Exists(Path.Combine(root,"Sync","Pending.bin")))return false;
        var pending=LauncherRelease.Pending(root,out _);
        return pending!=null && pending.Version>LauncherRelease.Current && pending.Digest==Update;
    }

    internal bool UpdateInstalled(string root) => Update!=null &&
        !File.Exists(Path.Combine(root,"Sync","Pending.bin")) &&
        LauncherRelease.Inspect(LauncherRelease.Local(root))?.Digest==Update;

    internal static FileStream OpenLauncher(string root)
    {
        var path=Launcher(root);
        ModSet.Plain(path);
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try
        {
            using var sha=System.Security.Cryptography.SHA256.Create();
            if(file.Length==0 || file.Length>32*1024*1024 ||
               !ModSet.Approved(root,"Launcher.sha256",ModSet.Hex(sha.ComputeHash(file))))
                throw new IOException("Open your original Below Zero Co-op launcher to set up rejoining.");
            file.Position=0;
            return file;
        }
        catch {file.Dispose();throw;}
    }
}
