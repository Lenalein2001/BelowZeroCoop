using BelowZeroMods;
using HarmonyLib;
using System.Linq;
using System.Reflection.Emit;
using System;
using System.Collections.Generic;
using Subnautica.Network.Models.Server;
using Subnautica.Network.Structures;
using Subnautica.Server.Core;

internal static partial class Integration
{
    private static void LegacyIntegrationTests()
    {
        var swimmer=new AuthorizationProfile{IsAuthorized=true,IsFullConnected=true,Health=70,Position=new ZeroVector3(0,-20,0)};
        var packet=new PlayerUpdatedArgs{Equipments=new List<TechType>{TechType.None,TechType.None,TechType.None,TechType.SwimChargeFins}};
        long start=SwimAuthority.Now, half=System.Diagnostics.Stopwatch.Frequency/2;
        var track=new SwimAuthority.Track();
        int Move(int time,int x,int y=-20)
        {
            swimmer.Position=new ZeroVector3(x,y,0);
            return track.Observe(swimmer,packet,start+time*half);
        }
        Check(Move(0,0)==0 && Move(1,0)==0 && Move(2,2)==500,"host measures real elapsed travel");
        Check(Move(3,202)==0 && Move(4,204,1)==0 && Move(5,206)==0,"teleports, air and reentry grant nothing");
        swimmer.VehicleId="seatruck";
        Check(Move(6,208)==0,"vehicles cannot charge backpack");
        swimmer.VehicleId=null;
        packet.Equipments[3]=TechType.Fins;
        Check(Move(7,210)==0,"ordinary fins grant nothing");
        packet.Equipments[3]=TechType.SwimChargeFins;
        Check(Move(8,212)==0 && Move(12,214)==0 && Move(13,216)==500,"delayed samples have no saved credit");
        var credit=new SwimAuthority.Credit();
        Guid session=Guid.NewGuid();
        var msg=SwimAuthority.Frame(session,1,300);
        bool Grant(byte[] bytes)=>credit.Receive(bytes,0,bytes.Length,session,start);
        Check(!Grant(SwimAuthority.Frame(Guid.NewGuid(),1,300)) && !Grant(SwimAuthority.Frame(session,1,501)) &&
            !Grant(msg.Take(26).ToArray()) && credit.Take(1,start)==0,"only a complete bounded grant for this connection");
        Check(Grant(msg) && !Grant(msg) && credit.Take(.2f,start)==.2f &&
            credit.Take(.5f,start)<.101f && credit.Take(1,start)==0,"no replay or overspend");
        Check(Grant(SwimAuthority.Frame(session,2,500)) && credit.Take(1,start+half*2)==0,"unspent credit expires");
        Check(Grant(SwimAuthority.Frame(session,3,200)),"fresh grant");
        credit.Revoke();
        Check(credit.Take(1,start)==0 && !Grant(SwimAuthority.Frame(session,3,200)),"live switch revokes credit");
        Check(LegacyIntegration.ChargeRoom(99.9f,100,1)<.101f &&
            LegacyIntegration.ChargeRoom(90,100,.25f)==.25f,"fins respect remaining capacity and tick budget");
        Check(LegacyIntegration.ChargeRoom(100,100,1)==0 && LegacyIntegration.ChargeRoom(0,0,1)==0 &&
            LegacyIntegration.ChargeRoom(float.NaN,100,1)==0 && LegacyIntegration.ChargeRoom(0,100,-1)==0,
            "full, absent and invalid batteries");
        Check(LegacyIntegration.TabIndex(1,6)==0 && LegacyIntegration.TabIndex(6,6)==5 &&
            LegacyIntegration.TabIndex(7,6)==-1 && LegacyIntegration.TabIndex(0,6)==-1,
            "number keys use visible tabs only");
        Check(LegacyIntegration.GroupFor(PDATab.Journal)==NotificationManager.Group.Blueprints &&
            LegacyIntegration.GroupFor(PDATab.Intro)==NotificationManager.Group.Undefined &&
            LegacyIntegration.GroupFor(PDATab.Encyclopedia)==NotificationManager.Group.Encyclopedia,
            "notification dismissal follows tab identity");
        Check(LegacyIntegrationGrapple.Upgrade(35f)==50 && LegacyIntegrationGrapple.Upgrade(2f)==.5f &&
            LegacyIntegrationGrapple.Upgrade(25f)==50 && LegacyIntegrationGrapple.Upgrade(400f)==600 &&
            LegacyIntegrationGrapple.Upgrade(15f)==20 && LegacyIntegrationGrapple.Upgrade(5f)==5,
            "Prawn arm performance and stock damage");
        Check(LegacyIntegration.Cycle(0,3,-1)==2 && LegacyIntegration.Cycle(2,3,1)==0 &&
            LegacyIntegration.Cycle(-1,0,1)==-1 && LegacyIntegration.Cycle(1,3,0)==1,"detector wraps unlocked targets");
        var harmony=new Harmony("bz.legacy.integration");
        Check(harmony.CreateClassProcessor(typeof(LegacyIntegration)).Patch().Count==7,"PDA, builder, detector and fins hooks");
        Check(harmony.CreateClassProcessor(typeof(LegacyIntegrationGrapple)).Patch().Count==3,"Prawn arm hooks");
        foreach (var name in new[]{"IExosuitArm.OnUseDown","OnHit","FixedUpdate"})
        {
            var method=AccessTools.Method(typeof(ExosuitGrapplingArm),name);
            var original=PatchProcessor.GetOriginalInstructions(method);
            var patched=LegacyIntegrationGrapple.TuneArm(original,method).ToList();
            var tuned=patched.Select((op,i)=>(op,i)).Where(x=>x.op.opcode==OpCodes.Call && Equals(x.op.operand,
                AccessTools.Method(typeof(LegacyIntegrationGrapple),"Tune"))).Select(x=>x.i).ToArray();
            int expected=name=="FixedUpdate" ? 3 : name=="OnHit" ? 1 : 2;
            Check(tuned.Length==expected && patched.Count==original.Count+2*expected,"Prawn arm IL "+name);
            if(name=="OnHit")
            {
                var constants=patched.Where(op=>op.opcode==OpCodes.Ldc_R4 && (float)op.operand==25f).ToArray();
                Check(constants.Length==2 && patched[tuned[0]-2]==constants[1],"only launch speed changes, not aim or audio");
            }
        }
    }
}
