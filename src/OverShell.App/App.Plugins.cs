using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Plugins;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class App
{
    private async Task<int> PluginCommandAsync(string[] args)
    {
        const string usage = "overshell plugin list | install SOURCE [--version REF] | sync [ID] | update [ID] | rollback ID | enable ID | disable ID | remove ID";
        var output = OpenCliOutput();
        var store = PluginStore.For(AppPaths.ConfigRoot);
        try
        {
            var preview = args.Contains("--preview");
            args = args.Where(a => a != "--preview").ToArray();
            switch (args)
            {
                case [] or ["list"]:
                    var list = Core.Modes.WorkspacePackages.Read(AppPaths.ConfigRoot).Modes.Plugins.All;
                    foreach (var item in list) output.WriteLine($"{item.Id,-24} {item.Status,-15} {item.Detail}");
                    if (list.Count == 0) output.WriteLine("No plugin declarations. " + usage);
                    return list.Any(i => i.Problem != null) ? 1 : 0;
                case ["enable" or "disable" or "remove", var id] when !preview:
                    if (args[0] == "remove") store.Remove(id); else store.Configure(id, args[0] == "enable");
                    output.WriteLine($"{id}: {(args[0] == "remove" ? "removed" : args[0] == "enable" ? "enabled" : "disabled")}");
                    return 0;
                case ["install", _] or ["install", _, "--version", _]:
                    return await Review(await Task.Run(() => store.InstallAsync(args[1], args.Length == 4 ? args[3] : null))) ? 0 : 3;
                case ["sync" or "update"] or ["sync" or "update" or "rollback", _]:
                    var ids = args.Length > 1 ? [args[1]] : store.Discover().All.Where(p => p.Spec?.Enabled == true && (args[0] != "sync" || p.Package == null)).Select(p => p.Id).ToArray();
                    if (ids.Length == 0) output.WriteLine("All enabled plugins are installed.");
                    foreach (var plugin in ids)
                        if (!await Review(await Task.Run(() => store.PrepareAsync(plugin, args[0])))) return 3;
                    return 0;
                default: output.WriteLine(usage); return 2;
            }
            async Task<bool> Review(PluginReview plan)
            {
                output.WriteLine($"{plan.Id} {plan.Package.Manifest().Version} · {plan.Package.Pin.Revision} · {plan.Spec.Location}");
                if (plan.Previous?.Pin == plan.Package.Pin) { output.WriteLine("Already at this revision."); return true; }
                output.WriteLine(plan.Changes);
                if (preview) { output.WriteLine(plan.Package.Summary()); return true; }
                output.Flush();
                if (!BeforeStartup(AppSettings.Load(AppPaths.SettingsFile), () => new PluginReviewWindow(null, plan).ShowDialog() == true)) return false;
                await Task.Run(() => store.Accept(plan));
                output.WriteLine("Installed · " + store.Definition(plan.Id));
                return true;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { output.WriteLine("Plugin: " + ex.Message); return 1; }
        finally { output.Flush(); }
    }
}
