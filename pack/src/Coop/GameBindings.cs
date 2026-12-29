using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Assembly = System.Reflection.Assembly;
using BindingFlags = System.Reflection.BindingFlags;
using Emit = System.Reflection.Emit;

namespace BelowZeroMods;

// Mods compiled against publicized BZ references can successfully install their
// patches, then fail on the first private field access inside a patch. Bind the
// exact game operations to typed delegates once, before the plugin constructor.
// The game assemblies and plugin files on disk retain their original metadata.
internal sealed class GameBindings
{
    private const string Container = "BelowZeroCoop.GameAccess";
    private readonly Dictionary<string,MethodDefinition> methods = new();
    private readonly List<Action<Type>> initializers = new();
    private TypeDefinition container;

    internal void Rewrite(ModuleDefinition module)
    {
        foreach (var type in module.GetTypes().ToArray())
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            foreach (var ins in method.Body.Instructions)
            {
                if (ins.Operand is not MemberReference member || member.DeclaringType == null ||
                    member.DeclaringType.Scope?.Name is not ("Assembly-CSharp" or "Assembly-CSharp-firstpass") ||
                    member is not (FieldReference or MethodReference)) continue;
                if (ins.OpCode == OpCodes.Ldtoken || member.DeclaringType.IsArray) continue;
                var definition = member.Resolve();
                if (definition == null) throw new MissingMemberException(member.FullName);
                if (definition is FieldDefinition { IsPublic: true } or MethodDefinition { IsPublic: true })
                {
                    if (definition.DeclaringType.IsPublic || definition.DeclaringType.IsNestedPublic) continue;
                }
                var code = ins.OpCode.Code;
                if (ins.Previous?.OpCode.OpCodeType == OpCodeType.Prefix ||
                    member.Name is ".ctor" or ".cctor" ||
                    (member.DeclaringType.IsValueType && code == Code.Ldfld && (ins.Previous?.Operand is not MethodReference source ||
                        source.Name != "get_Item" || source.DeclaringType is not GenericInstanceType list ||
                        list.ElementType.FullName != typeof(List<>).FullName ||
                        list.GenericArguments[0].FullName != member.DeclaringType.FullName)))
                    throw new NotSupportedException("Unsupported BZ member access " + member.FullName);
                string key = code + " " + member.FullName;
                if (!methods.TryGetValue(key,out var thunk))
                {
                    thunk = Create(module,member,code);
                    methods.Add(key,thunk);
                }
                ins.Operand = thunk;
                if (code != Code.Ldftn) ins.OpCode = OpCodes.Call;
            }
        }
    }

    private static TypeReference Close(TypeReference type,TypeReference owner)
    {
        if (!type.ContainsGenericParameter) return type;
        if (type is GenericParameter param && owner is GenericInstanceType instance &&
            param.Type == GenericParameterType.Type) return instance.GenericArguments[param.Position];
        if (type is GenericInstanceType original)
        {
            var closed = new GenericInstanceType(original.ElementType);
            foreach (var arg in original.GenericArguments) closed.GenericArguments.Add(Close(arg,owner));
            return closed;
        }
        throw new NotSupportedException("Unsupported generic BZ member " + type.FullName);
    }

    private MethodDefinition Create(ModuleDefinition module,MemberReference member,Code code)
    {
        var owner = member.DeclaringType;
        var args = new List<TypeReference>();
        var result = module.TypeSystem.Void;
        bool instance;
        if (member is FieldReference field && code is Code.Ldfld or Code.Stfld or Code.Ldsfld or Code.Stsfld)
        {
            instance = code is Code.Ldfld or Code.Stfld;
            if (instance) args.Add(owner);
            var value = Close(field.FieldType,owner);
            if (code is Code.Stfld or Code.Stsfld) args.Add(value);
            else result = value;
            // Only the value returned from List<T>.get_Item is accepted above.
            if (instance && owner.IsValueType && code != Code.Ldfld)
                throw new NotSupportedException("Unsupported BZ struct access " + member.FullName);
        }
        else if (member is MethodReference method && code is Code.Call or Code.Callvirt or Code.Ldftn &&
            !method.HasGenericParameters && !method.IsGenericInstance && !(method.HasThis && (code == Code.Ldftn || owner.IsValueType)))
        {
            instance = method.HasThis;
            if (instance) args.Add(owner);
            foreach (var p in method.Parameters) args.Add(Close(p.ParameterType,owner));
            result = Close(method.ReturnType,owner);
        }
        else throw new NotSupportedException("Unsupported BZ member " + member.FullName);

        if (container == null)
        {
            container = new TypeDefinition("BelowZeroCoop","GameAccess",
                TypeAttributes.Abstract | TypeAttributes.Sealed,module.TypeSystem.Object);
            module.Types.Add(container);
        }
        // A concrete signature also supports by-reference arguments and nested
        // game types without boxing or reflection on the update thread.
        string suffix = methods.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var callback = new TypeDefinition("", "Operation" + suffix,TypeAttributes.NestedPublic | TypeAttributes.Sealed,
            module.ImportReference(typeof(MulticastDelegate)));
        container.NestedTypes.Add(callback);
        var ctor = new MethodDefinition(".ctor",MethodAttributes.Public | MethodAttributes.SpecialName |
            MethodAttributes.RTSpecialName | MethodAttributes.HideBySig,module.TypeSystem.Void) { ImplAttributes=MethodImplAttributes.Runtime };
        ctor.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
        ctor.Parameters.Add(new ParameterDefinition(module.TypeSystem.IntPtr));
        callback.Methods.Add(ctor);
        var invoke = new MethodDefinition("Invoke",MethodAttributes.Public | MethodAttributes.Virtual |
            MethodAttributes.NewSlot | MethodAttributes.HideBySig,result) { ImplAttributes=MethodImplAttributes.Runtime };
        callback.Methods.Add(invoke);
        var slot = new FieldDefinition("Bound" + suffix,FieldAttributes.Static | FieldAttributes.Public,callback);
        container.Fields.Add(slot);
        var wrapper = new MethodDefinition("Call" + suffix,MethodAttributes.Static | MethodAttributes.Public,result);
        container.Methods.Add(wrapper);
        var il = wrapper.Body.GetILProcessor();
        il.Emit(OpCodes.Ldsfld,slot);
        foreach (var arg in args)
        {
            invoke.Parameters.Add(new ParameterDefinition(arg));
            var param = new ParameterDefinition(arg);
            wrapper.Parameters.Add(param);
            il.Emit(OpCodes.Ldarg,param);
        }
        il.Emit(OpCodes.Callvirt,invoke);
        il.Emit(OpCodes.Ret);
        string library = owner.Scope.Name, ownerName = owner.FullName.Replace('/','+'), name = member.Name;
        initializers.Add(t => Bind(t.GetField(slot.Name),library,ownerName,name,instance,code));
        return wrapper;
    }

    internal void Initialize(Assembly assembly)
    {
        if (initializers.Count == 0) return;
        var type = assembly.GetType(Container,true);
        foreach (var init in initializers) init(type);
    }

    private static void Bind(System.Reflection.FieldInfo slot,string library,string ownerName,string name,bool instance,Code code)
    {
        var signature = slot.FieldType.GetMethod("Invoke");
        var args = signature.GetParameters().Select(p => p.ParameterType).ToArray();
        Type owner = instance ? args[0] :
            (AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == library)
                ?? Assembly.Load(library)).GetType(ownerName,true);
        var access = BindingFlags.Public | BindingFlags.NonPublic | (instance ? BindingFlags.Instance : BindingFlags.Static);
        var operation = new Emit.DynamicMethod("BZ_" + owner.Name + "_" + name,signature.ReturnType,args,owner.Module,true);
        var il = operation.GetILGenerator();
        for (int i=0; i<args.Length; ++i) il.Emit(Emit.OpCodes.Ldarg,(short)i);
        if (code is Code.Ldfld or Code.Stfld or Code.Ldsfld or Code.Stsfld)
        {
            var field = owner.GetField(name,access) ?? throw new MissingFieldException(owner.FullName,name);
            if (field.FieldType != (code is Code.Stfld or Code.Stsfld ? args.Last() : signature.ReturnType))
                throw new InvalidOperationException("Changed BZ field " + name);
            il.Emit(code switch {
                Code.Ldfld => Emit.OpCodes.Ldfld, Code.Ldsfld => Emit.OpCodes.Ldsfld,
                Code.Stfld => Emit.OpCodes.Stfld, _ => Emit.OpCodes.Stsfld },field);
        }
        else
        {
            var method = owner.GetMethod(name,access,null,args.Skip(instance ? 1 : 0).ToArray(),null);
            if (method == null || method.ReturnType != signature.ReturnType) throw new MissingMethodException(owner.FullName,name);
            il.Emit(code == Code.Callvirt ? Emit.OpCodes.Callvirt : Emit.OpCodes.Call,method);
        }
        il.Emit(Emit.OpCodes.Ret);
        slot.SetValue(null,operation.CreateDelegate(slot.FieldType));
    }
}
