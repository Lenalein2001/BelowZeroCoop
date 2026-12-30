using System;
using System.IO;
using System.Linq;
using BelowZeroMods;
using HarmonyLib;

internal static partial class Integration
{
    private static void SharedTests()
    {
        string storage=Path.Combine(Scratch,"sm"+Guid.NewGuid().ToString("N").Substring(0,8));
        string local=Path.Combine(storage,"plugins");
        string sync=Path.Combine(storage,"Sync");
        string pending=Path.Combine(sync,"Pending.bin");
        string receipt=Path.Combine(sync,"SteamPending.txt");
        string current=Path.Combine(sync,"Current.txt");
        string share=Path.Combine(sync,"Share.txt");
        Directory.CreateDirectory(Path.Combine(local,"BelowZeroReadouts"));
        Directory.CreateDirectory(Path.Combine(sync,"Assets"));
        File.Copy(Environment.GetEnvironmentVariable("BZ_LOCAL_PISTOL_BUNDLE"),ModSet.PistolCache(storage));
        File.Copy(Path.Combine(Scratch,"fixtures","BelowZeroReadouts.dll"),Path.Combine(local,"BelowZeroReadouts","BelowZeroReadouts.dll"));
        var standard=ModSet.Capture(local).IncludePistol();
        File.WriteAllText(Path.Combine(sync,"SharedRuntime.txt"),GuestOffer.RuntimeId(true,true));
        File.WriteAllText(Path.Combine(sync,"Standard.txt"),standard.Digest);
        var published=AccessTools.Field(typeof(ModShare),"published");
        bool Served(ModSet set) => ((ModSet)published.GetValue(null))?.Digest==set?.Digest;
        Check(ModShare.Prepare(storage)==local && Served(standard) && !File.Exists(share),"only standard files served automatically");
        Check(AutoShare.Enabled(storage,standard) && AutoShare.Automatic(storage,standard),"launcher standard sharing needs no manual receipt");
        string off=Path.Combine(sync,AutoShare.Off);
        File.WriteAllText(off,new string('0',64));
        Check(ModShare.Prepare(storage)==local && Served(null) && ModShare.Icons==null,"explicit stop blocks even the standard offer");
        File.Delete(off);
        Check(ModShare.Prepare(storage)==local && Served(standard),"standard sharing resumes");
        Check(ModShare.Pistol!=null && ModShare.Id.SequenceEqual(standard.Id),"cache satisfies exact shared artwork on either PC");
        var extra=Path.Combine(local,"custom.txt");
        File.WriteAllText(extra,"local");
        Check(ModShare.Prepare(storage)==local && Served(null),"local changes never shared implicitly");
        var changed=ModSet.Capture(local).IncludePistol();
        File.WriteAllText(share,changed.Digest);
        Check(ModShare.Prepare(storage)==local && Served(changed),"exact additional host set");
        File.WriteAllText(extra,"edited");
        Check(ModShare.Prepare(storage)==local && Served(null),"stale sharing approval refused");
        changed.Stage(storage);
        File.WriteAllText(receipt,changed.Digest);
        Check(ModShare.Prepare(storage)==local && File.Exists(pending) && !File.Exists(current),"Steam receipt alone cannot approve plugins");
        File.WriteAllText(receipt,standard.Digest);
        Check(ModShare.Prepare(storage)==local && File.Exists(pending) && !File.Exists(current),"mismatched Steam receipt refused");
        standard.Stage(storage);
        Check(!File.Exists(receipt) && ModShare.Prepare(storage)==local,"old receipt cleared on direct download");
        File.WriteAllText(receipt,standard.Digest);
        Check(ModShare.Prepare(storage)!=local && ModShare.Id.SequenceEqual(standard.Id) &&
            !File.Exists(pending) && !File.Exists(receipt),"verified standard profile resumes on Steam restart");
        Check(File.ReadAllText(extra)=="edited" && Served(standard),"private plugins retained");
        File.Delete(share);
        var features=standard.WithFiles(new System.Collections.Generic.Dictionary<string,byte[]>{
            [VortexPolicy.Path]=VortexPolicy.Encode(new[]{"ResourceMonitor"})});
        features.Select(storage);
        File.WriteAllText(Path.Combine(sync,"Vortex.txt"),features.Digest);
        Check(ModShare.Prepare(storage)!=local && Served(null),"a guest's exact selection alone never grants automatic publishing");
        File.WriteAllText(Path.Combine(sync,AutoShare.Receipt),features.Digest);
        string game=Environment.GetEnvironmentVariable("BZ_MONITOR_TEST_GAME");
        Check(ModShare.Prepare(storage,game)!=local && Served(features) && VortexPolicy.Available(Key.MonitorScreens) &&
            !File.Exists(share),"automatic host publishes reviewed features without a sharing receipt");
        if(!string.IsNullOrEmpty(game))
            Check(ModShare.Icons?.Count==6,"host automatically offers the four locker and two monitor originals after admission");
        File.WriteAllText(off,new string('0',64));
        Check(ModShare.Prepare(storage,game)!=local && Served(null) && ModShare.Icons==null && VortexPolicy.Available(Key.MonitorScreens),
            "stopping transfer leaves approved gameplay features available");
        File.Delete(off);
        changed.Stage(storage);
        File.WriteAllText(receipt,changed.Digest);
        File.WriteAllText(Path.Combine(sync,"Approved",changed.Digest+".txt"),changed.Digest);
        Check(ModShare.Prepare(storage)!=local && !File.Exists(pending) && !File.Exists(receipt) &&
            ModShare.Id.SequenceEqual(changed.Id),"already trusted exact custom profile resumes on Steam restart");
        var state=new GuestState(Guid.NewGuid()){SteamProfile=standard.Id};
        Check(!state.AcceptsOffer(changed.Id) && state.AcceptsOffer(standard.Id),"Steam offer pins the right nonzero profile");
        File.WriteAllText(Path.Combine(sync,"SharedRuntime.txt"),new string('F',64));
        try {GuestOffer.Runtime(storage,storage);throw new Exception("accepted mismatched runtime");}
        catch(InvalidDataException){Check(true,"invalid shared runtime fails closed");}
    }
}
