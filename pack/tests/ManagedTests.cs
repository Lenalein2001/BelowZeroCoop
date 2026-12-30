using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using BelowZeroMods;
using HarmonyLib;

internal static partial class Integration
{
    private static Type ordinary;
    private static object options;
    private static object readouts;
    private static bool Clock()
        => (bool)readouts.GetType().GetField("Clock").GetValue(readouts);
    private static void Clock(bool value)
        => readouts.GetType().GetField("Clock").SetValue(readouts,value);
    private static string managedRoot;
    private static string managedConfig;
    private static readonly List<string> activated = new();
    private static object StaticValue(Type type,string field) => type.GetField(field).GetValue(null);
    private static object Option(string name) => options.GetType().GetField(name).GetValue(options);
    private static void Option(string name,object value) => options.GetType().GetField(name).SetValue(options,value);
    private static object Setting(string name) => StaticValue(ordinary,name);
    private static object Value(string name) => Setting(name).GetType().GetProperty("Value").GetValue(Setting(name));
    private static void Value(string name,object value) => Setting(name).GetType().GetProperty("Value").SetValue(Setting(name),value);
    private static string Scratch => Environment.GetEnvironmentVariable("BZ_TEST_SCRATCH");
    private static string PackPlugins => Directory.GetParent(Environment.GetCommandLineArgs().Last()).FullName;
    // Guest libraries can live outside Steam. Get the game from the Managed
    // argument, just as the plugin gets it from Application.dataPath.
    private static string TestGame => Directory.GetParent(Environment.GetCommandLineArgs().Reverse().Skip(2).First()).Parent.FullName;

    private static void CreateManagedProfile(string root=null)
    {
        managedRoot = root ?? Path.Combine(Scratch,"managed",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(managedRoot);
        Environment.CurrentDirectory = managedRoot;
        string parked = Directory.GetParent(PackPlugins).FullName;
        BepCompatibility.Prepare(TestGame,parked,managedRoot);
        managedConfig = Path.Combine(managedRoot,"config","example.storage.cfg");
    }

    private static void Populate(string root,bool plain = true,bool addon = true)
    {
        var path = Path.Combine(root,"plugins","Ordinary");
        Directory.CreateDirectory(path);
        if (plain) File.Copy(Path.Combine(Scratch,"fixtures","Plain.dll"),Path.Combine(path,"Plain.dll"));
        if (addon) File.Copy(Path.Combine(Scratch,"fixtures","Options.dll"),Path.Combine(path,"Options.dll"));
    }

    // Only the Unity component factory is replaced. Both BepInEx plugins'
    // ordinary Awake methods run, including HarmonyX and the Nautilus options API.
    private static object Component(Type type)
    {
        bool framework = type.FullName == "Nautilus.Initializer";
        var standIn = framework ? AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "BelowZeroReadouts")
            .GetType("BelowZeroReadouts.Plugin",true) : type;
        var plugin = FormatterServices.GetUninitializedObject(standIn);
        var basePlugin = type.BaseType;
        var attr = type.GetCustomAttributes(false).Single(a => a.GetType().FullName == "BepInEx.BepInPlugin");
        string id = (string)attr.GetType().GetProperty("GUID").GetValue(attr);
        var configType = basePlugin.GetProperty("Config").PropertyType;
        var path = Path.Combine(managedRoot,"config",id + ".cfg");
        var config = Activator.CreateInstance(configType,new object[]{path,false});
        AccessTools.Field(basePlugin,"<Config>k__BackingField").SetValue(plugin,config);
        var entries = (System.Collections.IDictionary)basePlugin.Assembly.GetType("BepInEx.Bootstrap.Chainloader",true)
            .GetProperty("PluginInfos").GetValue(null);
        Check(entries.Contains(id),"metadata present before component " + id);
        AccessTools.Field(basePlugin,"<Info>k__BackingField").SetValue(plugin,entries[id]);
        activated.Add(id);
        if (!framework)
        {
            AccessTools.Method(type,"Awake").Invoke(plugin,null);
            if (id == "example.storage") ordinary = type;
            else if (id == "lena.bz.readouts") readouts = AccessTools.Field(type,"Options").GetValue(null);
            else if (id != "com.mrpurple6411.RadialTabs") options = StaticValue(type,"Values");
        }
        return plugin;
    }

