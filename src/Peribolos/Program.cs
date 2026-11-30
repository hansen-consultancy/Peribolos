// Peribolos: run desktop apps in a Microsoft MXC process container, and mark their windows.
//
//   Peribolos.exe                  tray mode: green glow, " [contained]" title, own taskbar button
//   Peribolos.exe launch <app> [file...]   start an app in its MXC policy, granted those files (starts tray mode too)
//   Peribolos.exe shortcut <app>   add "<app> (contained)" to the Start menu
//   Peribolos.exe list             print visible windows and whether each is contained
//   Peribolos.exe apps|render|check|new|denials   write and troubleshoot app definitions (Cli.cs)
//
// "Contained" is read from the window's process token (TokenIsAppContainer), never from how it was
// launched: an uncontained copy of the same program can't get the glow.

using System.Diagnostics;
using System.Text.Json;
using Velopack;

namespace Peribolos;

static class Program
{
    const string Title = "Peribolos";
    const string TrayMutex = @"Local\Peribolos.Badge";

    /// <summary>Host-only state; the containers get subfolders of <see cref="Containers"/> only.</summary>
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Peribolos");
    static readonly string Policies = Path.Combine(Root, "policies");
    public static readonly string Icons = Path.Combine(Root, "icons");
    static readonly string Containers = Path.Combine(Root, "containers");
    /// <summary>The user's own definitions; one with a shipped app's id replaces it.</summary>
    public static readonly string UserApps = Path.Combine(Root, "apps");

    public static IReadOnlyList<AppDefinition> Apps { get; private set; } = [];

    /// <summary>Definition files skipped because they aren't valid, one message each.</summary>
    public static IReadOnlyList<string> Problems { get; private set; } = [];

    [STAThread]
    static int Main(string[] args)
    {
        // A downloaded update is applied by the tray, never at startup: applying stops every process
        // running from the install folder, the containers' wxc-exec among them.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnAfterInstallFastCallback(_ => Shortcuts.Restore(LoadApps()))
            .OnAfterUpdateFastCallback(_ => Shortcuts.Restore(LoadApps()))
            .OnBeforeUninstallFastCallback(_ => Shortcuts.RemoveFiles(LoadApps()))
            .Run();
        var console = args.FirstOrDefault() is { } command && (command == "list" || Cli.Commands.Contains(command));
        if (console) Native.AttachConsole(-1);
        var problems = new List<string>();
        Apps = LoadApps(problems);
        Problems = problems;
        if (console)
            foreach (var p in Problems) Console.Error.WriteLine("Skipped: " + p);
        if (console && args[0] != "list") return Cli.Run(args);

        switch (args.FirstOrDefault())
        {
            case "list": return List();
            case "launch": return Launch(args.ElementAtOrDefault(1), args.Skip(2).ToArray());
            case "shortcut": return Shortcut(args.ElementAtOrDefault(1), args.Contains("--remove"));
            case null: break;
            default:
                MessageBox.Show($"Unknown command \"{args[0]}\".\n\nUse: launch <app> [file...], shortcut <app>, list, apps, render <app>, check <file>, new <id> --exe <path> or denials <app>.", Title);
                return 2;
        }

        using var single = new Mutex(true, TrayMutex, out var first);
        if (!first) return 0;
        ApplicationConfiguration.Initialize();
        Application.Run(new Tray());
        return 0;
    }

    static IReadOnlyList<AppDefinition> LoadApps(ICollection<string>? problems = null) =>
        AppDefinition.LoadAll([Path.Combine(AppContext.BaseDirectory, "apps"), UserApps], problems);

    static int List()
    {
        foreach (var w in Native.TopLevelWindows())
        {
            var pid = Native.ProcessId(w);
            Console.WriteLine($"{(Native.IsContained(pid) ? "CONTAINED" : "-        ")} {pid,6} {Native.ExeName(pid),-24} {Native.Title(w)}");
        }
        return 0;
    }

    /// <summary>The app, or a message box naming the ones there are.</summary>
    static AppDefinition? Pick(string? name)
    {
        if (AppDefinition.Find(Apps, name) is { } app) return app;
        var known = Apps.Count == 0 ? "none" : string.Join(", ", Apps.Select(a => a.Id));
        var skipped = Problems.Count == 0 ? "" : "\n\nSkipped, not valid:\n" + string.Join("\n", Problems);
        MessageBox.Show($"No app \"{name}\". Known apps: {known}.\n\nAdd your own as JSON in {UserApps}.{skipped}", Title);
        return null;
    }

