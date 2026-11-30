using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Peribolos;

/// <summary>
/// One app Peribolos can start contained: which program, under what name, in which MXC policy.
/// Strings in <see cref="Install"/> and <see cref="Policy"/> may use <c>%VAR%</c> (the user's
/// environment, read at launch) and three tokens: <c>{install}</c>, the first <see cref="Install"/>
/// folder that exists, <c>{data}</c>, this app's container-only folder, and <c>{documents}</c>, the
/// user's Documents folder wherever it is redirected (to OneDrive, say). <see cref="Files"/>
/// (paths relative to <c>{data}</c>) are rewritten before every launch, so whatever the contained
/// app changed in them does not survive it. <see cref="ProfileFiles"/> maps a path inside the
/// container's own LocalAppData to a host file copied there at launch: that folder is a fresh
/// sandbox profile every time, so it is the only way to hand the app a file it reads from it.
/// </summary>
public sealed partial record AppDefinition(
    string Id,
    string Name,
    string Exe,
    string[] Install,
    IReadOnlyDictionary<string, string> Files,
    IReadOnlyDictionary<string, string> ProfileFiles,
    JsonObject Policy)
{
    /// <summary>The window's taskbar identity and the Start-menu shortcut's: one per app.</summary>
    public string AppUserModelId => "Peribolos." + Id;

    public string ShortcutName => Name + " (contained)";

    public static AppDefinition Parse(string json, string source)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new PolicyException($"{source}: not a JSON object.");
        string Required(string name) =>
            root[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0
                ? s
                : throw new PolicyException($"{source}: \"{name}\" is missing.");

        var id = Required("id");
        if (!IdPattern().IsMatch(id))
            throw new PolicyException($"{source}: \"id\" must be lowercase letters, digits and dashes (it names folders and the taskbar identity).");
        var displayName = Required("name");
        if (displayName is "." or ".." || displayName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new PolicyException($"{source}: \"name\" cannot contain characters that aren't allowed in a shortcut filename.");
        var exe = Required("exe");
        if (Path.GetFileName(exe) != exe || exe is "." or ".." || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new PolicyException($"{source}: \"exe\" is the program's file name, not a path.");
        if (root["install"] is not JsonArray installArray || installArray.Count == 0)
            throw new PolicyException($"{source}: \"install\" lists no folder.");
        var install = installArray.Select(n =>
            n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0
                ? s
                : throw new PolicyException($"{source}: \"install\" entries must be non-empty strings.")).ToArray();
        var files = Strings(root["files"], source, "files");
        var profileFiles = Strings(root["profileFiles"], source, "profileFiles");
        var policy = root["policy"] as JsonObject ?? throw new PolicyException($"{source}: \"policy\" is missing.");
        var openFiles = root["openFiles"] is null
            ? "read"
            : root["openFiles"] is JsonValue ov && ov.TryGetValue<string>(out var os)
                ? os
                : throw new PolicyException($"{source}: \"openFiles\" is \"read\" or \"readwrite\".");
        if (openFiles is not ("read" or "readwrite"))
            throw new PolicyException($"{source}: \"openFiles\" is \"read\" or \"readwrite\".");
        return new AppDefinition(id, displayName, exe, install, files, profileFiles, policy)
        {
            Source = source,
            OpenFilesWritable = openFiles == "readwrite",
        };
    }

    /// <summary>A file named on <c>launch</c> may be written, not only read (<c>"openFiles": "readwrite"</c>).</summary>
    public bool OpenFilesWritable { get; init; }

    /// <summary>Where the definition was read from: its file, for one loaded by <see cref="LoadAll"/>.</summary>
    public string Source { get; init; } = "";

    /// <summary>
    /// A starting definition for a program: it may read its install folder and nothing else of yours,
    /// connect out but not be connected to, and logs what it was refused, so <c>denials</c> can say
    /// which grants it needs.
    /// </summary>
    public static string Scaffold(string id, string name, string exePath)
    {
        if (!IdPattern().IsMatch(id))
            throw new PolicyException($"\"{id}\": an id is lowercase letters, digits and dashes.");
        var exe = Path.GetFileName(exePath);
        var definition = new JsonObject
        {
            ["id"] = id,
            ["name"] = name,
            ["exe"] = exe,
            ["install"] = new JsonArray(Path.GetDirectoryName(Path.GetFullPath(exePath))),
            ["policy"] = new JsonObject
            {
                ["version"] = "1.0.0",
                ["containment"] = "processcontainer",
                ["process"] = new JsonObject
                {
                    ["commandLine"] = $"\"{{install}}\\{exe}\"",
                    ["timeout"] = 0,
                    ["inheritDefaultEnv"] = true,
                },
                ["filesystem"] = new JsonObject
                {
                    ["readonlyPaths"] = new JsonArray("{install}"),
                    ["readwritePaths"] = new JsonArray(),
                },
                ["network"] = new JsonObject
                {
                    ["egress"] = new JsonObject { ["default"] = "allow" },
                    ["ingress"] = new JsonObject { ["default"] = "deny", ["hostLoopback"] = "deny" },
                },
                ["ui"] = new JsonObject { ["disable"] = false, ["clipboard"] = "all", ["injection"] = false },
                ["processContainer"] = new JsonObject
                {
                    ["captureDenials"] = new JsonObject { ["mode"] = "block", ["outputPath"] = "{data}\\denials\\denials.json" },
                },
            },
        };
        return definition.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    static Dictionary<string, string> Strings(JsonNode? node, string source, string field)
    {
        if (node is null) return [];
        if (node is not JsonObject obj)
            throw new PolicyException($"{source}: \"{field}\" must be a JSON object.");
        var result = new Dictionary<string, string>();
        foreach (var (key, value) in obj)
        {
            if (value is not JsonValue v || !v.TryGetValue<string>(out var s))
                throw new PolicyException($"{source}: \"{field}.{key}\" must be a string.");
            result[key] = s;
        }
        return result;
    }

    /// <summary>
    /// Every <c>*.json</c> in the folders, in order; a later folder's definition replaces an earlier
    /// one with the same id, so a user's own folder can override a shipped definition. Given
    /// <paramref name="problems"/>, a file that isn't a valid definition is skipped and its message
    /// added there, so one bad file can't take every other app with it; without, it throws.
    /// </summary>
    public static IReadOnlyList<AppDefinition> LoadAll(IEnumerable<string> folders, ICollection<string>? problems = null)
    {
        var byId = new Dictionary<string, AppDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders.Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var app = Parse(File.ReadAllText(file), file);
                    byId[app.Id] = app;
                }
                catch (Exception e) when (problems is not null && e is PolicyException or JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    problems.Add(e is PolicyException ? e.Message : $"{file}: {e.Message}");
                }
            }
        return [.. byId.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>By id, display name or program file name, ignoring case.</summary>
    public static AppDefinition? Find(IEnumerable<AppDefinition> apps, string? name) =>
        name is null ? null : apps.FirstOrDefault(a =>
            string.Equals(a.Id, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.ShortcutName, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(a.Exe, name, StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$")]
    private static partial Regex IdPattern();
}

/// <summary>An app definition that can't become a safe policy; the message is for the user.</summary>
public sealed class PolicyException(string message) : Exception(message);
