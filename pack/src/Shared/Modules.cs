using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using UWE;

namespace BelowZeroMods;

internal sealed class Module
{
    internal const float CraftSeconds = 5f;
    internal readonly TechType Id, Model, Unlock;
    internal readonly string Name, Title, Description;
    internal readonly EquipmentType Equipment;
    internal readonly ReadOnlyCollection<Ingredient> Cost;
    internal readonly bool Workbench;

    internal Module(TechType id, string name, string title, string description, TechType model, TechType unlock,
        EquipmentType equipment, bool workbench, params Ingredient[] cost)
    {
        Id = id;
        Name = "BZ" + name;
        Title = title;
        Description = description;
        Model = model;
        Unlock = unlock;
        Equipment = equipment;
        Workbench = workbench;
        Cost = Array.AsReadOnly(cost);
    }

    internal JsonValue Data()
    {
        var ingredients = new JsonValue(JsonValue.Type.Array);
        foreach (var part in Cost)
            ingredients.Add(new JsonValue {
                { TechData.propertyTechType, new JsonValue((int)part.techType) },
                { TechData.propertyAmount, new JsonValue(part.amount) }
            });
        var data = new JsonValue {
            { TechData.propertyTechType, new JsonValue((int)Id) },
            { TechData.propertyEquipmentType, new JsonValue((int)Equipment) },
            { TechData.propertySlotType, new JsonValue((int)(Equipment==EquipmentType.Hand ? QuickSlotType.Selectable : Equipment==EquipmentType.None ? QuickSlotType.None : QuickSlotType.Passive)) },
            { TechData.propertyIngredients, ingredients },
            { TechData.propertyCraftTime, new JsonValue((double)CraftSeconds) },
            { TechData.propertyCraftAmount, new JsonValue(1) },
            { TechData.propertySoundType, new JsonValue((int)TechData.SoundType.Tech) }
        };
        if (Equipment==EquipmentType.Hand)
            data.Add(TechData.propertyItemSize,new JsonValue {
                { TechData.propertyX,new JsonValue(2) }, { TechData.propertyY,new JsonValue(2) }
            });
        return data;
    }
}

[HarmonyPatch]
internal static class Modules
{
    // Stable IDs independent of plugin order. Do not reuse removed IDs.
    internal const TechType Drive1 = (TechType)28501, Drive2 = (TechType)28502, Regulator = (TechType)28503,
        Jets = (TechType)28504, Stride = (TechType)28505;

    internal static readonly Module[] All =
    {
        new(Drive1, "SeatruckDrive1", "Seatruck speed module MK1",
            "Increases cruising speed at a power cost. Only the fastest drive works.",
            TechType.SeaTruckUpgradeHorsePower, TechType.SeaTruckUpgradeHorsePower, EquipmentType.SeaTruckModule, false,
            new Ingredient(TechType.WiringKit, 1), new Ingredient(TechType.Lithium, 2), new Ingredient(TechType.Lubricant, 1)),
        new(Drive2, "SeatruckDrive2", "Seatruck speed module MK2",
            "A faster drive for long trips. Replaces the MK1.",
            TechType.SeaTruckUpgradeAfterburner, TechType.SeaTruckUpgradeHorsePower, EquipmentType.SeaTruckModule, true,
            new Ingredient(Drive1, 1), new Ingredient(TechType.AdvancedWiringKit, 1),
            new Ingredient(TechType.Nickel, 2), new Ingredient(TechType.Kyanite, 1)),
        new(Regulator, "SeatruckRegulator", "Seatruck motor regulator",
            "Reduces propulsion power use. Works alongside the energy efficiency module.",
            TechType.SeaTruckUpgradeEnergyEfficiency, TechType.SeaTruckUpgradeEnergyEfficiency, EquipmentType.SeaTruckModule, false,
            new Ingredient(TechType.ComputerChip, 1), new Ingredient(TechType.Polyaniline, 1), new Ingredient(TechType.Magnetite, 2)),
        new(Jets, "PrawnJets2", "Prawn suit jump jet upgrade MK2",
            "Keeps the upgraded jump boost and extends the time you can thrust.",
            TechType.ExosuitJetUpgradeModule, TechType.ExosuitJetUpgradeModule, EquipmentType.ExosuitModule, true,
            new Ingredient(TechType.ExosuitJetUpgradeModule, 1), new Ingredient(TechType.Aerogel, 2),
            new Ingredient(TechType.Kyanite, 2), new Ingredient(TechType.AdvancedWiringKit, 1)),
        new(Stride, "PrawnStride", "Prawn suit stride assist",
            "Increases horizontal acceleration for walking and steering in water.",
            TechType.ExosuitThermalReactorModule, TechType.Exosuit, EquipmentType.ExosuitModule, false,
            new Ingredient(TechType.WiringKit, 1), new Ingredient(TechType.Lubricant, 1),
            new Ingredient(TechType.Lithium, 1), new Ingredient(TechType.Magnetite, 1))
    };

