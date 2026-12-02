using System.Drawing;
using System.Windows.Forms;

namespace ClickRecorder
{
    internal static class AppPalette
    {
        internal static readonly bool HighContrast = SystemInformation.HighContrast;
        internal static readonly Color Canvas = HighContrast ? SystemColors.Control : Color.FromArgb(248, 243, 237);
        internal static readonly Color Surface = HighContrast ? SystemColors.Window : Color.FromArgb(255, 252, 248);
        internal static readonly Color Ink = HighContrast ? SystemColors.ControlText : Color.FromArgb(53, 40, 34);
        internal static readonly Color SurfaceInk = HighContrast ? SystemColors.WindowText : Ink;
        internal static readonly Color Muted = HighContrast ? SystemColors.ControlText : Color.FromArgb(101, 85, 76);
        internal static readonly Color ActionBar = HighContrast ? SystemColors.Control : Color.FromArgb(243, 226, 219);
        internal static readonly Color Divider = HighContrast ? SystemColors.ControlDark : Color.FromArgb(217, 205, 196);
        internal static readonly Color ButtonBorder = HighContrast ? SystemColors.ControlText : Color.FromArgb(148, 126, 114);
        internal static readonly Color DisabledInk = HighContrast ? SystemColors.GrayText : Color.FromArgb(134, 121, 112);
        internal static readonly Color Focus = HighContrast ? SystemColors.Highlight : Color.FromArgb(124, 68, 53);
        internal static readonly Color Selection = HighContrast ? SystemColors.Highlight : Color.FromArgb(243, 220, 210);
        internal static readonly Color OnSelection = HighContrast ? SystemColors.HighlightText : Ink;
        internal static readonly Color RecordFill = HighContrast ? SystemColors.Highlight : Color.FromArgb(233, 170, 152);
        internal static readonly Color RecordInk = HighContrast ? SystemColors.HighlightText : Color.FromArgb(64, 37, 30);
        internal static readonly Color StopFill = HighContrast ? SystemColors.Highlight : Color.FromArgb(140, 51, 52);
        internal static readonly Color OnStop = HighContrast ? SystemColors.HighlightText : Color.White;
        internal static readonly Color ErrorInk = HighContrast ? SystemColors.ControlText : StopFill;
    }

    internal sealed class PaletteButton : Button
    {
        internal PaletteButton()
        {
            FlatStyle = FlatStyle.Flat;
            BackColor = AppPalette.Surface;
            ForeColor = AppPalette.SurfaceInk;
            FlatAppearance.BorderColor = AppPalette.ButtonBorder;
            if (!AppPalette.HighContrast)
            {
                FlatAppearance.MouseOverBackColor = AppPalette.Selection;
                FlatAppearance.MouseDownBackColor = AppPalette.ActionBar;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled || AppPalette.HighContrast)
            {
                base.OnPaint(e);
                return;
            }

            var bounds = ClientRectangle;
            e.Graphics.Clear(AppPalette.Canvas);
            if (bounds.Width == 0 || bounds.Height == 0) return;
            using (var border = new Pen(AppPalette.Divider))
                e.Graphics.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, bounds, AppPalette.DisabledInk,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }
}
