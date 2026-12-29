using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using BelowZeroMods;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class Integration
{
    // Mono initializes SpriteManager when Harmony patches its static methods.
    // Keep its dictionaries, but don't ask Unity to load real atlases.
    private static class OfflineSprites
    {
        internal static Assembly Load(string path)
        {
            using var resolver = new DefaultAssemblyResolver();
            foreach (var dir in Environment.GetCommandLineArgs().Skip(2)) resolver.AddSearchDirectory(dir);
            using var module = ModuleDefinition.ReadModule(path,new ReaderParameters { AssemblyResolver=resolver });
            var ctor = module.GetType("SpriteManager").Methods.Single(m=>m.Name==".cctor").Body.Instructions;
            var request = ctor.Single(i=>i.Operand as string == "SpriteAtlases");
            if (request.Next.Operand is not MethodReference loader || loader.Name != "LoadAllAsync")
                throw new InvalidDataException("Unexpected SpriteManager initializer.");
            while (ctor.Last() != request) ctor.RemoveAt(ctor.Count-1);
            request.OpCode = OpCodes.Ret;
            request.Operand = null;
            using var buffer = new MemoryStream();
            module.Write(buffer);
            return Assembly.Load(buffer.ToArray());
        }
    }

    // Exercise both constructors and every patch registrar. Isolate just the
    // Unity-only sprite request and attaching a persistent scene component.
    private static Assembly StartupImage(string path)
    {
        Check(BepCompatibility.Matches(path,NautilusAdapter.NautilusHash),"pinned Nautilus image");
        var access = new GameBindings();
        byte[] image = (byte[])AccessTools.Method(typeof(NautilusAdapter),"ConvertImage")
            .Invoke(null,new object[]{File.ReadAllBytes(path),true,access});
        using var resolver = new DefaultAssemblyResolver();
        foreach (var dir in Environment.GetCommandLineArgs().Skip(2)) resolver.AddSearchDirectory(dir);
        resolver.AddSearchDirectory(Path.Combine(Directory.GetParent(PackPlugins).FullName,"core"));
        using var module = ModuleDefinition.ReadModule(new MemoryStream(image),new ReaderParameters { AssemblyResolver=resolver });
        var init = module.GetType("Nautilus.Initializer");
        var startup = init.Methods.Single(m=>m.Name==".cctor").Body.Instructions;
        var callback = startup.Single(i=>i.OpCode==OpCodes.Ldftn);
        Check(((MethodReference)callback.Operand).DeclaringType.FullName=="BelowZeroCoop.GameAccess",
            "sprite callback binds without a direct private method reference");
        var capture = new FieldDefinition("TestSpriteCallback",Mono.Cecil.FieldAttributes.Static | Mono.Cecil.FieldAttributes.Public,
            ((MethodReference)callback.Next.Operand).DeclaringType);
        init.Fields.Add(capture);
        int start = startup.IndexOf(startup.Single(i=>i.Operand as string == "SpriteAtlases"));
        int stop = startup.IndexOf(callback)-1;
        Check(start > 0 && stop > start && callback.Previous.OpCode==OpCodes.Ldnull,"sprite request boundaries");
        for (int i=stop-1;i>=start;--i) startup.RemoveAt(i);
        var completion = callback.Next.Next;
        completion.OpCode = OpCodes.Stsfld;
        completion.Operand = capture;
        while (completion.Next.OpCode != OpCodes.Ret) startup.Remove(completion.Next);
        var instance = init.Methods.Single(m=>m.Name==".ctor").Body.Instructions;
        int logger = instance.IndexOf(instance.Single(i=>i.Operand is MethodReference m && m.Name=="get_Logger"))-1;
        Check(instance[1].Operand is MethodReference baseCall && baseCall.DeclaringType.FullName=="BepInEx.BaseUnityPlugin" &&
            instance.Skip(2).Take(logger-2).Any(i=>i.Operand is MethodReference m && m.Name=="EnsureComponent"),"scene attachment boundaries");
        for (int i=logger-1;i>=2;--i) instance.RemoveAt(i);
        using var output = new MemoryStream();
        module.Write(output);
        var loaded = Assembly.Load(output.ToArray());
        access.Initialize(loaded);
        NautilusAdapter.Remember(loaded,path);
        return loaded;
    }

    private static void ExerciseGameAccess(Delegate[] bindings)
    {
        var closed = bindings.Single(b=>b.Method.Name=="BZ_TaskResult`1_value" &&
            b.Method.ReturnType==typeof(UnityEngine.Material[]));
        var result = new TaskResult<UnityEngine.Material[]>();
        var materials = new UnityEngine.Material[1];
        result.Set(materials);
        Check(ReferenceEquals(closed.DynamicInvoke(result),materials),"closed generic field");
        var tab = bindings.Single(b=>b.Method.Name=="BZ_Tab_container");
        var empty = Activator.CreateInstance(tab.Method.GetParameters()[0].ParameterType);
        Check(tab.DynamicInvoke(empty)==null,"options panel struct field");
        var language = FormatterServices.GetUninitializedObject(typeof(Language));
        var table = AccessTools.Field(typeof(Language),"strings");
        var values = Activator.CreateInstance(table.FieldType);
        table.SetValue(language,values);
        Check(ReferenceEquals(bindings.Single(b=>b.Method.Name=="BZ_Language_strings").DynamicInvoke(language),values),
            "language table");
        var binding = FormatterServices.GetUninitializedObject(typeof(uGUI_Binding));
        var entries = bindings.Where(b=>b.Method.Name=="BZ_uGUI_Binding_value").ToArray();
        var setter = entries.Single(b=>b.Method.ReturnType==typeof(void));
        var getter = entries.Single(b=>b!=setter);
        object item = getter.Method.ReturnType==typeof(string) ? "Test" :
            Activator.CreateInstance(getter.Method.ReturnType);
        setter.DynamicInvoke(binding,item);
        Check(Equals(item,getter.DynamicInvoke(binding)),"binding read and write");
    }

    private static void Startup()
    {
        CreateManagedProfile();
        var harness = new Harmony("bz.startup.preferences");
        harness.Patch(AccessTools.Method(typeof(UnityEngine.PlayerPrefs),"GetString",new[]{typeof(string),typeof(string)}),
            prefix:new HarmonyMethod(typeof(Integration),nameof(NoStoredLanguage)));
        var mods=new Harmony("bz.startup.mods");
        mods.PatchAll(typeof(Modules).Assembly);
        string folder = Path.Combine(managedRoot,"plugins");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(Scratch,"fixtures","BelowZeroReadouts.dll"),Path.Combine(folder,"BelowZeroReadouts.dll"));
        object Construct(Type type)
        {
            object component = Activator.CreateInstance(type,true);
            if (type.FullName=="Nautilus.Initializer")
            {
                var atlas = (Delegate)type.GetField("TestSpriteCallback").GetValue(null);
                Check(atlas != null && atlas.Method.DeclaringType.FullName=="BelowZeroCoop.GameAccess","sprite delegate created");
                var bindings = atlas.Method.DeclaringType.GetFields().Select(f=>(Delegate)f.GetValue(null)).ToArray();
                Check(bindings.Length >= 140 && bindings.All(b=>b!=null),"resolved game references");
                Console.WriteLine("Bound " + bindings.Length + " private game operations");
                ExerciseGameAccess(bindings);
            }
            else
            {
                AccessTools.Method(type,"Awake").Invoke(component,null);
                readouts = AccessTools.Field(type,"Options").GetValue(null);
            }
            return component;
        }
        var host = ManagedSync.Library();
        host.GetMethod("Start").Invoke(null,new object[] {
            folder, Path.Combine(PackPlugins,"Nautilus","Nautilus.dll"), null, (Func<string,Assembly>)StartupImage,
            (Func<byte[],string,Assembly>)((bytes,path)=>NautilusAdapter.LoadImage(bytes,path)), (Action<string>)Console.WriteLine,
            (Func<Type,object>)Construct, (Action<string>)NautilusAdapter.AddSearchDirectory });
        var registered = new Harmony("com.snmodding.nautilus").GetPatchedMethods().ToArray();
        Console.WriteLine("Bound " + registered.Length + " Nautilus constructor targets");
        Check(registered.Length >= 118,"all Nautilus registrars active");
        Check(registered.Any(t=>t.DeclaringType==typeof(SpriteManager)) && registered.Any(t=>t.DeclaringType==typeof(TooltipFactory)),
            "sprite and tooltip registrations");
        Check(((byte[])host.GetMethod("ReadValues").Invoke(null,null)).Length==16 && Clock(),"framework options remain local");
        VerifyReadouts(readouts.GetType().Assembly);
        VerifyPatches();
        Modules.BindIcons(mods);
        var getIcon=AccessTools.Method(typeof(SpriteManager),nameof(SpriteManager.Get),
            new[]{typeof(SpriteManager.Group),typeof(string),typeof(UnityEngine.Sprite)});
        Check(Harmony.GetPatchInfo(getIcon).Prefixes.Any(p=>p.owner==mods.Id),"workshop icons bound with Nautilus");
    }
}
