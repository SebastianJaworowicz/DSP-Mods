using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using RebindBuildBar;

static class Program
{
    static int checks;
    static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAILED: " + name);
        checks++;
        Console.WriteLine("PASS: " + name);
    }

    // Inspect the emitted metadata without loading any Unity or game assemblies.
    static void VerifyInputReference(string dllPath)
    {
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        int references = 0;
        foreach (var handle in metadata.TypeReferences)
        {
            var type = metadata.GetTypeReference(handle);
            if (metadata.GetString(type.Namespace) != "UnityEngine" || metadata.GetString(type.Name) != "Input") continue;
            references++;
            string scope = type.ResolutionScope.Kind == HandleKind.AssemblyReference
                ? metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name)
                : type.ResolutionScope.Kind.ToString();
            Check(scope == "UnityEngine.InputLegacyModule", "UnityEngine.Input resolves to UnityEngine.InputLegacyModule (actual: " + scope + ")");
        }
        Check(references > 0, "compiled DLL contains the UnityEngine.Input type reference");
    }

    static void Main(string[] args)
    {
        if (args.Length != 0)
        {
            if (args.Length != 1) throw new ArgumentException("Expected exactly one DLL path.");
            VerifyInputReference(args[0]);
            return;
        }
        var g = new SlotGesture();
        g.Begin(1, 2, 100, 100);
        g.Observe(1, 102, 102, true);
        Check(g.IsClick(1, 2), "short click on original slot");
        Check(!g.IsClick(1, 3), "release on another slot");
        g.Begin(1, -1, 100, 100);
        Check(!g.IsClick(1, 2), "camera rotation started outside build bar");
        g.Begin(1, 2, 100, 100);
        g.Observe(1, 145, 90, true);
        g.Observe(1, 100, 100, true);
        Check(!g.IsClick(1, 2), "mouse movement remains cancelled after returning to start");
        Check(g.CanDrop(1, 3), "drag to a different slot");
        Check(!g.CanDrop(2, 3), "cannot drag across categories");
        Check(!g.CanDrop(1, 2), "cannot drag onto original slot");
        g.Observe(2, 145, 90, true);
        g.Observe(1, 145, 90, true);
        Check(!g.CanDrop(1, 3), "category change permanently cancels gesture");
        g.Begin(1, 2, 100, 100);
        g.Observe(1, 145, 90, false);
        Check(!g.CanDrop(1, 3), "modifier release cancels drag");
        g.Reset();
        Check(!g.Active, "reset ends gesture");

        var slots = new string[16, 13];
        slots[1, 1] = "belt";
        slots[1, 2] = "sorter";
        slots[2, 1] = "assembler";
        slots[9, 1] = "special";
        slots[1, 11] = "reserved";
        Check(BarLayout.TrySwap(slots, 1, 1, 2) && slots[1, 1] == "sorter" && slots[1, 2] == "belt", "swap occupied slots");
        Check(BarLayout.TrySwap(slots, 1, 2, 3) && slots[1, 2] == null && slots[1, 3] == "belt", "move to an empty slot");
        Check(!BarLayout.TrySwap(slots, 1, 2, 3), "empty source is ignored");
        Check(!BarLayout.TrySwap(slots, 1, 3, 11), "reserved slot cannot be edited");
        Check(!BarLayout.TrySwap(slots, 9, 1, 2), "special category cannot be edited");
        var defaults = new string[16, 13];
        defaults[1, 1] = "belt";
        defaults[1, 2] = "sorter";
        defaults[2, 1] = "default assembler";
        BarLayout.RestoreCategory(slots, defaults, 1);
        Check(slots[1, 1] == "belt" && slots[1, 2] == "sorter" && slots[1, 3] == null, "reset restores default and clears added slots");
        Check(slots[2, 1] == "assembler" && slots[9, 1] == "special" && slots[1, 11] == "reserved", "reset preserves all unrelated slots");
        Console.WriteLine(checks + " regression checks passed.");
    }
}
