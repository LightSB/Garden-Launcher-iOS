// Rewrites ldstr operands in a managed DLL using a JSON dictionary.
// Usage: ilpatch <dll> <dict.json> <out.dll>
// Used to localize the bundled C# mods (SDVMobileControls,
// SDViOSTouchControls) and SMAPI's console messages without recompiling
// them: their projects reference proprietary game DLLs that CI cannot
// obtain, but IL rewriting needs no game references at all.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine(
                "usage: ilpatch <dll> <dict.json> <out.dll> [assembly-search-dir...]");
            return 2;
        }
        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(args[1]));
        // SMAPI's metadata has parameter constants typed by MonoGame
        // enums, so writing it needs MonoGame.Framework resolvable.
        // Callers pass the extracted .app dir (and smapi-internal) as
        // extra search directories; the DLL's own dir is always added.
        var inner = new DefaultAssemblyResolver();
        inner.AddSearchDirectory(
            Path.GetDirectoryName(Path.GetFullPath(args[0])));
        for (int i = 3; i < args.Length; i++)
            inner.AddSearchDirectory(args[i]);
        var resolver = new StubResolver(inner);
        var reader = new ReaderParameters
        {
            ReadWrite = false,
            AssemblyResolver = resolver,
        };
        using (var module = ModuleDefinition.ReadModule(args[0], reader))
        {
            resolver.Target = module;
            int replaced = 0;
            var seen = new HashSet<string>();
            foreach (var type in module.Types)
                replaced += PatchType(type, dict, seen);
            int defaultsPatched = PatchMobileDefaults(module, out bool hasMobileConfig);
            if (hasMobileConfig && defaultsPatched < 7)
            {
                Console.Error.WriteLine(
                    $"ilpatch: MobileConfig defaults patched {defaultsPatched}/7, aborting");
                return 1;
            }
            if (defaultsPatched > 0)
                Console.WriteLine(
                    $"ilpatch: zh fork defaults applied, {defaultsPatched} site(s)");
            module.Write(args[2]);
            Console.WriteLine(
                $"ilpatch {Path.GetFileName(args[0])}: {replaced} ldstr replaced, " +
                $"{seen.Count}/{dict.Count} dictionary entries matched");
            if (seen.Count == 0)
            {
                Console.Error.WriteLine("ilpatch: no dictionary entries matched");
                return 1;
            }
        }
        return 0;
    }

    static int PatchType(TypeDefinition type, Dictionary<string, string> dict,
        HashSet<string> seen)
    {
        int replaced = 0;
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            foreach (var ins in method.Body.Instructions)
            {
                if (ins.OpCode == OpCodes.Ldstr && ins.Operand is string s
                    && dict.TryGetValue(s, out var zh))
                {
                    ins.Operand = zh;
                    seen.Add(s);
                    replaced++;
                }
            }
        }
        foreach (var nested in type.NestedTypes)
            replaced += PatchType(nested, dict, seen);
        return replaced;
    }

    // zh fork first-install defaults (saved user config untouched):
    // visible joystick + 2 buttons (Mode 1->2), AutoTool on,
    // RestoreToolAfterAuto on, AutoAttack on, AutoCombatMode on,
    // tool hit box on, smooth/modern HUD style.
    // Constructor initializers are rewritten for all seven; outside the
    // constructor only the Mode invalid-value fallback and the
    // tool-hitbox migration default are rewritten, so parsing a saved
    // config value is never overridden.
    static int PatchMobileDefaults(ModuleDefinition module,
        out bool hasMobileConfig)
    {
        hasMobileConfig = false;
        var wanted = new Dictionary<string, int[]>
        {
            { "Mode", new[] { 1, 2 } },
            { "AutoTool", new[] { 0, 1 } },
            { "RestoreToolAfterAuto", new[] { 0, 1 } },
            { "AutoAttack", new[] { 0, 1 } },
            { "AutoCombatMode", new[] { 0, 1 } },
            { "ShowToolHitLocation", new[] { 0, 1 } },
            { "HudStyle", new[] { 0, 1 } },
        };
        var hits = new HashSet<string>();
        int patched = 0;
        foreach (var type in module.Types)
        {
            if (type.Name != "MobileConfig") continue;
            hasMobileConfig = true;
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                bool ctor = method.Name == ".ctor";
                var ins = method.Body.Instructions;
                for (int i = 1; i < ins.Count; i++)
                {
                    string prop = null;
                    if (ins[i].OpCode == OpCodes.Stfld
                        && ins[i].Operand is FieldReference fr
                        && fr.Name.StartsWith("<")
                        && fr.Name.EndsWith(">k__BackingField"))
                        prop = fr.Name.Substring(1, fr.Name.Length - 17);
                    else if ((ins[i].OpCode == OpCodes.Call
                            || ins[i].OpCode == OpCodes.Callvirt)
                        && ins[i].Operand is MethodReference mr
                        && mr.Name.StartsWith("set_"))
                        prop = mr.Name.Substring(4);
                    if (prop == null || !wanted.TryGetValue(prop, out var ft))
                        continue;
                    if (!ctor && prop != "Mode"
                        && prop != "ShowToolHitLocation")
                        continue;
                    var prev = ins[i - 1];
                    int val;
                    if (prev.OpCode == OpCodes.Ldc_I4_0) val = 0;
                    else if (prev.OpCode == OpCodes.Ldc_I4_1) val = 1;
                    else if (prev.OpCode == OpCodes.Ldc_I4_2) val = 2;
                    else if (prev.OpCode == OpCodes.Ldc_I4
                        && prev.Operand is int) val = (int)prev.Operand;
                    else continue;
                    if (val != ft[0]) continue;
                    prev.OpCode = ft[1] == 1 ? OpCodes.Ldc_I4_1
                        : OpCodes.Ldc_I4_2;
                    prev.Operand = null;
                    hits.Add(prop);
                    patched++;
                }
            }
        }
        // Reload() fallback: if (!sawAutoTool2) AutoTool = (Mode == TapToMove);
        // would override the ctor default when a config file exists but
        // lacks the autotool2 key. Rewrite that one site (set_AutoTool
        // immediately after ceq) to constant true via pop + ldc.i4.1;
        // the autotool2 parse site (preceded by ParseBool call) is untouched,
        // so a saved value still wins.
        if (hasMobileConfig)
        {
            foreach (var type in module.Types)
            {
                if (type.Name != "MobileConfig") continue;
                foreach (var method in type.Methods)
                {
                    if (method.Name != "Reload" || !method.HasBody) continue;
                    var il = method.Body.GetILProcessor();
                    var ins = method.Body.Instructions;
                    for (int i = 1; i < ins.Count; i++)
                    {
                        if ((ins[i].OpCode == OpCodes.Call
                                || ins[i].OpCode == OpCodes.Callvirt)
                            && ins[i].Operand is MethodReference mr
                            && mr.Name == "set_AutoTool"
                            && ins[i - 1].OpCode == OpCodes.Ceq)
                        {
                            il.InsertBefore(ins[i], il.Create(OpCodes.Pop));
                            il.InsertBefore(ins[i], il.Create(OpCodes.Ldc_I4_1));
                            patched++;
                            Console.WriteLine("ilpatch: AutoTool Reload fallback -> true");
                            break;
                        }
                    }
                }
            }
        }
        // = false / = 0 initializers are optimized away by the compiler
        // (CLR zero-init), so inject those defaults at the end of .ctor.
        // The constructor runs before any saved config is parsed, so a
        // user's saved values still win.
        if (hasMobileConfig && hits.Count < wanted.Count)
        {
            foreach (var type in module.Types)
            {
                if (type.Name != "MobileConfig") continue;
                foreach (var method in type.Methods)
                {
                    if (method.Name != ".ctor" || !method.HasBody) continue;
                    var il = method.Body.GetILProcessor();
                    var ret = method.Body.Instructions[
                        method.Body.Instructions.Count - 1];
                    foreach (var kv in wanted)
                    {
                        if (hits.Contains(kv.Key)) continue;
                        FieldDefinition field = null;
                        foreach (var f in type.Fields)
                            if (f.Name == "<" + kv.Key + ">k__BackingField")
                                field = f;
                        if (field == null) continue;
                        il.InsertBefore(ret,
                            il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(ret, il.Create(
                            kv.Value[1] == 1 ? OpCodes.Ldc_I4_1
                                             : OpCodes.Ldc_I4_2));
                        il.InsertBefore(ret,
                            il.Create(OpCodes.Stfld, field));
                        hits.Add(kv.Key);
                        patched++;
                    }
                    break;
                }
            }
        }
        Console.WriteLine($"ilpatch defaults hits: {string.Join(",", hits)}");
        return hasMobileConfig && hits.Count < wanted.Count ? hits.Count : patched;
    }

}

