using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace ClickRecorder
{
    internal sealed class ClickTestWindow : Form
    {
        private readonly Label result = new Label
        {
            Dock = DockStyle.Bottom, Height = 44, TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = AppPalette.Muted
        };
        private readonly Label target = new Label
        {
            Text = "Click here", Dock = DockStyle.Fill, BackColor = AppPalette.Surface,
            ForeColor = AppPalette.SurfaceInk, TextAlign = ContentAlignment.MiddleCenter
        };
        private readonly Stopwatch hold = new Stopwatch();
        private MouseButtons heldButton;
        private Point pressedAt;
        private int presses;
        private int releases;

        internal ClickTestWindow(Rectangle? pinnedWindow = null)
        {
            Text = "MAJ Auto Clicker · Test window";
            ClientSize = new Size(420, 260);
            MinimumSize = new Size(400, 220);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 10);
            BackColor = AppPalette.Canvas;
            ForeColor = AppPalette.Ink;
            Padding = new Padding(16);
            if (pinnedWindow.HasValue)
            {
                StartPosition = FormStartPosition.Manual;
                Location = pinnedWindow.Value.Location;
                Load += delegate { PlaceBeside(pinnedWindow.Value); };
            }
            Controls.Add(target);
            Controls.Add(result);
            target.MouseDown += OnPress;
            target.MouseUp += OnRelease;
            target.MouseCaptureChanged += delegate
            {
                if (!target.Capture && heldButton != MouseButtons.None)
                {
                    heldButton = MouseButtons.None;
                    hold.Stop();
                    ShowTarget();
                    ShowCounts("Capture lost");
                }
            };
            ShowCounts("Ready");
        }

        private void PlaceBeside(Rectangle pinnedWindow)
        {
            Rectangle area = Screen.FromRectangle(pinnedWindow).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(pinnedWindow.Left, area.Right - Width));
            int y = Math.Max(area.Top, Math.Min(pinnedWindow.Top, area.Bottom - Height));
            const int gap = 12;
            var candidates = new[]
            {
                new Point(pinnedWindow.Right + gap, y), new Point(pinnedWindow.Left - Width - gap, y),
                new Point(x, pinnedWindow.Bottom + gap), new Point(x, pinnedWindow.Top - Height - gap)
            };
            foreach (Point candidate in candidates)
            {
                if (!area.Contains(new Rectangle(candidate, Size))) continue;
                Location = candidate;
                return;
            }

            // A small screen may not have room beside the pinned window.
            TopMost = true;
            Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2),
                area.Top + Math.Max(0, (area.Height - Height) / 2));
        }

        private void OnPress(object sender, MouseEventArgs e)
        {
            presses++;
            heldButton = e.Button;
            pressedAt = e.Location;
            hold.Restart();
            ShowTarget();
            ShowCounts(e.Button + " held");
        }

        private void OnRelease(object sender, MouseEventArgs e)
        {
            releases++;
            string detail = e.Button + " released";
            if (heldButton == e.Button)
            {
                heldButton = MouseButtons.None;
                hold.Stop();
                ShowTarget();
                detail += " after " + hold.ElapsedMilliseconds + " ms";
                if (e.Location != pressedAt)
                    detail += " · Drag " + (e.X - pressedAt.X) + ", " + (e.Y - pressedAt.Y) + " px";
            }
            ShowCounts(detail);
        }

        private void ShowTarget()
        {
            bool held = heldButton != MouseButtons.None;
            target.Text = held ? heldButton + " held" : "Click here";
            target.BackColor = held ? AppPalette.RecordFill : AppPalette.Surface;
            target.ForeColor = held ? AppPalette.RecordInk : AppPalette.SurfaceInk;
        }

        private void ShowCounts(string detail)
        {
            result.Text = presses + " down · " + releases + " up · " + detail;
        }
    }
}
