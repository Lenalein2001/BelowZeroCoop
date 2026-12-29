using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace BelowZeroMods;

// Same verifier in the game and portable launcher. The only trust anchor is
// the publisher key compiled here. No host-supplied key, URI or filename.
internal sealed class LauncherRelease
{
    internal const string Publisher="w5iTo6Uo+YivT7kNUvrRsUk8bBLRQ+y0lXdAHo/oY9wglcyjzepi9m3zMGP3D3Obilnz9ELpUWOBlaYRxgfC8wd+s4Yy1TkwMriwh0/F4YpsOnn70HJV+oevw5YFPSCEIOvILtn0YeaagWeWhiuJ1VhDpYoP9hUwOo+e7vHPrvqmwrIZEAOYVmOtcH3yNOBYXGljiyfej/QNGyR8xW17An5BPs+YfC9tFxd6g9GL8P9bbVUEUSQjwbgIrFEsZxSL78bJAYfAoCCEL/xduVoYePJ37DQx41oNEw/0M4puiJb9RPR4pk/FW6p1RD9zvP+Gyq+LjsBOiPi42eeTL9laNtZdZaGFW5fnnL4c6BJuOJHXHDS+2oHvZ3nQCThwi/oqA8J17wKraOy4ZP8lNEMpgRDJpIhfpiEOtPZCQ3yQfHNsWieUcWn2cC++bEORzyzGQRYo88Sp88aAPlAyF3TalonLm/0J5Wf4ucQNvI2r97WVCm/D+cgrI6sO7xTSJqhB";
    private const int Statement=56;
    internal const int ReceiptSize=Statement+384, Limit=32*1024*1024;
    internal static readonly int Current=Number(typeof(LauncherRelease).Assembly.GetName().Version);
    internal readonly int Version, Size;
    internal readonly byte[] Receipt;
    internal readonly string Digest;
    private readonly byte[] hash;

    internal static int Number(Version v)
    {
        if(v==null || v.Major>999 || v.Minor>999 || v.Build<0 || v.Build>999 || v.Revision!=0)
            throw new InvalidDataException("This launcher has an unsupported version.");
        return v.Major*1000000+v.Minor*1000+v.Build;
    }

    internal static string Name(int id)
    {
        if(id<=0 || id>=1000000000)throw new InvalidDataException("Invalid launcher version.");
        return new Version(id/1000000,id/1000%1000,id%1000).ToString();
    }

    private LauncherRelease(byte[] receipt,int version,int size)
    {
        Version=version;
        Size=size;
        Receipt=(byte[])receipt.Clone();
        hash=receipt.Skip(24).Take(32).ToArray();
        Digest=ModSet.Hex(hash);
    }

    // Fixed little-endian v1 format. Authenticate the product, version, byte
    // count and payload hash before a guest reserves space for the download.
    internal static LauncherRelease Verify(byte[] receipt)
    {
        if(receipt?.Length!=ReceiptSize || Encoding.ASCII.GetString(receipt,0,16)!="BZCoopLauncher01")return null;
        int version=BitConverter.ToInt32(receipt,16), size=BitConverter.ToInt32(receipt,20);
        if(version<12000 || version>=1000000000 || size<4096 || size>Limit-ReceiptSize)return null;
        try
        {
            using var rsa=RSA.Create();
            rsa.ImportParameters(new RSAParameters{Modulus=Convert.FromBase64String(Publisher),Exponent=new byte[]{1,0,1}});
            if(!rsa.VerifyData(receipt,0,Statement,receipt.Skip(Statement).ToArray(),
                HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))return null;
        }
        catch(CryptographicException) { return null; }
        return new LauncherRelease(receipt,version,size);
    }

    internal bool Matches(byte[] image)
    {
        if(image?.Length!=Size+ReceiptSize)return false;
        for(int i=0;i<ReceiptSize;i++)if(Receipt[i]!=image[Size+i])return false;
        using var sha=SHA256.Create();
        return hash.SequenceEqual(sha.ComputeHash(image,0,Size));
    }

    internal static LauncherRelease Inspect(byte[] image)
    {
        if(image==null || image.Length<=ReceiptSize || image.Length>Limit)return null;
        var receipt=new byte[ReceiptSize];
        Buffer.BlockCopy(image,image.Length-ReceiptSize,receipt,0,ReceiptSize);
        var release=Verify(receipt);
        return release!=null && release.Matches(image)?release:null;
    }

    internal static byte[] Read(Stream stream)
    {
        if(stream.Length<=ReceiptSize || stream.Length>Limit)throw new InvalidDataException("Unexpected launcher size.");
        using var reader=new BinaryReader(stream,Encoding.ASCII,true);
        var image=reader.ReadBytes((int)stream.Length);
        if(image.Length!=stream.Length)throw new EndOfStreamException();
        return image;
    }

    internal static string FileFor(string root,int version) =>
        Path.Combine(Directory.GetParent(root).FullName,"Shared",Name(version),"BelowZeroCoop.exe");
    internal static string Staged(string root) =>
        Path.Combine(Directory.GetParent(root).FullName,"Updates","Pending.bzu");
    internal static string Active(string root) =>
        Path.Combine(Directory.GetParent(root).FullName,"Updates","Active.receipt");
    internal static string Attempt(string root) =>
        Path.Combine(Directory.GetParent(root).FullName,"Updates","Attempt.sha256");

    internal static byte[] Local(string root)
    {
        using var file=SteamReturn.OpenLauncher(root);
        var image=Read(file);
        return Inspect(image)?.Version==Current?image:null;
    }

    internal static LauncherRelease Pending(string root,out byte[] image)
    {
        string path=Staged(root);
        ModSet.Plain(path);
        image=null;
        if(!File.Exists(path))return null;
        using var file=File.OpenRead(path);
        if(file.Length<=ReceiptSize || file.Length>Limit)return null;
        image=Read(file);
        return Inspect(image);
    }

    internal static bool Stage(string root,byte[] image,int running)
    {
        var release=Inspect(image);
        if(release==null || release.Version<=running)return false;
        var existing=Pending(root,out _);
        if(existing!=null && (existing.Version>release.Version ||
            existing.Version==release.Version && existing.Digest!=release.Digest))return false;
        if(existing?.Digest!=release.Digest)ModSet.Write(Staged(root),image);
        if(Pending(root,out _)?.Digest!=release.Digest)return false;
        // A new explicit Steam Join may retry a previously interrupted update.
        string attempted=Attempt(root);
        ModSet.Plain(attempted);
        if(File.Exists(attempted))File.Delete(attempted);
        return true;
    }
}
