using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Subnautica.Server.Core;
using Subnautica.Network.Models.Core;
using Subnautica.Network.Models.Server;
using Subnautica.Server.Processors.Building;
using Network=Subnautica.API.Features.Network;
using ConstructionLoad=Subnautica.Client.Synchronizations.InitialSync.ConstructionProcessor;

namespace BelowZeroMods;

[HarmonyPatch]
internal static class MonitorItems
{
    internal const TechType Small=(TechType)28512, Large=(TechType)28513;
    internal static readonly Module[] Entries={Make(Small,1),Make(Large,2)};
    private static Module Make(TechType id,int cost)=>new(id,id==Small?"ResourceMonitor":"ResourceMonitorLarge",
        id==Small?"Resource monitor":"Large resource monitor",
        "Wall display for public storage in this base. Aim at an item to check the stock or take one.",
        TechType.PictureFrame,TechType.Workbench,EquipmentType.None,false,
        new Ingredient(TechType.Glass,cost),new Ingredient(TechType.ComputerChip,cost),new Ingredient(TechType.AdvancedWiringKit,cost));
    internal static Module Lookup(TechType type)=>type==Small?Entries[0]:type==Large?Entries[1]:null;
    internal static bool IsScreen(TechType type)=>type is Small or Large;

    [HarmonyPostfix,HarmonyPatch(typeof(Subnautica.API.Extensions.TechExtensions),"IsFurniture")]
    private static void Furniture(TechType __0,ref bool __result)
    {
        if(IsScreen(__0))__result=true;
    }

    internal static void SetRecipe(Constructable body,TechType id)
    {
        var resources=new List<TechType>();
        foreach(var part in Lookup(id).Cost)
            for(int i=0;i<part.amount;i++)resources.Add(part.techType);
        body.techType=id;
        // OnProtoDeserialize can precede reconciliation. Construct and
        // DeconstructAsync both use this cache without a null check.
        AccessTools.Field(typeof(Constructable),"resourceMap").SetValue(body,resources);
    }

    internal static void Install(List<TechType> list,int position)
    {
        foreach(var item in Entries)
        {
            if(!list.Contains(item.Id))list.Insert(position,item.Id);
            position=list.IndexOf(item.Id)+1;
        }
    }

    // The picture frame mesh, wall mount, construction shader and collider belong
    // to the installed game. The existing screen transform gives us the bezel
    // plane. Never change the source prefab or ordinary picture frames.
    internal static void ConfigureScreen(GameObject root,TechType id)
    {
        var body=root.GetComponent<Constructable>();
        var photo=root.GetComponentInChildren<PictureFrame>(true);
        if(!IsScreen(id) || !body || !photo || !photo.imageRenderer ||
            body.techType!=TechType.PictureFrame && body.techType!=id)
            throw new InvalidOperationException("The resource monitor needs the Below Zero wall frame.");
        SetRecipe(body,id);
        (root.GetComponent<TechTag>()??root.AddComponent<TechTag>()).type=id;
        photo.enabled=false;
        photo.imageRenderer.enabled=false;
        var display=root.GetComponent<ResourceScreen>();
        if(!display)
        {
            display=root.AddComponent<ResourceScreen>();
            // Both the game and BZ MP clone only model for placement previews.
            // Scale the model, screen and trigger together, once per native frame.
            if(id==Small)
            {
                var scale=new Vector3(.65f,.65f,1);
                foreach(Transform child in root.transform)
                {
                    child.localPosition=Vector3.Scale(child.localPosition,scale);
                    child.localScale=Vector3.Scale(child.localScale,scale);
                }
                if(root.TryGetComponent<ConstructableBounds>(out var area))
                {
                    area.bounds.position=Vector3.Scale(area.bounds.position,scale);
                    area.bounds.extents=Vector3.Scale(area.bounds.extents,scale);
                }
            }
        }
        display.Face=photo.imageRenderer.transform;
        display.enabled=body.constructed;
    }

    // SetState enables all attached behaviours on completion, including
    // the original slideshow. Keep its hand events, never run the slideshow.
    [HarmonyPostfix,HarmonyPatch(typeof(Constructable),nameof(Constructable.SetState))]
    private static void State(Constructable __instance)
    {
        if(!IsScreen(__instance.techType))return;
        if(!__instance.TryGetComponent<PictureFrame>(out var photo))return;
        if(!__instance.TryGetComponent<ResourceScreen>(out _))
            ConfigureScreen(__instance.gameObject,__instance.techType);
        photo.enabled=false;
        if(photo.imageRenderer)photo.imageRenderer.enabled=false;
    }

    // BZ MP keeps the tech ID on its construction record, while Unity restores
    // the native prefab from the base's protobuf hierarchy. Reconcile both sides
    // before gameplay, including unfinished construction and late joiners.
    [HarmonyPostfix,HarmonyPatch(typeof(ConstructionLoad),nameof(ConstructionLoad.InitialConstructions))]
    private static void Reload(ref IEnumerator __result) => __result=Restore(__result);

    private static IEnumerator Restore(IEnumerator original)
    {
        while(original.MoveNext())yield return original.Current;
        var list=Network.Session.Current?.Constructions;
        if(list==null)yield break;
        foreach(var unit in list)
        {
            if(unit==null || !IsScreen(unit.TechType) || unit.IsStatic || string.IsNullOrEmpty(unit.UniqueId))continue;
            try
            {
                var body=Network.Identifier.GetComponentByGameObject<Constructable>(unit.UniqueId);
                if(body)ConfigureScreen(body.gameObject,unit.TechType);
            }
            catch(Exception e){Debug.LogWarning("[BZ Mods] Could not restore a resource monitor. "+e.Message);}
        }
    }

    internal static bool CanPlace(ConstructionGhostTryPlacingArgs p,AuthorizationProfile owner,Rules rules,bool known)
    {
        if(p==null || !IsScreen(p.TechType) || !known || rules?[Key.MonitorScreens]!=1 ||
            !p.IsCanPlace || p.IsBasePiece || p.IsError || p.BaseGhostComponent!=null ||
            p.Position==null || p.Rotation==null || string.IsNullOrWhiteSpace(p.UniqueId) || p.UniqueId.Length>128 ||
            string.IsNullOrWhiteSpace(p.SubrootId) || owner?.IsAuthorized!=true || !owner.IsFullConnected ||
            owner.Position==null || owner.SubrootId!=p.SubrootId || owner.IsFrozen || owner.IsStoryCinematicModeActive ||
            !(owner.Health>0) || !string.IsNullOrEmpty(owner.VehicleId))return false;
        var q=p.Rotation;
        float len=q.X*q.X+q.Y*q.Y+q.Z*q.Z+q.W*q.W;
        return len>=.98f && len<=1.02f && p.Position.Distance(owner.Position)<=81f;
    }

    [HarmonyPrefix,HarmonyPriority(Priority.Last),HarmonyPatch(typeof(GhostTryPlacingProcessor),nameof(GhostTryPlacingProcessor.OnExecute))]
    private static void Gate(AuthorizationProfile profile,NetworkPacket networkPacket)
    {
        if(networkPacket is not ConstructionGhostTryPlacingArgs p || !IsScreen(p.TechType))return;
        if(!Transport.IsHost || !VortexPolicy.On(Key.MonitorScreens) ||
            !CanPlace(p,profile,Runtime.Current,CraftAuthority.CanBuild(p.TechType)) ||
            Server.Instance.Storages.Construction.GetConstruction(p.UniqueId)!=null)p.IsError=true;
    }
}
