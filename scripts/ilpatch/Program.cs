// Rewrites ldstr operands in a managed DLL using a JSON dictionary.
// Usage: ilpatch <dll> <dict.json> <out.dll>
// Used to localize the bundled C# mods (SDVMobileControls,
// SDViOSTouchControls) without recompiling them: their projects reference
// proprietary game DLLs that CI cannot obtain, but string replacement in
// IL needs no game references at all.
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
        if (args.Length != 3)
        {
            Console.Error.WriteLine("usage: ilpatch <dll> <dict.json> <out.dll>");
            return 2;
        }
        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(args[1]));
        var reader = new ReaderParameters { ReadWrite = false };
        using (var module = ModuleDefinition.ReadModule(args[0], reader))
        {
            int replaced = 0;
            var seen = new HashSet<string>();
            foreach (var type in module.Types)
                replaced += PatchType(type, dict, seen);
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
}
