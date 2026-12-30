using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Security.Cryptography;

namespace BelowZeroMods;

internal static class Program
{
    internal static void Show(ModSet set)
    {
        Console.WriteLine("Profile SHA-256  "+set.Digest);
        if (set.RequiresPistol)
        {
            Console.WriteLine("Tech Pistol model and icon by MrPurple6411, based on the mod by Coticvo.");
            Console.WriteLine("Mod Sync gets the artwork from the author's GitHub if needed (2 MiB).");
            Console.WriteLine("Artwork SHA-256  "+PistolArtwork.Digest);
        }
        foreach (var entry in set.Files)
        {
            using var sha=SHA256.Create();
            Console.WriteLine($"{entry.Path}  {entry.Size} bytes  {ModSet.Hex(sha.ComputeHash(set.Bytes,entry.Start,entry.Size))}");
        }
        if(set.Files.Count==0) Console.WriteLine("No additional plugins.");
    }

    internal static bool Confirm(string word,string id)
    {
        string phrase=word+" "+id.Substring(0,8);
        Console.WriteLine("Type "+phrase+" to continue. Press Enter to cancel.");
        return string.Equals(Console.ReadLine()?.Trim(),phrase,StringComparison.OrdinalIgnoreCase);
    }

    internal static void CheckClosed()
    {
        if(new[]{"SubnauticaZero","Subnautica.Multiplayer","BZCoopLauncher"}.Any(n=>Process.GetProcessesByName(n).Length>0))
            throw new IOException("Close Below Zero and the launcher first.");
    }

    private static int Main(string[] args) => Run(args,null);

