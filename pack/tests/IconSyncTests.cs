using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BelowZeroMods;

internal static partial class Integration
{
    // Use the host's read-only mod files only for this optional integration test.
    // No original art is checked in, copied to a guest plugin folder or packaged.
    private static void IconSyncTests(string game,string home)
    {
        string storage=Path.Combine(home,"BepInEx"), local=Path.Combine(storage,"plugins");
        string sync=Path.Combine(storage,"Sync");
        Directory.CreateDirectory(local);
        Directory.CreateDirectory(sync);
        var standard=ModSet.Capture(local);
        var profile=standard.WithFiles(new Dictionary<string,byte[]>{
            [VortexPolicy.Path]=VortexPolicy.Encode(new[]{"ResourceMonitor"})});
        var icons=IconApproval.Review(storage,game,profile);
        var lockers=IconApproval.Review(storage,game,standard);
        Check(icons.Count==6 && lockers.Count==4 && icons.Pin!=lockers.Pin &&
            !lockers.Description.Contains("ResourceMonitor") && icons.Description.Contains("AutosortExUnload.png"),
            "host can review all private icons, monitor images require the approved feature");
        Check(IconApproval.ForHost(storage,game,profile)==null,"never send without explicit sharing");
        string share=Path.Combine(sync,"Share.txt"), pin=Path.Combine(sync,IconApproval.Pointer);
        File.WriteAllText(share,profile.Digest);
        Check(IconApproval.ForHost(storage,game,profile)==null,"old approval does not grant icon sharing");
        File.WriteAllText(pin,lockers.Pin);
        Check(IconApproval.ForHost(storage,game,profile)==null,"approval for a different profile rejected");
        File.WriteAllText(pin,icons.Pin);
        Check(IconApproval.ForHost(storage,game,profile)?.Count==6,"private host approval bound to profile");
        File.WriteAllText(share,standard.Digest);
        Check(IconApproval.ForHost(storage,game,profile)==null,"revoked share cannot send");
        var sender=new IconStream.Sender();
        var receiver=new IconStream.Receiver();
        var bad=new IconStream.Receiver();
        var plain=new IconStream.Receiver();
        Guid nonce=Guid.NewGuid();
        long now=0;
        var blocks=new List<byte[]>();
        for(int i=0;i<100;i++)
        {
            now+=System.Diagnostics.Stopwatch.Frequency;
            var frame=sender.Next(icons,nonce,now);
            if(frame==null)break;
            Check(sender.Next(icons,nonce,now)==null,"icon transfer is paced");
            blocks.Add(frame);
        }
        Check(blocks.Count==25 && sender.Next(icons,nonce,long.MaxValue)==null,"bounded one-pass transfer");
        bool Accept(byte[] f)=>receiver.Receive(f,0,f.Length,nonce,true);
        var first=blocks[0];
        Check(!receiver.Receive(first,0,first.Length,Guid.NewGuid(),true) &&
            !receiver.Receive(first,0,first.Length,Guid.Empty,true) &&
            !receiver.Receive(first,-1,first.Length,nonce,true) && !receiver.Receive(first,0,first.Length+1,nonce,true) &&
            !Accept(first.Take(first.Length-1).ToArray()) && !Accept(blocks[1]),"bad nonce, range, size and out-of-order block");
        foreach(int i in new[]{0,5,22,23,26})
        {
            var broken=(byte[])first.Clone();
            broken[i]=255;
            Check(!Accept(broken),"unknown magic, kind, slot or offset");
        }
        foreach(var frame in blocks)
        {
            var padded=new byte[frame.Length+8];
            Buffer.BlockCopy(frame,0,padded,5,frame.Length);
            Check(receiver.Receive(padded,5,frame.Length,nonce,true) && !Accept(frame),"framing, sequence and replay");
            if(frame==first)Check(receiver.Get("BZAutoSorter")==null,"incomplete file is invisible");
            var altered=(byte[])frame.Clone();
            if(frame==first)altered[altered.Length-1]^=1;
            bad.Receive(altered,0,altered.Length,nonce,true);
            plain.Receive(frame,0,frame.Length,nonce,false);
        }
        foreach(var name in WorkshopArt.Names)
        {
            Check(WorkshopArt.Verified(name,receiver.Get(name)),"exact original "+name);
            Check((plain.Get(name)!=null)==(WorkshopArt.Slot(name)<WorkshopArt.FirstScreen),"unapproved screens ignored");
            Check((bad.Get(name)==null)==(name=="BZAutoSorter"),"altered art discarded before image decoding");
        }
        Check(ReferenceEquals(receiver.Get("BZStandingSorter"),receiver.Get("BZAutoSorter")) &&
            receiver.Get("BZTechPistol")==null && receiver.Get("../secret")==null &&
            new IconStream.Receiver().Get("BZAutoSorter")==null,"aliases, unknown names and session isolation");
        Console.WriteLine("PASS private session icon stream, 6 verified PNGs, 7 slots, 25 ordered blocks, consent, corruption and replay checks");
    }
}