// Cecil resolves parameter-constant types when writing a module.
// SMAPI has optional parameters typed by game enums (e.g.
// StardewValley.Audio.SoundContext), but the game DLL is the user's
// own and never available in CI. For any assembly that can't be
// found, hand Cecil a generated stub containing just the referenced
// type names (enums where a non-null constant uses them, classes
// otherwise). The stub is only consulted for constant typing; it is
// never written into the output.
class StubResolver : IAssemblyResolver
{
    readonly DefaultAssemblyResolver inner;
    readonly Dictionary<string, AssemblyDefinition> stubs =
        new Dictionary<string, AssemblyDefinition>();
    public ModuleDefinition Target;

    public StubResolver(DefaultAssemblyResolver inner) { this.inner = inner; }

    public AssemblyDefinition Resolve(AssemblyNameReference name)
        => Resolve(name, new ReaderParameters());

    public AssemblyDefinition Resolve(AssemblyNameReference name,
        ReaderParameters parameters)
    {
        try { return inner.Resolve(name, parameters); }
        catch (AssemblyResolutionException) { }
        if (stubs.TryGetValue(name.Name, out var cached))
            return cached;
        var asm = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition(name.Name, name.Version),
            name.Name, ModuleKind.Dll);
        var mod = asm.MainModule;
        var corlib = Target != null
            ? Target.TypeSystem.Corlib
            : mod.TypeSystem.Corlib;
        var enumBase = new TypeReference("System", "Enum", mod, corlib);
        var objectBase = new TypeReference("System", "Object", mod, corlib);

