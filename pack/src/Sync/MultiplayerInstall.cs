using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Pin=BelowZeroMods.MultiplayerRelease.Pin;

namespace BelowZeroMods;

internal static partial class GuestSetup
{
    // BZ MP is supplied only by the publisher. This code runs before any
    // multiplayer assembly is loaded and never executes a downloaded helper.
    private sealed class MultiplayerInstall
    {
        private const int MaxExisting=96*1024*1024;
        private const string Release=MultiplayerRelease.Version;
        private readonly string game, mp, app, home, live, backup;
        private readonly Action<string> progress;
        private readonly bool readOnly;
        private readonly List<Replacement> changes=new();
        private string notice;
        private bool checkedFeed;
        private string Stamp=>Path.Combine(home,"Shared","BZMP-"+Release+".checked");

        private sealed class Replacement
        {
            internal string Target, BackupName, Original;
            internal Pin File;
            internal byte[] Data;
        }

        internal MultiplayerInstall(string game,bool check,Action<string> progress)
        {
            this.game=game;
            readOnly=check;
            this.progress=progress;
            mp=GuestBundle.MpDir;
            app=Path.Combine(Directory.GetParent(mp).FullName,"App");
            home=Directory.GetParent(Storage).FullName;
            live=Path.Combine(game,@"SubnauticaZero_Data\Managed\Assembly-CSharp.dll");
            backup=Path.Combine(home,"Backups","BZMP",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)
                +"-"+Guid.NewGuid().ToString("N").Substring(0,8));
        }

        private static string Digest(string path)
        {
            ModSet.Plain(path);
            if(Directory.Exists(path))throw new IOException("A folder is in the way of "+Path.GetFileName(path)+".");
            if(!File.Exists(path))return null;
            using var stream=File.OpenRead(path);
            if(stream.Length>MaxExisting)throw new IOException("Check the unexpected file "+Path.GetFileName(path)+".");
            using var sha=System.Security.Cryptography.SHA256.Create();
            return ModSet.Hex(sha.ComputeHash(stream));
        }

        private static byte[] PreviousBytes(string path,string expected)
        {
            if(expected==null)return null;
            ModSet.Plain(path);
            using var input=File.OpenRead(path);
            if(input.Length>MaxExisting)throw new IOException("A multiplayer file changed during setup.");
            using var reader=new BinaryReader(input);
            var data=reader.ReadBytes((int)input.Length);
            if(ModSet.Hex(ModSet.Hash(data))!=expected)throw new IOException("A multiplayer file changed. Check setup again.");
            return data;
        }

        private static Version InstalledVersion(string path)
        {
            if(!File.Exists(path))return null;
            try
            {
                var name=AssemblyName.GetAssemblyName(path);
                if(name.Name==Path.GetFileNameWithoutExtension(path))return name.Version;
            }
            catch(BadImageFormatException) { }
            catch(FileLoadException) { }
            return null;
        }

        private static void GuardVersion(Version installed)
        {
            if(installed!=null && installed>new Version(3,0,5,0))
                throw new IOException("A newer BZ MP version is installed. Get a compatible Below Zero Co-op launcher. Your files were left in place.");
        }

