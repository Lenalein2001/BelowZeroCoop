using System;
using System.IO;

namespace BelowZeroMods;

// Automatic profiles are generated from the signed standard pack plus
// reviewed Vortex bytes. A download receipt alone never grants publishing.
internal static class AutoShare
{
    internal const string Receipt="Automatic.txt";
    internal const string Off="NoShare.txt";
    internal const string LocalOnly="NoVortex.txt";

    internal static bool Stopped(string root)
    {
        string path=Path.Combine(root,"Sync",Off);
        ModSet.Plain(path);
        return File.Exists(path);
    }

    internal static bool Automatic(string root,ModSet profile)
    {
        if(profile==null || !GuestOffer.Shared(root))return false;
        string digest=profile.Digest;
        if(ModSet.Approved(root,"Standard.txt",digest))return true;
        return ModSet.Approved(root,Receipt,digest) && ModSet.Approved(root,"Vortex.txt",digest) &&
            ModSet.Approved(root,"Current.txt",digest);
    }

    internal static bool Enabled(string root,ModSet profile)=>profile!=null && !Stopped(root) &&
        (ModSet.Approved(root,"Share.txt",profile.Digest) || Automatic(root,profile));

    internal static IconApproval Artwork(string root,string game,ModSet profile)=>
        Enabled(root,profile) && Automatic(root,profile) ? IconApproval.Review(root,game,profile) :
        IconApproval.ForHost(root,game,profile);
}