    private static void StartManaged()
    {
        CreateManagedProfile();
        Populate(managedRoot);
        File.Copy(Path.Combine(Scratch,"fixtures","BelowZeroReadouts.dll"),Path.Combine(managedRoot,"plugins","BelowZeroReadouts.dll"));
        ManagedSync.Start(managedRoot,PackPlugins,null,Component);
        Check(activated.SequenceEqual(new[]{"com.snmodding.nautilus","example.storage","example.addon","lena.bz.readouts"}),"plugin order");
        Check(ManagedSync.Size == 56 && ManagedSync.Fingerprint.Any(b => b != 0),"seven public settings and plugin fingerprint");
        Check(Clock() && !(bool)readouts.GetType().GetField("Numbers").GetValue(readouts),"readout defaults");
        Check((string)StaticValue(ordinary,"Origin") == Path.Combine(managedRoot,"plugins","Ordinary","Plain.dll"),"original location");
        Check((int)ordinary.GetMethod("Result").Invoke(null,null) == 8,"real HarmonyX-style plugin hook");
    }

    private static void ManagedTests()
    {
        StartManaged();
        var disk = File.ReadAllText(managedConfig);
        var captured = (Func<byte[]>)AccessTools.Field(typeof(ManagedSync),"read").GetValue(null);
        var enforce = (Action<byte[]>)AccessTools.Field(typeof(ManagedSync),"apply").GetValue(null);
        var reload = (Action)AccessTools.Field(typeof(ManagedSync),"poll").GetValue(null);
        var initial = captured();
        var peer = new GuestState(Guid.NewGuid());
        var initialPacket = Wire.Snapshot(peer.Nonce,1,Rules.Default,initial);
        Check(peer.Receive(true,initialPacket,0,initialPacket.Length),"valid plugin frame");
        VerifyReadouts(readouts.GetType().Assembly);
        Check(BitConverter.ToInt64(initial,0) == 10 && (bool)Option("Lights"),"real local config");
        var change = (byte[])initial.Clone();
        BitConverter.GetBytes(35L).CopyTo(change,0);
        BitConverter.GetBytes(0L).CopyTo(change,24);
        BitConverter.GetBytes(1L).CopyTo(change,32);
        BitConverter.GetBytes(0L).CopyTo(change,40);
        BitConverter.GetBytes(75L).CopyTo(change,48);
        enforce(change);
        Check(!Clock() && (bool)readouts.GetType().GetField("Numbers").GetValue(readouts),"readout options applied");
        Check((int)Value("Capacity") == 35 && !(bool)Option("Lights") && (int)Option("Radius") == 75,"guest applied typed options");
        Check((int)StaticValue(ordinary,"Changed") == 1,"BepInEx event fired");
        Check((int)StaticValue(options.GetType(),"Changes") == 1,"Nautilus event fired");
        Value("Capacity",4);
        Check((int)Value("Capacity") == 35,"guest config setter rejected");
        Check(File.ReadAllText(managedConfig) == disk,"guest changes not persisted");
        var config = Setting("Capacity").GetType().GetProperty("ConfigFile").GetValue(Setting("Capacity"));
        config.GetType().GetMethod("Save").Invoke(config,null);
        config.GetType().GetMethod("Reload").Invoke(config,null);
        Check(File.ReadAllText(managedConfig) == disk && (int)Value("Capacity") == 35,"guest disk save/reload blocked");
        Option("Lights",true);
        enforce(change);
        Check(!(bool)Option("Lights"),"guest field reconciled");
        Check((int)Value("Secret") == 4321 && (string)Value("PrivateText") == "leave local","private fields excluded");
        foreach (var bad in new[]{ (0,61L),(8,(long)BitConverter.ToInt32(BitConverter.GetBytes(float.NaN),0)),(16,3L),(48,101L) })
        {
            var bytes = (byte[])initial.Clone();
            BitConverter.GetBytes(bad.Item2).CopyTo(bytes,bad.Item1);
            var packet = Wire.Snapshot(peer.Nonce,2,Rules.Default.With(Key.QuickStore,0),bytes);
            Check(!peer.Receive(true,packet,0,packet.Length) && peer.Revision == 1 && peer.Value[Key.QuickStore] == 1,
                "invalid plugin frame cannot advance the rules");
            try { enforce(bytes); throw new Exception("accepted invalid option"); }
            catch (InvalidDataException) { Check(captured().SequenceEqual(change),"validate whole snapshot before application"); }
        }
        enforce(null);
        Check(captured().SequenceEqual(initial) && File.ReadAllText(managedConfig) == disk,"disconnect restores private config");
        File.WriteAllText(managedConfig,disk.Replace("Capacity = 10","Capacity = 44"));
        File.SetLastWriteTimeUtc(managedConfig,DateTime.UtcNow.AddSeconds(5));
        reload();
        Check((int)Value("Capacity") == 44,"host file edit");
        var hello = Wire.Hello(Guid.NewGuid());
        hello[hello.Length-1] ^= 1;
        Check(Wire.Challenge(hello,0,hello.Length) == Guid.Empty,"plugin set mismatch");
        Check(AppDomain.CurrentDomain.GetAssemblies().Count(a => a.GetName().Name == "0Harmony") == 1,"one patch engine");
    }

