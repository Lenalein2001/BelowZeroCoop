using System;
using System.IO;
using System.Linq;
using System.Text;

namespace BelowZeroMods;

// Host-only approval. The early ModSet offer is intentionally public to
// connecting peers. Never put these bytes, or this pin, inside that offer.
internal sealed class IconApproval
{
    internal const string Pointer="WorkshopIcons.txt";
    private readonly byte[][] files=new byte[WorkshopArt.Names.Length][];
    internal byte[] this[int i]=>files[i];
    internal int Count=>files.Count(b=>b!=null);
    internal string Pin { get; }
    internal string Description
    {
        get
        {
            if(Count==0)return "";
            var names=WorkshopArt.Names.Where((_,i)=>files[i]!=null).Select(n=>WorkshopArt.Asset(n).File);
            return "Private game only · Send original icons after guests join\r\n"+
                string.Join(", ",names)+"\r\n\r\n";
        }
    }

    internal IconApproval(string storage,string game,ModSet profile,bool monitors)
    {
        string home=Directory.GetParent(storage)?.FullName;
        var id=new StringBuilder("Private BZ icons v1\n").Append(profile?.Digest).Append('\n');
        for(int i=0;i<files.Length;i++)
        {
            if(!monitors && i>=WorkshopArt.FirstScreen)break;
            string name=WorkshopArt.Names[i];
            var bytes=WorkshopArt.Supplied(name,game,home,ModSet.Plain);
            if(bytes==null)continue;
            files[i]=bytes;
            var spec=WorkshopArt.Asset(name);
            id.Append(spec.File).Append(' ').Append(spec.Digest).Append('\n');
        }
        if(Count!=0 && profile!=null)Pin=ModSet.Hex(ModSet.Hash(Encoding.ASCII.GetBytes(id.ToString())));
    }

    internal static IconApproval Review(string storage,string game,ModSet profile)=>
        new(storage,game,profile,Array.IndexOf(VortexPolicy.Read(profile),"ResourceMonitor")>=0);

    internal bool Approved(string storage)=>Pin!=null && ModSet.Approved(storage,Pointer,Pin);

    internal static IconApproval ForHost(string storage,string game,ModSet profile)
    {
        if(profile==null || !ModSet.Approved(storage,"Share.txt",profile.Digest) ||
            !File.Exists(Path.Combine(storage,"Sync",Pointer)))return null;
        var local=Review(storage,game,profile);
        return local.Approved(storage)?local:null;
    }
}