    internal static int Run(string[] args,Func<string,ModSet,string,bool> approve)
    {
        try
        {
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BelowZeroCoopMods","BepInEx");
            // Match the installer when it targets a disposable profile for tests.
            string local=Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (!string.IsNullOrEmpty(local)) root=Path.Combine(local,"BelowZeroCoopMods","BepInEx");
            string sync=Path.Combine(root,"Sync");
            string pending=Path.Combine(sync,"Pending.bin"), shared=Path.Combine(sync,"Share.txt"), current=Path.Combine(sync,"Current.txt");
            if(args.Length>2) throw new ArgumentException("Choose join, check, share, unshare, review or local.");
            string command=args.Length==0?"join":args[0];
            string game=args.Length==2 ? Path.GetFullPath(args[1]) : null;
            ModSet.Plain(sync);
            if(command=="runtime")
            {
                Console.WriteLine(GuestOffer.Runtime(root,game));
                return 0;
            }
            if(command!="check") CheckClosed();
            if(command=="bundle")
            {
                var set=ModSet.Capture(Path.Combine(root,"plugins")).IncludePistol();
                if(set.Files.Count!=1 || !GuestBundle.StandardProfile(set,true))
                    throw new InvalidDataException("Build the launcher from a clean staging folder.");
                var offer=GuestBundle.Create(root,game,set);
                var pack=new GuestBundle(offer);
                if(!pack.Map || !pack.Nautilus || !pack.IsStandard()) throw new InvalidDataException("Incomplete standard pack.");
                GuestBundle.PutOnce(Path.Combine(sync,"Standard.bzpack"),offer.Bytes);
                return 0;
            }
            if(command=="join") return GuestSetup.Join(root,game);
            if(command=="check" || command=="prepare")
            {
                if(command=="prepare" && game!=null && GuestOffer.Shared(root))
                    GuestSetup.PrepareAutomaticProfile(game);
                string active=ModSet.Active(root);
                bool required=false;
                if (Directory.Exists(active))
                {
                    var profile=ModSet.Inspect(root,active,out var id);
                    Console.WriteLine("Profile SHA-256  "+ModSet.Hex(id));
                    if (profile==null) Console.WriteLine("Local profile only. Run Share BZ Mods for details.");
                    else Console.WriteLine(AutoShare.Enabled(root,profile) ? "Hosting with file sharing on." : "Hosting with file sharing off.");
                    required=profile?.RequiresPistol==true;
                }
                if (required && command=="prepare") ArtworkDownload.Ensure(root,game);
                if (ModSet.FindPistol(root,game,required,out string found)!=null)
                {
                    Console.WriteLine("Found the Subnautica 1 Tech Pistol model and icon at "+found);
                    if (required) Console.WriteLine("This profile requires the original Tech Pistol artwork.");
                }
                else if (required) throw new IOException("Tech Pistol artwork is missing or damaged. Run Open BZ MP to repair it.");
                else Console.WriteLine("Using the built-in Tech Pistol model and icon.");
                if (File.Exists(pending)) Console.WriteLine("A host profile is ready for review.");
                if (GuestOffer.Shared(root) || File.Exists(current) && File.Exists(Path.Combine(sync,"GuestRuntime.txt")))
                {
                    var runtime=GuestOffer.Runtime(root,game);
                    GuestLibraries.Verify(runtime,File.Exists(Path.Combine(runtime,"plugins","Nautilus","Nautilus.dll")));
                    if (Directory.Exists(Path.Combine(runtime,"plugins","SubnauticaMap_BZ"))) GuestOffer.VerifyMap(runtime);
                }
                return 0;
            }
            ModSet.Plain(pending);
            ModSet.Plain(current);
            ModSet.Plain(shared);
            string guestShare=Path.Combine(sync,"GuestShare.txt");
            string guestRuntime=Path.Combine(sync,"GuestRuntime.txt");
            ModSet.Plain(guestShare);
            ModSet.Plain(guestRuntime);
            if(command=="local")
            {
                // Keep trusted profile directories and all local plugin files.
                string previous=GuestOffer.ReadPointer(root,"Current.txt");
                if(previous!=null && ModSet.Approved(root,"Vortex.txt",previous))
                {
                    ModSet.Write(Path.Combine(sync,AutoShare.LocalOnly),Encoding.ASCII.GetBytes(previous));
                    // Retire the host role with its selection. A subsequent
                    // guest download with that same ID is still a guest pack.
                    if(ModSet.Approved(root,AutoShare.Receipt,previous))File.Delete(Path.Combine(sync,AutoShare.Receipt));
                    if(ModSet.Approved(root,"Share.txt",previous))File.Delete(shared);
                    File.Delete(Path.Combine(sync,"Vortex.txt"));
                }
                SteamReturn.Clear(root,SteamReturn.Request);
                SteamReturn.Clear(root,SteamReturn.Ack);
                SteamReturn.Clear(root,SteamReturn.Ready);
                ModSet.ClearSteamReceipt(root);
                if (File.Exists(current)) File.Delete(current);
                if (File.Exists(guestRuntime)) File.Delete(guestRuntime);
                if (File.Exists(pending)) File.Delete(pending);
                Console.WriteLine("Your own co-op mods are selected.");
            }
            else if(command=="unshare")
            {
                ModSet.Write(Path.Combine(sync,AutoShare.Off),Encoding.ASCII.GetBytes(new string('0',64)));
                if(File.Exists(shared)) File.Delete(shared);
                if(File.Exists(guestShare)) File.Delete(guestShare);
                string icons=Path.Combine(sync,IconApproval.Pointer);
                ModSet.Plain(icons);
                if(File.Exists(icons))File.Delete(icons);
                Console.WriteLine("Mod sharing is off.");
            }
            else if(command=="share" || command=="host")
            {
                string active=ModSet.Active(root);
                bool selected=File.Exists(current);
                var set=selected ? ModSet.Inspect(root,active,out _) : ModSet.Capture(active);
                bool found=ModSet.FindPistol(root,game,selected ? set.RequiresPistol : GuestOffer.Shared(root),out _)!=null;
                if (!selected && found) set=set.IncludePistol();
                if (set.RequiresPistol && !found) throw new IOException("Run Open BZ MP to restore the Tech Pistol artwork first.");
                Show(set);
                var offer=command=="host" ? GuestBundle.Create(root,game,set) : null;
                Console.WriteLine("Anyone who can reach your BZ MP host can request the profile before joining.");
                var art=IconApproval.Review(root,game,set);
                if(art.Count!=0)Console.WriteLine(art.Description);
                Console.WriteLine("Check the files for private data and only share mods you have permission to distribute.");
                if(!(approve?.Invoke("share",set,art.Description) ?? Confirm("share",set.Digest))) return 1;
                if(IconApproval.Review(root,game,set).Pin!=art.Pin)
                    throw new IOException("The original icons changed. Review them again.");
                if (offer!=null)
                {
                    GuestBundle.Export(root,offer);
                    ModSet.Write(guestShare,Encoding.ASCII.GetBytes(offer.Digest));
                }
                else if(File.Exists(guestShare)) File.Delete(guestShare);
                GuestSetup.ApproveHost(root,set,art);
                Console.WriteLine("Sharing this exact set. Reapprove it after changing files.");
            }
            else if(command=="review")
            {
                if(!File.Exists(pending)) return 0;
                var set=ModSet.Pending(root);
                Show(set);
                bool known=ModSet.Approved(root,Path.Combine("Approved",set.Digest+".txt"),set.Digest);
                if (!known)
                {
                    Console.WriteLine("Plugins run code on your PC. Verify the SHA-256 with a host you trust before enabling this profile.");
                    Console.WriteLine("Your own plugins and settings stay separate.");
                    if(!(approve?.Invoke("trust",set,"") ?? Confirm("trust",set.Digest))) return 1;
                }
                if (set.RequiresPistol) ArtworkDownload.Ensure(root,game);
                set.Select(root,game);
                set.ClearPending(root);
                Console.WriteLine("Host mods selected. Use Local BZ Mods restores your own set.");
            }
            else throw new ArgumentException("Unknown sync command.");
            return 0;
        }
        catch(Exception ex)
        {
            Console.Error.WriteLine("Couldn't update BZ mods. "+ex.Message);
            return 2;
        }
        finally
        {
            if(args.Length==0 && !Console.IsInputRedirected)
            {
                Console.WriteLine("Press Enter to close.");
                Console.ReadLine();
            }
        }
    }
}
