namespace Peribolos;

/// <summary>
/// Resolves a <c>profileFiles</c> entry whose host path has wildcard segments, for folder names an
/// app or Windows generated per user (.NET's IsolatedStorage, say). Each source segment holding a
/// <c>*</c> matches the names that exist there; the target's wildcard segments, in order, take the
/// names matched, so the copy lands at the same generated path inside the container.
/// </summary>
public static class ProfileFileMatch
{
    /// <param name="list">The names in a folder matching a pattern; none when the folder is missing.</param>
    public static IEnumerable<(string Relative, string Source)> Expand(
        string relative, string source, Func<string, string, IEnumerable<string>> list)
    {
        var normSource = source.Replace('/', '\\');
        var normRelative = relative.Replace('/', '\\');
        var root = Path.GetPathRoot(normSource);
        string[] rest;
        IEnumerable<(string Path, string[] Names)> found;
        if (!string.IsNullOrEmpty(root))
        {
            found = [(root, [])];
            rest = normSource[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        }
        else
        {
            var parts = normSource.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) yield break;
            found = [(parts[0], [])];
            rest = parts[1..];
        }

        foreach (var part in rest)
            found = IsWildcard(part)
                ? found.SelectMany(f => list(f.Path, part).Select(n => (Path.Combine(f.Path, n), (string[])[.. f.Names, n])))
                : found.Select(f => (Path.Combine(f.Path, part), f.Names));

        var relativeParts = normRelative.Split('\\');
        foreach (var (path, names) in found)
        {
            var i = 0;
            yield return (string.Join('\\', relativeParts.Select(t => IsWildcard(t) ? names[i++] : t)), path);
        }
    }

    public static int Wildcards(string path) => path.Replace('/', '\\').Split('\\').Count(IsWildcard);

    static bool IsWildcard(string segment) => segment.Contains('*');
}
