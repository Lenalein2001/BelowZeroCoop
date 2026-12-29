using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BelowZeroMods;

// Metadata only. Every install obtains the official files from the publisher.
// The release never includes the original launcher, game binaries or a user's cache.
internal static class MultiplayerRelease
{
    internal const string Version="3.0.5";
    internal const string PublicInfo="https://rest.subnauticamultiplayer.com/info/details?key=FREE&lang=en-US";
    private const string Files="https://rest.subnauticamultiplayer.com/full/";
    private const string Repository="https://raw.githubusercontent.com/ismail0234/Subnautica-Below-Zero-Multiplayer/";
    internal const string SteamAssembly="8893317746763226CF8F3976C73E8905FF52C0EA2A9D9AE09FB29FEF1B9DD93A";
    internal const string OldAssembly="F5A9630CFD3F50C3A67E00170D96F2B48E05019E789443F61826EF4CF85C5B99";
    internal const int MaxReply=1024*1024;

    internal sealed class Pin
    {
        internal readonly string Path, Hash, Url, Source;
        internal readonly int Size;
        internal Pin(string path,int size,string hash)
        {
            Path=path; Size=size; Hash=hash;
            string name=System.IO.Path.GetFileName(path);
            Url=path switch {
                "Core/SpawnPoints.bin"=>Repository+"main/Data/SpawnPoints.bin",
                "Core/NetBird/netbird_temp.exe"=>Files+"netbird.exe",
                "credits.json"=>Repository+"main/credits.json",
                _ when path.StartsWith("Languages/",StringComparison.Ordinal)=>Repository+"languages/"+name,
                _=>Files+name
            };
            // Validate the URL exactly as advertised. Fetch the corresponding
            // GitHub assets by commit so later translation or credit edits
            // cannot invalidate an otherwise compatible installation.
            Source=Url.Replace(Repository+"main/",Repository+"d985df4c681269906a4077f36894c31a48c82dc4/")
                .Replace(Repository+"languages/",Repository+"bb9e80c8e025211055b80feb89a9bbeaf4d934c8/");
        }
    }