    internal static Module Lookup(TechType id)
    {
        int i = (int)id - (int)Drive1;
        return (uint)i < All.Length ? All[i] : null;
    }

    private static readonly Dictionary<string, string> Text = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Icons = new(StringComparer.Ordinal);
    private static readonly Dictionary<TechType, GameObject> Prefabs = new();
    private static GameObject templates;

    private static IEnumerable<Module> Registered()
    {
        foreach (var m in All) yield return m;
        foreach (var m in Workshop.Entries) yield return m;
#if COOP
        foreach (var m in MonitorItems.Entries) yield return m;
#endif
    }

    internal static Module Entry(TechType id) => Lookup(id) ?? Workshop.Lookup(id)
#if COOP
        ?? MonitorItems.Lookup(id)
#endif
        ;

    internal static void Register()
    {
        foreach (var m in Registered())
        {
            if (Enum.IsDefined(typeof(TechType), m.Id) || TechTypeExtensions.sTechTypes.Contains(m.Id))
                throw new InvalidOperationException("Another mod has registered " + (int)m.Id);
            Text.Add(m.Name, m.Title);
            Text.Add("Tooltip_" + m.Name, m.Description);
            Icons.Add(m.Name, m.Model.AsString());
        }
        foreach (var m in Registered())
        {
            TechTypeExtensions.sTechTypes.Add(m.Id);
            string key = ((int)m.Id).ToString(CultureInfo.InvariantCulture);
            Map<TechType,string>("stringsNormal").Add(m.Id, m.Name);
            Map<TechType,string>("stringsLowercase").Add(m.Id, m.Name.ToLowerInvariant());
            Map<string,TechType>("techTypesNormal").Add(m.Name, m.Id);
            Map<string,TechType>("techTypesIgnoreCase").Add(m.Name, m.Id);
            Map<TechType,string>("techTypeKeys").Add(m.Id, key);
            Map<string,TechType>("keyTechTypes").Add(key, m.Id);
        }
        Workshop.RegisterBuilders(Text);
        if (TechData.Contains(TechType.SeaTruckUpgradeHorsePower)) RegisterData();
        if ((bool)AccessTools.Field(typeof(CraftTree), "initialized").GetValue(null)) Trees();
    }

    private static Dictionary<T, U> Map<T, U>(string name) =>
        (Dictionary<T, U>)AccessTools.Field(typeof(TechTypeExtensions), name).GetValue(null);

