using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
#if COOP
using Subnautica.Client.Core;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Server.Core;
using Subnautica.Server.Processors.Building;
#endif

namespace BelowZeroMods;

[HarmonyPatch]
internal static class GameplayTweaks
{
    internal static float Scale(float value,Key key,Rules rules) =>
        rules == null || value<=0 ? value : value * (rules[key]/100f);

    // Time arguments preserve the game's own game-mode checks, critical
    // warnings, starvation damage and existing overfilled hunger bar.
    [HarmonyPrefix,HarmonyPatch(typeof(Survival),"UpdateFoodStats")]
    private static void Hunger(ref float __0) => __0=Scale(__0,Key.FoodLoss,Runtime.Current);

    [HarmonyPrefix,HarmonyPatch(typeof(Survival),"UpdateWaterStats")]
    private static void Thirst(ref float __0) => __0=Scale(__0,Key.WaterLoss,Runtime.Current);

    [HarmonyPostfix,HarmonyPatch(typeof(Player),"GetOxygenPerBreath")]
    private static void Oxygen(ref float __result) => __result=Scale(__result,Key.OxygenCost,Runtime.Current);

    internal static float Threshold() => Runtime.Current?[Key.HealThreshold] ?? 150;

    [HarmonyTranspiler,HarmonyPatch(typeof(Survival),"UpdateHunger")]
    private static IEnumerable<CodeInstruction> Regen(IEnumerable<CodeInstruction> instructions)
    {
        int found=0;
        foreach(var i in instructions)
        {
            if (i.opcode==OpCodes.Ldc_R4 && i.operand is float threshold && threshold==150f)
            {
                i.opcode=OpCodes.Call;
                i.operand=AccessTools.Method(typeof(GameplayTweaks),nameof(Threshold));
                ++found;
            }
            yield return i;
        }
        if(found!=1) throw new InvalidOperationException("Unexpected BZ hunger threshold.");
    }

    [HarmonyPostfix,HarmonyPatch(typeof(Constructable),"GetConstructInterval")]
    private static void Construction(ref float __result)
    {
        var rules=Runtime.Current;
        // Don't accelerate the game's instant-build path or skip ingredients on a slow frame.
        if(rules!=null && __result>=0.2f)
            __result=Math.Max(Math.Min(__result,Time.deltaTime*1.01f),__result*100f/rules[Key.BuildSpeed]);
    }

#if COOP
    // The host computes energy demand and pays the real power cost per charge.
    [HarmonyPrefix,HarmonyPatch(typeof(Subnautica.Server.Logic.Furnitures.BatteryCharger),"GetSingleChargeTheBatteries")]
    private static void Charge(ref float __1)
    {
        if (Transport.IsHost) __1=Scale(__1,Key.Charging,Runtime.Current);
    }
#else
    [HarmonyPrefix,HarmonyPatch(typeof(Charger),"Update")]
    private static void ChargerStart(Charger __instance,out float __state)
    {
        __state=__instance.chargeSpeed;
        __instance.chargeSpeed=Scale(__state,Key.Charging,Runtime.Current);
    }

    [HarmonyFinalizer,HarmonyPatch(typeof(Charger),"Update")]
    private static void ChargerEnd(Charger __instance,float __state) => __instance.chargeSpeed=__state;
#endif
}

[HarmonyPatch]
internal static class BuildingTweaks
{
    private struct Placement
    {
        internal bool Active, Original;
        internal List<SurfaceType> Surfaces;
    }

    internal static bool Furnishing(TechType type) =>
#if COOP
        MonitorItems.IsScreen(type) ||
#endif
        Workshop.IsLocker(type) || type is TechType.Locker or TechType.SmallLocker or
        TechType.Bench or TechType.StarshipChair or TechType.StarshipChair2 or TechType.StarshipChair3 or
        TechType.Sign or TechType.PictureFrame or TechType.SingleWallShelf or TechType.PlanterShelf or
        TechType.BarTable or TechType.LabCounter or TechType.CoffeeVendingMachine or TechType.VendingMachine or
        TechType.BatteryCharger or TechType.PowerCellCharger or TechType.Trashcans or TechType.LabTrashcan;

