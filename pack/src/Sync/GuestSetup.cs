using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace BelowZeroMods;

// Runs only from the portable, user-opened helper. No remote script,
// installer, preloader or game is ever launched by setup.
internal static partial class GuestSetup
{
    private static readonly Dictionary<string,string> Previous=new()
    {
        ["13535A782515B6D27848BEA12033A7B32FA21AAAF8F3C83F7CDB342D4033B7B9"]="0.1.0",
        ["0987ED22D1238768E03E0BEEF06F05238601F09EE357651BFFE62B1D07E9B697"]="0.2.0",
        ["12E06A5C03D0DC43FD2C86447EE91AEC659228CFBE6144686ED93A3201C2093B"]="0.3.0",
        ["D39DE9ACBC58F13A6E9478388048F7ED52596CB08C6157F6A89BC416972B9D50"]="0.4.0",
        ["F3D56FCE429DAEDA40A75206B0E42432A729B01EEE9FE865DC268E6D4B0CB9A3"]="0.5.0",
        ["9BF21E6F26F468D1208CF14A1EF5FD999F08BD07585450D31102FC7314EFCFD7"]="0.6.0",
        ["B00F53044EEED067684692492801F40BE004CB9B1D02DD5D616FFE1D1ADBD0AA"]="0.6.1",
        ["A75AF51757BCA2930F791EB7C6A19676F184ED652F4CE16027E69929C461DC81"]="0.7.0",
        ["FD943B72E2C9A7CDE620BD33D8D9247BC1EB5D58D87AA62A97D311025AD977BF"]="0.8.0",
        ["366D3C4C3A24AF8E6F7FE84D72E2DE8B873772CB1207DA8ECFC6E3B588AFA485"]="0.9.0",
        ["03605A3A00CE9281EA04C772D0806D73C36B37E1672A73A446004F9B95ED8994"]="0.10.0",
        ["3665E0AB871B3CE99251D398CDD7A77F3A62839916E65FAEB8D98D0B585571AE"]="0.11.0",
        ["B07A73A48770B70D6B45B34ECB9A3BFE2D55DC9A5B5350B3F33072E096FEDF91"]="0.12.0",
        ["CD3441EE0B9E67AC9BF8FD335B7C04A1D877E51176AD5B84946A73F453F3A276"]="0.13.0",
        ["8C088B237810CF8AAA1DDEE7ACEBA06B666CDECD3FDDEAFEF12DF8F3B907C9F2"]="0.14.0-D9B0B216",
        ["C345D3AB7F2AFA40F29A2A510558EBDCEFB9D35AC6A3774781C2E8F6412D18F9"]="0.14.0-862BB11E",
        ["324F1DB2820C802C91B55E3CDA8D5FB29FBBFDF7D2992748AC719677AACAB342"]="0.14.0-BD13E5AF"
    };