    /// <param name="open">Files to open in the app, granted to this launch only.</param>
    static int Launch(string? name, string[] open)
    {
        if (Pick(name) is not { } app) return 2;
        open = [.. open.Select(Path.GetFullPath)];
        if (open.FirstOrDefault(f => !File.Exists(f)) is { } missing)
        {
            MessageBox.Show($"{missing} isn't a file.", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        // Wider than HostOnly: an app handed a definition in UserApps, or another app's container
        // file, could widen its own grants on the next launch.
        if (open.FirstOrDefault(f => PolicyRenderer.IsSameOrUnder(f, Root) || PolicyRenderer.IsSameOrUnder(f, AppContext.BaseDirectory)) is { } own)
        {
            MessageBox.Show($"{app.Name} can't open {own}: it belongs to Peribolos.", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        var wxc = Path.Combine(AppContext.BaseDirectory, "mxc", "wxc-exec.exe");
        if (!File.Exists(wxc))
        {
            MessageBox.Show($"Microsoft MXC's wxc-exec.exe is missing from {Path.GetDirectoryName(wxc)}. Reinstall Peribolos.", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        RenderedPolicy rendered;
        try
        {
            rendered = Render(app, open);
        }
        catch (PolicyException e)
        {
            MessageBox.Show(e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        foreach (var dir in rendered.Directories) Directory.CreateDirectory(dir);
        foreach (var (path, content) in rendered.Files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        Directory.CreateDirectory(Policies);
        var policyPath = Path.Combine(Policies, app.Id + ".json");
        File.WriteAllText(policyPath, rendered.Policy.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        if (!Mutex.TryOpenExisting(TrayMutex, out var running))
            Process.Start(Environment.ProcessPath!);
        running?.Dispose();

        var started = DateTime.UtcNow;
        Process.Start(new ProcessStartInfo(wxc, $"\"{policyPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Root,
        });
        SeedProfile(rendered.ProfileFiles, started);
        return 0;
    }

    /// <summary>
    /// Copies files into the container's LocalAppData. The process container gives every launch a new
    /// profile, <c>Packages\sandbox.{guid}\AC</c>, so the copy races the app: it is made the moment the
    /// profile appears, before a .NET app has finished starting. A missing source is skipped, and a
    /// profile that never appears leaves the app without the files rather than failing the launch. A
    /// source with <c>*</c> segments copies every match: see <see cref="ProfileFileMatch"/>.
    /// Two launches within the same moment could each pick the other's profile.
    /// </summary>
    static void SeedProfile(IReadOnlyDictionary<string, string> files, DateTime started)
    {
        if (files.Count == 0) return;
        var packages = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"));
        var deadline = started.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var profile = packages.EnumerateDirectories("sandbox.{*}")
                .Where(d => d.CreationTimeUtc >= started.AddSeconds(-1))
                .OrderByDescending(d => d.CreationTimeUtc)
                .Select(d => Path.Combine(d.FullName, "AC"))
                .FirstOrDefault(Directory.Exists);
            if (profile is not null)
            {
                foreach (var (relative, source) in files
                    .SelectMany(f => ProfileFileMatch.Expand(f.Key, f.Value, Names))
                    .Where(f => File.Exists(f.Source)))
                {
                    var target = Path.Combine(profile, relative);
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.Copy(source, target, overwrite: true);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                return;
            }
            Thread.Sleep(10);
        }
    }

    static IEnumerable<string> Names(string folder, string pattern)
    {
        try { return Directory.Exists(folder) ? [.. new DirectoryInfo(folder).EnumerateFileSystemInfos(pattern).Select(i => i.Name)] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The app's policy for this user, as <c>launch</c> runs it. Throws <see cref="PolicyException"/>.</summary>
    public static RenderedPolicy Render(AppDefinition app, IReadOnlyList<string>? open = null) =>
        PolicyRenderer.Render(app, DataFolder(app), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), HostOnly, Environment.ExpandEnvironmentVariables, Directory.Exists, open);

    /// <summary>The app's container-only folder, <c>{data}</c>.</summary>
    public static string DataFolder(AppDefinition app) => Path.Combine(Containers, app.Id);

    /// <summary>Folders no policy may grant: see <see cref="PolicyRenderer.Render"/>.</summary>
    static string[] HostOnly => [AppContext.BaseDirectory, Policies, Icons];

    static int Shortcut(string? name, bool remove)
    {
        // A message box, not the console: the shell doesn't wait for a GUI program, so console output
        // would land after its next prompt.
        if (Pick(name) is not { } app) return 2;
        if (remove)
        {
            MessageBox.Show(Shortcuts.Remove(app) is { } removed ? $"Removed {removed}" : $"{app.ShortcutName} had no shortcut.", Title);
            return 0;
        }
        var lnk = Shortcuts.Create(app);
        MessageBox.Show($"Created {lnk}\n\nOpen it from Start, then pin its taskbar button. Updates keep it.\nTo remove it: shortcut {app.Id} --remove", Title);
        return 0;
    }

    /// <summary>The program the app's install folder holds, for its icon; null when it isn't installed.</summary>
    public static string? ExePath(AppDefinition app) =>
        app.Install.Select(Environment.ExpandEnvironmentVariables)
            .Select(dir => Path.Combine(dir, app.Exe))
            .FirstOrDefault(File.Exists);
}
