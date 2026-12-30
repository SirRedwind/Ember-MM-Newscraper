using System;
using System.CodeDom.Compiler;
using System.IO;
using System.Linq;
using System.Reflection;
using EmberAPI;

// A module that cannot be loaded is reported and keeps its settings, all other modules work.
static class ModuleLoading
{
    static int checks, failed;

    static void Check(bool condition, string message)
    {
        checks++;
        if (condition) return;
        failed++;
        Console.WriteLine("FAILED " + message);
    }

    static string Module(string onCreate, string onInit)
    {
        return @"using System.Collections.Generic; using EmberAPI;
public class FixtureModule : Interfaces.GenericModule {
    public FixtureModule() { " + onCreate + @" }
    public event Interfaces.GenericModule.GenericEventEventHandler GenericEvent; public event Interfaces.GenericModule.ModuleSettingsChangedEventHandler ModuleSettingsChanged;
    public event Interfaces.GenericModule.ModuleSetupChangedEventHandler ModuleSetupChanged; public event Interfaces.GenericModule.SetupNeedsRestartEventHandler SetupNeedsRestart;
    public bool Enabled { get; set; } public bool IsBusy { get { return false; } } public string ModuleName { get { return ""Fixture""; } }
    public List<Enums.ModuleEventType> ModuleType { get { return new List<Enums.ModuleEventType>(); } } public string ModuleVersion { get { return ""1""; } }
    public void Init(string a, string b) { " + onInit + @" }
    public Containers.SettingsPanel InjectSetup() { return null; } public void SaveSetup(bool d) { }
    public Interfaces.ModuleResult RunGeneric(Enums.ModuleEventType t, ref List<object> p, ref object s, ref Database.DBElement e) { return new Interfaces.ModuleResult(); }
}";
    }

    static void Compile(string modules, string name, string source, params string[] references)
    {
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(modules, name)).FullName, name + ".dll");
        var options = new CompilerParameters(new[] { typeof(Master).Assembly.Location, "System.dll", "System.Windows.Forms.dll", "System.Drawing.dll", "System.Xml.dll" }.Concat(references).ToArray(), file);
        var result = CodeDomProvider.CreateProvider("CSharp").CompileAssemblyFromSource(options, source);
        if (result.Errors.HasErrors) throw new Exception(string.Join("; ", result.Errors.Cast<CompilerError>()));
    }

    static int Main(string[] args)
    {
        if (Environment.Is64BitProcess != args.Contains("--x64")) return 2;
        Master.SettingsPath = Directory.CreateDirectory("profile").FullName;
        Master.eSettings = new Settings();
        AdvancedSettings.Start();
        string modules = Directory.CreateDirectory("modules").FullName;
        // Alphabetical order: a healthy module follows every faulty one.
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(modules, "a.damaged")).FullName, "a.damaged.dll"), "incomplete copy");
        string library = Path.Combine(Path.GetFullPath("."), "missing.library.dll");
        CodeDomProvider.CreateProvider("CSharp").CompileAssemblyFromSource(new CompilerParameters(new string[0], library), "public class Missing { }");
        Compile(modules, "b.dependency", Module("", "") + " public class NeedsLibrary : Missing { }", library);
        File.Delete(library);
        Compile(modules, "c.create", Module("throw new System.InvalidOperationException(\"create\");", ""));
        Compile(modules, "d.init", Module("", "throw new System.InvalidOperationException(\"init\");"));
        Compile(modules, "e.healthy", Module("", ""));
        // Windows marks every file of a downloaded ZIP; a marked module works as well.
        string marked = Path.Combine(modules, "e.healthy", "e.healthy.dll");
        using (var cmd = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c (echo [ZoneTransfer]& echo ZoneId=3)>\"" + marked + ":Zone.Identifier\"") { UseShellExecute = false })) cmd.WaitForExit();
        Check(System.Security.Policy.Zone.CreateFromUrl(marked).SecurityZone == System.Security.SecurityZone.Internet, "the healthy module is marked as downloaded");
        // Left behind by an old version, its function is part of Ember now.
        const string retired = "generic.EmberCore.TagManager";
        Compile(modules, retired, Module("throw new System.InvalidOperationException(\"retired\");", ""));
        string[] faulty = { "a.damaged", "b.dependency", "c.create", "d.init" };
        foreach (string name in faulty.Concat(new[] { "e.healthy", retired }))
            Master.eSettings.EmberModules.Add(new ModulesManager._XMLEmberModuleClass { AssemblyName = name, AssemblyFileName = name + ".dll", GenericEnabled = true, ModuleEnabled = true, ModuleOrder = 7, ContentType = Enums.ContentType.Generic });

        var manager = ModulesManager.Instance;
        typeof(ModulesManager).GetField("moduleLocation", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(manager, modules);
        try { manager.LoadModules(); }
        catch (Exception ex) { Check(false, "loading does not stop: " + ex.GetType().Name); }
        Check(manager.externalGenericModules.Select(m => m.AssemblyName).SequenceEqual(new[] { "e.healthy" }), "only the healthy module is in use");
        Check(manager.externalGenericModules.Any(m => m.ProcessorModule.Enabled), "the healthy module is enabled from its settings");
        var field = typeof(ModulesManager).GetField("FailedModules");
        var reported = field == null ? new string[0] : ((System.Collections.Generic.List<string>)field.GetValue(manager)).ToArray();
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => !a.IsDynamic && a.Location.StartsWith(modules) && a.GetName().Name == retired), "a module of an old version is not loaded");
        Check(reported.SequenceEqual(faulty), "every faulty module is reported once: " + string.Join(", ", reported));
        manager.SaveSettings();
        var kept = Master.eSettings.EmberModules;
        Check(kept.Count == 6, "one settings entry for each module: " + kept.Count);
        Check(faulty.All(name => kept.Any(k => k.AssemblyName == name && k.GenericEnabled && k.ModuleEnabled && k.ModuleOrder == 7)), "a faulty module keeps its settings");
        Console.WriteLine("{0} module loading assertions, {1} failed", checks, failed);
        return failed == 0 ? 0 : 1;
    }
}
