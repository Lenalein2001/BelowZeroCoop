using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace BelowZeroMods;

// Only process local, approved managed plugins. Keep MP's Harmony as the sole
// patch engine. All redirected call sites must be callable across assemblies.
public static class NautilusAdapter
{
    internal const string NautilusHash = "5F8F2F1621D87BB57FF7DBA098D92190BB89E376EF979B1042FFD7E712DF8154";
    private static readonly Dictionary<Assembly, string> originals = new();
    private static string[] references = Array.Empty<string>();

    internal static void Configure(string game, string parked)
    {
        string mp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ".botbenson", "Subnautica Below Zero", "Game");
        references = new[] { Path.Combine(mp, "Core"), Path.Combine(mp, "Dependencies"),
            Path.Combine(game, "SubnauticaZero_Data", "Managed"), Path.Combine(parked, "core") };
    }

    internal static void AddSearchDirectory(string folder)
    {
        string full = Path.GetFullPath(folder);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException(full);
        if (!references.Contains(full, StringComparer.OrdinalIgnoreCase))
            references = references.Concat(new[] { full }).ToArray();
    }

    internal static Assembly Load(string path)
    {
        var source = File.ReadAllBytes(path);
        using var sha = SHA256.Create();
        if (BitConverter.ToString(sha.ComputeHash(source)).Replace("-", "") != NautilusHash)
            throw new InvalidDataException("Expected Below Zero Nautilus 1.0.0-pre.57.");
        if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Nautilus"))
            throw new InvalidOperationException("Nautilus is already loaded.");
        return LoadImage(source,path,true);
    }

    internal static Assembly LoadImage(byte[] source,string path,bool nautilus = false)
    {
        var access = new GameBindings();
        var loaded = Assembly.Load(ConvertImage(source,nautilus,access));
        access.Initialize(loaded);
        Remember(loaded, path);
        return loaded;
    }

    internal static void Remember(Assembly assembly, string sourcePath)
    {
        lock (originals) originals[assembly] = Path.GetFullPath(sourcePath);
    }

    public static string PluginLocation(Assembly assembly)
    {
        lock (originals) if (originals.TryGetValue(assembly, out var path)) return path;
        return assembly.Location;
    }

    public static void PatchType(Harmony instance, Type type)
    {
        if (instance.CreateClassProcessor(type).Patch() == null)
            throw new NotSupportedException("Missing patch metadata for " + type.FullName);
    }

    public static Harmony PatchNewType(Type type, string id)
    {
        var harmony = new Harmony(id ?? "bz.managed." + Guid.NewGuid().ToString("N"));
        PatchType(harmony, type);
        return harmony;
    }

    public static Harmony PatchNewAssembly(Assembly assembly, string id)
    {
        var harmony = new Harmony(id ?? "bz.managed." + Guid.NewGuid().ToString("N"));
        harmony.PatchAll(assembly);
        return harmony;
    }

    public static void UnpatchOwner(Harmony instance)
    {
        if (string.IsNullOrEmpty(instance.Id)) throw new InvalidOperationException("Missing Harmony owner.");
        instance.UnpatchAll(instance.Id);
    }

    public static CodeMatcher Forward(CodeMatcher matcher, bool end, CodeMatch[] matches) =>
        end ? matcher.MatchEndForward(matches) : matcher.MatchStartForward(matches);

    public static CodeMatcher Back(CodeMatcher matcher, bool end, CodeMatch[] matches) =>
        end ? matcher.MatchEndBackwards(matches) : matcher.MatchStartBackwards(matches);

    private static MethodReference Bridge(ModuleDefinition module, string method) =>
        module.ImportReference(typeof(NautilusAdapter).GetMethod(method, BindingFlags.Public | BindingFlags.Static));

    // HarmonyX permits PatchAll(type) on types bearing only method-level
    // annotations. Stock 2.3.3 skips them unless the class also has metadata.
    // Mark only the explicit, local typeof(...) operands at those call sites.
    private static void MarkType(ModuleDefinition module, Instruction call, bool hasId)
    {
        var conversion = hasId ? call.Previous?.Previous : call.Previous;
        if (conversion?.Operand is not MethodReference convert || convert.FullName !=
                "System.Type System.Type::GetTypeFromHandle(System.RuntimeTypeHandle)" ||
            conversion.Previous?.Operand is not TypeDefinition target || target.Module != module)
            return; // A dynamic target must already carry its class metadata.
        if (target.CustomAttributes.Any(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPatch")) return;
        var marker = module.ImportReference(typeof(HarmonyPatch).GetConstructor(Type.EmptyTypes));
        target.CustomAttributes.Add(new CustomAttribute(marker));
    }

    private static void Rewrite(ModuleDefinition module, Instruction call, MethodReference method)
    {
        if (method.FullName == "System.String System.Reflection.Assembly::get_Location()" &&
            method.DeclaringType.Scope.Name == "mscorlib")
        {
            call.OpCode = OpCodes.Call;
            call.Operand = Bridge(module, nameof(PluginLocation));
            return;
        }
        if (method.DeclaringType.Scope.Name != "0Harmony") return;
        string shim;
        switch (method.FullName)
        {
            case "System.Void HarmonyLib.Harmony::PatchAll(System.Type)":
                MarkType(module, call, false);
                shim = nameof(PatchType);
                break;
            case "HarmonyLib.Harmony HarmonyLib.Harmony::CreateAndPatchAll(System.Type,System.String)":
                MarkType(module, call, true);
                shim = nameof(PatchNewType);
                break;
            case "HarmonyLib.Harmony HarmonyLib.Harmony::CreateAndPatchAll(System.Reflection.Assembly,System.String)":
                shim = nameof(PatchNewAssembly);
                break;
            case "System.Void HarmonyLib.Harmony::UnpatchSelf()":
                shim = nameof(UnpatchOwner);
                break;
            case "System.Void HarmonyLib.Harmony::UnpatchAll()":
                throw new NotSupportedException("Global Harmony unpatching is unavailable in co-op.");
            case "HarmonyLib.CodeMatcher HarmonyLib.CodeMatcher::MatchForward(System.Boolean,HarmonyLib.CodeMatch[])":
                shim = nameof(Forward);
                break;
            case "HarmonyLib.CodeMatcher HarmonyLib.CodeMatcher::MatchBack(System.Boolean,HarmonyLib.CodeMatch[])":
                shim = nameof(Back);
                break;
            case "System.Reflection.MethodInfo HarmonyLib.Harmony::Patch(System.Reflection.MethodBase,HarmonyLib.HarmonyMethod,HarmonyLib.HarmonyMethod,HarmonyLib.HarmonyMethod,HarmonyLib.HarmonyMethod,HarmonyLib.HarmonyMethod)":
                // HarmonyX's last argument is an IL manipulator. Only its
                // default null value is representable on the MP patch engine.
                if (call.Previous?.OpCode != OpCodes.Ldnull)
                    throw new NotSupportedException("HarmonyX IL manipulators require the solo loader.");
                call.Previous.OpCode = OpCodes.Nop;
                call.Operand = module.ImportReference(typeof(Harmony).GetMethod(nameof(Harmony.Patch), new[] {
                    typeof(MethodBase), typeof(HarmonyMethod), typeof(HarmonyMethod), typeof(HarmonyMethod), typeof(HarmonyMethod) }));
                return;
            default:
                if (method is GenericInstanceMethod generic && generic.ElementMethod.FullName ==
                    "HarmonyLib.CodeInstruction HarmonyLib.Transpilers::EmitDelegate(!!0)")
                {
                    var converted = new GenericInstanceMethod(module.ImportReference(
                        typeof(CodeInstruction).GetMethod(nameof(CodeInstruction.CallClosure))));
                    converted.GenericArguments.Add(generic.GenericArguments.Single());
                    call.Operand = converted;
                }
                return;
        }
        call.OpCode = OpCodes.Call;
        call.Operand = Bridge(module, shim);
    }

    // Nautilus pre.57 branches to stelem.ref without the three stack values
    // required by that instruction when a custom enum value is encountered.
    // The pinned version also supplies ParseEnum and TryToString hooks for
    // custom values. Keep Newtonsoft's reflection cache limited to real fields.
    public static IEnumerable<CodeInstruction> EnumNames(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.Method(typeof(Enum), nameof(Enum.GetNames), new[] {typeof(Type)});
        var substitute = AccessTools.Method(typeof(NautilusAdapter), nameof(DeclaredNames));
        int replacements = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(original))
            {
                instruction.operand = substitute;
                ++replacements;
            }
            yield return instruction;
        }
        if (replacements != 1) throw new InvalidDataException("Unexpected Newtonsoft enum metadata.");
    }

    public static string[] DeclaredNames(Type enumType) =>
        Enum.GetNames(enumType).Where(n => enumType.GetField(n, BindingFlags.Public | BindingFlags.Static) != null).ToArray();

    private static void AdaptNautilusJson(ModuleDefinition module)
    {
        var method = module.GetType("Nautilus.Patchers.NewtonsoftJsonPatcher")?.Methods.Single(
            m => m.Name == "InitializeValuesAndNamesTranspiler");
        if (method == null || !method.IsStatic || method.Parameters.Count != 1 ||
            method.Parameters[0].ParameterType.FullName != method.ReturnType.FullName)
            throw new InvalidDataException("Unexpected Nautilus JSON hook.");
        method.Body = new Mono.Cecil.Cil.MethodBody(method);
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, Bridge(module, nameof(EnumNames)));
        il.Emit(OpCodes.Ret);
    }

    internal static byte[] Adapt(byte[] source) => ConvertImage(source, false);

    private static byte[] ConvertImage(byte[] source, bool nautilus, GameBindings access = null)
    {
        using var input = new MemoryStream(source, false);
        // Cecil resolves enum constants such as FMOD when serializing.
        // Do not probe a working directory supplied by an individual plugin.
        using var resolver = new DefaultAssemblyResolver();
        foreach (var path in resolver.GetSearchDirectories()) resolver.RemoveSearchDirectory(path);
        foreach (var path in references) resolver.AddSearchDirectory(path);
        using var module = ModuleDefinition.ReadModule(input, new ReaderParameters { AssemblyResolver = resolver });
        if (nautilus) AdaptNautilusJson(module);
        if (!module.Attributes.HasFlag(ModuleAttributes.ILOnly) || module.Assembly == null ||
            module.Assembly.Name.HasPublicKey || module.Attributes.HasFlag(ModuleAttributes.StrongNameSigned))
            throw new NotSupportedException("The co-op adapter requires an unsigned managed plugin.");
        var harmony = typeof(Harmony).Assembly.GetName();
        if (harmony.Version != new Version(2, 3, 3, 0))
            throw new InvalidOperationException("BZ Multiplayer 3.0.5 Harmony is required.");
        foreach (var library in module.AssemblyReferences)
        {
            if (library.Name == "0Harmony")
            {
                if (library.Version.Major != 2 || library.PublicKeyToken?.Length > 0)
                    throw new NotSupportedException("Unsupported Harmony reference.");
                library.Version = harmony.Version;
            }
            if (library.Name == "BepInEx")
            {
                var installed = new Version(5, 4, 23, 5);
                if (library.Version.Major != 5 || library.Version > installed || library.PublicKeyToken?.Length > 0)
                    throw new NotSupportedException("Unsupported BepInEx reference.");
                library.Version = installed;
            }
        }
        foreach (var type in module.GetTypes())
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            foreach (var instruction in method.Body.Instructions)
                if ((instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) &&
                    instruction.Operand is MethodReference member)
                    Rewrite(module, instruction, member);
        }
        access?.Rewrite(module);
        using var output = new MemoryStream();
        module.Write(output);
        // Validate the emitted references before running the first constructor.
        // The input's reference table still contains the original HarmonyX calls.
        output.Position = 0;
        using var checkedImage = ModuleDefinition.ReadModule(output, new ReaderParameters { AssemblyResolver = resolver });
        foreach (var member in checkedImage.GetMemberReferences())
        {
            if (member.DeclaringType.Scope.Name != "0Harmony") continue;
            var bound = member.Resolve();
            if (bound == null || bound.DeclaringType.Module.Assembly.Name.Version != harmony.Version)
                throw new NotSupportedException("Unsupported multiplayer Harmony member " + member.FullName);
        }
        return output.ToArray();
    }
}
