// Rewrites ldstr operands in a managed DLL using a JSON dictionary, and
// removes button-label text shadows from SDVMobileControls.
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
            int shadows = RemoveLabelShadows(module);
            if (shadows < 0)
                return 1;
            module.Write(args[2]);
            Console.WriteLine(
                $"ilpatch {Path.GetFileName(args[0])}: {replaced} ldstr replaced, " +
                $"{seen.Count}/{dict.Count} dictionary entries matched, " +
                $"{shadows} label-shadow constants zeroed");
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

    // Button labels in the key-layout editor (and the same HUD buttons,
    // which share these draw methods) were drawn twice: an offset dark
    // copy under the real text, plus Utility.drawTextWithShadow's own
    // shadows for smallFont text. With Chinese labels that reads as a
    // heavy smudge, so zero the shadow alphas / shadow count. Button
    // box drop shadows are untouched, and label ink already contrasts
    // with the button fills, so readability is preserved.
    // Returns the number of constants zeroed, or -1 if a known method
    // is present but its expected pattern is gone (upstream changed;
    // fail the build instead of silently shipping shadows again).
    static int RemoveLabelShadows(ModuleDefinition module)
    {
        // (type, method, float constants to zero, expected count)
        // DrawEditStudioButton: Color.Black * 0.78f shadow text.
        // DrawPixelPill / DrawCustomKeyButton: shCol alpha factors
        //   0.62 (dark surface) and 0.45 (light surface, only the one
        //   right after Color.get_White; other 0.45s are blends/clamps).
        // DrawPixelMedallion: shadow alpha 0.70 pressed / 0.42 idle.
        var floatRules = new[]
        {
            ("MobileControlsEngine", "DrawEditStudioButton",
                new[] { 0.78f }, 1),
            ("PixelUi", "DrawPixelPill",
                new[] { 0.62f, 0.45f }, 2),
            ("PixelUi", "DrawCustomKeyButton",
                new[] { 0.62f, 0.45f }, 2),
            ("PixelUi", "DrawPixelMedallion",
                new[] { 0.70f, 0.42f }, 2),
        };
        int zeroed = 0;
        foreach (var (typeName, methodName, constants, expected) in floatRules)
        {
            var method = FindMethod(module, typeName, methodName);
            if (method == null) continue; // not SDVMobileControls
            int count = 0;
            var ins = method.Body.Instructions;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].OpCode != OpCodes.Ldc_R4
                    || !(ins[i].Operand is float f)
                    || Array.IndexOf(constants, f) < 0)
                    continue;
                if (f == 0.45f)
                {
                    // Only the light-surface shadow: Color.White * (0.45f * alpha)
                    bool afterWhite = i > 0 && ins[i - 1].Operand is MethodReference prev
                        && prev.Name == "get_White";
                    if (!afterWhite) continue;
                }
                ins[i].Operand = 0f;
                count++;
            }
            if (count != expected)
            {
                Console.Error.WriteLine(
                    $"ilpatch: {typeName}.{methodName} shadow pattern changed " +
                    $"(zeroed {count}, expected {expected})");
                return -1;
            }
            zeroed += count;
        }

        // DrawSmallFontSafe: Utility.drawTextWithShadow(..., numShadows: 3)
        // -> 0 shadows, plain text. This is the smallFont path used for
        // edit-bar buttons and other centered labels.
        var drawSafe = FindMethod(module, "PixelUi", "DrawSmallFontSafe");
        if (drawSafe != null)
        {
            int count = 0;
            var ins = drawSafe.Body.Instructions;
            for (int i = 0; i + 1 < ins.Count; i++)
            {
                if (ins[i].OpCode == OpCodes.Ldc_I4_3
                    && ins[i + 1].Operand is MethodReference next
                    && next.Name == "drawTextWithShadow")
                {
                    ins[i].OpCode = OpCodes.Ldc_I4_0;
                    count++;
                }
            }
            if (count != 2)
            {
                Console.Error.WriteLine(
                    $"ilpatch: PixelUi.DrawSmallFontSafe shadow pattern changed " +
                    $"(zeroed {count}, expected 2)");
                return -1;
            }
            zeroed += count;
        }
        return zeroed;
    }

    static MethodDefinition FindMethod(ModuleDefinition module,
        string typeName, string methodName)
    {
        foreach (var type in module.Types)
        {
            if (type.Name != typeName) continue;
            foreach (var method in type.Methods)
                if (method.Name == methodName && method.HasBody)
                    return method;
        }
        return null;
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