        private void ValidateGame(out bool oldActive)
        {
            string root=Directory.GetParent(game)?.Parent?.FullName;
            if(root==null || !string.Equals(Path.GetFileName(game),"SubnauticaZero",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose your SubnauticaZero folder in your Steam library.");
            var exe=Path.Combine(game,"SubnauticaZero.exe");
            ModSet.Plain(exe);
            if(!File.Exists(exe) || new FileInfo(exe).Length==0)
                throw new IOException("Couldn't find SubnauticaZero.exe. Choose your game folder or verify Below Zero in Steam.");
            var acf=Path.Combine(root,"appmanifest_848450.acf");
            ModSet.Plain(acf);
            if(!File.Exists(acf) || new FileInfo(acf).Length>1024*1024)
                throw new IOException("Check the Below Zero installation in Steam.");
            var text=File.ReadAllText(acf);
            if(!Regex.IsMatch(text,"(?m)^\\s*\"buildid\"\\s+\"20245197\"\\s*$") ||
               !Regex.IsMatch(text,"(?m)^\\s*\"installdir\"\\s+\"SubnauticaZero\"\\s*$"))
                throw new IOException("This launcher needs Below Zero Steam build 20245197. Check the game version in Steam.");
            string current=Digest(live);
            oldActive=current==MultiplayerRelease.OldAssembly;
            if(!oldActive && current!=MultiplayerRelease.SteamAssembly && current!=MultiplayerRelease.Core.Hash)
            {
                // Older active builds must match a prior BZ MP installation.
                // Never mistake an unrelated modified game DLL for a solo backup.
                var loader=Path.Combine(mp,"Subnautica.Loader.dll");
                var api=Path.Combine(mp,"Dependencies","Subnautica.API.dll");
                ModSet.Plain(loader); ModSet.Plain(api);
                var version=InstalledVersion(loader);
                GuardVersion(version);
                oldActive=current!=null && version!=null && version<new Version(3,0,5,0) &&
                    version==InstalledVersion(api) && current==Digest(Path.Combine(mp,MultiplayerRelease.Core.Path));
                if(!oldActive)throw new IOException("Below Zero's game assembly has changed. Check your mods or verify the game in Steam.");
            }
        }

        private static byte[] Fetch(string address,int limit)
        {
            for(int attempt=0;;attempt++)
            {
                try
                {
                    var request=WebRequest.CreateHttp(address);
                    request.UserAgent="BelowZeroCoop/0.14.0 (Windows; BZ Multiplayer 3.0.5)";
                    request.AllowAutoRedirect=false;
                    request.AutomaticDecompression=DecompressionMethods.None;
                    request.Timeout=15000;
                    request.ReadWriteTimeout=20000;
                    using var timer=new Timer(_=>request.Abort(),null,limit<MultiplayerRelease.MaxReply*2?30000:180000,Timeout.Infinite);
                    using var response=(HttpWebResponse)request.GetResponse();
                    if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>limit)
                        throw new InvalidDataException("Unexpected file size or redirect from the BZ MP publisher.");
                    using var stream=response.GetResponseStream();
                    if(limit==MultiplayerRelease.MaxReply) return MultiplayerRelease.ReadBounded(stream,limit);
                    var data=new byte[limit];
                    for(int offset=0;offset<data.Length;)
                    {
                        int n=stream.Read(data,offset,data.Length-offset);
                        if(n==0)throw new EndOfStreamException("The BZ MP download was interrupted.");
                        offset+=n;
                    }
                    if(stream.ReadByte()!=-1)throw new InvalidDataException("Unexpected BZ MP file size.");
                    return data;
                }
                catch(WebException error)
                {
                    using var response=error.Response as HttpWebResponse;
                    if(attempt!=0 || response!=null && (int)response.StatusCode<500)throw;
                }
                catch(IOException) when(attempt==0) { }
                Thread.Sleep(500);
            }
        }

        private bool CurrentCache(string file)
        {
            ModSet.Plain(file);
            if(!File.Exists(file) || new FileInfo(file).Length>2*MultiplayerRelease.MaxReply)return false;
            byte[] data;
            try { data=Convert.FromBase64String(File.ReadAllText(file)); }
            catch(FormatException){return false;}
            bool valid=MultiplayerRelease.Compatible(data,out var version);
            GuardVersion(version);
            return valid;
        }

        private void Manifest(bool needsFiles)
        {
            string cache=Path.Combine(app,"Api.json");
            bool current=CurrentCache(cache);
            if(readOnly)
            {
                if(!current)throw new IOException("Open Below Zero Co-op to restore BZ MP's startup information.");
                return;
            }
            ModSet.Plain(Stamp);
            var age=DateTime.UtcNow-File.GetLastWriteTimeUtc(Stamp);
            if(!needsFiles && current && age>=TimeSpan.Zero && age<TimeSpan.FromHours(12))return;
            progress?.Invoke("Checking for BZ MP updates…");
            byte[] data;
            try
            {
                data=MultiplayerRelease.Decode(Fetch(MultiplayerRelease.PublicInfo,MultiplayerRelease.MaxReply));
                if(!MultiplayerRelease.Compatible(data,out var remote))
                {
                    string message=remote!=null && remote>new Version(Release)
                        ? "BZ MP "+remote+" needs a newer co-op launcher.": "The publisher's BZ MP files have changed.";
                    if(!needsFiles && current) {notice=message+" Keeping the verified version.";return;}
                    throw new InvalidDataException(message+" Update Below Zero Co-op before installing.");
                }
            }
            catch(Exception e) when(e is IOException || e is WebException || e is FormatException ||
                e is InvalidDataException || e is ArgumentException || e is ObjectDisposedException)
            {
                if(current && !needsFiles)
                { notice="Couldn't check for updates. Using your verified BZ MP installation.";return; }
                if(e is InvalidDataException)throw;
                throw new IOException("Couldn't check BZ MP with the publisher. Check your connection and try again.",e);
            }
            checkedFeed=true;
            // Keep an existing compatible cache, including personal language
            // and supporter preferences. Never read or transmit supporter keys.
            if(!current)
                changes.Add(new Replacement{Target=cache,BackupName="App/Api.json",Original=Digest(cache),
                    Data=Encoding.ASCII.GetBytes(Convert.ToBase64String(data))});
        }

        private bool Queue(Pin file,string root,string name,string path=null)
        {
            string target=path??Path.Combine(root,file.Path.Replace('/','\\'));
            string before=Digest(target);
            if(before==file.Hash)return false;
            if(file.Path.StartsWith("Plugins/Subnautica.",StringComparison.Ordinal) ||
               file.Path.StartsWith("Dependencies/Subnautica.",StringComparison.Ordinal) ||
               file.Path=="Subnautica.Loader.dll")GuardVersion(InstalledVersion(target));
            if(readOnly)throw new IOException("Open Below Zero Co-op to install or repair "+Path.GetFileName(target)+".");
            changes.Add(new Replacement{File=file,Target=target,BackupName=name,Original=before});
            return true;
        }

        private void QueueAppFiles()
        {
            string language=CultureInfo.CurrentCulture.Name;
            string key=Path.Combine(mp,@"Core\language.key");
            ModSet.Plain(key);
            if(File.Exists(key) && new FileInfo(key).Length<=64)language=File.ReadAllText(key).Trim();
            foreach(var file in MultiplayerRelease.Languages)
            {
                string code=Path.GetFileNameWithoutExtension(file.Path);
                if(code=="en-US" || string.Equals(code,language,StringComparison.OrdinalIgnoreCase))
                    Queue(file,app,"App/"+file.Path);
            }
            Queue(MultiplayerRelease.Credits,app,"App/credits.json");
        }

        private byte[] LocalCopy(Pin pin)
        {
            // A second copy may already be available from a prior setup.
            if(pin==MultiplayerRelease.NetBird || pin==MultiplayerRelease.Core)
            {
                var candidates=pin==MultiplayerRelease.NetBird
                    ? new[]{Path.Combine(mp,pin.Path),Path.Combine(mp,@"Core\NetBird\netbird.exe")}
                    : new[]{Path.Combine(mp,pin.Path),live};
                foreach(string file in candidates)
                    if(Digest(file)==pin.Hash)return PreviousBytes(file,pin.Hash);
            }
            return null;
        }

        private byte[] Obtain(Pin pin)
        {
            byte[] data;
            try { data=Fetch(pin.Source,pin.Size); }
            catch(Exception e) when(e is IOException || e is WebException || e is InvalidDataException || e is ObjectDisposedException)
            { throw new IOException("Couldn't download "+Path.GetFileName(pin.Path)+" for BZ MP. Check your connection and try again.",e); }
            if(data.Length!=pin.Size || ModSet.Hex(ModSet.Hash(data))!=pin.Hash)
                throw new InvalidDataException("The publisher's copy of "+Path.GetFileName(pin.Path)+
                    " doesn't match BZ MP "+Release+". Check for a newer co-op launcher.");
            return data;
        }

        private void Download()
        {
            var groups=changes.Where(c=>c.File!=null && c.Data==null).GroupBy(c=>c.File).ToArray();
            if(groups.Length==0)return;
            int done=0;
            void Update(string file) => progress?.Invoke("Preparing BZ MP "+Release+" ("+done+" of "+groups.Length+")   "+file);
            Update("Downloading verified files…");
            try
            {
                Parallel.ForEach(groups,new ParallelOptions{MaxDegreeOfParallelism=3},group=>
                {
                    byte[] data=Obtain(group.Key);
                    foreach(var item in group)item.Data=data;
                    lock(groups){done++;Update(Path.GetFileName(group.Key.Path));}
                });
            }
            catch(AggregateException e) {throw e.Flatten().InnerExceptions[0];}
        }

        internal string Apply(Activation tx)
        {
            progress?.Invoke("Checking Below Zero and BZ MP…");
            ValidateGame(out bool oldActive);
            foreach(var file in MultiplayerRelease.Game)Queue(file,mp,"Game/"+file.Path);
            // The official manifest stages the service binary under a temporary
            // name. A clean client also needs the runnable copy. Leave a live
            // legacy service to NetworkSetup, which checks its exact identity.
            var client=Path.Combine(mp,@"Core\NetBird\netbird.exe");
            string clientHash=Digest(client);
            if(clientHash==null)Queue(MultiplayerRelease.NetBird,mp,"Game/Core/NetBird/netbird.exe",client);
            else if(clientHash!=MultiplayerRelease.NetBird.Hash &&
                clientHash!="811A25FDB79DC23EA90E6EA4720C7B10F2ED0DFA1C227AE7FC4E4738A3F266CC")
                throw new IOException("An unfamiliar NetBird client is installed. Check the BZ MP network files before continuing.");
            if(oldActive)Queue(MultiplayerRelease.Core,game,"Steam/Assembly-CSharp.dll",live);
            QueueAppFiles();
            // A missing second copy of the active assembly or NetBird can
            // be restored offline. Require the exact signed-build hash and
            // a compatible manifest before changing anything.
            if(!readOnly)
                foreach(var group in changes.GroupBy(c=>c.File))
                {
                    var bytes=LocalCopy(group.Key);
                    if(bytes!=null)foreach(var item in group)item.Data=bytes;
                }
            Manifest(changes.Any(item=>item.Data==null));
            if(readOnly)return null;
            Download();
            Program.CheckClosed();
            foreach(var item in changes)
            {
                if(item.Data==null)throw new InvalidDataException("Incomplete BZ MP download.");
                if(Digest(item.Target)!=item.Original)throw new IOException("BZ MP files changed. Check setup again.");
                if(item.Original!=null)
                {
                    string copy=Path.Combine(backup,item.BackupName.Replace('/','\\'));
                    GuestBundle.PutOnce(copy,PreviousBytes(item.Target,item.Original));
                    if(Digest(copy)!=item.Original)throw new IOException("Couldn't verify the BZ MP backup.");
                }
            }
            if(changes.Count>0)progress?.Invoke("Installing BZ MP "+Release+"…");
            Program.CheckClosed();
            foreach(var dir in new[]{Path.Combine(mp,"Logs"),Path.Combine(mp,"Plugins","Cache")})
            {
                ModSet.Plain(dir);
                Directory.CreateDirectory(dir);
            }
            foreach(var item in changes)
            {
                tx.Set(item.Target,item.Data,PreviousBytes(item.Target,item.Original));
                if(Digest(item.Target)!=(item.File?.Hash??ModSet.Hex(ModSet.Hash(item.Data))))
                    throw new IOException("Couldn't verify the installed "+Path.GetFileName(item.Target)+".");
                item.Data=null;
            }
            return notice;
        }

        internal void Complete()
        {
            if(!checkedFeed)return;
            // Last check time is a network optimization only. Every launch
            // verifies installed bytes regardless of when we queried the feed.
            try { ModSet.Write(Stamp,Encoding.ASCII.GetBytes(Release)); }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }
    }
}