    // Public stable 3.0.5 file list. Neither the host nor the downloaded
    // metadata can add paths, select URLs or relax these size and hash pins.
    internal static readonly Pin[] Game={
        new("Core/Assembly-CSharp.dll",4964352,"A29D5B635B1CA78C2923295713909173F2BEE41C2E630FB6BC13DC889A75A153"),
        new("Core/SpawnPoints.bin",31275756,"31421DAAEB4CC443EEFB1463640F951B672347E5B40156B0415DDE4B255C0E95"),
        new("Core/NetBird/netbird_temp.exe",40395184,"8197A4FA1BEBE149217FD62A66CECF05401406B9530CED903CD7EA58E73F1B05"),
        new("Core/NetBird/wintun.dll",427552,"E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE"),
        new("Core/AssetBundles/ChatBox",364205,"0E8F8E1D3F9183E46B929A01F3020DA33C2245EA223815E403DE16020A13C2B7"),
        new("Core/Subnautica.Firewall.exe",393728,"E9E0B0E420BC8AB16FBFA379B40A1C973AB69523EFD0C716FBC03D285E7F1306"),
        new("Core/Subnautica.NetBird.exe",570880,"311724F052995C363B5F30EDA769762402289258F938E9B31181A5B0EEBC5F80"),
        new("Core/Subnautica.Debugger.exe",735744,"19335F9DA88A6D74E214A9D85CB9A7A483AA26BDEED2767C556A9BF16314CEAC"),
        new("Dependencies/MessagePack.Annotations.dll",34304,"7ECF18DB7E98845D9F1C4108FEE6DC01993B0781443444DD62058630381BFDF5"),
        new("Dependencies/MessagePack.dll",418304,"3F354CA8F9A5664C90FAD9866C8CF8F998A1BE987D66D13389D7B42662AFC552"),
        new("Dependencies/DiscordRPC.dll",83968,"25C39F91F737D80040C72C9E3F95DB0FECE1C9653F501828ADC16CFB1EC59D26"),
        new("Dependencies/DiscordRPCNativeNamedPipe.dll",13312,"441A50EFC75D22ADAA125B9DA4B15CEE1A441449C9B9A06ECA2B4FC02EC6D14A"),
        new("Dependencies/LiteNetLib.dll",111104,"572B27C5CBDE98493868C9A80164F0230F77259964677260820F9ECDEE7913B4"),
        new("Dependencies/Newtonsoft.Json.dll",711952,"E1E27AF7B07EEEDF5CE71A9255F0422816A6FC5849A483C6714E1B472044FA9D"),
        new("Dependencies/0Harmony.dll",2195456,"E96FC01100B6BBDC094B900EFE47850CF97AA9DF7C6A78CBE723B1DECF5A506A"),
        new("Dependencies/System.Memory.dll",142240,"BF3FB84664F4097F1A8A9BC71A51DCF8CF1A905D4080A4D290DA1730866E856F"),
        new("Dependencies/System.Buffers.dll",20856,"ACCCCFBE45D9F08FFEED9916E37B33E98C65BE012CFFF6E7FA7B67210CE1FEFB"),
        new("Dependencies/System.Collections.Immutable.dll",193664,"69E57AC412200E47FE7B5F933A30C594E1FC1517498C88920AABC702F5EA00A7"),
        new("Dependencies/System.Reflection.Emit.dll",20704,"C7681C127972AB3077FCEA6A0FCBB37E15DF763004DA46D2ECD387D01198463B"),
        new("Dependencies/System.Reflection.Emit.ILGeneration.dll",20752,"574E7020B81C80A45BB604F1BF53FFD6DB08376629EBE071AB277535F3E0CBF4"),
        new("Subnautica.Loader.dll",10240,"6E889DB33C3305CF2EF7C1EBE61A9039F15AABB4277D1C54BCFCBE35A3F81EAC"),
        new("Dependencies/Subnautica.API.dll",477184,"CC3A2C38BDD33A635CE4D6E181B53E29CCB127BAC4BB5CC13D834BB752BCE1F5"),
        new("Dependencies/Subnautica.Network.dll",302592,"A1B454644B9CF675D297743A8245B1BEBEA48AA570D3B3C757DDEC5B36F3CA3A"),
        new("Dependencies/Subnautica.Server.dll",326656,"FA1900D5BC727082E89F73EF359F606586A35A2121E8FC82AB8FE5A65687F899"),
        new("Plugins/Subnautica.Client.dll",619520,"3180EA67FF7CE5C49C14402BBEBF9AEBD46AD41DA5E77CCE4E64B3C3911534B1"),
        new("Plugins/Subnautica.Events.dll",732672,"35C42008435D0960F0B04EC338427CA582AC40528BB1581418CCD23B312E74BC"),
    };
    internal static readonly Pin[] Languages={
        new("Languages/az-AZ.json",9928,"5C299E39BB42F4B52AB1065BBB2A9971E857FABBF94C06D42E67D40E191180A0"),
        new("Languages/bg-BG.json",13911,"865670F1E77B098C4DADC1113288BB1CE4E995B0D727A9DD9DE23B286C617DB1"),
        new("Languages/cs-CZ.json",9670,"F0DE7BD3F855621315D760E2BBAAFABFAE3AB23DDFEDB1DD1A0B06F193CC3029"),
        new("Languages/da-DK.json",9387,"BA9E53BF0761C9EF3E91B1A753A243F7FFFFDB3F30BABD564BC26FD394549CC1"),
        new("Languages/de-DE.json",10320,"5F118241EB4868F3DF80E9F83C51EAE23A43DB4FDC7B521974D05AA9F1CD9823"),
        new("Languages/en-US.json",9207,"6B21B961BC12BE7347E6E5EDC911D04F8F0FDF1B7AD47B3B0F7A10303244F1B4"),
        new("Languages/es-ES.json",10055,"6FAC470BF957F988068192BBBFC9A4CC60B92E77767A0276D89A3D9D0DC628FF"),
        new("Languages/fi-FI.json",9519,"612BAB02D4790B9340EAF78C10ADF9F9B32EBA86DFC6679DF2F42C5BCA3CF979"),
        new("Languages/fr-FR.json",10351,"A05B4CB744E489FAB60C0E57FEC6305337194971DF12115BE4EA2F70A40EA80D"),
        new("Languages/hr-HR.json",9624,"C08EDBD36D57ABF976F3C476478449F4F9AF5345B25DAA7395C9389AC0FE2158"),
        new("Languages/hu-HU.json",10088,"BFC2900CCD8363AFBE2BD49F794C8B28D579AC70C24BBBAAAA0A8D91DEBC127B"),
        new("Languages/is-IS.json",9920,"71C896379C78D4266A831811761696A171CE93A64FA1F5215CD787358A5DD99A"),
        new("Languages/it-IT.json",9879,"9F9379BCE3AA88A57DCC97F01102E97837466F55219223C533C6BAA27EDB1802"),
        new("Languages/ja-JP.json",11760,"E4B0EB89DB9C9B77BA08965DE4FC1AA28D51017C980CE637D4D45B7D750AC62D"),
        new("Languages/ko-KR.json",10506,"F04D95F478D88860BE15F0B73B3E528F636DEB54593B6FE60D9E80C7FD50ACB1"),
        new("Languages/nl-NL.json",9791,"73E723B9D8D1D37ABC4C36CB50420E570F6BB57181A3B20C779EA4CA9014DE2D"),
        new("Languages/pl-PL.json",9922,"047D46C1A5CF916EAA74C7AA76F315AFCB4826BC1C949CA70BCEB9E5F9D5506C"),
        new("Languages/pt-BR.json",9761,"8712342BA6DB4A2A6DEC1B74C729597A7C9BDEA3371849B2216F17B419DEBA8F"),
        new("Languages/pt-PT.json",9964,"64C0718B45127A3A75991749DCA907D27D970D67848471E57605FB25B77BA3F1"),
        new("Languages/ro-RO.json",10092,"FA2B52FE655C67BE54A71089B490FF6CA81549CF79C1E6E397EBF38ABCD61DCF"),
        new("Languages/ru-RU.json",13406,"869412991EA8C5BD23DB9CCFA5301639A3AC90EC705575028A88391DD78B4703"),
        new("Languages/sk-SK.json",9741,"F671E6E928E9DBE4995090B3AE22DCD749B5E434CAD41E4F42EE3C32A0C112D1"),
        new("Languages/sr-CS.json",9536,"80DE683ED55F8C836F6CD5E5F32F90B135DCF52885AD82EF7452D99561ABDD60"),
        new("Languages/sv-SE.json",9498,"EEE83E7A0F0E005CD1602BCE24C6E8FB21C0A99C4827035E0E4A2F60A3A46D30"),
        new("Languages/tr-TR.json",9799,"3BF69F16D3D9D0E7C746F221CFC718C207EC24DC004E482C6DBFEE586B995ACB"),
        new("Languages/uk-UA.json",13351,"E8273EB4CE8A2537D37137A7E40BD07E3D93D2ACCAE1B8155B38CA88EF1FD4F8"),
        new("Languages/zh-CN.json",8792,"904E2BD1D6C0842811B80AA5499D06A0307BBFABC3F68C6FC97E741F53099FD6"),
    };
    internal static readonly Pin Credits=new("credits.json",135296,"49745C7E7DCC339BC4C9FDFA96B6890BC029A504D829FC6B2111DBE0910D8F4E");
    internal static Pin Core=>Game[0];
    internal static Pin NetBird=>Game[2];

