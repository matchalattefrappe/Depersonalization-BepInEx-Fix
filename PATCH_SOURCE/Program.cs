using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

// Patches Il2CppInterop.Runtime.dll so MetadataCache::GetTypeInfoFromTypeDefinitionIndex is resolved
// correctly on MSVC builds where the xref walk stops at GetTypeInfoFromHandle, a small wrapper of the form
//     sub rsp, N ; call GetIndexForTypeDefinitionInternal ; mov ecx, eax ; add rsp, N ; jmp GetTypeInfoFromTypeDefinitionIndex
// The hook expects an int index, the wrapper takes a handle pointer, so hooking it crashes (AccessViolation).
// The patch follows the wrapper's tail jump. Functions that don't match this exact byte shape are left untouched.
class Program
{
    const string HookType = "Il2CppInterop.Runtime.Injection.Hooks.MetadataCache_GetTypeInfoFromTypeDefinitionIndex_Hook";
    const string FindMethod = "FindGetTypeInfoFromTypeDefinitionIndex";
    const string NewMethod = "FollowHandleToIndexWrapper";

    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--refs")
        {
            using var rm = ModuleDefinition.ReadModule(args[1]);
            Console.WriteLine(rm.Assembly.FullName + " runtime=" + rm.RuntimeVersion + " attrs=" + rm.Attributes);
            foreach (var r in rm.AssemblyReferences) Console.WriteLine("  " + r.FullName);
            return 0;
        }
        if (args.Length == 2 && args[0] == "--dump")
        {
            using var mm = ModuleDefinition.ReadModule(args[1]);
            var tt = mm.GetType(HookType);
            foreach (var md in tt.Methods.Where(x => x.Name == FindMethod || x.Name == NewMethod))
            {
                Console.WriteLine($"== {md.FullName}");
                foreach (var ins in md.Body.Instructions) Console.WriteLine("  " + ins);
            }
            return 0;
        }
        if (args.Length != 2) { Console.Error.WriteLine("usage: Patcher <in.dll> <out.dll>"); return 2; }
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
        using var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });

        var type = module.GetType(HookType) ?? throw new Exception("hook type not found");
        if (type.Methods.Any(m => m.Name == NewMethod)) { Console.Error.WriteLine("already patched"); return 3; }
        var find = type.Methods.Single(m => m.Name == FindMethod);

        // Reuse the module's own references so the patched DLL keeps targeting the same runtime (net6).
        var marshalRef = module.GetTypeReferences().FirstOrDefault(t => t.FullName == "System.Runtime.InteropServices.Marshal")
                         ?? throw new Exception("Marshal reference not found");
        var intPtrT = module.TypeSystem.IntPtr;
        var int32T = module.TypeSystem.Int32;
        var byteT = module.TypeSystem.Byte;
        var boolT = module.TypeSystem.Boolean;

        MethodReference M(TypeReference decl, string name, TypeReference ret, params TypeReference[] ps)
        {
            var mr = new MethodReference(name, ret, decl) { HasThis = false };
            foreach (var p in ps) mr.Parameters.Add(new ParameterDefinition(p));
            return module.ImportReference(mr);
        }
        var readByte = M(marshalRef, "ReadByte", byteT, intPtrT, int32T);
        var readInt32 = M(marshalRef, "ReadInt32", int32T, intPtrT, int32T);
        var opEq = M(intPtrT, "op_Equality", boolT, intPtrT, intPtrT);
        var opAdd = M(intPtrT, "op_Addition", intPtrT, intPtrT, int32T);
        var zeroField = module.ImportReference(new FieldReference("Zero", intPtrT, intPtrT));

        var helper = new MethodDefinition(NewMethod,
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig, intPtrT);
        helper.Parameters.Add(new ParameterDefinition("ptr", ParameterAttributes.None, intPtrT));
        var il = helper.Body.GetILProcessor();
        var retPtr = Instruction.Create(OpCodes.Ldarg_0);

        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Ldsfld, zeroField));
        il.Append(il.Create(OpCodes.Call, opEq));
        il.Append(il.Create(OpCodes.Brtrue, retPtr));
        // 48 83 EC ?? | E8 ?? ?? ?? ?? | 8B C8 | 48 83 C4 ?? | E9 rel32
        var expected = new (int off, byte val)[] {
            (0,0x48),(1,0x83),(2,0xEC),(4,0xE8),(9,0x8B),(10,0xC8),(11,0x48),(12,0x83),(13,0xC4),(15,0xE9) };
        foreach (var (off, val) in expected)
        {
            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldc_I4, off));
            il.Append(il.Create(OpCodes.Call, readByte));
            il.Append(il.Create(OpCodes.Ldc_I4, (int)val));
            il.Append(il.Create(OpCodes.Bne_Un, retPtr));
        }
        // same stack size on both sides
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Ldc_I4_3));
        il.Append(il.Create(OpCodes.Call, readByte));
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Ldc_I4, 14));
        il.Append(il.Create(OpCodes.Call, readByte));
        il.Append(il.Create(OpCodes.Bne_Un, retPtr));
        // return ptr + 20 + rel32
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Ldc_I4, 16));
        il.Append(il.Create(OpCodes.Call, readInt32));
        il.Append(il.Create(OpCodes.Ldc_I4, 20));
        il.Append(il.Create(OpCodes.Add));
        il.Append(il.Create(OpCodes.Call, opAdd));
        il.Append(il.Create(OpCodes.Ret));
        il.Append(retPtr);
        il.Append(il.Create(OpCodes.Ret));
        helper.Body.OptimizeMacros();
        type.Methods.Add(helper);

        // Wrap every return value of FindGetTypeInfoFromTypeDefinitionIndex
        find.Body.SimplifyMacros();
        var fil = find.Body.GetILProcessor();
        var rets = find.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList();
        foreach (var r in rets)
        {
            // Insert call *before* ret, but keep branch targets pointing at the new first instruction
            var call = fil.Create(OpCodes.Call, helper);
            var newRet = fil.Create(OpCodes.Ret);
            r.OpCode = OpCodes.Call; r.Operand = helper;   // existing branches to 'ret' now hit the call
            fil.InsertAfter(r, newRet);
        }
        find.Body.OptimizeMacros();
        Console.WriteLine($"Patched {rets.Count} return(s) in {FindMethod}");

        module.Write(args[1]);
        return 0;
    }
}
