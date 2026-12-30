using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Linq;
using HarmonyLib;
using Subnautica.API.Features;
using Subnautica.API.Extensions;
using Subnautica.Network.Models.Server;
using Subnautica.Server.Core;
using ServerCrafter=Subnautica.Server.Logic.Furnitures.Crafter;
using ClientCrafter=Subnautica.Client.Synchronizations.Processors.Metadata.CrafterProcessor;
using Metadata=Subnautica.Network.Models.Metadata;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class BatchJob
{
    // BZ MP calls LogicCraft on live updates and when restoring a station.
    // Replace the count rather than multiplying a previously restored value.
    [HarmonyPostfix,HarmonyPatch(typeof(ZeroGame),"LogicCraft")]
    private static void Output(GhostCrafter __0,TechType __1,float __3)
    {
        int count=BatchAuthority.Copies(__3);
        if(count>1 && __0 && __0.logic)
            __0.logic.numCrafted=TechData.GetCraftAmount(__1)*count;
    }

    [ThreadStatic] private static bool restoring;

    [HarmonyPrefix,HarmonyPatch(typeof(ClientCrafter),"OnDataReceived")]
    private static void Snapshot(bool __3,out bool __state)
    {
        __state=restoring;
        restoring=__3;
    }

    [HarmonyFinalizer,HarmonyPatch(typeof(ClientCrafter),"OnDataReceived")]
    private static void Restore(bool __state) => restoring=__state;

    // Native ZeroGame.Craft pays for one recipe on the owner only. A silent
    // station snapshot must reconstruct the job without charging it again.
    [HarmonyPrefix,HarmonyPatch(typeof(ZeroGame),"Craft")]
    private static void Pay(GhostCrafter __0,TechType __1,float __2,float __3,ref bool __4)
    {
        int count=BatchAuthority.Copies(__3);
        if(count<=1 || !__4 || !__0 || !__0.logic) return;
        if(restoring || (__0.logic.craftingTechType==__1 && __0.logic.timeCraftingBegin==__2))
        {
            __4=false;
            return;
        }
        for(int i=1;i<count;++i) CrafterLogic.ConsumeResources(__1);
    }

    private static float Energy(float unit,MetadataComponentArgs packet) =>
        unit*BatchAuthority.Copies(packet.Component.GetComponent<Metadata.Crafter>().CraftingDuration);

    // Native 3.0.5 reserves the station on receipt, before it checks power
    // in the Unity queue. Release that reservation if power changed meanwhile.
    private static bool Ready(MetadataComponentArgs packet)
    {
        var job=packet.Component.GetComponent<Metadata.Crafter>();
        var station=job?.CrafterClone;
        int count=BatchAuthority.Copies(job?.CraftingDuration??0);
        if(count==1) return true;
        if(station==null || station.CraftingTechType!=job.CraftingTechType ||
            station.CraftingDuration!=job.CraftingDuration) return false;
        var logic=Server.Instance.Logices;
        var owner=packet.GetPacketOwnerId();
        var profile=Server.Instance.Players.Values.FirstOrDefault(p=>p?.PlayerId==owner);
        if(!BatchAuthority.StillFunded(profile,job.CraftingTechType,count))
        {
            station.TryPickup();
            return false;
        }
        if(logic.World.IsStaticFabricator(packet.UniqueId)) return true;
        var obj=Network.Identifier.GetGameObject(packet.UniqueId,false);
        var machine=obj ? obj.GetGhostCrafter() : null;
        if(machine && SortBulk.Powered(machine) &&
            (!machine.needsPower || !logic.PowerConsumer.IsTechnologyRequiresPower() ||
                (SortBulk.Power(machine) is PowerRelay relay && relay && relay.GetPower()>=5f*count))) return true;
        station.TryPickup();
        return false;
    }

    // Scale both the checks and the debit in MP's existing queue, including
    // vehicle power. Fail patch binding on incompatible queue layouts.
    [HarmonyTranspiler,HarmonyPatch(typeof(ServerCrafter),"OnUpdate")]
    private static IEnumerable<CodeInstruction> Power(IEnumerable<CodeInstruction> input,ILGenerator generator)
    {
        var code=new List<CodeInstruction>(input);
        int dequeue=code.FindIndex(i=>i.operand is System.Reflection.MethodInfo method && method.Name=="Dequeue");
        if(dequeue<0 || code[dequeue+1].opcode!=OpCodes.Stloc_1 ||
            code.Count(i=>i.Calls(AccessTools.PropertyGetter(typeof(ServerCrafter),"EnergyAmount")))!=4)
            throw new InvalidOperationException("Unsupported multiplayer fabricator queue.");
        Label next=generator.DefineLabel();
        int loop=code.FindLastIndex(i=>i.Calls(AccessTools.PropertyGetter(typeof(ServerCrafter),"Queue")))-1;
        code[loop].labels.Add(next);
        for(int index=0;index<code.Count;++index)
        {
            var op=code[index];
            yield return op;
            if(index==dequeue+1)
            {
                yield return new CodeInstruction(OpCodes.Ldloc_1);
                yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(BatchJob),nameof(Ready)));
                yield return new CodeInstruction(OpCodes.Brfalse,next);
            }
            if(op.Calls(AccessTools.PropertyGetter(typeof(ServerCrafter),"EnergyAmount")))
            {
                yield return new CodeInstruction(OpCodes.Ldloc_1);
                yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(BatchJob),nameof(Energy)));
            }
        }
    }
}
