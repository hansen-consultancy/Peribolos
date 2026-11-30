namespace Peribolos;

/// <summary>
/// The Start-menu shortcuts Peribolos made, remembered so they come back after a reinstall (an
/// uninstall removes them, so none points at a missing program) or an update. The record is a list
/// of app ids in <see cref="Program.Root"/>, which neither touches.
/// </summary>
public static class Shortcuts
{
    static readonly string Record = Path.Combine(Program.Root, "shortcuts.txt");

    static string Lnk(AppDefinition app) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), app.ShortcutName + ".lnk");

    /// <returns>The shortcut's path.</returns>
    public static string Create(AppDefinition app)
    {
        var lnk = Lnk(app);
        Native.CreateShortcut(lnk, Environment.ProcessPath!, $"launch {app.Id}", Badges.EnsureIcon(app), app.AppUserModelId, app.ShortcutName);
        Save(Remembered().Append(app.Id));
        return lnk;
    }

    /// <returns>The shortcut's path, or null when there was none.</returns>
    public static string? Remove(AppDefinition app)
    {
        Save(Remembered().Where(id => !id.Equals(app.Id, StringComparison.OrdinalIgnoreCase)));
        var lnk = Lnk(app);
        if (!File.Exists(lnk)) return null;
        File.Delete(lnk);
        return lnk;
    }

    /// <summary>Recreates every remembered shortcut, pointing at this install: after it is installed or updated.</summary>
    public static void Restore(IEnumerable<AppDefinition> apps)
    {
        var remembered = Remembered().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps.Where(a => remembered.Contains(a.Id)))
            try
            {
                Native.CreateShortcut(Lnk(app), Environment.ProcessPath!, $"launch {app.Id}", Badges.EnsureIcon(app), app.AppUserModelId, app.ShortcutName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
    }

    /// <summary>Deletes the shortcuts but keeps the record: before the app is uninstalled.</summary>
    public static void RemoveFiles(IEnumerable<AppDefinition> apps)
    {
        foreach (var lnk in apps.Select(Lnk).Where(File.Exists))
            try { File.Delete(lnk); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Brings the record up to the shortcuts there are: at tray start.</summary>
    public static void Sync(IEnumerable<AppDefinition> apps)
    {
        var lnks = apps.ToDictionary(a => a.Id, Lnk, StringComparer.OrdinalIgnoreCase);
        var before = Remembered();
        var after = Reconcile(before, lnks.Keys, id => File.Exists(lnks[id]))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (!after.SequenceEqual(before, StringComparer.OrdinalIgnoreCase))
            Save(after);
    }

    /// <summary>
    /// A known app's id stays remembered exactly while its shortcut exists: one made before Peribolos
    /// kept a record is adopted, one the user deleted is forgotten. An id no definition has any more
    /// (a user definition moved away, say) is kept, so its shortcut returns with it.
    /// </summary>
    public static IEnumerable<string> Reconcile(IEnumerable<string> remembered, IEnumerable<string> known, Func<string, bool> hasShortcut)
    {
        var knownIds = known.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return remembered.Where(id => !knownIds.Contains(id)).Concat(knownIds.Where(hasShortcut));
    }

    static string[] Remembered() =>
        File.Exists(Record) ? [.. File.ReadAllLines(Record).Where(l => l.Length > 0)] : [];

    static void Save(IEnumerable<string> ids)
    {
        Directory.CreateDirectory(Program.Root);
        File.WriteAllLines(Record, ids.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase));
    }
}
