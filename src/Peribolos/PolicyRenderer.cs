using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Peribolos;

/// <summary>An app's MXC policy, resolved for this user, plus what must exist before it runs.</summary>
/// <param name="Directories">Every read-write grant, created so the app can use it on its first run.</param>
/// <param name="Files">Full path to content, written before every launch.</param>
/// <param name="ProfileFiles">Path relative to the container's LocalAppData to the host file copied there.</param>
public sealed record RenderedPolicy(
    JsonObject Policy,
    string InstallFolder,
    IReadOnlyList<string> Directories,
    IReadOnlyDictionary<string, string> Files,
    IReadOnlyDictionary<string, string> ProfileFiles);

/// <summary>
/// Turns an <see cref="AppDefinition"/> into the policy wxc-exec runs. Pure: the environment and the
/// file system come in as functions, so the tests can check a definition without the app installed.
/// </summary>
public static partial class PolicyRenderer
{
    /// <param name="dataFolder">The app's container-only folder, <c>{data}</c>. Only its subfolders may be granted.</param>
    /// <param name="hostOnly">
    /// Folders the host trusts and the container must never reach: Peribolos's install folder, and
    /// where the policies and icons live. A grant that is one of these, inside one or above one is
    /// refused: a container that can rewrite its policy, its relaunch icon or the program that
    /// launches it is not contained.
    /// </param>
    /// <param name="documents">The user's Documents folder, <c>{documents}</c>, which may be redirected (to OneDrive, say).</param>
    /// <param name="open">
    /// Full paths of files to open: each is granted for this launch only, read-only unless the definition
    /// says <c>"openFiles": "readwrite"</c>, and added to the command line.
    /// </param>
    public static RenderedPolicy Render(
        AppDefinition app,
        string dataFolder,
        string documents,
        IReadOnlyList<string> hostOnly,
        Func<string, string> expandEnvironment,
        Func<string, bool> directoryExists,
        IReadOnlyList<string>? open = null)
    {
        open = [.. (open ?? []).Select(Path.GetFullPath)];
        var install = app.Install.Select(expandEnvironment).FirstOrDefault(directoryExists)
            ?? throw new PolicyException($"{app.Name} isn't installed: none of {string.Join(", ", app.Install.Select(expandEnvironment))} exists.");

        (string Value, string? MissingVar) ExpandCore(string value)
        {
            var s = expandEnvironment(value.Replace("{install}", install).Replace("{data}", dataFolder).Replace("{documents}", documents));
            if (LeftoverToken().Match(s) is { Success: true } t)
                throw new PolicyException($"{app.Name}: the policy uses {t.Value}; only {{install}}, {{data}} and {{documents}} exist.");
            return LeftoverVariable().Match(s) is { Success: true } v ? (s, v.Value) : (s, null);
        }

        string? TryExpand(string value) => ExpandCore(value) is { MissingVar: null, Value: var s } ? s : null;

        string Expand(string value) => ExpandCore(value) switch
        {
            { MissingVar: null, Value: var s } => s,
            { MissingVar: var v } => throw new PolicyException($"{app.Name}: the policy uses {v}, which isn't set."),
        };

        // A read-only grant naming an unset variable is left out, like a missing folder: %DOTNET_ROOT%
        // matters only on machines where it is set. Everything else must resolve.
        var source = (JsonObject)app.Policy.DeepClone();
        if (source["filesystem"] is JsonObject sourceFs && sourceFs["readonlyPaths"] is { } rawReadOnly)
        {
            if (rawReadOnly is not JsonArray optional)
                throw new PolicyException($"{app.Name}: filesystem.readonlyPaths must be a JSON array.");
            sourceFs["readonlyPaths"] = new JsonArray([.. optional
                .Select(n => n?.GetValueKind() == System.Text.Json.JsonValueKind.String
                    ? TryExpand(n.GetValue<string>())
                    : throw new PolicyException($"{app.Name}: filesystem.readonlyPaths entries must be strings."))
                .OfType<string>()
                .Select(p => JsonValue.Create(p))]);
        }
        var policy = (JsonObject)ExpandAll(source, Expand)!;
        var filesystem = policy["filesystem"] as JsonObject;
        var readOnly = Paths(app.Name, filesystem, "readonlyPaths");
        var readWrite = Paths(app.Name, filesystem, "readwritePaths");

        bool TouchesHostOnly(string grant) =>
            hostOnly.Any(h => Overlaps(grant, h) && !(IsStrictlyUnder(dataFolder, h) && IsStrictlyUnder(grant, dataFolder)));

        foreach (var grant in readOnly.Concat(readWrite))
        {
            if (IsSameOrUnder(dataFolder, grant))
                throw new PolicyException($"{app.Name}: the policy grants {grant}; grant subfolders of {{data}} instead.");
            if (TouchesHostOnly(grant))
                throw new PolicyException($"{app.Name}: the policy grants {grant}, which holds Peribolos itself or its policies.");
        }

        foreach (var file in open)
            if (hostOnly.Any(h => IsSameOrUnder(file, h)))
                throw new PolicyException($"{app.Name} can't open {file}: it belongs to Peribolos itself or its policies.");

        // A missing read-only folder (an optional plugins folder, say) is left out: MXC refuses a
        // grant for a path that doesn't exist. Read-write grants are where the app keeps its state,
        // so they are created instead.
        if (filesystem is not null)
        {
            filesystem["readonlyPaths"] = new JsonArray([.. readOnly.Where(directoryExists).Select(p => JsonValue.Create(p))]);
            filesystem["readwritePaths"] = new JsonArray([.. readWrite.Select(p => JsonValue.Create(p))]);
        }

        // Granted after the folders, so neither is filtered out as a missing folder nor created as one.
        if (open.Count > 0)
        {
            filesystem ??= (JsonObject)(policy["filesystem"] = new JsonObject());
            var grants = (filesystem[app.OpenFilesWritable ? "readwritePaths" : "readonlyPaths"] ??= new JsonArray()).AsArray();
            foreach (var file in open) grants.Add(file);
            if (policy["process"]?["commandLine"] is JsonValue commandLine)
                policy["process"]!["commandLine"] = commandLine.GetValue<string>() + string.Concat(open.Select(f => $" \"{f}\""));
        }

        var directories = new List<string>(readWrite);
        if (policy["processContainer"]?["captureDenials"]?["outputPath"]?.GetValue<string>() is { } denials)
        {
            var denialsFull = Path.GetFullPath(denials);
            var denialsDir = Path.GetDirectoryName(denialsFull)
                ?? throw new PolicyException($"{app.Name}: captureDenials.outputPath ({denials}) must be inside a folder.");
            if (TouchesHostOnly(denialsDir))
                throw new PolicyException($"{app.Name}: captureDenials.outputPath ({denials}) targets Peribolos itself or its policies.");
            directories.Add(denialsDir);
        }

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (relative, content) in app.Files)
        {
            var full = Path.GetFullPath(Path.Combine(dataFolder, relative));
            if (Path.IsPathRooted(relative) || !IsStrictlyUnder(full, dataFolder))
                throw new PolicyException($"{app.Name}: file {relative} is outside {{data}}.");
            files[full] = content;
        }

