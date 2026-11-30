using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Peribolos;

/// <summary>
/// The console commands for writing and troubleshooting app definitions. Plain text by default,
/// JSON with <c>--json</c>; errors on stderr. Exit codes: 0 done, 1 failed, 2 not understood.
/// </summary>
static class Cli
{
    public static readonly string[] Commands = ["apps", "render", "check", "new", "denials"];

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static int Run(string[] args)
    {
        var json = args.Contains("--json");
        var positional = Positional(args);
        try
        {
            return args[0] switch
            {
                "apps" => Apps(json),
                "render" => Render(positional.ElementAtOrDefault(0)),
                "check" => Check(positional.ElementAtOrDefault(0), json),
                "new" => New(positional.ElementAtOrDefault(0), Option(args, "--exe"), Option(args, "--name"), json),
                "denials" => Denials(positional.ElementAtOrDefault(0), json, args.Contains("--all")),
                _ => 2,
            };
        }
        catch (Exception e) when (e is PolicyException or JsonException or InvalidOperationException or KeyNotFoundException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    /// <summary>Arguments that are neither a flag nor a flag's value, after the command.</summary>
    static string[] Positional(string[] args)
    {
        var rest = new List<string>();
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] is "--exe" or "--name") i++;
            else if (!args[i].StartsWith("--")) rest.Add(args[i]);
        }
        return [.. rest];
    }

    static string? Option(string[] args, string name) =>
        Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

    static int Apps(bool json)
    {
        var rows = Program.Apps.Select(a => new
        {
            a.Id,
            a.Name,
            Origin = IsShipped(a) ? "shipped" : "user",
            a.Source,
        }).ToArray();
        if (json) Console.WriteLine(JsonSerializer.Serialize(rows, Indented));
        else
        {
            foreach (var r in rows) Console.WriteLine($"{r.Id,-16} {r.Origin,-8} {r.Name,-24} {r.Source}");
            Console.WriteLine($"Your own definitions go in {Program.UserApps}; one with a shipped id replaces it.");
        }
        return 0;
    }

    /// <summary>A shipped definition is replaced on update; changes belong in the user's own folder.</summary>
    static bool IsShipped(AppDefinition app) => PolicyRenderer.IsSameOrUnder(app.Source, Path.Combine(AppContext.BaseDirectory, "apps"));

    static AppDefinition? Find(string? name)
    {
        if (AppDefinition.Find(Program.Apps, name) is { } app) return app;
        Console.Error.WriteLine($"No app \"{name}\". Known: {string.Join(", ", Program.Apps.Select(a => a.Id))}.");
        return null;
    }

    /// <summary>Exactly what <c>launch</c> would hand MXC, and what it would create and copy first.</summary>
    static int Render(string? name)
    {
        if (Find(name) is not { } app) return 2;
        var r = Program.Render(app);
        Console.WriteLine(new JsonObject
        {
            ["source"] = app.Source,
            ["install"] = r.InstallFolder,
            ["dataFolder"] = Program.DataFolder(app),
            ["directoriesCreated"] = new JsonArray([.. r.Directories.Select(d => JsonValue.Create(d))]),
            ["filesWritten"] = new JsonArray([.. r.Files.Keys.Select(f => JsonValue.Create(f))]),
            ["profileFiles"] = new JsonObject(r.ProfileFiles.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)JsonValue.Create(p.Value)))),
            ["policy"] = r.Policy.DeepClone(),
        }.ToJsonString(Indented));
        return 0;
    }

    /// <summary>Parses a definition file and renders it for this user, without installing it.</summary>
    static int Check(string? file, bool json)
    {
        if (file is null) return 2;
        var app = AppDefinition.Parse(File.ReadAllText(file), file);
        Program.Render(app);
        if (json)
            Console.WriteLine(JsonSerializer.Serialize(new { ok = true, app.Id, app.Name, source = file }, Indented));
        else
            Console.WriteLine($"ok: {app.Id} ({app.Name}) renders for this user.");
        return 0;
    }

    static int New(string? id, string? exe, string? name, bool json)
    {
        if (id is null || exe is null)
        {
            Console.Error.WriteLine("Use: new <id> --exe <path to the program> [--name <display name>]");
            return 2;
        }
        if (!File.Exists(exe))
        {
            Console.Error.WriteLine($"{exe} doesn't exist.");
            return 1;
        }
        name ??= FileVersionInfo.GetVersionInfo(exe).ProductName is { Length: > 0 } product ? product : Path.GetFileNameWithoutExtension(exe);
        var definition = AppDefinition.Scaffold(id, name, exe);
        // Parsed before writing: a product name can hold characters a definition's name may not.
        try { AppDefinition.Parse(definition, id + ".json"); }
        catch (PolicyException e)
        {
            Console.Error.WriteLine(e.Message + " Choose one with --name.");
            return 1;
        }
        var target = Path.Combine(Program.UserApps, id + ".json");
        if (File.Exists(target))
        {
            Console.Error.WriteLine($"{target} exists already; edit it, or delete it first.");
            return 1;
        }
        Directory.CreateDirectory(Program.UserApps);
        File.WriteAllText(target, definition);
        if (json)
            Console.WriteLine(JsonSerializer.Serialize(new { path = target, id, name }, Indented));
        else
        {
            Console.WriteLine(target);
            Console.WriteLine($"Next: launch {id}, use it, close it, then run: denials {id}");
        }
        return 0;
    }

    /// <summary>The newest denial log of an app, grouped; noise and non-file denials only with --all.</summary>
    static int Denials(string? name, bool json, bool all)
    {
        if (Find(name) is not { } app) return 2;
        var folder = Path.Combine(Program.DataFolder(app), "denials");
        var log = Directory.Exists(folder)
            ? new DirectoryInfo(folder).EnumerateFiles("denials.*.json")
                .Where(f => !f.Name.EndsWith(".verbose.json", StringComparison.OrdinalIgnoreCase))
                .MaxBy(f => f.LastWriteTimeUtc)
            : null;
        if (log is null)
        {
            Console.Error.WriteLine($"No denial log in {folder}. MXC writes one when the app exits, if its policy sets processContainer.captureDenials.");
            return 1;
        }

        string[] readOnly = [], readWrite = [];
        try
        {
            var filesystem = Program.Render(app).Policy["filesystem"];
            readOnly = Grants(filesystem, "readonlyPaths");
            readWrite = Grants(filesystem, "readwritePaths");
        }
        catch (PolicyException) { }
        var pathFolders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Select(Environment.ExpandEnvironmentVariables);
        var entries = DenialReport.Build(DenialReport.Parse(File.ReadAllText(log.FullName)), readOnly, readWrite, pathFolders);
        var shown = all ? entries : [.. entries.Where(e => e.Kind is DenialReport.Kind.Ungranted or DenialReport.Kind.Granted or DenialReport.Kind.ReadOnlyGrant)];

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { log = log.FullName, log.LastWriteTime, definition = app.Source, entries = shown.Select(e => new { kind = e.Kind.ToString(), e.Folder, e.Access, e.Count, e.Examples }) }, Indented));
            return 0;
        }

        Console.WriteLine($"{log.FullName} ({log.LastWriteTime:g})");
        foreach (var group in shown.GroupBy(e => e.Kind))
        {
            Console.WriteLine();
            Console.WriteLine(group.Key switch
            {
                DenialReport.Kind.Ungranted => "Not granted (a grant here may be what the app needs):",
                DenialReport.Kind.Granted => "Refused inside a read-write grant (often the granted folder itself, not its files; widening it won't help):",
                DenialReport.Kind.ReadOnlyGrant => "Writes refused inside a read-only grant (on purpose, unless the app must write there):",
                DenialReport.Kind.Noise => "Probes most apps make (PATH, drive roots, folders above a grant, desktop.ini):",
                _ => "Not files (registry, capabilities, UI); no filesystem grant changes these:",
            });
            foreach (var e in group)
                Console.WriteLine($"  {e.Folder}  [{string.Join(",", e.Access)}] x{e.Count}");
        }
        var hidden = entries.Count - shown.Count;
        if (hidden > 0) Console.WriteLine($"\n{hidden} more groups of noise and non-file denials; add --all to see them.");
        Console.WriteLine(IsShipped(app)
            ? $"\nTo change grants, copy {app.Source} to {Path.Combine(Program.UserApps, app.Id + ".json")} and edit that copy: readonlyPaths to read, readwritePaths to write."
            : $"\nGrants go in {app.Source}: readonlyPaths to read, readwritePaths to write.");
        return 0;
    }

    static string[] Grants(JsonNode? filesystem, string name) =>
        filesystem?[name]?.AsArray().Select(n => n!.GetValue<string>()).ToArray() ?? [];
}
