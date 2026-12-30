using System;
using System.Diagnostics;
using Subnautica.Network.Models.Server;
using Subnautica.Server.Core;

namespace BelowZeroMods;

// The host sees the four worn items and world position on BZ MP movement
// updates. A guest receives credit for observed swimming time, never an item,
// a target battery value or permission to write a different player's inventory.
internal static class SwimAuthority
{
    private const byte Kind=0xb3;
    internal const int Length=28;
    internal static long Now=>Stopwatch.GetTimestamp();

    internal sealed class Track
    {
        private bool sampled;
        private long last;
        private float x,y,z;
        internal uint Sequence;
        internal ushort Observe(AuthorizationProfile profile, PlayerUpdatedArgs update, long now)
        {
            var p=profile?.Position;
            if(p==null || !profile.IsAuthorized || !profile.IsFullConnected || profile.IsHost ||
                !(profile.Health>0) || profile.IsFrozen || profile.IsStoryCinematicModeActive ||
                !string.IsNullOrEmpty(profile.VehicleId) || !(p.Y<0) || update?.Equipments?.Count!=4 ||
                update.Equipments[3]!=TechType.SwimChargeFins || update.IsInWaterPark)
            {
                sampled=false;
                return 0;
            }
            double seconds=(now-last)/(double)Stopwatch.Frequency;
            if(sampled && seconds>=0 && seconds<.25)return 0;
            float dx=p.X-x,dy=p.Y-y,dz=p.Z-z;
            bool valid=sampled && seconds>=.25 && seconds<=.75;
            last=now; x=p.X; y=p.Y; z=p.Z; sampled=true;
            if(!valid)return 0;
            double speed2=(dx*dx+dy*dy+dz*dz)/(seconds*seconds);
            return speed2>4 && speed2<=32*32 ? (ushort)Math.Min(500,Math.Floor(seconds*1000)) : (ushort)0;
        }
    }

    internal static byte[] Frame(Guid nonce,uint sequence,ushort milliseconds)
    {
        var data=new byte[Length];
        Wire.Prefix(data,Kind,nonce);
        BitConverter.GetBytes(sequence).CopyTo(data,22);
        BitConverter.GetBytes(milliseconds).CopyTo(data,26);
        return data;
    }

    // Only the active host connection can reach this reader. Work inside the
    // transport lock. Late, replayed and oversized frames cannot bank energy.
    internal sealed class Credit
    {
        private uint sequence;
        private long expires;
        private float left;
        internal bool Receive(byte[] data,int pos,int length,Guid nonce,long now)
        {
            if(nonce==Guid.Empty || length!=Length || !Wire.Reserved(data,pos,length) || data[pos+5]!=Kind)return false;
            var expected=nonce.ToByteArray();
            for(int i=0;i<16;++i)if(data[pos+6+i]!=expected[i])return false;
            uint next=BitConverter.ToUInt32(data,pos+22);
            ushort ms=BitConverter.ToUInt16(data,pos+26);
            if(next<=sequence || ms==0 || ms>500)return false;
            sequence=next;
            expires=now+Stopwatch.Frequency*3/4;
            left=ms/1000f;
            return true;
        }

        internal float Take(float seconds,long now)
        {
            if(now>=expires || !(seconds>0))return 0;
            float amount=Math.Min(left,seconds);
            left-=amount;
            return amount;
        }
        internal void Revoke(){left=0;expires=0;}
    }
}
