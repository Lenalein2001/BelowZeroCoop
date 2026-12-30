using System;
using System.IO;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static partial class Integration
{
    // The Windows CLR cannot bind Unity's native ECalls. Give these imports
    // throwing bodies in memory so Harmony can inspect the unmodified managed
    // callers. Mono eagerly initializes ShaderPropertyID, Creature and
    // LayerID while binding patches, before there's a Unity player.
    private static Assembly EngineStub(string path)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(path));
        using var module = ModuleDefinition.ReadModule(path,new ReaderParameters { AssemblyResolver=resolver });
        var exception = module.ImportReference(typeof(NotSupportedException).GetConstructor(new[] { typeof(string) }));
        foreach (var type in module.GetTypes())
        foreach (var method in type.Methods)
        {
            if (!method.IsInternalCall) continue;
            method.IsInternalCall = false;
            method.IsRuntime = false;
            method.IsIL = true;
            method.IsManaged = true;
            method.Body = new Mono.Cecil.Cil.MethodBody(method);
            var il = method.Body.GetILProcessor();
            if (method.FullName == "System.IntPtr Unity.Profiling.ProfilerMarker::Internal_Create(System.String,System.UInt16)")
            {
                // No profiler is attached to the standalone test runtime.
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Ret);
                continue;
            }
            if (method.FullName == "System.Int32 UnityEngine.LayerMask::NameToLayer(System.String)")
            {
                // This fixture has no physics scene. Use Unity's missing-layer
                // result for class initialization, never for gameplay tests.
                il.Emit(OpCodes.Ldc_I4_M1);
                il.Emit(OpCodes.Ret);
                continue;
            }
            if (method.FullName == "System.Int32 UnityEngine.Shader::PropertyToID(System.String)" ||
                method.FullName == "System.Int32 UnityEngine.Animator::StringToHash(System.String)")
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Callvirt,module.ImportReference(typeof(string).GetMethod("GetHashCode",Type.EmptyTypes)));
                il.Emit(OpCodes.Ret);
                continue;
            }
            il.Emit(OpCodes.Ldstr, method.FullName);
            il.Emit(OpCodes.Newobj, exception);
            il.Emit(OpCodes.Throw);
        }
        using var buffer = new MemoryStream();
        module.Write(buffer);
        return Assembly.Load(buffer.ToArray());
    }
}