    internal static int Allowed(TechType type, Rules rules) => rules==null || !Furnishing(type) ? 0 :
        rules[Key.Attach] | (rules[Key.Ceiling]<<1) | (rules[Key.BuildFree]<<2) | (rules[Key.BuildLock]<<3)
#if COOP
        | (VortexPolicy.Available(Key.SnapGrid) ? rules[Key.SnapGrid]<<4 : 0)
#endif
        ;
    private static int used;
    private static bool ceiling;

    private static bool skipAttach, free, locked, checking;
#if COOP
    private static bool skipGrid;
#endif
    private static Collider hit;
    private static SubRoot room;
    private static Vector3 origin, offset;
    private static Quaternion orientation;
    private static Rules permission;
    private static int lockedFlags;

    [HarmonyPostfix,HarmonyPatch(typeof(Builder),nameof(Builder.End))]
    private static void Reset()
    {
        hit=null;
        room=null;
        permission=null;
        locked=free=skipAttach=checking=false;
#if COOP
        skipGrid=false;
#endif
        used=lockedFlags=0;
    }

    [HarmonyPrefix,HarmonyPatch(typeof(Builder),nameof(Builder.Update))]
    private static void Controls(Vector3 ___placePosition,Quaternion ___placeRotation,float ___placeMaxDistance)
    {
        if(!Builder.isPlacing || !Player.main || !Furnishing(Builder.lastTechType)) { Reset(); return; }
        var rules=Runtime.Current;
        if(!ReferenceEquals(rules,permission)) { Reset(); permission=rules; }
        int allow=Allowed(Builder.lastTechType,rules);
        if(allow==0) return;
        var current=Player.main.GetCurrentSub();
        if(locked && (!hit || !hit.enabled || !hit.gameObject.activeInHierarchy || !room || current!=room ||
            (Player.main.transform.position-(origin+offset)).sqrMagnitude>___placeMaxDistance*___placeMaxDistance))
            locked=false;
        if(GameInput.IsScanningInput() || Time.timeScale<=0) return;
#if COOP
        if((allow&16)!=0 && Input.GetKeyDown(KeyCode.Mouse2))
        {
            locked=false;
            skipGrid=!skipGrid;
            Notices.Enqueue(skipGrid?"Furniture grid off":"Furniture grid on");
            return;
        }
#endif
        if((allow&1)!=0 && Input.GetKeyDown(KeyCode.T))
        {
            locked=false;
            skipAttach=!skipAttach;
            Notices.Enqueue(skipAttach?"Furniture attachment off":"Furniture attachment on");
            return;
        }
        if((allow&4)!=0 && Input.GetKeyDown(KeyCode.G))
        {
            locked=false;
            free=!free;
            Notices.Enqueue(free?"Free placement on":"Free placement off");
            return;
        }
        if((allow&8)!=0 && Input.GetKeyDown(KeyCode.F))
        {
            if(locked) { locked=false; Notices.Enqueue("Preview unlocked"); return; }
            if(!Builder.canPlace || !hit || !current || !current.isBase)
            {
                Notices.Enqueue("Aim at a valid spot in your base first.");
                return;
            }
            origin=___placePosition;
            orientation=___placeRotation;
            room=current;
            offset=Vector3.zero;
            lockedFlags=used|8;
            locked=true;
            Notices.Enqueue("Preview locked. Use the number pad to adjust it.");
        }
        if(!locked) return;
        if(Input.GetKeyDown(KeyCode.KeypadDivide)) { offset=Vector3.zero; return; }
        int Axis(KeyCode a,KeyCode b) => (Input.GetKeyDown(a)?1:0)-(Input.GetKeyDown(b)?1:0);
        int x=Axis(KeyCode.Keypad6,KeyCode.Keypad4), z=Axis(KeyCode.Keypad8,KeyCode.Keypad2);
#if COOP
        float angle=ExtraIntegration.RotationDegrees((allow&16)!=0,locked,
            Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl),
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),x);
        if(angle!=0)
        {
            orientation=Quaternion.AngleAxis(angle,room.transform.up)*orientation;
            lockedFlags|=16;
            return;
        }