    [HarmonyPrefix, HarmonyPatch(typeof(TechData), "Cache")]
    internal static void RegisterData()
    {
        var costs = (Dictionary<TechType, ReadOnlyCollection<Ingredient>>)
            AccessTools.Field(typeof(TechData), "cachedIngredients").GetValue(null);
        foreach (var m in Registered())
        {
            if (!TechData.Contains(m.Id)) TechData.Add(m.Id, m.Data());
            // Handle an already initialized game without invalidating other mods' entries.
            costs[m.Id] = m.Cost;
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(TechTypeExtensions), nameof(TechTypeExtensions.IsObsolete))]
    private static void Available(TechType __0, ref bool __result)
    {
        if (Entry(__0) != null) __result = false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(KnownTech), nameof(KnownTech.Contains))]
    private static bool Unlock(TechType __0, ref bool __result)
    {
        var item = Entry(__0);
        if (item == null) return true;
#if COOP
        if (MonitorItems.IsScreen(__0))
        {
            __result=VortexPolicy.On(Key.MonitorScreens) && KnownTech.Contains(item.Unlock);
            return false;
        }
#endif
        __result = Workshop.Unlocked(item,Runtime.Current,KnownTech.Contains);
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Language), nameof(Language.TryGet), new[] { typeof(string), typeof(string) },
        new[] { ArgumentType.Normal, ArgumentType.Out })]
    private static bool Localize(string __0, ref string __1, ref bool __result)
    {
        if (__0 == null || !Text.TryGetValue(__0, out var value)) return true;
        __1 = value;
        __result = true;
        return false;
    }

    // Patching this method runs SpriteManager's static constructor, which loads
    // addressable atlases. Wait for the game UI before binding it.
    internal static void BindIcons(Harmony harmony)
    {
        var target = AccessTools.Method(typeof(SpriteManager), nameof(SpriteManager.Get),
            new[] { typeof(SpriteManager.Group), typeof(string), typeof(Sprite) });
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(Modules), nameof(ResolveIcon)));
    }

    private static bool ResolveIcon(SpriteManager.Group __0, ref string __1, ref Sprite __result)
    {
        if (__0 == SpriteManager.Group.Item && __1 != null && Icons.ContainsKey(__1) &&
            WorkshopIcons.TryGet(__1, out var sprite))
        {
            __result = sprite;
            return false;
        }
        Icon(__0,ref __1);
        return true;
    }

    internal static void Icon(SpriteManager.Group __0, ref string __1)
    {
        if (__0 == SpriteManager.Group.Item && __1 != null && Icons.TryGetValue(__1, out var name)) __1 = name;
    }

    [HarmonyPostfix, HarmonyPriority(Priority.Last), HarmonyPatch(typeof(CraftTree), nameof(CraftTree.GetTree))]
    private static void Tree(CraftTree.Type __0, CraftTree __result)
    {
        if (__result != null) Populate(__0, __result.nodes);
    }

    internal static void Populate(CraftTree.Type type, CraftNode root)
    {
        Workshop.Populate(type,root);
        bool bench = type == CraftTree.Type.Workbench;
        bool console = type == CraftTree.Type.SeamothUpgrades;
        if (!bench && !console && type != CraftTree.Type.Fabricator && type != CraftTree.Type.SeaTruckFabricator) return;
        foreach (var m in All)
        {
            if (m.Workbench != bench) continue;
            bool suit = m.Equipment == EquipmentType.ExosuitModule;
            string group = console ? (suit ? "ExosuitModules" : "SeaTruckUpgrade") :
                (suit ? "ExosuitUpgrades" : "SeatruckUpgrades");
            var branch = bench ? root : root.FindNodeById(group) as CraftNode;
            if (branch != null && branch.FindNodeById(m.Name) == null)
                branch.AddNode(new CraftNode(m.Name, TreeAction.Craft, m.Id));
        }
    }

    private static void Trees()
    {
        foreach (var type in new[] { CraftTree.Type.Fabricator, CraftTree.Type.SeaTruckFabricator,
                     CraftTree.Type.Workbench, CraftTree.Type.SeamothUpgrades })
            CraftTree.GetTree(type);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(CraftTree), nameof(CraftTree.IsCraftable))]
    private static void Craftable(TechType __0, ref bool __result)
    {
        if (Entry(__0) != null) __result = Runtime.Current != null;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(CraftData), nameof(CraftData.GetPrefabForTechTypeAsync), typeof(TechType), typeof(bool))]
    private static bool Prefab(TechType __0, ref CoroutineTask<GameObject> __result)
    {
        var item = Entry(__0);
        if (item == null) return true;
        var result = new TaskResult<GameObject>();
        __result = new CoroutineTask<GameObject>(Load(item, result), result);
        return false;
    }

    private static IEnumerator Load(Module item, TaskResult<GameObject> result)
    {
        if (!Prefabs.TryGetValue(item.Id, out var prefab) || !prefab)
        {
            var request = CraftData.GetPrefabForTechTypeAsync(item.Model);
            yield return request;
            var model = request.GetResult();
            if (!model || (item.Equipment==EquipmentType.None ? !model.GetComponent<Constructable>() : !model.GetComponent<Pickupable>())) throw new InvalidOperationException("Missing model for " + item.Title);
            if (!Prefabs.TryGetValue(item.Id, out prefab) || !prefab)
            {
                if (!templates)
                {
                    templates = new GameObject("BZ module templates");
                    templates.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(templates);
                }
                prefab = UnityEngine.Object.Instantiate(model, templates.transform, false);
                prefab.name = item.Name;
                if (Workshop.IsLocker(item.Id)) Workshop.PrepareLocker(prefab,item.Id);
#if COOP
                else if (MonitorItems.IsScreen(item.Id)) MonitorItems.ConfigureScreen(prefab,item.Id);
#endif
                else
                {
                    var tag = prefab.GetComponent<TechTag>() ?? prefab.AddComponent<TechTag>();
                    tag.type = item.Id;
                    prefab.GetComponent<Pickupable>().SetTechTypeOverride(item.Id);
                    if (item.Id==Workshop.Pistol) Workshop.PrepareTool(prefab);
                }
                prefab.SetActive(true);
                Prefabs[item.Id] = prefab;
            }
        }
        result.Set(prefab);
    }

    // Awake on instantiated clones restores the non-Unity-serialized override.
    // Protobuf persists the override, while the original class ID still resolves
    // to the game's real vehicle-module model when loading an inventory.
    [HarmonyPostfix, HarmonyPatch(typeof(Pickupable), nameof(Pickupable.Awake))]
    private static void Clone(Pickupable __instance)
    {
        if (__instance.TryGetComponent<TechTag>(out var tag) && Entry(tag.type) != null)
        {
            __instance.SetTechTypeOverride(tag.type);
            if(tag.type==Workshop.Pistol) Workshop.PrepareTool(__instance.gameObject);
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Pickupable), nameof(Pickupable.OnProtoDeserializeObjectTree))]
    private static void Restore(Pickupable __instance)
    {
        if (__instance.overrideTechUsed && Entry(__instance.overrideTechType) != null)
        {
            var tag = __instance.GetComponent<TechTag>() ?? __instance.gameObject.AddComponent<TechTag>();
            tag.type = __instance.overrideTechType;
            if(tag.type==Workshop.Pistol) Workshop.PrepareTool(__instance.gameObject);
        }
    }
}
