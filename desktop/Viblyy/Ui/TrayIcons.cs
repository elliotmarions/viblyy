using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Viblyy.Ui;

internal enum TrayState { Playing, Down, Paused }

/// <summary>
/// The icon in the notification area, in three states that say what the music is doing
/// without a click — the tray's version of a status light. Windows' guidelines: a variation
/// of the icon for status, no flashing and no animation, since the eye catches every change
/// at the edge of the screen.
///
/// Drawn from the mark's own geometry (tools/vibly.svg): the navy plate and the cream curve.
/// Music down is the curve that has dropped and stays low; paused is the mark on a muted plate.
/// </summary>
internal static class TrayIcons
{
    private static readonly Color Plate = Color.FromArgb(0x2e, 0x2a, 0x5d);
    private static readonly Color Muted = Color.FromArgb(0x5f, 0x5c, 0x8a);
    private static readonly Color Stroke = Color.FromArgb(0xf5, 0xf4, 0xef);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    public static TrayState Of(TrackerView view, DateTimeOffset now) =>
        view.IsPaused(now) ? TrayState.Paused : view.Ducked ? TrayState.Down : TrayState.Playing;

    public static Icon Draw(TrayState state, int size)
    {
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ScaleTransform(size / 128f, size / 128f);

            using (var plate = Shapes.Rounded(new Rectangle(0, 0, 128, 128), 28))
            using (var fill = new SolidBrush(state == TrayState.Paused ? Muted : Plate))
                g.FillPath(fill, plate);

            // Thicker than the SVG's 10: at 16 px a 1.25 px line greys out against the plate.
            using var pen = new Pen(Stroke, size <= 20 ? 14 : 11) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            using var curve = new GraphicsPath();
            if (state == TrayState.Down)
            {
                curve.AddLine(13, 48, 36, 48);
                curve.AddBezier(36, 48, 50, 48, 50, 80, 64, 80);
                curve.AddLine(64, 80, 115, 80);
            }
            else
            {
                curve.AddLine(13, 64, 20, 64);
                curve.AddBezier(20, 64, 30, 64, 30, 43, 40, 43);
                curve.AddBezier(40, 43, 55, 43, 55, 85, 70, 85);
                curve.AddBezier(70, 85, 81, 85, 81, 64, 92, 64);
                curve.AddLine(92, 64, 115, 64);
            }
            g.DrawPath(pen, curve);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }
}