    [DataContract] private sealed class Envelope
    {
        [DataMember(IsRequired=true)] public bool IsError {get;set;}
        [DataMember(IsRequired=true)] public Info Response {get;set;}
    }
    [DataContract] private sealed class Info
    {
        [DataMember(IsRequired=true)] public bool IsStatus {get;set;}
        [DataMember(IsRequired=true)] public bool IsPreRelease {get;set;}
        [DataMember(IsRequired=true)] public string Version {get;set;}
        [DataMember(IsRequired=true)] public Download[] Downloads {get;set;}
        [DataMember(IsRequired=true)] public Plugin[] Plugins {get;set;}
    }
    [DataContract] private sealed class Plugin
    {
        [DataMember(IsRequired=true)] public Asset[] Assets {get;set;}
    }
    [DataContract] private sealed class Asset
    {
        [DataMember(IsRequired=true)] public string Path {get;set;}
    }
    [DataContract] private sealed class Download
    {
        [DataMember(IsRequired=true)] public string LocalPath {get;set;}
        [DataMember(IsRequired=true)] public string RemoteUrl {get;set;}
        [DataMember(IsRequired=true)] public int FileSize {get;set;}
        [DataMember] public string TempName {get;set;}
    }

    internal static bool Compatible(byte[] json,out System.Version version)
    {
        version=null;
        if(json==null || json.Length==0 || json.Length>MaxReply)return false;
        try
        {
            using var stream=new MemoryStream(json,false);
            var format=new DataContractJsonSerializer(typeof(Envelope),
                new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=4096});
            var top=(Envelope)format.ReadObject(stream);
            var result=top?.Response;
            if(result==null || top.IsError || !result.IsStatus || result.IsPreRelease ||
               !System.Version.TryParse(result.Version,out version) || result.Version!=Version ||
               result.Downloads?.Length!=Game.Length || result.Plugins==null ||
               result.Plugins.Any(p=>p?.Assets==null || p.Assets.Any(a=>a?.Path==null)))return false;
            foreach(var pin in Game)
            {
                string folder=System.IO.Path.GetDirectoryName(pin.Path)?.Replace('\\','/')??"";
                if(result.Downloads.Count(item=>item!=null && item.RemoteUrl==pin.Url &&
                    item.FileSize==pin.Size && item.LocalPath==folder &&
                    string.Equals(item.TempName,pin==NetBird?"netbird_temp.exe":null,StringComparison.Ordinal))!=1)
                    return false;
            }
            return true;
        }
        catch(Exception ex) when(ex is SerializationException || ex is FormatException ||
            ex is ArgumentException || ex is System.Xml.XmlException || ex is InvalidOperationException)
        { return false; }
    }

    internal static byte[] Decode(byte[] response)
    {
        if(response==null || response.Length>MaxReply)throw new InvalidDataException("Unexpected BZ MP response size.");
        var bytes=Convert.FromBase64String(Encoding.ASCII.GetString(response).Trim());
        if(bytes.Length>=2 && bytes[0]==31 && bytes[1]==139)
        {
            using var gzip=new GZipStream(new MemoryStream(bytes,false),CompressionMode.Decompress);
            return ReadBounded(gzip,MaxReply);
        }
        return new UTF8Encoding(false,true).GetBytes(LauncherData.ReadZlib(bytes));
    }

    internal static byte[] ReadBounded(Stream source,int max)
    {
        using var buffer=new MemoryStream();
        var chunk=new byte[16384];
        int n;
        while((n=source.Read(chunk,0,chunk.Length))>0)
        {
            if(buffer.Length+n>max)throw new InvalidDataException("BZ MP download exceeded its expected size.");
            buffer.Write(chunk,0,n);
        }
        return buffer.ToArray();
    }
}
