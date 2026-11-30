using System.Diagnostics;

namespace Peribolos;

/// <summary>Tray icon plus one glow per contained window, refreshed from WinEvents and a slow sweep.</summary>
sealed class Tray : ApplicationContext
{
    const string Marker = " [contained]";
    readonly NotifyIcon icon;
    readonly Dictionary<nint, Glow> glows = [];
    readonly HashSet<nint> branded = [];
    readonly Dictionary<int, bool> containedByPid = [];
    readonly Native.WinEventProc proc;
    readonly List<nint> hooks = [];
    readonly System.Windows.Forms.Timer sweep = new() { Interval = 2000 };
    readonly Updater updater = new();
    bool restart;

    public Tray()
    {
        icon = new NotifyIcon
        {
            Icon = Badges.Dot(),
            Text = "Peribolos: contained windows glow green",
            Visible = true,
            ContextMenuStrip = new ContextMenuStrip(),
        };
        icon.ContextMenuStrip.Items.Add("Exit", null, (_, _) => ExitThread());
        updater.Downloaded += OfferUpdate;
        Shortcuts.Sync(Program.Apps);
        proc = OnEvent;
        // FOREGROUND; MINIMIZESTART/END; DESTROY/SHOW/HIDE/REORDER; LOCATIONCHANGE/NAMECHANGE.
        // WINEVENT_SKIPOWNPROCESS (0x0002) keeps our own Glow moves/shows from re-triggering Refresh.
        foreach (var (min, max) in new[] { (0x0003u, 0x0003u), (0x0016u, 0x0017u), (0x8001u, 0x8004u), (0x800Bu, 0x800Cu) })
        {
            var hook = Native.SetWinEventHook(min, max, 0, proc, 0, 0, 0x0002);
            if (hook != 0) hooks.Add(hook);
        }
        sweep.Tick += (_, _) => Refresh();
        sweep.Start();
        Refresh();
    }

    void OfferUpdate()
    {
        var version = updater.Ready!.Version;
        icon.ContextMenuStrip!.Items.Insert(0, new ToolStripMenuItem($"Restart to update to {version}", null, (_, _) =>
        {
            if (Updater.ContainersRunning())
            {
                MessageBox.Show($"Close your contained apps first: updating stops them.\n\nOtherwise Peribolos updates to {version} when it exits.", "Peribolos");
                return;
            }
            restart = true;
            ExitThread();
        }));
        icon.ShowBalloonTip(3000, "Peribolos", $"Peribolos {version} is ready. It installs when Peribolos exits, or from this menu.", ToolTipIcon.Info);
    }

    void OnEvent(nint hook, uint ev, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != 0 || idChild != 0) return;
        if (ev == 0x800C) { if (branded.Contains(hwnd)) Brand(hwnd, titleOnly: true); return; } // NAMECHANGE: re-add the marker
        if (ev == 0x800B && glows.Count == 0) return; // LOCATIONCHANGE: nothing to follow
        Refresh();
    }

    void Refresh()
    {
        var seen = new HashSet<nint>();
        var pids = new HashSet<int>();
        foreach (var w in Native.TopLevelWindows())
        {
            var pid = Native.ProcessId(w);
            pids.Add(pid);
            if (pid == Environment.ProcessId) continue;
            if (!containedByPid.TryGetValue(pid, out var contained))
                containedByPid[pid] = contained = Native.IsContained(pid);
            if (!contained || Native.IsDecoration(w)) continue;
            seen.Add(w);
            if (!glows.TryGetValue(w, out var glow)) glows[w] = glow = new Glow();
            glow.Follow(w);
            if (branded.Add(w)) Brand(w, titleOnly: false);
        }
        // A process id is reused once its process exits; forget the answer once its windows are gone,
        // so a later, uncontained process with the same id is asked again.
        foreach (var pid in containedByPid.Keys.Where(p => !pids.Contains(p)).ToArray())
            containedByPid.Remove(pid);
        foreach (var gone in glows.Keys.Where(k => !seen.Contains(k)).ToArray())
        {
            if (Native.IsWindow(gone) && Native.IsWindowVisible(gone)) { glows[gone].Follow(gone); continue; } // minimised: glow hides
            glows[gone].Dispose();
            glows.Remove(gone);
            branded.Remove(gone);
        }
    }

    void Brand(nint w, bool titleOnly)
    {
        if (Native.Owner(w) != 0 || !Native.HasCaption(w)) return;
        var title = Native.Title(w);
        if (!title.EndsWith(Marker)) Native.SetTitle(w, title + Marker);
        if (titleOnly) return;
        var exe = Native.ExePath(Native.ProcessId(w));
        var app = Program.Apps.FirstOrDefault(a => string.Equals(a.Exe, Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase));
        var result = app is null
            ? Native.SetAppId(w, "Peribolos.Unknown." + new string([.. Path.GetFileNameWithoutExtension(exe ?? "app").Where(char.IsLetterOrDigit)]), null, null, null)
            : Native.SetAppId(w, app.AppUserModelId, $"\"{Environment.ProcessPath}\" launch {app.Id}", app.ShortcutName, Badges.EnsureIcon(app));
        Native.SetIcon(w, Badges.ForExe(exe));
        Debug.WriteLine($"peribolos: {Native.Title(w)} app id -> 0x{result:X8}");
        if (result != 0) icon.ShowBalloonTip(3000, "Peribolos", $"Couldn't give the window its own taskbar button (0x{result:X8}).", ToolTipIcon.Warning);
    }

    protected override void ExitThreadCore()
    {
        sweep.Stop();
        foreach (var h in hooks) Native.UnhookWinEvent(h);
        foreach (var w in branded.Where(Native.IsWindow))
        {
            var t = Native.Title(w);
            if (t.EndsWith(Marker)) Native.SetTitle(w, t[..^Marker.Length]);
        }
        foreach (var g in glows.Values) g.Dispose();
        sweep.Dispose();
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
        updater.ApplyAfterExit(restart);
        updater.Dispose();
        base.ExitThreadCore();
    }
}
