using System.Diagnostics;
using Velopack;
using Velopack.Sources;

namespace Peribolos;

/// <summary>
/// Looks for a newer GitHub release while the tray runs, at start and every few hours, and downloads
/// it in the background. The tray applies it when it exits, but never while a container runs: applying
/// stops every process started from the install folder, and each container's wxc-exec is one.
/// Does nothing in a build Velopack didn't install.
/// </summary>
sealed class Updater : IDisposable
{
    const string Repository = "https://github.com/hansen-consultancy/Peribolos";

    readonly UpdateManager manager = new(new GithubSource(Repository, null, false));
    static readonly int Every = (int)TimeSpan.FromHours(6).TotalMilliseconds;

    // The first check is a tick too, not a call from the constructor: the tray is built before
    // Application.Run installs WinForms' SynchronizationContext, so a check started there would
    // resume, and raise Downloaded, on a thread-pool thread. A tick runs in the message loop.
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };

    /// <summary>The downloaded release, once there is one.</summary>
    public VelopackAsset? Ready { get; private set; }

    /// <summary>Raised on the UI thread once <see cref="Ready"/> is set.</summary>
    public event Action? Downloaded;

    public Updater()
    {
        if (!manager.IsInstalled) return;
        timer.Tick += async (_, _) =>
        {
            timer.Interval = Every;
            await Check();
        };
        timer.Start();
    }

    async Task Check()
    {
        if (Ready is not null) return;
        try
        {
            if (await manager.CheckForUpdatesAsync() is not { } info) return;
            await manager.DownloadUpdatesAsync(info);
            Ready = info.TargetFullRelease;
            timer.Stop();
            Downloaded?.Invoke();
        }
        // Offline, rate-limited, a release mid-upload: whatever it was, the next check tries again.
        catch (Exception e) { Debug.WriteLine("peribolos: update check failed: " + e.Message); }
    }

    /// <summary>A container started from this install is running; applying now would stop it.</summary>
    public static bool ContainersRunning()
    {
        var running = false;
        foreach (var p in Process.GetProcessesByName("wxc-exec"))
        {
            using (p)
            {
                if (running) continue;
                try
                {
                    var exe = Native.ExePath(p.Id);
                    if (exe is not null)
                        running = PolicyRenderer.IsSameOrUnder(exe, AppContext.BaseDirectory);
                    else if (!p.HasExited)
                        running = true;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    running = true;
                }
            }
        }
        return running;
    }

    /// <summary>Applies the downloaded release once this process has exited, unless a container runs.</summary>
    public void ApplyAfterExit(bool restart)
    {
        if (Ready is null || ContainersRunning()) return;
        manager.WaitExitThenApplyUpdates(Ready, silent: true, restart, []);
    }

    public void Dispose() => timer.Dispose();
}
