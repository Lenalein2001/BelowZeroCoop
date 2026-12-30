using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Subnautica.API.Extensions;
using Subnautica.Events.EventArgs;
using Subnautica.Client.Synchronizations.Processors.Player;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class LegacyIntegration
{
    internal static float ChargeRoom(float charge,float capacity,float budget)
    {
        if (!(charge>=0 && capacity>charge && budget>0) || float.IsInfinity(capacity) || float.IsInfinity(budget)) return 0;
        return System.Math.Min(capacity-charge,budget);
    }

    // Stock BZ MP only checks the held tool. Send changed backpack items
    // through the same inventory processor at most once per second per tool,
    // with a final update when swimming stops or the target changes.
    private static Pickupable pending;
    private static float dirtyAt,lastCharge;

    private static void Flush(Inventory bag)
    {
        var target=pending;
        pending=null;
        if(!target || !bag || bag.container==null || !bag.container.Contains(target) ||
            !Subnautica.API.Features.World.IsLoaded || Runtime.Current==null)return;
        try
        {
            string id=target.gameObject.GetIdentityId();
            if(!string.IsNullOrEmpty(id))
                ToolEnergyProcessor.OnToolBatteryEnergyChanged(new ToolBatteryEnergyChangedEventArgs(id,target));
        }
        catch(System.Exception e){Debug.LogWarning("[BZ Mods] Couldn't sync the charged item. "+e.Message);}
    }

    private static void Changed(Inventory bag,Pickupable item)
    {
        if(pending!=item)
        {
            if(pending)Flush(bag);
            pending=item;
            dirtyAt=Time.unscaledTime;
        }
        lastCharge=Time.unscaledTime;
    }

    // Sample before vanilla charges the hand. A finishing tick must never pay a second item.
    [HarmonyPrefix,HarmonyPatch(typeof(UpdateSwimCharge),"FixedUpdate")]
    private static void Fins(UpdateSwimCharge __instance)
    {
        if(pending && (Time.unscaledTime-dirtyAt>=1 || Time.unscaledTime-lastCharge>=.15f))Flush(Inventory.main);
        if (!VortexPolicy.On(Key.SwimCharge)) return;
        var bag=Inventory.main;
        var player=Player.main;
        if (!bag || !player || bag.container==null || bag.equipment==null ||
            bag.equipment.GetCount(TechType.SwimChargeFins)==0 || !player.IsUnderwater() ||
            !player.TryGetComponent<Rigidbody>(out var body) || body.velocity.sqrMagnitude<=4f ||
            !GameModeManager.GetOption<bool>(GameOption.TechnologyRequiresPower)) return;

        float budget=__instance.chargePerSecond*Transport.ChargeTime(Time.deltaTime);
        if(!(budget>0))return;
        var held=bag.GetHeldTool();
        if (held && held.TryGetComponent<EnergyMixin>(out var active) && active.charge<active.capacity) return;
        bool loose=VortexPolicy.On(Key.LooseBatteries);
        foreach (var entry in bag.container)
        {
            var item=entry.item;
            if (!item || (held && held.gameObject==item.gameObject)) continue;
            if (item.TryGetComponent<EnergyMixin>(out var tool))
            {
                float amount=ChargeRoom(tool.charge,tool.capacity,budget);
                if (amount>0 && tool.AddEnergy(amount)){Changed(bag,item);return;}
            }
            else if (loose && item.TryGetComponent<Battery>(out var cell))
            {
                float amount=ChargeRoom(cell.charge,cell.capacity,budget);
                if (amount<=0) continue;
                cell.charge+=amount;
                Changed(bag,item);
                return;
            }
        }
    }

    // Work on the local backpack only. World and shared storage tooltips are read-only.
    private static readonly AccessTools.FieldRef<MetalDetector,List<TechType>> Targets=
        AccessTools.FieldRefAccess<MetalDetector,List<TechType>>("detectableTechTypes");
    private static readonly AccessTools.FieldRef<MetalDetector,int> TargetIndex=
        AccessTools.FieldRefAccess<MetalDetector,int>("targetTechTypeIndex");
    private static int scrolledFrame=-1;

    internal static int Cycle(int index,int count,float wheel)
    {
        if (count<2 || index<0 || index>=count || wheel==0) return index;
        return (index+count+(wheel>0 ? 1 : -1))%count;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(TooltipFactory),"ItemActions")]
    private static void Detector(StringBuilder __0,InventoryItem __1)
    {
        if (!VortexPolicy.On(Key.UiTweaks) || __1==null || !__1.item ||
            !__1.item.TryGetComponent<MetalDetector>(out var detector) || !Inventory.main ||
            !Inventory.main.container.Contains(__1) || !detector.TryGetComponent<EnergyMixin>(out var energy) || energy.charge<=0) return;
        var choices=Targets(detector);
        ref int index=ref TargetIndex(detector);
        if (choices.Count<2 || index<0 || index>=choices.Count) return;
        float wheel=Input.mouseScrollDelta.y;
        if (wheel!=0 && scrolledFrame!=Time.frameCount && Player.main && Player.main.GetPDA().isFocused)
        {
            index=Cycle(index,choices.Count,wheel);
            scrolledFrame=Time.frameCount;
        }
        __0.Append("\nScroll to change target: ").Append(Language.main.Get(choices[index]));
    }

    internal static int TabIndex(int number,int count) => number>=1 && number<=9 && number<=count ? number-1 : -1;

    private static int Shortcut(int count)
    {
        if (!Input.anyKeyDown || !VortexPolicy.On(Key.UiTweaks) || GameInput.IsScanningInput() ||
            (EventSystem.current && EventSystem.current.currentSelectedGameObject)) return -1;
        for (int n=1;n<=9;++n)
            if (Input.GetKeyDown(KeyCode.Alpha0+n)) return TabIndex(n,count);
        return -1;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_PDA),"OnUpdate")]
    private static void Tabs(uGUI_PDA __instance,List<PDATab> ___currentTabs)
    {
        if (!__instance.focused || __instance.introActive || !__instance.toolbarCanvasGroup.interactable) return;
        int index=Shortcut(___currentTabs.Count);
        if (index>=0) __instance.OnToolbarClick(index,0);
    }

    private static int builderIcons;
    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_BuilderMenu),"Update")]
    private static void BuilderTabs(uGUI_BuilderMenu __instance,Dictionary<string,TechType> ___items)
    {
        if (!__instance.focused || !uGUI_BuilderMenu.IsOpen()) return;
        // SetSprite updates the foreground in place. Don't recreate the grid,
        // change the active tab or interrupt selection while images arrive.
        if(builderIcons!=WorkshopIcons.Revision && ___items!=null && __instance.iconGrid)
        {
            builderIcons=WorkshopIcons.Revision;
            foreach(var pair in ___items)
                if(WorkshopArt.Slot(Modules.Entry(pair.Value)?.Name)>=0)
                    __instance.iconGrid.SetSprite(pair.Key,SpriteManager.Get(pair.Value));
        }
        int index=Shortcut(__instance.TabCount);
        if (index>=0) __instance.OnToolbarClick(index,0);
    }

    internal static NotificationManager.Group GroupFor(PDATab tab) => tab switch
    {
        PDATab.Inventory => NotificationManager.Group.Inventory,
        PDATab.Journal => NotificationManager.Group.Blueprints,
        PDATab.Ping => NotificationManager.Group.Pings,
        PDATab.Gallery => NotificationManager.Group.Gallery,
        PDATab.Log => NotificationManager.Group.Log,
        PDATab.Encyclopedia => NotificationManager.Group.Encyclopedia,
        _ => NotificationManager.Group.Undefined
    };

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_PDA),nameof(uGUI_PDA.OnToolbarClick))]
    private static void Dismiss(int __0,int __1,List<PDATab> ___currentTabs)
    {
        if (__1!=1 || !VortexPolicy.On(Key.UiTweaks) || __0<0 || __0>=___currentTabs.Count) return;
        var group=GroupFor(___currentTabs[__0]);
        var manager=NotificationManager.main;
        if (group==NotificationManager.Group.Undefined || !manager || manager.GetCount(group)==0) return;
        foreach (var id in manager.Serialize().notifications.Keys)
            if (id.group==group) manager.Remove(group,id.key);
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_PDA),nameof(uGUI_PDA.GetToolbarTooltip))]
    private static void TabHint(int __0,TooltipData __1,List<PDATab> ___currentTabs)
    {
        if (!VortexPolicy.On(Key.UiTweaks) || __0<0 || __0>=___currentTabs.Count) return;
        if (__0<9) __1.prefix.Append("  [").Append(__0+1).Append(']');
        var group=GroupFor(___currentTabs[__0]);
        if (group!=NotificationManager.Group.Undefined && NotificationManager.main &&
            NotificationManager.main.GetCount(group)>0) __1.prefix.Append("\nRight-click to clear notifications");
    }

    [HarmonyPostfix,HarmonyPatch(typeof(uGUI_BuilderMenu),nameof(uGUI_BuilderMenu.GetToolbarTooltip))]
    private static void BuilderHint(uGUI_BuilderMenu __instance,int __0,TooltipData __1)
    {
        if (VortexPolicy.On(Key.UiTweaks) && __0>=0 && __0<9 && __0<__instance.TabCount)
            __1.prefix.Append("  [").Append(__0+1).Append(']');
    }
}