        var profileFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawRelative, hostFile) in app.ProfileFiles)
        {
            var relative = rawRelative.Replace('/', '\\');
            // Resolved against a stand-in root: the real profile folder exists only once the container does.
            var root = Path.GetFullPath(@"C:\profile");
            var target = Path.GetFullPath(Path.Combine(root, relative));
            if (Path.IsPathRooted(relative) || !IsStrictlyUnder(target, root))
                throw new PolicyException($"{app.Name}: profile file {rawRelative} is outside the container's LocalAppData.");
            var host = Path.GetFullPath(Expand(hostFile));
            if (ProfileFileMatch.Wildcards(relative) != ProfileFileMatch.Wildcards(host))
                throw new PolicyException($"{app.Name}: profile file {rawRelative} and its host file {host} need the same number of * segments.");
            if (hostOnly.Any(h => IsSameOrUnder(host, h)))
                throw new PolicyException($"{app.Name}: profile file {rawRelative} copies {host}, which holds Peribolos itself or its policies.");
            profileFiles[relative] = host;
        }

        return new RenderedPolicy(policy, install, directories, files, profileFiles);
    }

    static JsonNode? ExpandAll(JsonNode? node, Func<string, string> expand) => node switch
    {
        JsonObject o => Rebuild(o, expand),
        JsonArray a => new JsonArray([.. a.Select(n => ExpandAll(n?.DeepClone(), expand))]),
        JsonValue v when v.TryGetValue<string>(out var s) => JsonValue.Create(expand(s)),
        _ => node,
    };

    static JsonObject Rebuild(JsonObject o, Func<string, string> expand)
    {
        var copy = new JsonObject();
        foreach (var (key, value) in o)
            copy[key] = ExpandAll(value?.DeepClone(), expand);
        return copy;
    }

    static string[] Paths(string appName, JsonObject? filesystem, string name)
    {
        if (filesystem?[name] is not { } node) return [];
        if (node is not JsonArray arr)
            throw new PolicyException($"{appName}: filesystem.{name} must be a JSON array.");
        return [.. arr.Select(n => n?.GetValueKind() == System.Text.Json.JsonValueKind.String
            ? Path.GetFullPath(n.GetValue<string>())
            : throw new PolicyException($"{appName}: filesystem.{name} entries must be strings."))];
    }

    static bool Overlaps(string a, string b) => IsSameOrUnder(a, b) || IsSameOrUnder(b, a);

    static bool IsStrictlyUnder(string path, string folder) =>
        IsSameOrUnder(path, folder) && !IsSameOrUnder(folder, path);

    /// <summary>True when <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    public static bool IsSameOrUnder(string path, string folder)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var prefix = f.EndsWith(Path.DirectorySeparatorChar) ? f : f + Path.DirectorySeparatorChar;
        return p.Equals(f, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"%[A-Za-z_][A-Za-z0-9_()]*%")]
    private static partial Regex LeftoverVariable();

    [GeneratedRegex(@"\{[a-z]+\}")]
    private static partial Regex LeftoverToken();
}
