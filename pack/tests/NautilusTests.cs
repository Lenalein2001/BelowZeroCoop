using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BelowZeroMods;
using HarmonyLib;
using Mono.Cecil;

internal static partial class Integration
{
    private enum LocalMode { Standard = 0, Heavy = 5 }

    // Nautilus reads this once in its language patcher's static initializer.
    // The test process has no Unity PlayerPrefs store.
    private static bool NoStoredLanguage(ref string __result)
    {
        __result = null;
        return false;
    }

    private static void NautilusTests()
    {
        var mapDir = Environment.GetCommandLineArgs().Last();
        var plugins = Directory.GetParent(mapDir).FullName;
        var parked = Directory.GetParent(plugins).FullName;
        var game = TestGame;
        var fixture = Path.Combine(Environment.GetEnvironmentVariable("BZ_TEST_SCRATCH"), "nautilus", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        Environment.CurrentDirectory = fixture;
        var framework = BepCompatibility.Prepare(game, parked, fixture);
        var path = Path.Combine(plugins, "Nautilus", "Nautilus.dll");
        var bad = File.ReadAllBytes(path);
        bad[bad.Length - 1] ^= 1;
        string changed = Path.Combine(fixture, "Nautilus.dll");
        File.WriteAllBytes(changed, bad);
        try { NautilusAdapter.Load(changed); throw new Exception("Accepted unrecognized Nautilus"); }
        catch (InvalidDataException) { Check(true, "reject unrecognized Nautilus"); }
        var original = File.ReadAllBytes(path);
        var invalid = (byte[])original.Clone();
        int offset = System.Text.Encoding.ASCII.GetString(invalid).IndexOf("MatchForward\0",StringComparison.Ordinal);
        Check(offset > 0, "HarmonyX matcher reference");
        System.Text.Encoding.ASCII.GetBytes("UnboundMatch").CopyTo(invalid,offset);
        try { NautilusAdapter.Adapt(invalid); throw new Exception("Accepted unsupported patch method"); }
        catch (NotSupportedException e) { Check(e.Message.Contains("UnboundMatch"), "unresolved hook rejected before plugin activation"); }
        var adapted = NautilusAdapter.Adapt(original);
        using (var module = ModuleDefinition.ReadModule(new MemoryStream(adapted)))
        {
            Check(module.AssemblyReferences.Single(a => a.Name == "0Harmony").Version ==
                typeof(Harmony).Assembly.GetName().Version, "one MP patch engine");
            Check(module.AssemblyReferences.Single(a => a.Name == "BepInEx").Version ==
                framework.GetName().Version, "BepInEx binding");
            var calls = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions).Select(i => i.Operand).OfType<MethodReference>().ToArray();
            int Routed(string name) => calls.Count(r => r.DeclaringType.FullName == typeof(NautilusAdapter).FullName && r.Name == name);
            Check(Routed(nameof(NautilusAdapter.PatchType)) == 20, "type patch dispatch");
            Check(Routed(nameof(NautilusAdapter.PluginLocation)) == 4, "in-memory plugin locations");
            Check(Routed(nameof(NautilusAdapter.Forward)) == 1, "code matcher dispatch");
            Check(calls.Count(r => r.DeclaringType.FullName == "HarmonyLib.Harmony" && r.Name == "Patch" && r.Parameters.Count == 5) == 46,
                "null sixth arguments removed");
            Check(calls.OfType<GenericInstanceMethod>().Any(m => m.Name == "CallClosure" &&
                m.DeclaringType.FullName == "HarmonyLib.CodeInstruction"), "delegate binding");
            Check(module.GetTypes().Count(t => t.CustomAttributes.Any(a => a.AttributeType.Name == "HarmonyPatch")) >= 20,
                "method-only HarmonyX declarations acquired class metadata");
        }
        var plugin = NautilusAdapter.Load(path);
        Check(plugin.GetType("Nautilus.Initializer", true).BaseType == framework.GetType("BepInEx.BaseUnityPlugin", true), "real BepInEx component");
        Check(NautilusAdapter.PluginLocation(plugin) == path, "remember original path");
        Check(NautilusAdapter.PluginLocation(typeof(Integration).Assembly) == typeof(Integration).Assembly.Location, "normal assembly location");
        Check(File.ReadAllBytes(path).SequenceEqual(original), "parked file unchanged");
        using (var atlas = plugin.GetManifestResourceStream("Nautilus.Resources.MatFilePathMapBZ.json"))
            Check(atlas != null && atlas.Length > 10000, "Below Zero material path resource");
        new Harmony("bz.nautilus.test.preferences").Patch(
            AccessTools.Method(typeof(UnityEngine.PlayerPrefs), "GetString", new[]{typeof(string), typeof(string)}),
            prefix: new HarmonyMethod(typeof(Integration), nameof(NoStoredLanguage)));
        var language = plugin.GetType("Nautilus.Handlers.LanguageHandler", true);
        language.GetMethod("SetLanguageLine").Invoke(null, new object[] { "BZTest", "local line", "English" });
        var lines = (Dictionary<string, Dictionary<string,string>>)AccessTools.Field(
            plugin.GetType("Nautilus.Patchers.LanguagePatcher", true), "_customLines").GetValue(null);
        Check(lines["English"]["BZTest"] == "local line", "Nautilus language API");
        var system = plugin.GetType("Nautilus.Utility.ModMessages.ModMessageSystem", true);
        var inbox = Activator.CreateInstance(plugin.GetType("Nautilus.Utility.ModMessages.ModInbox", true),
            "bz.local.fixture", false, true);
        object[] received = null;
        var reader = Activator.CreateInstance(plugin.GetType("Nautilus.Utility.ModMessages.BasicModMessageReader", true),
            "probe", new Action<object[]>(data => received = data));
        inbox.GetType().GetMethod("AddMessageReader").Invoke(inbox, new[]{reader});
        system.GetMethod("RegisterInbox").Invoke(null, new[]{inbox});
        system.GetMethod("Send", new[]{typeof(string), typeof(string), typeof(object[])}).Invoke(null,
            new object[] { "bz.local.fixture", "probe", new object[] { "ok", 42 } });
        Check(received != null && received.SequenceEqual(new object[] { "ok", 42 }), "Nautilus cross-mod inbox and reader");
        // Exercise the real plugin Awake using its own CreateAndPatchAll call.
        // The installed AllItems1x1 version only registers a Harmony patch here.
        var sizing = Path.Combine(plugins, "AllItems1x1", "AllItems1x1.dll");
        if (Path.GetFileName(parked)==GuestOffer.RuntimeId(true,true))
        {
            Check(!File.Exists(sizing) && BepCompatibility.ResizeItem==null, "guest needs no solo sizing plugin");
            var size=AccessTools.Method(typeof(CompactStorage),"Size");
            object[] args={new Vector2int(3,4)};
            var remote=AccessTools.Field(typeof(Transport),"remote");
            var previous=remote.GetValue(null);
            try
            {
                remote.SetValue(null,Rules.Default);
                size.Invoke(null,args);
                var resized=(Vector2int)args[0];
                Check(resized.x==1 && resized.y==1, "guest built-in sizing with host rules");
            }
            finally { remote.SetValue(null,previous); }
        }
        else if (BepCompatibility.Matches(sizing, "E5DB58755C10D0896E15EC16ECA2F0A933A43B50748770E3A6238AC2CDB454F6"))
        {
            var originalMod = Assembly.Load(NautilusAdapter.Adapt(File.ReadAllBytes(sizing)));
            var entry = originalMod.GetType("AllItems1x1.Main",true);
            AccessTools.Method(entry, "Awake").Invoke(
                System.Runtime.Serialization.FormatterServices.GetUninitializedObject(entry), null);
            Check(Harmony.HasAnyPatches("AllItems1x1"), "ordinary BepInEx Awake and HarmonyX CreateAndPatchAll");
        }
        BindNautilus(plugin, framework, fixture);
        Check(AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "0Harmony") ==
            typeof(Harmony).Assembly, "single Harmony after Nautilus API calls");
    }

    private static void BindNautilus(Assembly plugin, Assembly framework, string fixture)
    {
        var harmony = new Harmony("bz.nautilus.test.compat");
        var config = Activator.CreateInstance(framework.GetType("BepInEx.Configuration.ConfigFile", true),
            new object[] { Path.Combine(fixture, "Nautilus.cfg"), false, null });
        Type Patcher(string name) => plugin.GetType("Nautilus.Patchers." + name, true);
        AccessTools.Method(Patcher("MainMenuPatcher"), "Patch").Invoke(null, new object[] { harmony, config });
        foreach (var type in plugin.GetTypes().Where(t => t.GetCustomAttributes(typeof(HarmonyPatch), false).Any()))
            NautilusAdapter.PatchType(harmony, type);

        // Run managed patch registrars in isolation. The sprite and tooltip
        // registrars start Unity Addressables, so they require an engine test.
        foreach (var name in new[] {
            "LanguagePatcher", "FontReferencesPatcher", "KnownTechPatcher", "NewtonsoftJsonPatcher",
            "ItemsContainerPatcher", "WaitScreenPatcher", "WorldEntityDatabasePatcher", "SaveUtilsPatcher",
            "PDALogPatcher", "PDAScannerPatcher", "PDAEncyclopediaPatcher", "SurvivalPatcher",
            "LootDistributionPatcher", "LargeWorldStreamerPatcher", "CustomSoundPatcher" })
            AccessTools.Method(Patcher(name), "Patch").Invoke(null, new object[] { harmony });
        var bindings = harmony.GetPatchedMethods().ToArray();
        Console.WriteLine("Bound " + bindings.Length + " managed Nautilus targets");
        Check(bindings.Length >= 118, "managed Nautilus hooks against installed multiplayer game assemblies");
        Check(bindings.Contains(AccessTools.Method(typeof(TechData), "Cache")), "method annotations run on MP Harmony");
        Check(bindings.Contains(AccessTools.Method(typeof(Language), "LoadLanguageFile")), "manual Harmony patch installed");

        // A custom enum name has no reflected field. Exercise both of the
        // original Nautilus string converters on real and synthetic entries.
        var add = plugin.GetType("Nautilus.Handlers.EnumHandler", true).GetMethods()
            .Single(m => m.Name == "AddEntry" && m.GetParameters().Length == 2).MakeGenericMethod(typeof(LocalMode));
        var entry = add.Invoke(null, new object[] { "Extension", typeof(Integration).Assembly });
        var custom = entry.GetType().GetProperty("Value").GetValue(entry);
        Check(Array.IndexOf(Enum.GetNames(typeof(LocalMode)), "Extension") >= 0, "registered custom enum");
        Check(Array.IndexOf(NautilusAdapter.DeclaredNames(typeof(LocalMode)), "Extension") < 0, "custom name bypasses field lookup");
        var json = bindings.Single(m => m.Name == "InitializeValuesAndNames" &&
            m.DeclaringType.FullName == "Newtonsoft.Json.Utilities.EnumUtils").DeclaringType.Assembly;
        var api = json.GetType("Newtonsoft.Json.JsonConvert", true);
        var converters = Array.CreateInstance(json.GetType("Newtonsoft.Json.JsonConverter", true), 1);
        converters.SetValue(Activator.CreateInstance(json.GetType("Newtonsoft.Json.Converters.StringEnumConverter", true)), 0);
        var encode = api.GetMethod("SerializeObject", new[] { typeof(object), converters.GetType() });
        var decode = api.GetMethods().Single(m => m.Name == "DeserializeObject" && m.IsGenericMethodDefinition &&
            m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == converters.GetType()).MakeGenericMethod(typeof(LocalMode));
        foreach (var value in new object[] { LocalMode.Standard, custom })
        {
            var encoded = (string)encode.Invoke(null, new object[] { value, converters });
            Check(encoded == "\"" + value + "\"", "enum name written");
            Check(value.Equals(decode.Invoke(null, new object[] { encoded, converters })), "typed JSON round trip");
        }
    }
}