        // Which referenced types carry non-null constants (=> enums)?
        var enumTypes = new HashSet<string>();
        if (Target != null)
            foreach (var type in Target.Types)
                CollectEnumTypes(type, name.Name, enumTypes);

        if (Target != null)
            foreach (var tref in Target.GetTypeReferences())
            {
                if (tref.Scope == null || tref.Scope.Name != name.Name)
                    continue;
                EnsureType(mod, tref.FullName,
                    enumTypes.Contains(tref.FullName), enumBase, objectBase);
            }
        stubs[name.Name] = asm;
        return asm;
    }

    static void CollectEnumTypes(TypeDefinition type, string scope,
        HashSet<string> into)
    {
        foreach (var field in type.Fields)
            if (field.HasConstant && field.Constant != null
                && field.FieldType.Scope != null
                && field.FieldType.Scope.Name == scope)
                into.Add(field.FieldType.FullName);
        foreach (var method in type.Methods)
            foreach (var param in method.Parameters)
                if (param.HasConstant && param.Constant != null
                    && param.ParameterType.Scope != null
                    && param.ParameterType.Scope.Name == scope)
                    into.Add(param.ParameterType.FullName);
        foreach (var nested in type.NestedTypes)
            CollectEnumTypes(nested, scope, into);
    }

    static void EnsureType(ModuleDefinition mod, string fullName,
        bool isEnum, TypeReference enumBase, TypeReference objectBase)
    {
        // fullName like "StardewValley.LightSource/LightContext"
        string[] nested = fullName.Split('/');
        string outer = nested[0];
        int dot = outer.LastIndexOf('.');
        string ns = dot >= 0 ? outer.Substring(0, dot) : "";
        string name = dot >= 0 ? outer.Substring(dot + 1) : outer;
        TypeDefinition current = null;
        foreach (var t in mod.Types)
            if (t.Namespace == ns && t.Name == name) current = t;
        if (current == null)
        {
            current = new TypeDefinition(ns, name,
                TypeAttributes.Public | TypeAttributes.Class, objectBase);
            mod.Types.Add(current);
        }
        for (int i = 1; i < nested.Length; i++)
        {
            TypeDefinition next = null;
            foreach (var t in current.NestedTypes)
                if (t.Name == nested[i]) next = t;
            if (next == null)
            {
                next = new TypeDefinition("", nested[i],
                    TypeAttributes.NestedPublic | TypeAttributes.Class,
                    objectBase);
                current.NestedTypes.Add(next);
            }
            current = next;
        }
        if (isEnum)
        {
            current.BaseType = enumBase;
            current.Attributes |= TypeAttributes.Sealed;
            bool hasValue = false;
            foreach (var f in current.Fields)
                if (f.Name == "value__") hasValue = true;
            if (!hasValue)
                current.Fields.Add(new FieldDefinition("value__",
                    FieldAttributes.Public | FieldAttributes.SpecialName
                    | FieldAttributes.RTSpecialName,
                    mod.TypeSystem.Int32));
        }
    }

    public void Dispose()
    {
        inner.Dispose();
        foreach (var stub in stubs.Values) stub.Dispose();
    }
}
