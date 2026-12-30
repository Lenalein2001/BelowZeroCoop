using System;

namespace BelowZeroMods;

// Optional, host-to-guest data after BZ MP authorizes the player. The peer,
// role and delivery channel are checked by Transport before decoding. No
// filenames, image dimensions or allocation sizes are supplied by a peer.
internal static class IconStream
{
    internal const byte Kind=0xb4;
    private const int Header=27;
    private const int Block=16*1024;
    internal sealed class Sender
    {
        private int index,offset;
        private long next;
        internal byte[] Next(IconApproval icons,Guid nonce,long now)
        {
            if(icons==null || nonce==Guid.Empty || now<next)return null;
            while(index<WorkshopArt.Names.Length && icons[index]==null)index++;
            if(index==WorkshopArt.Names.Length)return null;
            var bytes=icons[index];
            int count=Math.Min(Block,bytes.Length-offset);
            var frame=new byte[Header+count];
            Wire.Prefix(frame,Kind,nonce);
            frame[22]=(byte)index;
            BitConverter.GetBytes(offset).CopyTo(frame,23);
            Buffer.BlockCopy(bytes,offset,frame,Header,count);
            offset+=count;
            if(offset==bytes.Length){index++;offset=0;}
            next=now+System.Diagnostics.Stopwatch.Frequency/40;
            return frame;
        }
    }

    internal sealed class Receiver
    {
        private readonly byte[][] verified=new byte[WorkshopArt.Names.Length][];
        internal volatile int Ready;
        private byte[] partial;
        private int index,offset;
        internal byte[] Get(string name)
        {
            int slot=WorkshopArt.Slot(name);
            return slot<0?null:verified[slot];
        }

        // One bounded pass per connection. A later slot can follow a missing
        // or damaged file. A bad digest consumes its slot without decoding it.
        internal bool Receive(byte[] frame,int at,int length,Guid nonce,bool monitors)
        {
            if(nonce==Guid.Empty || length<=Header || length>Header+Block ||
                !Wire.Reserved(frame,at,length) || frame[at+5]!=Kind)return false;
            var expected=nonce.ToByteArray();
            for(int i=0;i<16;i++)if(frame[at+6+i]!=expected[i])return false;
            int slot=frame[at+22];
            if(slot<index || slot>=verified.Length || (!monitors && slot>=WorkshopArt.FirstScreen))return false;
            string name=WorkshopArt.Names[slot];
            int size=WorkshopArt.Asset(name).Length;
            int start=slot==index?offset:0;
            int count=Math.Min(Block,size-start);
            if(length!=Header+count || BitConverter.ToInt32(frame,at+23)!=start)return false;
            if(start==0)partial=new byte[size];
            Buffer.BlockCopy(frame,at+Header,partial,start,count);
            index=slot;
            offset=start+count;
            if(offset<size)return true;
            bool valid=WorkshopArt.Verified(name,partial);
            if(valid)
            {
                verified[slot]=partial;
                Ready|=1<<slot;
            }
            partial=null;
            index++;
            offset=0;
            return valid;
        }
    }
}