#endif
        int y=Axis(KeyCode.KeypadPlus,KeyCode.KeypadMinus);
        if((x|y|z)==0) return;
        var right=Vector3.ProjectOnPlane(orientation*Vector3.right,Vector3.up).normalized;
        if(right.sqrMagnitude<.5f) right=Vector3.right;
        var delta=right*x+Vector3.Cross(right,Vector3.up)*z+Vector3.up*y;
        offset=Vector3.ClampMagnitude(offset+delta*.05f,.5f);
    }

    [HarmonyPrefix,HarmonyPatch(typeof(Builder),"UpdateAllowed")]
    private static void Enter() => checking=true;
    [HarmonyFinalizer,HarmonyPatch(typeof(Builder),"UpdateAllowed")]
    private static void Exit() => checking=false;

    // Only ignore finished, nonstructural furniture in the current base.
    [HarmonyPostfix,HarmonyPatch(typeof(Builder),nameof(Builder.CheckSpace),typeof(Vector3),typeof(Quaternion),
        typeof(List<OrientedBounds>),typeof(int),typeof(Collider),typeof(List<GameObject>))]
    private static void Overlap(List<GameObject> __5)
    {
        if(!checking || (used&4)==0 || __5==null || !Player.main) return;
        var root=Player.main.GetCurrentSub();
        if(!root || !root.isBase) return;
        for(int i=__5.Count-1;i>=0;--i)
        {
            var obj=__5[i];
            var part=obj ? obj.GetComponentInParent<Constructable>() : null;
            if(part && part.constructed && Furnishing(part.techType) && part.GetComponentInParent<SubRoot>()==root)
                __5.RemoveAt(i);
        }
    }

    [HarmonyPrefix,HarmonyPatch(typeof(Builder),"CheckAsSubModule")]
    private static bool Start(TechType ___constructableTechType,ref bool ___allowedOnConstructables,
        ref List<SurfaceType> ___allowedSurfaceTypes,out Placement __state,ref bool __result,ref Collider __0,
        ref Vector3 ___placePosition,ref Quaternion ___placeRotation,ref GameObject ___placementTarget)
    {
        __state=default;
        used=0;
        ceiling=false;
        int allow=Allowed(___constructableTechType,Runtime.Current);
        if(allow==0 || ___allowedSurfaceTypes==null) return true;
        if(locked && hit && (allow&lockedFlags)==lockedFlags)
        {
            used=lockedFlags;
            ___placePosition=origin+offset;
            ___placeRotation=orientation;
            ___placementTarget=hit.gameObject;
            __0=hit;
            __result=true;
            return false;
        }
        hit=null;
        __state=new Placement { Active=true,Original=___allowedOnConstructables,Surfaces=___allowedSurfaceTypes };
        if ((allow&1)!=0 && !skipAttach) ___allowedOnConstructables=true;
        bool freeRequest=free;
#if COOP
        if((allow&4)!=0 && VortexPolicy.On(Key.Aeyos) && !GameInput.IsScanningInput() && Input.GetKey(KeyCode.X))
            freeRequest=true;
#endif
        if(freeRequest && (allow&4)!=0 && Player.main && Player.main.GetCurrentSub() && Player.main.GetCurrentSub().isBase)
        {
            used=4;
            ___allowedSurfaceTypes=new List<SurfaceType>{SurfaceType.Wall,SurfaceType.Ground};
            if((allow&2)!=0 || __state.Surfaces.Contains(SurfaceType.Ceiling)) ___allowedSurfaceTypes.Add(SurfaceType.Ceiling);
        }
        else if((allow&2)!=0 && ___allowedSurfaceTypes.Contains(SurfaceType.Wall) &&
            !___allowedSurfaceTypes.Contains(SurfaceType.Ceiling))
            ___allowedSurfaceTypes=new List<SurfaceType>(___allowedSurfaceTypes){SurfaceType.Ceiling};
        return true;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(Builder),"CheckSurfaceType")]
    private static void Surface(SurfaceType __0) => ceiling=__0==SurfaceType.Ceiling;

    [HarmonyFinalizer,HarmonyPatch(typeof(Builder),"CheckAsSubModule")]
    private static void Finish(Placement __state,bool __result,Collider __0,GameObject ___placementTarget,
        ref bool ___allowedOnConstructables,ref List<SurfaceType> ___allowedSurfaceTypes)
    {
        if(!__state.Active) return;
        bool attach=!__state.Original && ___allowedOnConstructables;
        bool extra=ceiling && !__state.Surfaces.Contains(SurfaceType.Ceiling);
        ___allowedOnConstructables=__state.Original;
        ___allowedSurfaceTypes=__state.Surfaces;
        if(!__result) return;
        hit=__0;
        if(extra) used|=2;
        if(attach && ___placementTarget && ___placementTarget.GetComponentInParent<Constructable>()) used|=1;
    }