    private static readonly string[] Tools={
        "Open-BZMP.ps1","Switch-BZ.ps1","Open BZ MP.cmd","Check BZ Mods.cmd","Use Local BZ Mods.cmd",
        "Share BZ Mods.cmd","Stop Sharing BZ Mods.cmd","BZ Coop.cmd","BZ Solo.cmd","README.md","BZCoopLauncher.exe"
    };
    private static string Game(bool interactive=true)
    {
        var steam=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
        if(!string.IsNullOrEmpty(steam))
        {
            var path=Path.Combine(steam,"steamapps","libraryfolders.vdf");
            if(File.Exists(path))
            {
                var games=Regex.Matches(File.ReadAllText(path),"(?im)^\\s*\"path\"\\s+\"([^\"]+)\"")
                    .Cast<Match>().Select(m=>Path.GetFullPath(Path.Combine(m.Groups[1].Value.Replace(@"\\",@"\"),
                        "steamapps","common","SubnauticaZero"))).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(p=>File.Exists(Path.Combine(p,"SubnauticaZero.exe"))).ToArray();
                if(games.Length==1) return games[0];
            }
        }
        if(!interactive) throw new IOException("Choose your SubnauticaZero folder in your Steam library.");
        Console.WriteLine("Enter your Steam SubnauticaZero folder.");
        return Path.GetFullPath((Console.ReadLine()??"").Trim().Trim('"'));
    }

    private static void CheckInstallation(string game)
    {
        foreach(var file in new[]{"Subnautica.Loader.dll","Dependencies/Subnautica.API.dll",
            "Dependencies/Subnautica.Server.dll","Dependencies/Subnautica.Network.dll",
            "Plugins/Subnautica.Client.dll","Plugins/Subnautica.Events.dll"})
        {
            string path=Path.Combine(GuestBundle.MpDir,file);
            ModSet.Plain(path);
            if(!File.Exists(path) || AssemblyName.GetAssemblyName(path).Version!=new Version(3,0,5,0))
                throw new IOException("Install BZ Multiplayer 3.0.5 before joining.");
        }
        const string mp="A29D5B635B1CA78C2923295713909173F2BEE41C2E630FB6BC13DC889A75A153";
        const string steam="8893317746763226CF8F3976C73E8905FF52C0EA2A9D9AE09FB29FEF1B9DD93A";
        string Hash(string path) => ModSet.Hex(ModSet.Hash(GuestBundle.ReadFile(path,32*1024*1024)));
        string current=Hash(Path.Combine(game,"SubnauticaZero_Data","Managed","Assembly-CSharp.dll"));
        if((current!=mp && current!=steam) || Hash(Path.Combine(GuestBundle.MpDir,"Core","Assembly-CSharp.dll"))!=mp)
            throw new InvalidDataException("This pack needs Below Zero build 20245197 and the original BZ MP 3.0.5 files.");
    }

    private static byte[] ReadCode()
    {
        Console.WriteLine("Paste the 64-character setup code from your host. Only use a code from someone you trust.");
        return ParseCode(Console.ReadLine()?.Trim());
    }

    private static byte[] ParseCode(string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if(!Regex.IsMatch(text,@"\A[0-9A-Fa-f]{64}\z")) throw new InvalidDataException("Copy the full setup code from Share BZ Mods.");
        return Enumerable.Range(0,32).Select(i=>Convert.ToByte(text.Substring(i*2,2),16)).ToArray();
    }

    internal static int Join(string storage,string game)
    {
        Console.WriteLine("Below Zero guest setup for BZ Multiplayer 3.0.5");
        game??=Game();
        CheckInstallation(game);
        string sync=Path.Combine(storage,"Sync");
        if(File.Exists(Path.Combine(sync,"Pending.bin")))
            throw new IOException("A previous download is waiting. Review it with Open BZ MP or choose Use Local BZ Mods first.");
        var file=Path.Combine(Path.GetDirectoryName(GuestBundle.Executable),"Host.bzpack");
        bool offline=File.Exists(file);
        string address=null;
        if (!offline)
        {
            Console.WriteLine("Enter the host's address, with a port if needed. The default is UDP 666.");
            Console.WriteLine("If you use an in-game invite code, ask the host for BZ Guest.zip instead.");
            address=Console.ReadLine()?.Trim();
            if(string.IsNullOrEmpty(address)) return 1;
        }
        GuestOffer offer;
        if (offline) offer=new GuestOffer(GuestBundle.ReadFile(file,GuestOffer.Limit));
        else
        {
            byte[] expected=ReadCode();
            if(expected==null) return 1;
            offer=new GuestOffer(GuestTransfer.Receive(GuestBundle.MpDir,address,expected));
            MatchCode(expected,offer);
        }
        var pack=new GuestBundle(offer);
        bool standard=offline && pack.IsStandard();
        if(offline && !standard)
        {
            Console.WriteLine("This pack includes custom files. Verify it with the host first.");
            var expected=ReadCode();
            if(expected==null) return 1;
            MatchCode(expected,offer);
        }
        Console.WriteLine("Verified the base pack. Setup will add the co-op plugin and prepare private BepInEx libraries.");
        if(pack.Nautilus) Console.WriteLine("Nautilus BZ pre.57");
        if(pack.Map) Console.WriteLine(GuestBundle.MapCredit);
        Program.Show(pack.Profile);
        Console.WriteLine("Missing libraries and artwork come from their publishers on GitHub.");
        string receipt=Path.Combine("GuestApproved",offer.Digest+".txt");
        if (!ModSet.Approved(storage,receipt,offer.Digest))
        {
            Console.WriteLine("These mods run code when you open BZ. Trust and install this set?");
            if(standard)
            {
                Console.WriteLine("All files match the standard pack. Type install to continue or press Enter to cancel.");
                Console.WriteLine("You can also paste a host setup code to check it first.");
                string answer=Console.ReadLine()?.Trim();
                if (string.IsNullOrEmpty(answer)) return 1;
                if (!string.Equals(answer,"install",StringComparison.OrdinalIgnoreCase))
                {
                    MatchCode(ParseCode(answer),offer);
                    if(!Program.Confirm("trust",offer.Digest)) return 1;
                }
            }
            else if(!Program.Confirm("trust",offer.Digest)) return 1;
        }
        var previous=ReadPrevious(pack.Core);
        if(pack.Profile.RequiresPistol) ArtworkDownload.Ensure(storage,game);
        string runtimeId=PrepareRuntime(pack,storage,game);
        pack.Profile.PrepareFiles(storage,game);
        var home=Directory.GetParent(storage).FullName;
        string toolDir=PrepareTools(home);
        Program.CheckClosed();
        if(previous!=null && !previous.SequenceEqual(pack.Core))
            GuestBundle.PutOnce(Path.Combine(home,"Backups",Previous[ModSet.Hex(ModSet.Hash(previous))],GuestBundle.PluginName),previous);
        using(var tx=new Activation())
        {
            // Activation only switches verified, local data. Refuse concurrent changes.
            tx.Set(GuestBundle.Plugin,pack.Core,previous);
            tx.Pointer(Path.Combine(sync,"GuestRuntime.txt"),runtimeId);
            tx.Pointer(Path.Combine(sync,"Approved",pack.Profile.Digest+".txt"),pack.Profile.Digest);
            tx.Pointer(Path.Combine(sync,receipt),offer.Digest);
            tx.Pointer(Path.Combine(sync,"Current.txt"),pack.Profile.Digest);
            if(ModSet.Inspect(storage,ModSet.Active(storage),out _)?.Digest!=pack.Profile.Digest)
                throw new IOException("The selected profile changed during installation.");
            GuestLibraries.Verify(GuestOffer.Runtime(storage,game),pack.Nautilus);
            tx.Commit();
        }
        Console.WriteLine("Guest setup complete. The game is still closed.");
        Console.WriteLine("For first-time BZ MP network setup, run "+Path.Combine(toolDir,"Open BZ MP.cmd")+" and select Play.");
        Console.WriteLine("If BZ MP already works, run "+Path.Combine(toolDir,"BZ Coop.cmd")+" once.");
        Console.WriteLine("Then choose Join Game on your friend's Steam profile.");
        return 0;
    }

    private static void MatchCode(byte[] expected,GuestOffer offer)
    {
        if (!expected.SequenceEqual(offer.Id)) throw new InvalidDataException("The guest pack doesn't match the host's setup code.");
    }

    private static byte[] ReadPrevious(byte[] core)
    {
        ModSet.Plain(GuestBundle.Plugin);
        if(!File.Exists(GuestBundle.Plugin)) return null;
        var existing=GuestBundle.ReadFile(GuestBundle.Plugin,4*1024*1024);
        if(!existing.SequenceEqual(core) && !Previous.ContainsKey(ModSet.Hex(ModSet.Hash(existing))))
            throw new IOException("An unrecognized co-op plugin is installed. Back it up and check its version first.");
        return existing;
    }

    private static string PrepareTools(string home,byte[] helper=null,Activation repair=null)
    {
        string dir=Path.Combine(home,helper==null?"Guest":"Shared",typeof(GuestSetup).Assembly.GetName().Version.ToString(3));
        void Install(string name,byte[] bytes)
        {
            string path=Path.Combine(dir,name);
            if(repair==null) GuestBundle.PutOnce(path,bytes);
            else repair.Tool(path,bytes);
        }
        foreach(var name in Tools) Install(name,GuestBundle.Resource("Guest."+name));
        Install("BZModSync.exe",helper??GuestBundle.ReadFile(GuestBundle.Executable,4*1024*1024));
        return dir;
    }

    private static string PrepareRuntime(GuestBundle pack,string storage,string game)
    {
        var runtimeId=GuestOffer.RuntimeId(pack.Map,pack.Nautilus);
        var path=Path.Combine(storage,"Sync","Runtime",runtimeId);
        ModSet.Plain(path);
        bool repair=false;
        if(Directory.Exists(path))
        {
            try
            {
                GuestLibraries.Verify(path,pack.Nautilus);
                if(pack.Map) GuestOffer.VerifyMap(path);
                return runtimeId;
            }
            catch(Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException || e is InvalidDataException)
            {
                // Rebuild only this cache. Preserve the previous files for recovery.
                repair=true;
            }
        }
        Console.WriteLine("Preparing the co-op libraries...");
        string stage=Path.Combine(Path.GetDirectoryName(path),"new-"+Guid.NewGuid().ToString("N"));
        ModSet.Plain(stage);
        Directory.CreateDirectory(stage);
        var created=new List<string>();
        try
        {
            GuestLibraries.Prepare(stage,game,pack.Nautilus,repair?path:null);
            foreach(var pair in pack.Maps)
            {
                var dest=Path.Combine(stage,"plugins","SubnauticaMap_BZ",pair.Key);
                created.Add(dest);
                GuestBundle.PutOnce(dest,pair.Value);
            }
            if(pack.Map)
            {
                GuestOffer.VerifyMap(stage);
                string notice=Path.Combine(stage,"Map-CREDITS.txt");
                created.Add(notice);
                GuestBundle.PutOnce(notice,Encoding.UTF8.GetBytes(GuestBundle.MapCredit));
            }
            // A suffix on the full digest can put nested map files over MAX_PATH.
            Program.CheckClosed();
            string saved=Path.Combine(Path.GetDirectoryName(path),"previous-"+Guid.NewGuid().ToString("N"));
            if(repair)
            {
                ModSet.Plain(path);
                Directory.Move(path,saved);
            }
            try { Directory.Move(stage,path); }
            catch { if(repair) Directory.Move(saved,path); throw; }
        }
        finally
        {
            // Never recurse into an unknown or linked tree on failure.
            if (Directory.Exists(stage))
            {
                created.AddRange(new[]{"core/BepInEx.dll","core/Mono.Cecil.dll","core/MonoMod.Utils.dll","plugins/Nautilus/Nautilus.dll"}
                    .Select(f=>Path.Combine(stage,f)));
                foreach(var f in created) { ModSet.Plain(f); if(File.Exists(f)) File.Delete(f); }
                foreach(var sub in new[]{"plugins/SubnauticaMap_BZ/maps/default","plugins/SubnauticaMap_BZ/maps",
                    "plugins/SubnauticaMap_BZ","plugins/Nautilus","plugins","core",""})
                {
                    var dir=Path.Combine(stage,sub);
                    ModSet.Plain(dir);
                    if(Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                }
            }
        }
        GuestLibraries.Verify(path,pack.Nautilus);
        if(pack.Map) GuestOffer.VerifyMap(path);
        return runtimeId;
    }

    private sealed partial class Activation : IDisposable
    {
        private readonly Stack<Action> undo=new();
        internal void RemovePointer(string path,string expected)
        {
            if(expected==null) return;
            var bytes=Encoding.ASCII.GetBytes(expected);
            if(!GuestBundle.ReadFile(path,64).SequenceEqual(bytes)) throw new IOException("The profile changed during setup.");
            File.Delete(path);
            undo.Push(()=>GuestBundle.PutOnce(path,bytes));
        }
        internal void Pointer(string path,string digest)
        {
            ModSet.Plain(path);
            Set(path,Encoding.ASCII.GetBytes(digest),File.Exists(path)?GuestBundle.ReadFile(path,64):null);
        }
        internal void Set(string path,byte[] next,byte[] previous)
        {
            ModSet.Plain(path);
            if(previous==null ? File.Exists(path) : previous.Length==0 ? !File.Exists(path) || new FileInfo(path).Length!=0 :
               !GuestBundle.ReadFile(path,previous.Length).SequenceEqual(previous))
                throw new IOException("A file changed during setup. Try again.");
            if(previous!=null && next.SequenceEqual(previous)) return;
            if(previous==null) GuestBundle.PutOnce(path,next);
            else ModSet.Write(path,next);
            undo.Push(()=>{
                if(!GuestBundle.ReadFile(path,next.Length).SequenceEqual(next)) throw new IOException("Another program changed "+path);
                if(previous==null) File.Delete(path);
                else ModSet.Write(path,previous);
            });
        }
        internal void Commit() => undo.Clear();
        public void Dispose()
        {
            while(undo.Count>0)
                try { undo.Pop()(); }
                catch(Exception e) { Console.Error.WriteLine("Couldn't restore a file. "+e.Message); }
        }
    }
}
