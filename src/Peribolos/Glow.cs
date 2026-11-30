using System.Drawing.Drawing2D;

namespace Peribolos;

/// <summary>A click-through soft green glow around one window, kept just above it in z-order.</summary>
sealed class Glow : Form
{
    const int Fade = 12;   // px of fade outside the window
    const int Corner = 8;  // Windows 11 window corner radius
    static readonly Color Green = Color.FromArgb(0x22, 0xC5, 0x5E);
    Size drawn;

    public Glow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    /// Per-pixel alpha: a crisp 2px line on the window edge, fading out over Fade px.
    void Draw(Size size)
    {
        using var bmp = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (var d = Fade; d >= 1; d--)
            {
                var a = (int)(150 * Math.Pow(1 - (d - 1) / (double)Fade, 2.2));
                using var pen = new Pen(Color.FromArgb(a, Green), 2);
                using var path = Rounded(new Rectangle(Fade - d, Fade - d, size.Width - 2 * (Fade - d) - 1, size.Height - 2 * (Fade - d) - 1), Corner + d);
                g.DrawPath(pen, path);
            }
            using var edge = new Pen(Green, 2f);
            using var inner = Rounded(new Rectangle(Fade, Fade, size.Width - 2 * Fade - 1, size.Height - 2 * Fade - 1), Corner);
            g.DrawPath(edge, inner);
        }
        Native.UpdateLayered(Handle, bmp);
        drawn = size;
    }

    static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80 | 0x20 | 0x08000000 | 0x80000; // TOOLWINDOW | TRANSPARENT | NOACTIVATE | LAYERED
            return cp;
        }
    }

    public void Follow(nint target)
    {
        if (!Native.IsWindowVisible(target) || Native.IsIconic(target) || Native.IsCloaked(target)) { Native.ShowWindow(Handle, 0); return; }
        var r = Native.Bounds(target);
        if (r.Width <= 2 || r.Height <= 2) { Native.ShowWindow(Handle, 0); return; }
        var outer = Rectangle.FromLTRB(r.Left - Fade, r.Top - Fade, r.Right + Fade, r.Bottom + Fade);
        if (drawn != outer.Size) Draw(outer.Size);
        var above = Native.GetWindow(target, 3); // GW_HWNDPREV
        while (above == Handle) above = Native.GetWindow(above, 3);
        Native.SetWindowPos(Handle, above, outer.X, outer.Y, outer.Width, outer.Height, 0x0010 | 0x0040); // NOACTIVATE | SHOWWINDOW
    }
}
