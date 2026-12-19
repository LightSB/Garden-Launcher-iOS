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
            int direct = ReplaceDrawTextWithShadow(module);
            if (direct < 0)
                return 1;
            module.Write(args[2]);
            Console.WriteLine(
                $"ilpatch {Path.GetFileName(args[0])}: {replaced} ldstr replaced, " +
                $"{seen.Count}/{dict.Count} dictionary entries matched, " +
                $"{shadows} label-shadow constants zeroed, " +
                $"{direct} drawTextWithShadow calls made direct");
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

        return zeroed;
    }


    // Utility.drawTextWithShadow still rendered a heavy shadow under
    // the edit-bar / inspector labels on device even with
    // numShadows: 0 (the shadow intensity / offsets were still
    // passed), so bypass it entirely: rewrite every call in the
    // module to a plain SpriteBatch.DrawString with the same font,
    // text, position, color, scale and layer depth. This covers
    // PixelUi.DrawSmallFontSafe (edit bar, inspector size bar and
    // every other centered smallFont label), LanCoopHelper's
    // TryDrawSmallFont and ModEntry's HUD-message text, which were
    // the only remaining shadowed text paths in SDVMobileControls.
    // Returns the number of calls rewritten, or -1 on pattern drift.
    static int ReplaceDrawTextWithShadow(ModuleDefinition module)
    {
        TypeReference FindRef(string fullName)
        {
            foreach (var t in module.GetTypeReferences())
                if (t.FullName == fullName) return t;
            return null;
        }
        var spriteBatch = FindRef(
            "Microsoft.Xna.Framework.Graphics.SpriteBatch");
        var spriteFont = FindRef(
            "Microsoft.Xna.Framework.Graphics.SpriteFont");
        var vector2 = FindRef("Microsoft.Xna.Framework.Vector2");
        var color = FindRef("Microsoft.Xna.Framework.Color");
        var spriteEffects = FindRef(
            "Microsoft.Xna.Framework.Graphics.SpriteEffects");
        if (spriteBatch == null || spriteFont == null || vector2 == null
            || color == null || spriteEffects == null)
            return 0; // no text drawing in this module

        var drawString = new MethodReference(
            "DrawString", module.TypeSystem.Void, spriteBatch)
        { HasThis = true };
        foreach (var pt in new TypeReference[] {
            spriteFont, module.TypeSystem.String, vector2, color,
            module.TypeSystem.Single, vector2, module.TypeSystem.Single,
            spriteEffects, module.TypeSystem.Single })
            drawString.Parameters.Add(new ParameterDefinition(pt));
        var vector2Zero = new MethodReference(
            "get_Zero", vector2, vector2) { HasThis = false };

        int count = 0;
        void Walk(TypeDefinition type)
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                var body = method.Body;
                var il = body.GetILProcessor();
                VariableDefinition vText = null, vFont = null,
                    vPos = null, vColor = null, vScale = null,
                    vLayer = null;
                foreach (var ins in new List<Instruction>(
                             body.Instructions))
                {
                    if (!(ins.Operand is MethodReference mr)
                        || mr.Name != "drawTextWithShadow"
                        || mr.Parameters.Count != 11)
                        continue;
                    if (vText == null)
                    {
                        body.InitLocals = true;
                        vText = new VariableDefinition(
                            module.TypeSystem.String);
                        vFont = new VariableDefinition(spriteFont);
                        vPos = new VariableDefinition(vector2);
                        vColor = new VariableDefinition(color);
                        vScale = new VariableDefinition(
                            module.TypeSystem.Single);
                        vLayer = new VariableDefinition(
                            module.TypeSystem.Single);
                        foreach (var v in new[] { vText, vFont, vPos,
                                     vColor, vScale, vLayer })
                            body.Variables.Add(v);
                    }
                    // Stack: sb, text, font, pos, color, scale,
                    // layerDepth, hOffset, vOffset, intensity,
                    // numShadows. Drop the shadow arguments, stash
                    // the rest, then reload in DrawString order:
                    // sb, font, text, pos, color, 0, Vector2.Zero,
                    // scale, SpriteEffects.None, layerDepth.
                    var seq = new List<Instruction>();
                    for (int i = 0; i < 4; i++)
                        seq.Add(il.Create(OpCodes.Pop));
                    seq.Add(il.Create(OpCodes.Stloc, vLayer));
                    seq.Add(il.Create(OpCodes.Stloc, vScale));
                    seq.Add(il.Create(OpCodes.Stloc, vColor));
                    seq.Add(il.Create(OpCodes.Stloc, vPos));
                    seq.Add(il.Create(OpCodes.Stloc, vFont));
                    seq.Add(il.Create(OpCodes.Stloc, vText));
                    seq.Add(il.Create(OpCodes.Ldloc, vFont));
                    seq.Add(il.Create(OpCodes.Ldloc, vText));
                    seq.Add(il.Create(OpCodes.Ldloc, vPos));
                    seq.Add(il.Create(OpCodes.Ldloc, vColor));
                    seq.Add(il.Create(OpCodes.Ldc_R4, 0f));
                    seq.Add(il.Create(OpCodes.Call, vector2Zero));
                    seq.Add(il.Create(OpCodes.Ldloc, vScale));
                    seq.Add(il.Create(OpCodes.Ldc_I4_0));
                    // layerDepth -1 is drawTextWithShadow's "auto"
                    // sentinel (the default for most calls); raw
                    // DrawString treats it as out of [0,1] range and
                    // the text vanishes / throws (device-confirmed:
                    // edit-bar labels disappeared). Map negative
                    // depths to 0.99 so labels draw on top, keep
                    // explicit depths (e.g. HUD message's 1) as-is.
                    var keepLayer = il.Create(OpCodes.Ldloc, vLayer);
                    seq.Add(il.Create(OpCodes.Ldloc, vLayer));
                    seq.Add(il.Create(OpCodes.Ldc_R4, 0f));
                    seq.Add(il.Create(OpCodes.Bge_Un, keepLayer));
                    seq.Add(il.Create(OpCodes.Ldc_R4, 0.99f));
                    seq.Add(il.Create(OpCodes.Br, ins));
                    seq.Add(keepLayer);
                    foreach (var n in seq)
                        il.InsertBefore(ins, n);
                    ins.OpCode = OpCodes.Callvirt;
                    ins.Operand = drawString;
                    count++;
                }
            }
            foreach (var nested in type.NestedTypes) Walk(nested);
        }
        foreach (var type in module.Types) Walk(type);

        bool isMobile = FindMethod(module, "MobileControlsEngine",
            "DrawEditStudioButton") != null;
        if (isMobile && count != 4)
        {
            Console.Error.WriteLine(
                $"ilpatch: drawTextWithShadow pattern changed " +
                $"(rewrote {count}, expected 4)");
            return -1;
        }
        return count;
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
