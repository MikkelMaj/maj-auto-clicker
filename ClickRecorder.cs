using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("MAJ Auto Clicker")]
[assembly: AssemblyProduct("MAJ Auto Clicker")]
[assembly: AssemblyDescription("Record, edit, and replay timed mouse clicks.")]
[assembly: AssemblyVersion("1.7.4.0")]
[assembly: AssemblyFileVersion("1.7.4.0")]
[assembly: AssemblyInformationalVersion("1.7.4")]

namespace ClickRecorder
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (Stream iconStream = typeof(Program).Assembly.GetManifestResourceStream("ClickRecorder.AppIcon"))
            using (Icon icon = iconStream == null ? null : new Icon(iconStream, SystemInformation.IconSize))
            using (Form window = args.Length > 0 && args[0] == "--test-window"
                ? (Form)new ClickTestWindow(ReadTestWindowAnchor(args))
                : new RecorderWindow())
            {
                if (icon != null) window.Icon = icon;
                Application.Run(window);
            }
        }

        private static Rectangle? ReadTestWindowAnchor(string[] args)
        {
            int x, y, width, height;
            if (args.Length != 5 ||
                !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out x) ||
                !int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out y) ||
                !int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out width) ||
                !int.TryParse(args[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out height) ||
                width <= 0 || height <= 0 || (long)x + width > int.MaxValue || (long)y + height > int.MaxValue)
                return null;
            return new Rectangle(x, y, width, height);
        }
    }

    internal sealed class RecorderWindow : Form
    {
        private const int RecordKey = 1;
        private const int PlayKey = 2;
        private const int StopKey = 3;
        private const int DefaultHoldMs = 35;
        private const int HoldColumn = 4;
        private const int EndXColumn = 5;
        private const int EndYColumn = 6;
        private const int MovementFrameMs = 16;
        private const int MinimumTravelMs = 3 * MovementFrameMs;
        private const string SequenceFilter = "Click sequences (*.clicks.json)|*.clicks.json|JSON files (*.json)|*.json";
        private const string DonationUrl = "https://buymeacoffee.com/mikkelmaj";
        private readonly uint processId = (uint)Process.GetCurrentProcess().Id;
        private readonly NativeMouse.HookProcedure hookCallback;
        private readonly HashSet<int> registeredKeys = new HashSet<int>();
        private readonly List<ClickStep> captured = new List<ClickStep>();
        private readonly Dictionary<ClickButton, PendingPress> pending = new Dictionary<ClickButton, PendingPress>();
        private readonly List<int> changedHolds = new List<int>();
        private readonly System.Windows.Forms.Timer recordStatus = new System.Windows.Forms.Timer { Interval = 33 };
        private readonly DataGridView grid = new DataGridView();
        private int repeats = 1;
        private int loopWait = 250;
        private bool loop;
        private readonly CheckBox linearMovement = new CheckBox { Text = "Replay drags", AutoSize = true };
        private readonly CheckBox mouseSmoothing = new CheckBox { Text = "Smooth motion", AutoSize = true };
        private readonly CheckBox addNoise = new CheckBox { Text = "Vary path", AutoSize = true };
        private readonly NumericUpDown movementSpeed = new NumericUpDown
        {
            Minimum = SequenceFile.MinMovementSpeed / 100m, Maximum = SequenceFile.MaxMovementSpeed / 100m,
            Value = SequenceFile.DefaultMovementSpeed / 100m, DecimalPlaces = 2, Increment = 0.01m,
            Width = 56, Margin = new Padding(0, 3, 0, 0), AccessibleName = "Movement speed multiplier",
            BackColor = AppPalette.Surface, ForeColor = AppPalette.SurfaceInk
        };
        private readonly ContextMenuStrip commandMenu = new ContextMenuStrip();
        private readonly ToolTip controlTips = new ToolTip();
        private readonly Random movementRandom = new Random();
        private readonly Label status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label count = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
        private readonly Label mode = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        private readonly RowStyle statusHeight = new RowStyle(SizeType.Absolute, 38);
        private readonly CheckBox alwaysOnTop = new CheckBox
        {
            Text = "Always on top", AccessibleName = "Always on top", Appearance = Appearance.Button,
            FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleCenter,
            Anchor = AnchorStyles.Left, Size = new Size(114, 28), Margin = Padding.Empty
        };
        private Button recordButton, playButton, stopButton, menuButton, playbackSettingsButton;
        private Button addClickButton, removeClickButton, moveUpButton, moveDownButton;
        private IntPtr recordHook;
        private uint lastDown;
        private int capturesAvailable;
        private int recordingStartRow;
        private int displayedCaptures;
        private CancellationTokenSource playback;
        private ClickButton? pressedButton;
        private bool dialogOpen;
        private bool dirty;
        private string stopShortcut;

        private sealed class PendingPress
        {
            public int Index;
            public uint Time;
        }

        internal RecorderWindow()
        {
            Text = "MAJ Auto Clicker";
            ClientSize = new Size(650, 400);
            MinimumSize = SizeFromClientSize(new Size(620, 380));
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = AppPalette.Canvas;
            ForeColor = AppPalette.Ink;
            Font = new Font("Segoe UI", 9);
            hookCallback = OnMouseHook;
            BuildLayout();

            recordStatus.Tick += delegate
            {
                FlushRecordedRows();
                if (captured.Count >= capturesAvailable && pending.Count == 0)
                    FinishRecording(true);
                else
                    SetStatus(RecordingHelp());
            };
            linearMovement.CheckedChanged += delegate { dirty = true; UpdateControls(); };
            mouseSmoothing.CheckedChanged += delegate { dirty = true; };
            addNoise.CheckedChanged += delegate { dirty = true; };
            movementSpeed.ValueChanged += delegate { dirty = true; };
            grid.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e)
            {
                dirty = true;
                if (e.RowIndex >= 0 && e.ColumnIndex >= 0)
                    grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ErrorText = "";
            };
            grid.CurrentCellChanged += delegate { UpdateRowTools(); };
            Shown += delegate
            {
                UpdateControls();
                if (registeredKeys.Count == 3)
                    SetReadyStatus();
                else
                    SetStatus("Unavailable shortcuts: " + MissingHotkeys() + ".", true);
            };
        }

        private void BuildLayout()
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 51));
            layout.RowStyles.Add(statusHeight);
            Controls.Add(layout);

            var actions = Row();
            recordButton = ActionButton("●  Record", 110, ToggleRecording);
            playButton = ActionButton("▶  Play in 3 s", 115, StartFromButton);
            controlTips.SetToolTip(playButton, "Start a three-second countdown so you can focus the target window.");
            stopButton = ActionButton("■  Stop", 172, Stop);
            stopButton.Margin = new Padding(0, 2, 0, 0);
            menuButton = ActionButton("Menu  ▾", 76, ShowCommandMenu);
            menuButton.AccessibleName = "Commands";
            menuButton.Margin = new Padding(0, 2, 0, 0);
            actions.Controls.AddRange(new Control[] { recordButton, playButton, stopButton });
            var actionBar = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = AppPalette.ActionBar };
            var actionButtons = Toolbar(actions, menuButton, 76);
            actionButtons.Padding = new Padding(12, 8, 12, 4);
            actionBar.Controls.Add(actionButtons);
            actionBar.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = AppPalette.Divider });
            layout.Controls.Add(actionBar, 0, 0);
            BuildCommandMenu();

            count.ForeColor = AppPalette.Ink;
            count.TextAlign = ContentAlignment.MiddleLeft;
            count.Font = new Font(Font, FontStyle.Bold);
            count.Dock = DockStyle.None;
            count.Size = new Size(72, 34);
            count.Margin = new Padding(0, 0, 4, 0);
            addClickButton = RowTool("+", "Add click", AddClick);
            removeClickButton = RowTool("−", "Remove selected", RemoveSelected);
            moveUpButton = RowTool("↑", "Move up", delegate { MoveSelected(-1); });
            moveDownButton = RowTool("↓", "Move down", delegate { MoveSelected(1); });
            var rowTools = Row();
            rowTools.Controls.AddRange(new Control[] { count, addClickButton, removeClickButton, moveUpButton, moveDownButton });
            var sequenceBar = new Panel
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(12, 0, 12, 0)
            };
            sequenceBar.Controls.Add(rowTools);
            layout.Controls.Add(sequenceBar, 0, 1);

            ConfigureGrid();
            layout.Controls.Add(grid, 0, 2);
            layout.Controls.Add(BuildReplayBox(), 0, 3);

            alwaysOnTop.BackColor = AppPalette.Surface;
            alwaysOnTop.ForeColor = AppPalette.SurfaceInk;
            alwaysOnTop.FlatAppearance.BorderColor = AppPalette.ButtonBorder;
            if (!AppPalette.HighContrast)
            {
                alwaysOnTop.FlatAppearance.CheckedBackColor = AppPalette.Selection;
                alwaysOnTop.FlatAppearance.MouseOverBackColor = AppPalette.Selection;
            }
            alwaysOnTop.CheckedChanged += delegate
            {
                TopMost = alwaysOnTop.Checked;
                alwaysOnTop.Text = alwaysOnTop.Checked ? "✓  Always on top" : "Always on top";
            };
            alwaysOnTop.Checked = true;
            controlTips.SetToolTip(alwaysOnTop, "Keep this window above other windows.");

            var footer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty,
                Padding = new Padding(12, 0, 12, 0), BackColor = AppPalette.Canvas
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));
            mode.Font = new Font(Font, FontStyle.Bold);
            playbackSettingsButton = new PaletteButton
            {
                Text = "Playback settings", Anchor = AnchorStyles.Right, Size = new Size(132, 28), Margin = new Padding(8, 0, 0, 0)
            };
            playbackSettingsButton.Click += delegate { EditPlaybackSettings(); };
            footer.Controls.Add(alwaysOnTop, 0, 0);
            footer.Controls.Add(mode, 1, 0);
            footer.Controls.Add(status, 2, 0);
            footer.Controls.Add(playbackSettingsButton, 3, 0);
            layout.Controls.Add(footer, 0, 4);
        }

        private GroupBox BuildReplayBox()
        {
            var replayBox = new GroupBox
            {
                Text = "Mouse replay", Dock = DockStyle.Fill, ForeColor = AppPalette.Ink,
                Margin = new Padding(12, 0, 12, 5), Padding = new Padding(8, 0, 8, 2)
            };
            var movement = Row();
            var speedLabel = OptionLabel("Speed");
            speedLabel.Margin = new Padding(8, 6, 5, 0);
            linearMovement.Margin = new Padding(0, 5, 12, 0);
            linearMovement.AccessibleDescription = "Glide between clicks, replay recorded drags, and enable Smooth motion and Vary path.";
            mouseSmoothing.Margin = new Padding(0, 5, 12, 0);
            mouseSmoothing.AccessibleDescription = "With Replay drags on, gradually speed up and slow down when moving the cursor.";
            addNoise.Margin = new Padding(0, 5, 12, 0);
            addNoise.AccessibleDescription = "With Replay drags on, add small random changes along the mouse path while keeping the endpoints exact.";
            movement.Controls.AddRange(new Control[] { linearMovement, mouseSmoothing, addNoise, speedLabel, movementSpeed });
            controlTips.SetToolTip(linearMovement, "Glide between clicks and replay recorded drags.");
            controlTips.SetToolTip(mouseSmoothing, "Ease the cursor into and out of each move.");
            controlTips.SetToolTip(addNoise, "Vary the mouse path while keeping the recorded start and end points.");
            controlTips.SetToolTip(movementSpeed, "Type a speed multiplier from 0.01 to 2.00.");
            replayBox.Controls.Add(movement);
            return replayBox;
        }

        private void BuildCommandMenu()
        {
            commandMenu.BackColor = AppPalette.Surface;
            commandMenu.ForeColor = AppPalette.SurfaceInk;
            commandMenu.Items.Add("&Open…", null, delegate { OpenSequence(); });
            commandMenu.Items.Add("&Save…", null, delegate { SaveSequence(); });
            commandMenu.Items.Add(new ToolStripSeparator());
            commandMenu.Items.Add("&Test window", null, delegate { OpenTestWindow(); });
            commandMenu.Items.Add(new ToolStripSeparator());
            commandMenu.Items.Add("&About…", null, delegate { ShowAbout(); });
            commandMenu.Items.Add("&Donate a coffee", null, delegate { OpenDonationPage(); });
        }

        private void ShowCommandMenu()
        {
            commandMenu.Show(menuButton, new Point(menuButton.Width, menuButton.Height), ToolStripDropDownDirection.BelowLeft);
        }

        private void OpenDonationPage()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(DonationUrl) { UseShellExecute = true })) { }
            }
            catch (Win32Exception)
            {
                SetStatus("Could not open the browser. Donation link: " + DonationUrl, true);
            }
        }

        private void ShowAbout()
        {
            string version = "Version " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            using (var dialog = new Form
            {
                Text = "About " + Text, ClientSize = new Size(360, 140), AutoScaleMode = AutoScaleMode.Dpi,
                Font = Font, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false, BackColor = AppPalette.Canvas, ForeColor = AppPalette.Ink
            })
            {
                var heading = new Label
                {
                    Text = Text, Dock = DockStyle.Top, Height = 28, Font = new Font(Font.FontFamily, 15, FontStyle.Bold)
                };
                var details = new Label
                {
                    Text = version + " · Portable Windows app\nRecord, edit, and replay timed mouse clicks.",
                    Dock = DockStyle.Fill, ForeColor = AppPalette.Muted
                };
                var buttons = Row();
                buttons.Dock = DockStyle.Bottom;
                buttons.Height = 36;
                var copy = new PaletteButton { Text = "Copy version", Size = new Size(105, 28) };
                var close = new PaletteButton { Text = "Close", DialogResult = DialogResult.OK, Size = new Size(75, 28) };
                copy.Click += delegate
                {
                    try
                    {
                        Clipboard.SetText(Text + " " + version);
                        copy.Text = "Copied";
                    }
                    catch (ExternalException) { copy.Text = "Try again"; }
                };
                buttons.Controls.AddRange(new Control[] { copy, close });
                dialog.Padding = new Padding(14);
                dialog.Controls.Add(details);
                dialog.Controls.Add(buttons);
                dialog.Controls.Add(heading);
                dialog.AcceptButton = close;
                dialog.CancelButton = close;

                dialogOpen = true;
                try { dialog.ShowDialog(this); }
                finally { dialogOpen = false; }
            }
        }

        private void EditPlaybackSettings()
        {
            using (var dialog = new Form
            {
                Text = "Playback settings", ClientSize = new Size(348, 174), AutoScaleMode = AutoScaleMode.Dpi,
                Font = Font, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false, BackColor = AppPalette.Canvas, ForeColor = AppPalette.Ink
            })
            {
                var passes = NumberBox(1, SequenceFile.MaxRepeats, repeats);
                var pause = NumberBox(0, SequenceFile.MaxTimeMs, loopWait);
                var repeat = new CheckBox { Text = "Loop until stopped", AutoSize = true, Checked = loop };
                repeat.CheckedChanged += delegate { passes.Enabled = !repeat.Checked; };
                passes.Enabled = !repeat.Checked;

                var fields = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 4
                };
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                for (int row = 0; row < 3; row++) fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
                fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                fields.Controls.Add(OptionLabel("Passes"), 0, 0);
                fields.Controls.Add(passes, 1, 0);
                fields.Controls.Add(repeat, 0, 1);
                fields.SetColumnSpan(repeat, 2);
                fields.Controls.Add(OptionLabel("Pause between passes (ms)"), 0, 2);
                fields.Controls.Add(pause, 1, 2);
                var buttons = Row();
                buttons.FlowDirection = FlowDirection.RightToLeft;
                var cancel = new PaletteButton { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = new Size(78, 28) };
                var okay = new PaletteButton { Text = "OK", DialogResult = DialogResult.OK, Size = new Size(78, 28) };
                buttons.Controls.AddRange(new Control[] { cancel, okay });
                fields.Controls.Add(buttons, 0, 3);
                fields.SetColumnSpan(buttons, 2);
                dialog.Controls.Add(fields);
                dialog.AcceptButton = okay;
                dialog.CancelButton = cancel;

                dialogOpen = true;
                try
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    dirty |= repeats != (int)passes.Value || loopWait != (int)pause.Value ||
                        loop != repeat.Checked;
                    repeats = (int)passes.Value;
                    loopWait = (int)pause.Value;
                    loop = repeat.Checked;
                    SetReadyStatus();
                }
                finally { dialogOpen = false; }
            }
        }

        private static TableLayoutPanel Toolbar(Control left, Control right, int rightWidth = 128)
        {
            var bar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, rightWidth));
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bar.Controls.Add(left, 0, 0);
            bar.Controls.Add(right, 1, 0);
            return bar;
        }

        private void ConfigureGrid()
        {
            grid.Dock = DockStyle.Fill;
            grid.Margin = new Padding(12, 0, 12, 0);
            grid.BackgroundColor = AppPalette.Surface;
            grid.BorderStyle = BorderStyle.None;
            grid.GridColor = AppPalette.Divider;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersHeight = 28;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersDefaultCellStyle.BackColor = AppPalette.Canvas;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = AppPalette.Ink;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold);
            grid.RowHeadersDefaultCellStyle.BackColor = AppPalette.Canvas;
            grid.RowHeadersDefaultCellStyle.SelectionBackColor = AppPalette.Selection;
            grid.RowHeadersDefaultCellStyle.SelectionForeColor = AppPalette.OnSelection;
            grid.DefaultCellStyle.ForeColor = AppPalette.SurfaceInk;
            grid.DefaultCellStyle.BackColor = AppPalette.Surface;
            grid.DefaultCellStyle.SelectionBackColor = AppPalette.Selection;
            grid.DefaultCellStyle.SelectionForeColor = AppPalette.OnSelection;
            grid.DefaultCellStyle.Font = new Font(Font.FontFamily, 10, FontStyle.Regular);
            grid.DefaultCellStyle.Padding = new Padding(4, 0, 6, 0);
            grid.RowTemplate.Height = 26;
            grid.RowHeadersWidth = 30;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            var buttonColumn = new DataGridViewComboBoxColumn { HeaderText = "Button", FillWeight = 86 };
            buttonColumn.Items.AddRange("Left", "Right", "Middle");
            grid.Columns.Add(buttonColumn);
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "X", FillWeight = 60, ToolTipText = "Screen X at mouse-down." });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Y", FillWeight = 60, ToolTipText = "Screen Y at mouse-down." });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Wait (ms)", FillWeight = 88, ToolTipText = "Time before the click." });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Hold (ms)", FillWeight = 82 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "End X", FillWeight = 67,
                ToolTipText = "Optional release coordinate for a linear drag. Enter both End X and End Y." });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "End Y", FillWeight = 67,
                ToolTipText = "Optional release coordinate for a linear drag. Enter both End X and End Y." });
            for (int column = 1; column < grid.Columns.Count; column++)
                grid.Columns[column].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Paint += delegate(object sender, PaintEventArgs e)
            {
                if (grid.Rows.Count > 0) return;
                string text = registeredKeys.Contains(RecordKey)
                    ? "Press F8 in the target window to record your first click."
                    : "Click Record to capture your first click.";
                var bounds = new Rectangle(12, grid.ColumnHeadersHeight, Math.Max(0, grid.ClientSize.Width - 24), 64);
                TextRenderer.DrawText(e.Graphics, text, grid.Font, bounds, AppPalette.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            };
            grid.RowPostPaint += delegate(object sender, DataGridViewRowPostPaintEventArgs e)
            {
                var bounds = new Rectangle(e.RowBounds.Left, e.RowBounds.Top, grid.RowHeadersWidth, e.RowBounds.Height);
                bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
                Color text = selected ? AppPalette.OnSelection : AppPalette.Muted;
                if (selected && !AppPalette.HighContrast)
                {
                    float width = 3f * e.Graphics.DpiX / 96f;
                    using (var rule = new SolidBrush(AppPalette.Focus))
                        e.Graphics.FillRectangle(rule, bounds.X, bounds.Y, width, bounds.Height - 1);
                }
                TextRenderer.DrawText(e.Graphics, (e.RowIndex + 1).ToString(), grid.Font, bounds, text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            if (!AppPalette.HighContrast)
                grid.CellPainting += PaintFocusedCell;
        }

        private void PaintFocusedCell(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || !grid.Focused || grid.IsCurrentCellInEditMode ||
                grid.CurrentCellAddress != new Point(e.ColumnIndex, e.RowIndex))
                return;

            float width = 2f * e.Graphics.DpiX / 96f;
            var bounds = e.CellBounds;
            if (bounds.Width <= 2 * width || bounds.Height <= 2 * width) return;
            e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.Focus);
            using (var outline = new Pen(AppPalette.Focus, width))
                e.Graphics.DrawRectangle(outline, bounds.X + width, bounds.Y + width,
                    bounds.Width - 2 * width, bounds.Height - 2 * width);
            e.Handled = true;
        }

        private static FlowLayoutPanel Row()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
        }

        private static Button ActionButton(string caption, int width, Action handler)
        {
            var button = new PaletteButton
            {
                Text = caption, Size = new Size(width, 34), Margin = new Padding(0, 2, 8, 0)
            };
            button.Click += delegate { handler(); };
            return button;
        }

        private Button RowTool(string glyph, string name, Action handler)
        {
            var button = new PaletteButton
            {
                Text = glyph, AccessibleName = name, Size = new Size(28, 28), Margin = new Padding(0, 3, 4, 0),
                Font = new Font(Font.FontFamily, 12, FontStyle.Regular)
            };
            button.Click += delegate { handler(); };
            controlTips.SetToolTip(button, name);
            return button;
        }

        private static NumericUpDown NumberBox(int min, int max, int value)
        {
            return new NumericUpDown
            {
                Minimum = min, Maximum = max, Value = value, Width = 79,
                Margin = new Padding(0, 2, 10, 0), ThousandsSeparator = true,
                BackColor = AppPalette.Surface, ForeColor = AppPalette.SurfaceInk
            };
        }

        private static Label OptionLabel(string value)
        {
            return new Label { Text = value, AutoSize = true, Margin = new Padding(0, 6, 8, 0), ForeColor = AppPalette.Muted };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Register(RecordKey, Keys.F8);
            Register(PlayKey, Keys.F9);
            stopShortcut = null;
            if (Register(StopKey, Keys.F10))
                stopShortcut = "F10";
            else if (Register(StopKey, Keys.F10, NativeMouse.ControlModifier | NativeMouse.ShiftModifier))
                stopShortcut = "Ctrl+Shift+F10";
        }

        private bool Register(int id, Keys key, uint modifiers = 0)
        {
            if (!NativeMouse.RegisterHotKey(Handle, id, modifiers | NativeMouse.NoHotkeyRepeat, (uint)key))
                return false;
            registeredKeys.Add(id);
            return true;
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            foreach (int id in registeredKeys) NativeMouse.UnregisterHotKey(Handle, id);
            registeredKeys.Clear();
            base.OnHandleDestroyed(e);
        }

        private string MissingHotkeys()
        {
            var missing = new List<string>();
            if (!registeredKeys.Contains(RecordKey)) missing.Add("F8");
            if (!registeredKeys.Contains(PlayKey)) missing.Add("F9");
            if (stopShortcut == null) missing.Add("F10 and Ctrl+Shift+F10 (playback disabled)");
            return string.Join(", ", missing);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == NativeMouse.HotkeyMessage && !dialogOpen && (commandMenu == null || !commandMenu.Visible))
            {
                switch (message.WParam.ToInt32())
                {
                    case RecordKey: ToggleRecording(); break;
                    case PlayKey: StartPlayback(false); break;
                    case StopKey: Stop(); break;
                }
            }
            base.WndProc(ref message);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys key)
        {
            if (key == Keys.Escape && (IsRecording || playback != null))
            {
                Stop();
                return true;
            }
            return base.ProcessCmdKey(ref message, key);
        }

        private void OpenTestWindow()
        {
            try
            {
                string arguments = "--test-window";
                if (TopMost)
                {
                    Rectangle bounds = Bounds;
                    arguments = string.Format(CultureInfo.InvariantCulture, "--test-window {0} {1} {2} {3}",
                        bounds.X, bounds.Y, bounds.Width, bounds.Height);
                }
                using (Process.Start(Application.ExecutablePath, arguments)) { }
            }
            catch (Win32Exception error)
            {
                SetStatus("Could not open the test window. " + error.Message, true);
            }
        }

        private string RecordingHelp()
        {
            if (stopShortcut != null)
                return "Press " + stopShortcut + " or click Stop to finish.";
            if (registeredKeys.Contains(RecordKey)) return "Press F8 or click Stop to finish.";
            return "Click Stop to finish.";
        }

        private bool IsRecording { get { return recordHook != IntPtr.Zero; } }

        private void ToggleRecording()
        {
            if (playback != null) return;
            if (IsRecording)
            {
                FinishRecording(false);
                return;
            }

            recordingStartRow = grid.Rows.Count;
            capturesAvailable = SequenceFile.MaxSteps - recordingStartRow;
            if (capturesAvailable <= 0)
            {
                SetStatus("The sequence has reached its click limit.", true);
                return;
            }

            grid.EndEdit();
            captured.Clear();
            pending.Clear();
            changedHolds.Clear();
            displayedCaptures = 0;
            try
            {
                recordHook = NativeMouse.InstallHook(hookCallback);
                recordStatus.Start();
                UpdateControls();
                SetStatus(RecordingHelp());
            }
            catch (Win32Exception error)
            {
                SetStatus("Recording could not start. " + error.Message, true);
            }
        }

        private IntPtr OnMouseHook(int code, IntPtr message, IntPtr data)
        {
            ClickButton button;
            bool down;
            if (code >= 0 && IsRecording && NativeMouse.TryGetButton(message.ToInt32(), out button, out down))
            {
                var mouse = (NativeMouse.MouseEvent)Marshal.PtrToStructure(data, typeof(NativeMouse.MouseEvent));
                if (down && captured.Count < capturesAvailable && !pending.ContainsKey(button) &&
                    NativeMouse.ProcessAt(mouse.Position) != processId)
                {
                    int wait = 0;
                    if (captured.Count > 0)
                    {
                        uint interval = unchecked(mouse.Time - lastDown);
                        int previousHold = captured[captured.Count - 1].HoldMs;
                        wait = (int)Math.Min(SequenceFile.MaxTimeMs,
                            Math.Max(0L, (long)interval - (previousHold == 0 ? DefaultHoldMs : previousHold)));
                    }
                    var step = new ClickStep
                    {
                        X = mouse.Position.X, Y = mouse.Position.Y, Button = button.ToString(),
                        DelayMs = wait
                    };
                    pending.Add(button, new PendingPress { Index = captured.Count, Time = mouse.Time });
                    captured.Add(step);
                    lastDown = mouse.Time;
                }
                else if (!down)
                {
                    PendingPress press;
                    if (pending.TryGetValue(button, out press))
                    {
                        ClickStep step = captured[press.Index];
                        if (step.X != mouse.Position.X || step.Y != mouse.Position.Y)
                        {
                            step.EndX = mouse.Position.X;
                            step.EndY = mouse.Position.Y;
                        }
                        uint hold = unchecked(mouse.Time - press.Time);
                        CompleteHold(press, (int)Math.Min(SequenceFile.MaxTimeMs, Math.Max(1L, hold)));
                        pending.Remove(button);
                    }
                }
            }
            return NativeMouse.CallNextHookEx(recordHook, code, message, data);
        }

        private void CompleteHold(PendingPress press, int milliseconds)
        {
            captured[press.Index].HoldMs = milliseconds;
            if (press.Index < displayedCaptures) changedHolds.Add(press.Index);
        }

        private void FlushRecordedRows()
        {
            foreach (int index in changedHolds)
            {
                ClickStep step = captured[index];
                DataGridViewCellCollection cells = grid.Rows[recordingStartRow + index].Cells;
                cells[HoldColumn].Value = step.HoldMs;
                cells[EndXColumn].Value = step.EndX;
                cells[EndYColumn].Value = step.EndY;
            }
            changedHolds.Clear();

            if (displayedCaptures == captured.Count) return;
            int firstVisible = grid.FirstDisplayedScrollingRowIndex;
            bool followTail = firstVisible < 0 || firstVisible + grid.DisplayedRowCount(false) >= grid.Rows.Count;
            while (displayedCaptures < captured.Count)
            {
                AddStep(captured[displayedCaptures]);
                displayedCaptures++;
            }
            dirty = true;
            if (followTail) SelectRow(grid.Rows.Count - 1);
            UpdateClickCount();
        }

        private void FinishRecording(bool limitReached)
        {
            if (!IsRecording) return;
            NativeMouse.UnhookWindowsHookEx(recordHook);
            recordHook = IntPtr.Zero;
            recordStatus.Stop();
            foreach (PendingPress press in pending.Values) CompleteHold(press, DefaultHoldMs);
            pending.Clear();
            FlushRecordedRows();
            int added = captured.Count;
            captured.Clear();
            UpdateControls();
            SetStatus(limitReached ? "Recording stopped at the sequence limit." : "Recorded " + added + " click(s).");
        }

        private void StartFromButton()
        {
            StartPlayback(true);
        }

        private async void StartPlayback(bool countdown)
        {
            if (IsRecording || playback != null || dialogOpen) return;
            if (stopShortcut == null)
            {
                SetStatus("Free F10 or Ctrl+Shift+F10, then reopen MAJ Auto Clicker to enable playback.", true);
                return;
            }

            IntPtr target = countdown ? IntPtr.Zero : NativeMouse.GetForegroundWindow();
            if (!countdown && (target == IntPtr.Zero || NativeMouse.GetProcess(target) == processId))
            {
                SetStatus("Focus the window you want to click and press F9.", true);
                return;
            }

            SequenceFile sequence;
            if (!TryReadSequence(out sequence)) return;
            if (sequence.Steps.Count == 0)
            {
                SetStatus("Record or add a click before playing.", true);
                return;
            }

            var source = new CancellationTokenSource();
            playback = source;
            UpdateControls();
            try
            {
                if (countdown)
                {
                    mode.Text = "Countdown";
                    for (int seconds = 3; seconds > 0; seconds--)
                    {
                        SetStatus("Focus the target window. Starts in " + seconds + "…");
                        await Task.Delay(1000, source.Token);
                    }
                    target = NativeMouse.GetForegroundWindow();
                }

                // Return to the message pump before a first step with no wait.
                await Task.Yield();
                source.Token.ThrowIfCancellationRequested();
                if (target == IntPtr.Zero || NativeMouse.GetProcess(target) == processId)
                    throw new InvalidOperationException("Playback stopped. Focus the window you want to click.");

                mode.Text = "Playing";
                bool smooth = sequence.LinearMovement && sequence.MouseSmoothing;
                Random variation = sequence.LinearMovement && sequence.PathVariation ? movementRandom : null;
                int? speed = sequence.LinearMovement ? (int?)sequence.MovementSpeedPercent : null;
                for (long pass = 1; sequence.Loop || pass <= sequence.Repeats; pass++)
                {
                    string passLabel = "Pass " + pass + (sequence.Loop ? "" : " of " + sequence.Repeats);
                    for (int index = 0; index < sequence.Steps.Count; index++)
                    {
                        ClickStep step = sequence.Steps[index];
                        SetStatus(passLabel + " · click " + (index + 1) + " of " + sequence.Steps.Count +
                            " · " + stopShortcut + " to stop.");
                        var point = new NativeMouse.Point(step.X, step.Y);
                        await ApproachClick(step.DelayMs, target, point, speed, variation, smooth, source.Token);
                        var end = new NativeMouse.Point(step.EndX ?? step.X, step.EndY ?? step.Y);
                        var drag = sequence.LinearMovement && (point.X != end.X || point.Y != end.Y)
                            ? new CursorPath(point, end, variation) : null;
                        if (drag != null) VerifyPoint(end, target, source.Token);
                        VerifyPoint(point, target, source.Token);
                        ClickButton button;
                        SequenceFile.TryParseButton(step.Button, out button);
                        NativeMouse.SendButton(button, true);
                        pressedButton = button;
                        try
                        {
                            if (drag == null) await WaitForTarget(step.HoldMs, target, source.Token);
                            else await MoveAlong(drag, MovementDuration(step.HoldMs, sequence.MovementSpeedPercent), target,
                                smooth, source.Token);
                        }
                        finally { ReleaseButton(); }
                    }

                    if (sequence.Loop || pass < sequence.Repeats)
                        await WaitForTarget(sequence.LoopWaitMs, target, source.Token);
                }
                SetStatus("Playback complete.");
            }
            catch (OperationCanceledException) { SetStatus("Playback stopped."); }
            catch (InvalidOperationException error) { SetStatus(error.Message, true); }
            catch (Win32Exception error) { SetStatus("Playback stopped. " + error.Message, true); }
            finally { TryReleaseButton(); }

            // Let Cancel return before the playback task disposes its source.
            if (source.IsCancellationRequested) await Task.Yield();
            playback = null;
            source.Dispose();
            if (!IsDisposed) UpdateControls();
        }

        private static async Task ApproachClick(int wait, IntPtr target, NativeMouse.Point point,
            int? speed, Random variation, bool smooth, CancellationToken cancellation)
        {
            if (speed.HasValue)
            {
                VerifyTarget(target, cancellation);
                NativeMouse.Point start = NativeMouse.CursorPosition();
                if (NativeMouse.PointBelongsToWindow(start, target) && (start.X != point.X || start.Y != point.Y))
                {
                    var path = new CursorPath(start, point, variation);
                    int baseDuration = (int)Math.Max(MinimumTravelMs, Math.Min(180, path.Length / 2));
                    int duration = MovementDuration(baseDuration, speed.Value);
                    await WaitForTarget(Math.Max(0, wait - duration), target, cancellation);
                    await MoveAlong(path, duration, target, smooth, cancellation);
                    return;
                }
            }
            await WaitForTarget(wait, target, cancellation);
            MoveWithinTarget(point, target, cancellation);
        }

        private static int MovementDuration(int milliseconds, int speedPercent)
        {
            double scaled = milliseconds * 100.0 / speedPercent;
            return Math.Max(MinimumTravelMs, (int)Math.Round(scaled, MidpointRounding.AwayFromZero));
        }

        private static async Task MoveAlong(CursorPath path, int duration, IntPtr target, bool smooth, CancellationToken cancellation)
        {
            // Schedule against the total elapsed time so a delayed frame never causes a burst of input.
            var elapsed = Stopwatch.StartNew();
            for (long remaining = duration; remaining > 0; remaining = duration - elapsed.ElapsedMilliseconds)
            {
                await Task.Delay((int)Math.Min(MovementFrameMs, remaining), cancellation);
                double progress = elapsed.ElapsedMilliseconds / (double)duration;
                if (progress >= 1) break;
                NativeMouse.Point straight = path.PointAt(progress, false, smooth);
                VerifyPoint(straight, target, cancellation);
                NativeMouse.Point curved = path.PointAt(progress, true, smooth);
                NativeMouse.Point point = NativeMouse.PointBelongsToWindow(curved, target) ? curved : straight;
                MoveWithinTarget(point, target, cancellation);
            }
            MoveWithinTarget(path.PointAt(1, false), target, cancellation);
        }

        private static void MoveWithinTarget(NativeMouse.Point point, IntPtr target, CancellationToken cancellation)
        {
            VerifyPoint(point, target, cancellation);
            NativeMouse.MoveTo(point);
            VerifyPoint(point, target, cancellation);
        }

        private static void VerifyPoint(NativeMouse.Point point, IntPtr target, CancellationToken cancellation)
        {
            VerifyTarget(target, cancellation);
            if (!NativeMouse.PointBelongsToWindow(point, target))
                throw new InvalidOperationException("Playback stopped. A click or drag path is outside the target window.");
        }

        private static async Task WaitForTarget(int ms, IntPtr target, CancellationToken cancellation)
        {
            VerifyTarget(target, cancellation);
            var elapsed = Stopwatch.StartNew();
            for (long remaining = ms; remaining > 0; remaining = ms - elapsed.ElapsedMilliseconds)
            {
                await Task.Delay((int)Math.Min(remaining, 75), cancellation);
                VerifyTarget(target, cancellation);
            }
        }

        private static void VerifyTarget(IntPtr target, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (NativeMouse.GetForegroundWindow() != target)
                throw new InvalidOperationException("Playback stopped because the target window lost focus.");
        }

        private void ReleaseButton()
        {
            if (!pressedButton.HasValue) return;
            NativeMouse.SendButton(pressedButton.Value, false);
            pressedButton = null;
        }

        private void TryReleaseButton()
        {
            try { ReleaseButton(); }
            catch (Win32Exception) { SetStatus("Windows blocked the button release. Press and release that mouse button once.", true); }
        }

        private void Stop()
        {
            if (IsRecording) FinishRecording(false);
            if (playback != null)
            {
                TryReleaseButton();
                if (!playback.IsCancellationRequested) playback.Cancel();
            }
        }

        private void AddClick()
        {
            if (grid.Rows.Count >= SequenceFile.MaxSteps)
            {
                SetStatus("The sequence has reached its click limit.", true);
                return;
            }
            AddStep(new ClickStep { Button = "Left", DelayMs = 100, HoldMs = DefaultHoldMs });
            dirty = true;
            SelectRow(grid.Rows.Count - 1);
            UpdateControls();
            SetStatus("Click added. Enter its screen coordinates in the table.");
        }

        private void AddStep(ClickStep step)
        {
            object hold = step.HoldMs == 0 ? (object)"Held…" : step.HoldMs;
            grid.Rows.Add(step.Button, step.X, step.Y, step.DelayMs, hold, step.EndX, step.EndY);
        }

        private void SelectRow(int index)
        {
            grid.CurrentCell = grid.Rows[index].Cells[1];
            grid.Rows[index].Selected = true;
        }

        private void RemoveSelected()
        {
            if (grid.CurrentRow == null) return;
            int index = grid.CurrentRow.Index;
            grid.Rows.RemoveAt(index);
            if (grid.Rows.Count > 0) SelectRow(Math.Min(index, grid.Rows.Count - 1));
            dirty = true;
            UpdateControls();
        }

        private void MoveSelected(int direction)
        {
            if (grid.CurrentRow == null) return;
            grid.EndEdit();
            int index = grid.CurrentRow.Index;
            int next = index + direction;
            if (next < 0 || next >= grid.Rows.Count) return;
            var values = new object[grid.Columns.Count];
            for (int i = 0; i < values.Length; i++) values[i] = grid.Rows[index].Cells[i].Value;
            grid.Rows.RemoveAt(index);
            grid.Rows.Insert(next, values);
            SelectRow(next);
            dirty = true;
        }

        private bool TryReadSequence(out SequenceFile sequence)
        {
            grid.EndEdit();
            sequence = new SequenceFile
            {
                Steps = new List<ClickStep>(), Repeats = repeats, Loop = loop, LoopWaitMs = loopWait,
                LinearMovement = linearMovement.Checked, MouseSmoothing = mouseSmoothing.Checked, PathVariation = addNoise.Checked,
                MovementSpeedPercent = (int)Math.Round(movementSpeed.Value * 100, MidpointRounding.AwayFromZero)
            };
            foreach (DataGridViewRow row in grid.Rows)
            {
                int x, y, wait, hold;
                ClickButton button;
                string value = Convert.ToString(row.Cells[0].Value);
                if (!SequenceFile.TryParseButton(value, out button))
                    return InvalidCell(row, 0, "choose Left, Right, or Middle.");
                if (!ReadNumber(row, 1, out x))
                    return InvalidCell(row, 1, "enter a whole number.");
                if (!ReadNumber(row, 2, out y))
                    return InvalidCell(row, 2, "enter a whole number.");
                if (!ReadNumber(row, 3, out wait) || wait < 0 || wait > SequenceFile.MaxTimeMs)
                    return InvalidCell(row, 3, "enter 0 to " + SequenceFile.MaxTimeMs + " ms.");
                if (!ReadNumber(row, HoldColumn, out hold) || hold < 1 || hold > SequenceFile.MaxTimeMs)
                    return InvalidCell(row, HoldColumn, "enter 1 to " + SequenceFile.MaxTimeMs + " ms.");
                int? endX, endY;
                if (!ReadOptionalCoordinate(row, EndXColumn, out endX))
                    return InvalidCell(row, EndXColumn, "enter a whole number or leave both end fields blank.");
                if (!ReadOptionalCoordinate(row, EndYColumn, out endY))
                    return InvalidCell(row, EndYColumn, "enter a whole number or leave both end fields blank.");
                if (endX.HasValue != endY.HasValue)
                    return InvalidCell(row, endX.HasValue ? EndYColumn : EndXColumn, "enter both release coordinates.");
                sequence.Steps.Add(new ClickStep
                {
                    X = x, Y = y, Button = value, DelayMs = wait, HoldMs = hold, EndX = endX, EndY = endY
                });
            }
            return true;
        }

        private bool InvalidCell(DataGridViewRow row, int column, string help)
        {
            DataGridViewCell cell = row.Cells[column];
            grid.CurrentCell = cell;
            cell.ErrorText = help;
            SetStatus("Row " + (row.Index + 1) + " · " + grid.Columns[column].HeaderText + " · " + help, true);
            return false;
        }

        private static bool ReadNumber(DataGridViewRow row, int column, out int number)
        {
            return int.TryParse(Convert.ToString(row.Cells[column].Value, CultureInfo.CurrentCulture), out number);
        }

        private static bool ReadOptionalCoordinate(DataGridViewRow row, int column, out int? number)
        {
            number = null;
            if (string.IsNullOrWhiteSpace(Convert.ToString(row.Cells[column].Value, CultureInfo.CurrentCulture)))
                return true;
            int parsed;
            if (!ReadNumber(row, column, out parsed)) return false;
            number = parsed;
            return true;
        }

        private void OpenSequence()
        {
            dialogOpen = true;
            try
            {
                using (var dialog = new OpenFileDialog { Filter = SequenceFilter, Title = "Open a click sequence" })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    SequenceFile sequence = SequenceFile.Load(dialog.FileName);
                    if (dirty && MessageBox.Show(this, "Replace the current unsaved sequence?", Text,
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
                    grid.Rows.Clear();
                    foreach (ClickStep step in sequence.Steps) AddStep(step);
                    repeats = sequence.Repeats;
                    loopWait = sequence.LoopWaitMs;
                    loop = sequence.Loop;
                    linearMovement.Checked = sequence.LinearMovement;
                    mouseSmoothing.Checked = sequence.MouseSmoothing;
                    addNoise.Checked = sequence.PathVariation;
                    movementSpeed.Value = sequence.MovementSpeedPercent / 100m;
                    dirty = false;
                    UpdateControls();
                    SetStatus("Opened " + Path.GetFileName(dialog.FileName) + ".");
                }
            }
            catch (Exception error)
            {
                if (!IsFileError(error)) throw;
                SetStatus("Could not open sequence. " + error.Message, true);
            }
            finally { dialogOpen = false; }
        }

        private bool SaveSequence()
        {
            SequenceFile sequence;
            if (!TryReadSequence(out sequence)) return false;
            dialogOpen = true;
            try
            {
                using (var dialog = new SaveFileDialog { Filter = SequenceFilter, DefaultExt = "clicks.json", Title = "Save click sequence" })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                    sequence.Save(dialog.FileName);
                    dirty = false;
                    SetStatus("Saved " + Path.GetFileName(dialog.FileName) + ".");
                    return true;
                }
            }
            catch (Exception error)
            {
                if (!IsFileError(error)) throw;
                SetStatus("Could not save sequence. " + error.Message, true);
                return false;
            }
            finally { dialogOpen = false; }
        }

        private static bool IsFileError(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is InvalidOperationException;
        }

        private void UpdateControls()
        {
            bool idle = !IsRecording && playback == null;
            recordButton.Enabled = playback == null;
            recordButton.Text = (IsRecording ? "Finish" : "●  Record") + (registeredKeys.Contains(RecordKey) ? "  F8" : "");
            recordButton.BackColor = idle ? AppPalette.RecordFill : AppPalette.Surface;
            recordButton.ForeColor = idle ? AppPalette.RecordInk : AppPalette.SurfaceInk;
            recordButton.FlatAppearance.BorderColor = idle ? AppPalette.Focus : AppPalette.ButtonBorder;
            playButton.Enabled = idle && grid.Rows.Count > 0 && stopShortcut != null;
            stopButton.Enabled = !idle;
            stopButton.Text = stopShortcut != null ? "■  Stop  " + stopShortcut : "■  Stop";
            stopButton.BackColor = idle ? AppPalette.Canvas : AppPalette.StopFill;
            stopButton.ForeColor = idle ? AppPalette.DisabledInk : AppPalette.OnStop;
            stopButton.FlatAppearance.BorderColor = idle ? AppPalette.Divider :
                (AppPalette.HighContrast ? AppPalette.OnStop : AppPalette.StopFill);
            stopButton.FlatAppearance.MouseOverBackColor = stopButton.BackColor;
            stopButton.FlatAppearance.MouseDownBackColor = stopButton.BackColor;
            menuButton.Enabled = idle;
            playbackSettingsButton.Enabled = idle;
            grid.ReadOnly = !idle;
            linearMovement.Enabled = idle;
            mouseSmoothing.Enabled = idle && linearMovement.Checked;
            addNoise.Enabled = idle && linearMovement.Checked;
            movementSpeed.Enabled = idle;
            mode.Text = IsRecording ? "●  Recording" : (playback == null ? "Ready" : "Playing");
            mode.ForeColor = IsRecording ? AppPalette.ErrorInk : AppPalette.Ink;
            UpdateRowTools();
            UpdateClickCount();
        }

        private void UpdateRowTools()
        {
            bool idle = !IsRecording && playback == null;
            int row = grid.CurrentRow == null ? -1 : grid.CurrentRow.Index;
            addClickButton.Enabled = idle && grid.Rows.Count < SequenceFile.MaxSteps;
            removeClickButton.Enabled = idle && row >= 0;
            moveUpButton.Enabled = idle && row > 0;
            moveDownButton.Enabled = idle && row >= 0 && row < grid.Rows.Count - 1;
        }

        private void SetReadyStatus()
        {
            string repeat = loop ? "Loop until stopped" : repeats + (repeats == 1 ? " pass" : " passes");
            string shortcut = registeredKeys.Contains(PlayKey) ? " · F9 plays in the focused window" : "";
            SetStatus(repeat + shortcut);
        }

        private void UpdateClickCount()
        {
            count.Text = grid.Rows.Count + (grid.Rows.Count == 1 ? " click" : " clicks");
        }

        private void SetStatus(string message, bool error = false)
        {
            if (IsDisposed) return;
            status.Text = message;
            status.ForeColor = error ? AppPalette.ErrorInk : AppPalette.Ink;
            int height = error ? Font.Height * 4 : Font.Height * 3;
            if (statusHeight.Height != height) statusHeight.Height = height;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Stop();
            TryReleaseButton();
            if (dirty && e.CloseReason == CloseReason.UserClosing)
            {
                dialogOpen = true;
                try
                {
                    DialogResult result = MessageBox.Show(this, "Save this click sequence before closing?", Text,
                        MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    e.Cancel = result == DialogResult.Cancel || (result == DialogResult.Yes && !SaveSequence());
                }
                finally { dialogOpen = false; }
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            recordStatus.Dispose();
            commandMenu.Dispose();
            controlTips.Dispose();
            base.OnFormClosed(e);
        }
    }
}