// Use the existing arm and save ID. Remote arm replicas must never add local forces.
[HarmonyPatch]
internal static class LegacyIntegrationGrapple
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> Arms()
    {
        yield return AccessTools.Method(typeof(ExosuitGrapplingArm),"IExosuitArm.OnUseDown");
        yield return AccessTools.Method(typeof(ExosuitGrapplingArm),"OnHit");
        yield return AccessTools.Method(typeof(ExosuitGrapplingArm),"FixedUpdate");
    }

    internal static float Upgrade(float stock) => stock switch
    {
        2f => .5f,
        35f => 50f,
        25f => 50f,
        15f => 20f,
        400f => 600f,
        _ => stock
    };

    private static float Tune(float stock,ExosuitGrapplingArm arm)
    {
        if (!VortexPolicy.On(Key.GrappleUpgrade) || !Player.main ||
            Player.main.GetVehicle() is not Exosuit suit || !arm.transform.IsChildOf(suit.transform)) return stock;
        return Upgrade(stock);
    }

    [HarmonyTranspiler]
    internal static IEnumerable<CodeInstruction> TuneArm(IEnumerable<CodeInstruction> instructions,MethodBase original)
    {
        // OnHit uses 25 for both the fallback aim point and velocity, then 15 for audio.
        int aim=0;
        var adjust=AccessTools.Method(typeof(LegacyIntegrationGrapple),nameof(Tune));
        foreach (var op in instructions)
        {
            yield return op;
            if (op.opcode!=OpCodes.Ldc_R4 || op.operand is not float value) continue;
            bool change=original.Name switch
            {
                "IExosuitArm.OnUseDown" => value is 35f or 2f,
                "OnHit" => value==25f && ++aim==2,
                "FixedUpdate" => value is 15f or 400f or 35f,
                _ => false
            };
            if (!change) continue;
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Call,adjust);
        }
    }
}
