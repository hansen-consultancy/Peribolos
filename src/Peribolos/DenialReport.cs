using System.Text.Json;

namespace Peribolos;

/// <summary>One access the container was refused, as MXC's captureDenials writes it.</summary>
public sealed record Denial(string Resource, string ResourceType, string AccessType);

/// <summary>
/// Turns a captureDenials log into what a person editing a policy needs: which refused paths are
/// worth a grant, set apart from the ones every contained app produces and the ones the policy
/// refuses on purpose.
/// </summary>
public static class DenialReport
{
    public enum Kind
    {
        /// <summary>Not covered by any grant: the candidates for a new one.</summary>
        Ungranted,
        /// <summary>
        /// Inside a read-write grant, refused all the same. Seen for the granted folder itself (its attributes,
        /// say) while its files stay writable; widening the grant won't help.
        /// </summary>
        Granted,
        /// <summary>A write inside a read-only grant: refused on purpose.</summary>
        ReadOnlyGrant,
        /// <summary>Probes every app makes and none needs: PATH folders, drive roots, folders above a grant, desktop.ini.</summary>
        Noise,
        /// <summary>Registry, capabilities, UI handles: no filesystem grant can fix these.</summary>
        NotAFile,
    }

    /// <param name="Folder">The denied folder, or the folder holding the denied file.</param>
    public sealed record Entry(Kind Kind, string Folder, string[] Access, int Count, string[] Examples);

    public static Denial[] Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("denials", out var denials)
            || denials.ValueKind != JsonValueKind.Array)
            throw new PolicyException("Denial log is missing a \"denials\" array.");
        return [.. denials.EnumerateArray().Select(d => new Denial(
            d.TryGetProperty("resource", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() ?? "" : "",
            d.TryGetProperty("resourceType", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "",
            d.TryGetProperty("accessType", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : ""))];
    }

    /// <summary>Grouped by folder, the candidates for a grant first.</summary>
    public static IReadOnlyList<Entry> Build(
        IEnumerable<Denial> denials,
        IReadOnlyList<string> readOnly,
        IReadOnlyList<string> readWrite,
        IEnumerable<string> pathFolders)
    {
        var path = pathFolders.Where(p => p.Length > 0).Select(Normal).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var grants = readOnly.Select(g => (Path: g, Writable: false))
            .Concat(readWrite.Select(g => (Path: g, Writable: true)))
            .OrderByDescending(g => Path.TrimEndingDirectorySeparator(Path.GetFullPath(g.Path)).Length)
            .ThenByDescending(g => g.Writable)
            .ToArray();

        (Kind, string) Classify(Denial d)
        {
            if (d.ResourceType != "file") return (Kind.NotAFile, d.ResourceType + ": " + d.Resource);
            var resource = Normal(d.Resource);
            if (resource.Length == 0) return (Kind.NotAFile, "file: ");
            string folder;
            try
            {
                _ = Path.GetFullPath(resource);
                folder = LooksLikeFile(resource) ? Path.GetDirectoryName(resource) ?? resource : resource;
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return (Kind.NotAFile, "file: " + d.Resource);
            }
            if (path.Contains(resource) || path.Contains(folder)
                || (Path.GetPathRoot(resource) is { } root && Normal(root).Equals(resource, StringComparison.OrdinalIgnoreCase))
                || Path.GetFileName(resource).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
                || grants.Any(g => PolicyRenderer.IsSameOrUnder(g.Path, resource) && !PolicyRenderer.IsSameOrUnder(resource, g.Path)))
                return (Kind.Noise, folder);
            foreach (var grant in grants)
            {
                if (!PolicyRenderer.IsSameOrUnder(resource, grant.Path)) continue;
                return grant.Writable || d.AccessType == "read"
                    ? (Kind.Granted, grant.Path)
                    : (Kind.ReadOnlyGrant, grant.Path);
            }
            return (Kind.Ungranted, folder);
        }

        return [.. denials
            .Select(d => (d, c: Classify(d)))
            .GroupBy(x => x.c, x => x.d)
            .Select(g => new Entry(g.Key.Item1, g.Key.Item2,
                [.. g.Select(d => d.AccessType).Distinct().Order()],
                g.Count(),
                [.. g.Select(d => d.Resource).Distinct(StringComparer.OrdinalIgnoreCase).Take(3)]))
            .OrderBy(e => e.Kind)
            .ThenBy(e => e.Folder, StringComparer.OrdinalIgnoreCase)];
    }

    static string Normal(string p) => Path.TrimEndingDirectorySeparator(p.Trim());

    // A denial names a file or a folder without saying which; an extension is the best hint there is.
    static bool LooksLikeFile(string p) => Path.HasExtension(p) && !p.EndsWith('\\');
}