#if COOP
    // Apply the preview adjustment before UpdateAllowed checks the occupied
    // space. Preserve the surface plane, including the offset of a rotated base.
    internal static Vector3 GridPoint(Vector3 p,Vector3 normal,int cm)
    {
        if(cm<5 || cm>50 || cm%5!=0) return p;
        float Round(float v)=>(float)(Math.Round(v*100d/cm,MidpointRounding.AwayFromZero)*cm/100d);
        if(Math.Abs(normal.y)>.999f) return new Vector3(Round(p.x),p.y,Round(p.z));
        if(Math.Abs(normal.x)>.999f) return new Vector3(p.x,Round(p.y),Round(p.z));
        if(Math.Abs(normal.z)>.999f) return new Vector3(Round(p.x),Round(p.y),p.z);
        return p;
    }

    [HarmonyPostfix,HarmonyPatch(typeof(Builder),"SetPlaceOnSurface")]
    private static void Align(RaycastHit __0,ref Vector3 __1)
    {
        if(!checking || skipGrid || locked || !VortexPolicy.On(Key.SnapGrid) ||
            !Furnishing(Builder.lastTechType) || !Player.main || !__0.collider)return;
        var root=Player.main.GetCurrentSub();
        if(!root || !root.isBase || __0.collider.GetComponentInParent<SubRoot>()!=root)return;
        var tr=root.transform;
        var point=tr.InverseTransformPoint(__1);
        var snapped=GridPoint(point,tr.InverseTransformDirection(__0.normal),Runtime.Current?[Key.SnapStep]??0);
        if(snapped==point)return;
        __1=tr.TransformPoint(snapped);
        used|=16;
    }

    // Furniture carries its actual rotation in the quaternion. Keep its stock
    // lastRotation in the low bits and remove the marker before persistence.
    private const int Marker=0x5b400000;

    [HarmonyPrefix,HarmonyPatch(typeof(NetworkClient),nameof(NetworkClient.SendPacket))]
    private static void Mark(NetworkPacket __0)
    {
        if(used!=0 && __0 is ConstructionGhostTryPlacingArgs packet && !packet.IsBasePiece &&
            !packet.IsError && packet.TechType==Builder.lastTechType && Furnishing(packet.TechType) &&
            packet.LastRotation>=0 && packet.LastRotation<=65535)
            packet.LastRotation=Marker | (used<<16) | packet.LastRotation;
    }

    internal static bool Validate(ConstructionGhostTryPlacingArgs packet,AuthorizationProfile profile,Rules rules)
    {
        if((packet.LastRotation & unchecked((int)0xffe00000))!=Marker) return true;
        int requested=(packet.LastRotation>>16)&31;
        packet.LastRotation &= 65535;
        var q=packet.Rotation;
        if(requested==0 || (Allowed(packet.TechType,rules)&requested)!=requested || packet.IsBasePiece ||
            !packet.IsCanPlace || profile?.IsAuthorized!=true || !profile.IsFullConnected ||
            profile.Position==null || packet.Position==null || q==null) return false;
        float len=q.X*q.X+q.Y*q.Y+q.Z*q.Z+q.W*q.W;
        float x=profile.Position.X-packet.Position.X, y=profile.Position.Y-packet.Position.Y, z=profile.Position.Z-packet.Position.Z;
        return len>=0.98f && len<=1.02f && x*x+y*y+z*z<=81;
    }

    [HarmonyPrefix,HarmonyPatch(typeof(GhostTryPlacingProcessor),nameof(GhostTryPlacingProcessor.OnExecute))]
    private static void Approve(AuthorizationProfile profile,NetworkPacket networkPacket)
    {
        if(networkPacket is ConstructionGhostTryPlacingArgs packet &&
            !Validate(packet,profile,Transport.IsHost ? Runtime.Current : null)) packet.IsError=true;
    }
#endif
}