    private static void VerifyReadouts(Assembly mod)
    {
        var clock = mod.GetType("BelowZeroReadouts.InventoryClock",true);
        var format = AccessTools.Method(clock,"Format");
        foreach (int minute in new[]{0,5,719,720,765,1439})
        {
            string text = (string)format.Invoke(null,new object[]{"Inventory",minute});
            Check(text.StartsWith("Inventory") && text.Contains(new DateTime(2020,1,1).AddMinutes(minute).ToString("HH:mm",
                System.Globalization.CultureInfo.InvariantCulture)), "PDA clock minute " + minute);
        }
        var vitals = mod.GetType("BelowZeroReadouts.Vitals",true);
        var transform = AccessTools.Method(vitals,"Transpiler");
        foreach (var type in new[]{typeof(uGUI_HealthBar),typeof(uGUI_FoodBar),typeof(uGUI_WaterBar)})
        {
            var target = AccessTools.Method(type,"LateUpdate");
            Check(Harmony.GetPatchInfo(target).Transpilers.Any(x=>x.owner=="lena.bz.readouts"),"active vitals patch");
            var original = PatchProcessor.GetOriginalInstructions(target);
            var rewritten = (IEnumerable<CodeInstruction>)transform.Invoke(null,new object[]{original});
            Check(rewritten.Count(i=>i.Calls(AccessTools.Method(vitals,"Always"))) == 1,"only the initial visibility flag changes");
        }
        Check(Harmony.GetPatchInfo(AccessTools.Method(typeof(uGUI_InventoryTab),"OnUpdate")).Postfixes
            .Any(x=>x.owner=="lena.bz.readouts"),"active clock patch");
    }

    private static void ReadoutsProfile()
    {
        CreateManagedProfile();
        new Harmony("bz.nautilus.test.preferences").Patch(
            AccessTools.Method(typeof(UnityEngine.PlayerPrefs), "GetString", new[]{typeof(string), typeof(string)}),
            prefix: new HarmonyMethod(typeof(Integration), nameof(NoStoredLanguage)));
        var native = new Harmony("bz.integrated.events");
        var events = Assembly.Load("Subnautica.Events");
        foreach (var name in new[] { "Inventory.EquipmentEquiped", "Inventory.ItemRemoved", "Storage.ItemToggle" })
            native.CreateClassProcessor(events.GetType("Subnautica.Events.Patches.Events." + name, true)).Patch();
        BindGamePatches(new Harmony("bz.integrated.mods"));
        var folder = Path.Combine(managedRoot,"plugins","BelowZeroReadouts");
        Directory.CreateDirectory(folder);
        var original = Path.Combine(Scratch,"fixtures","BelowZeroReadouts.dll");
        File.Copy(original,Path.Combine(folder,"BelowZeroReadouts.dll"));
        ManagedSync.Start(managedRoot,PackPlugins,null,Component);
        Check(activated.SequenceEqual(new[]{"com.snmodding.nautilus","lena.bz.readouts"}),"release activation order");
        Check(ManagedSync.Size == 16 && Clock(),"release schema");
        VerifyReadouts(readouts.GetType().Assembly);
        var off = new byte[16];
        ManagedSync.Tick(off);
        Check(!Clock(),"host clock off");
        ManagedSync.Tick(null);
        Check(Clock(),"release profile restored");
        var registry = readouts.GetType().BaseType.Assembly;
        BindNautilus(registry,
            AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="BepInEx"),managedRoot);
        VerifyPatches();
    }

    private static void DependencyTests()
    {
        CreateManagedProfile();
        void Invalid(string label,Action<string> setup,string expected)
        {
            string root = Path.Combine(managedRoot,label);
            setup(root);
            try { ManagedSync.Start(root,PackPlugins,null,Component); throw new Exception("accepted " + label); }
            catch (TargetInvocationException e) when (e.GetBaseException().Message.Contains(expected))
            { Check(activated.Count == 0,"reject " + label + " before activation"); }
        }
        Invalid("missing", root => Populate(root,false), "needs example.storage");
        Invalid("duplicates", root => {
            Populate(root);
            File.Copy(Path.Combine(Scratch,"fixtures","Plain.dll"),Path.Combine(root,"plugins","Copy.dll"));
        }, "Duplicate or reserved assembly");
        Invalid("built-in", root => {
            Directory.CreateDirectory(Path.Combine(root,"plugins"));
            File.Copy(Path.Combine(PackPlugins,"AllItems1x1","AllItems1x1.dll"),Path.Combine(root,"plugins","items.dll"));
        }, "Duplicate or built-in plugin");
    }
}
