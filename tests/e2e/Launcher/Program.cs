// The tests' launcher: FortRise's own steps (its launcher's Launch), called in its released FortRise.dll, without its windows. It depends on
// FortRise and on nothing else of ours. Two things differ from a player's start, both because the tests run on Linux with the Windows game:
// FortRise is told "Windows" while it patches (its rules follow the system, and the two TowerFall.exe differ), and the game's XNA names are
// pointed at FNA, as FortRise does itself on Windows.
//   Launcher FORTRISE_DIR TowerFall.exe OUT_Patch.dll [--run]
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

string dir = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (context, name) =>
{
    string path = Path.Combine(dir, name.Name + ".dll");
    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
};
return Start.Game(dir, Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), args.Contains("--run"));

static class Start
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int Game(string dir, string exe, string patch, bool run)
    {
        using var logs = Microsoft.Extensions.Logging.LoggerFactory.Create(b => Microsoft.Extensions.Logging.LoggingBuilderExtensions.SetMinimumLevel(Microsoft.Extensions.Logging.ConsoleLoggerExtensions.AddConsole(b), Microsoft.Extensions.Logging.LogLevel.Debug));
        var log = logs.CreateLogger("FortRise");
        var fortRise = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, "FortRise.dll"));
        Type Of(string name) => fortRise.GetTypes().Single(t => t.Name == name);
        string version = (string)Of("FortRiseConstants").GetField("Version", Any)!.GetRawConstantValue()!;
        Console.WriteLine("FortRise " + version);

        var utils = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, "MonoMod.Utils.dll"));
        var detection = utils.GetType("MonoMod.Utils.PlatformDetection", true)!; var kind = utils.GetType("MonoMod.Utils.OSKind", true)!;
        _ = detection.GetProperty("OS", Any)!.GetValue(null);   // read once, then replaced
        var system = detection.GetFields(Any).Single(f => f.FieldType == kind); object? real = system.GetValue(null);

        Directory.SetCurrentDirectory(dir);   // FortRise reads its patch from there
        var handler = Activator.CreateInstance(Of("FortRiseHandler"), dir, new List<string> { "--version", version }, log, logs)!;
        system.SetValue(null, Enum.Parse(kind, "Windows"));
        bool ok;
        using (var game = Edited(Of, exe, dir, log)) ok = (bool)handler.GetType().GetMethod("TryPatch")!.Invoke(handler, new object[] { game, patch })!;
        system.SetValue(null, real);   // at run time the real one: it finds the functions to replace
        Console.WriteLine(ok ? "patched: " + patch : "patch failed");
        if (ok && run) handler.GetType().GetMethod("Run")!.Invoke(handler, new object[] { exe, patch });
        return ok ? 0 : 1;
    }

    static MemoryStream Edited(Func<string, Type> of, string exe, string dir, object log)
    {
        var editorType = of("AssemblyEditor");
        using var editor = (IDisposable)Activator.CreateInstance(editorType, exe)!;
        editorType.GetMethod("Add")!.Invoke(editor, new[] { Activator.CreateInstance(of("Remove32BitFlagsPatcher"), log) });
        using var edited = (MemoryStream)editorType.GetMethod("Write")!.Invoke(editor, null)!;
        edited.Position = 0;
        var module = Mono.Cecil.ModuleDefinition.ReadModule(edited);
        bool Xna(Mono.Cecil.IMetadataScope s) => s is Mono.Cecil.AssemblyNameReference && s.Name.StartsWith("Microsoft.Xna.Framework");
        var names = module.AssemblyReferences.Where(Xna).ToList();
        if (names.Count > 0)
        {
            var fna = new Mono.Cecil.AssemblyNameReference("FNA", AssemblyName.GetAssemblyName(Path.Combine(dir, "FNA.dll")).Version);
            module.AssemblyReferences.Add(fna);
            foreach (var type in module.GetTypeReferences()) if (Xna(type.Scope)) type.Scope = fna;
            foreach (var name in names) module.AssemblyReferences.Remove(name);
        }
        var result = new MemoryStream(); module.Write(result); result.Position = 0;
        return result;
    }
}
