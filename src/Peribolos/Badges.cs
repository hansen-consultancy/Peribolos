using System.Drawing.Drawing2D;

namespace Peribolos;

/// <summary>The green dot: on its own for the tray, or on a program's icon for its contained windows.</summary>
static class Badges
{
    static readonly Color Green = Color.FromArgb(0x22, 0xC5, 0x5E);
    static Icon? dot;
    static readonly Dictionary<string, Icon> byExe = new(StringComparer.OrdinalIgnoreCase);

    public static Icon Dot()
    {
        if (dot is not null) return dot;
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(Green);
            using var ring = new Pen(Color.White, 3);
            g.FillEllipse(fill, 2, 2, 28, 28);
            g.DrawEllipse(ring, 9, 9, 14, 14);
        }
        return dot = Icon.FromHandle(bmp.GetHicon());
    }

    /// <summary>The program's own icon with a green dot in the corner, for its window and taskbar button.</summary>
    public static Icon ForExe(string? exe)
    {
        if (exe is null) return Dot();
        if (byExe.TryGetValue(exe, out var cached)) return cached;
        using var bmp = (Icon.ExtractAssociatedIcon(exe) ?? Dot()).ToBitmap();
        using var big = new Bitmap(bmp, 32, 32);
        using (var g = Graphics.FromImage(big))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(Green);
            using var ring = new Pen(Color.White, 2);
            g.FillEllipse(fill, 17, 17, 14, 14);
            g.DrawEllipse(ring, 17, 17, 14, 14);
        }
        return byExe[exe] = Icon.FromHandle(big.GetHicon());
    }

    /// <summary>
    /// The same icon saved as .ico in Peribolos's host-only icons folder, for the shortcut and the
    /// pinned button's relaunch. No policy can grant that folder, so a contained app can't swap it.
    /// </summary>
    public static string EnsureIcon(AppDefinition app)
    {
        var path = Path.Combine(Program.Icons, app.Id + ".ico");
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(Program.Icons);
        using var fs = File.Create(path);
        ForExe(Program.ExePath(app)).Save(fs);
        return path;
    }
}
