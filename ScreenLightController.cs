using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using Microsoft.Win32;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var window = new Controller(Array.IndexOf(args, "--smoke-test") >= 0))
            Application.Run(window);
    }

    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
}

sealed class Controller : Form
{
    readonly string settingsPath;
    bool restoringSelections;
    readonly RadioButton hardwareMode = new RadioButton { Text = "硬件亮度", AutoSize = true, Checked = true };
    readonly RadioButton pictureMode = new RadioButton { Text = "画面亮度", AutoSize = true };
    readonly RadioButton bothModes = new RadioButton { Text = "组合", AutoSize = true };
    readonly Label methodDescription = new Label { AutoSize = true, MaximumSize = new Size(455, 0), Margin = new Padding(3, 3, 3, 12) };
    readonly TableLayoutPanel pictureControls = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, ColumnCount = 1 };
    readonly TableLayoutPanel hardwareControls = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, ColumnCount = 1 };
    readonly DesktopColor desktopColor = new DesktopColor();
    readonly RadioButton overlayMode = new RadioButton { Text = "遮罩", AutoSize = true, Checked = true };
    readonly RadioButton colorMode = new RadioButton { Text = "全屏色彩", AutoSize = true };
    readonly RadioButton combinedMode = new RadioButton { Text = "遮罩 + 全屏色彩", AutoSize = true };
    readonly Label modeStatus = new Label { AutoSize = true, MaximumSize = new Size(440, 0) };
    readonly List<Shade> shades = new List<Shade>();
    readonly TrackBar dim = new BrightnessSlider { AutoSize = false, Minimum = 15, Maximum = 100, Value = 100, TickStyle = TickStyle.None, Dock = DockStyle.Fill };
    readonly TrackBar hardware = new BrightnessSlider { AutoSize = false, Minimum = 0, Maximum = 100, Value = 50, TickStyle = TickStyle.None, Dock = DockStyle.Fill, Height = 35 };
    readonly Font trayFont = new Font("Microsoft YaHei UI", 11F);
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
    readonly ToolStripDropDown trayPopup = new ToolStripDropDown { Padding = new Padding(12, 10, 12, 8), DropShadowEnabled = true };
    readonly TrayModeSwitch trayMode = new TrayModeSwitch { Size = new Size(288, 44), AccessibleName = "托盘调节模式" };
    readonly TraySlider traySlider = new TraySlider { Size = new Size(288, 54), AccessibleName = "托盘亮度" };
    readonly Timer hardwareDelay = new Timer { Interval = 350 };
    readonly Label hardwareValue = new Label { AutoSize = true, Text = "正在读取…" };
    bool applyingHardware;
    bool hardwareAdjusted;
    bool hardwarePending;
    readonly Label dimLabel = new Label { AutoSize = true };
    readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(440, 0), Text = "适用于支持硬件调节的屏幕。" };

    public Controller(bool smokeTest)
    {
        settingsPath = smokeTest ? Path.GetTempFileName() : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenLightController", "selections.txt");
        Text = "屏幕亮度调节";
        Font = new Font("Microsoft YaHei UI", 10F);
        ClientSize = new Size(540, 510);
        MinimumSize = new Size(485, 530);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        BackColor = Color.FromArgb(247, 246, 253);

        var layout = new TableLayoutPanel {
            Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 1, AutoScroll = true
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        Controls.Add(layout);
        layout.Controls.Add(new Label {
            Text = "屏幕亮度", AutoSize = true, Font = new Font(Font.FontFamily, 19F, FontStyle.Bold)
        });
        layout.Controls.Add(new Label { Text = "调节范围：所有支持的屏幕", AutoSize = true, Margin = new Padding(3, 3, 3, 12) });
        var methods = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        methods.Controls.AddRange(new Control[] { hardwareMode, pictureMode, bothModes });
        layout.Controls.Add(methods);
        layout.Controls.Add(methodDescription);

        hardwareControls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        var hardwareHeading = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2 };
        hardwareHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        hardwareHeading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        hardwareHeading.Controls.Add(new Label { Text = "硬件亮度", AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, 0, 0);
        hardwareHeading.Controls.Add(hardwareValue, 1, 0);
        hardwareControls.Controls.Add(hardwareHeading);
        hardware.AccessibleName = "硬件亮度百分比";
        hardwareControls.Controls.Add(hardware);
        hardwareControls.Controls.Add(status);
        layout.Controls.Add(hardwareControls);

        pictureControls.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        pictureControls.Controls.Add(new Label {
            Text = "画面亮度", AutoSize = true, Font = new Font(Font, FontStyle.Bold)
        });
        var effects = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        effects.Controls.AddRange(new Control[] { overlayMode, colorMode, combinedMode });
        pictureControls.Controls.Add(effects);
        pictureControls.Controls.Add(modeStatus);
        foreach (var effect in new[] { overlayMode, colorMode, combinedMode })
            effect.CheckedChanged += delegate {
                if (!effect.Checked) return;
                dim.Maximum = colorMode.Checked ? 150 : 100;
                UpdateShades();
                SaveSelections();
            };
        pictureControls.Controls.Add(dimLabel);
        dim.Height = 35;
        dim.AccessibleName = "画面亮度百分比";
        pictureControls.Controls.Add(dim);
        layout.Controls.Add(pictureControls);

        var presets = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Bottom, Padding = new Padding(22, 8, 22, 14) };
        presets.Controls.Add(new Label { Text = "画面预设", AutoSize = true, Margin = new Padding(3, 7, 8, 0) });
        AddPreset(presets, "原始画面", 0);
        AddPreset(presets, "柔和", 25);
        AddPreset(presets, "深夜", 55);
        Controls.Add(presets);
        presets.SendToBack();
        foreach (var panel in new[] { layout, hardwareControls, pictureControls })
        {
            panel.RowCount = panel.Controls.Count;
            for (int row = 0; row < panel.RowCount; row++)
                panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        foreach (var method in new[] { hardwareMode, pictureMode, bothModes })
            method.CheckedChanged += delegate { if (method.Checked) { UpdateMethod(); SaveSelections(); } };

        dim.ValueChanged += delegate { UpdateShades(); };
        hardware.Scroll += delegate { QueueHardwareBrightness(); };
        hardwareDelay.Tick += async delegate {
            hardwareDelay.Stop();
            if (!applyingHardware && hardwarePending)
                await ApplyBrightness();
        };
        ConfigureTray();
        RestoreSelections();
        UpdateMethod();
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        FormClosed += delegate {
            SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            tray.Dispose();
            trayMenu.Dispose();
            trayPopup.Dispose();
            trayFont.Dispose();
            hardwareDelay.Dispose();
            desktopColor.Dispose();
            ClearShades();
        };
        if (!smokeTest)
            Shown += async delegate { await ReadHardwareBrightness(); };
        if (smokeTest)
            Shown += delegate {
                if (!hardwareControls.Visible || pictureControls.Visible) Environment.Exit(5);
                pictureMode.Checked = true;
                if (hardwareControls.Visible || !pictureControls.Visible) Environment.Exit(6);
                bothModes.Checked = true;
                if (!hardwareControls.Visible || !pictureControls.Visible) Environment.Exit(7);
                PerformLayout();
                layout.PerformLayout();
                foreach (Control preset in presets.Controls)
                {
                    var bounds = RectangleToClient(presets.RectangleToScreen(preset.Bounds));
                    if (!presets.ClientRectangle.Contains(preset.Bounds) || !ClientRectangle.Contains(bounds) || layout.Bounds.IntersectsWith(presets.Bounds)) Environment.Exit(8);
                }
                dim.Value = 45;
                var outsideSlider = dim.PointToScreen(new Point(dim.Width / 2, dim.Height + 12));
                int wheelPosition = (outsideSlider.X & 0xffff) | ((outsideSlider.Y & 0xffff) << 16);
                SendMessage(dim.Handle, 0x020A, new IntPtr(120 << 16), new IntPtr(wheelPosition));
                if (dim.Value != 45) Environment.Exit(9);
                if (shades.Count != Screen.AllScreens.Length || shades.Exists(s => !s.Visible || s.Opacity != 0.55))
                    Environment.Exit(2);
                dim.Value = 100;
                if (shades.Count != 0)
                    Environment.Exit(3);
                colorMode.Checked = true;
                dim.Value = 75;
                bool colorApplied = shades.Count == 0 && desktopColor.IsApplied;
                dim.Value = 125;
                if (!desktopColor.IsApplied || shades.Count != 0) Environment.Exit(13);
                dim.Value = 75;
                combinedMode.Checked = true;
                bool combinedApplied = shades.Count == Screen.AllScreens.Length && desktopColor.IsApplied;
                overlayMode.Checked = true;
                bool colorRestored = !desktopColor.IsApplied;
                hardwareMode.Checked = true;
                trayMode.SelectedIndex = 1;
                traySlider.Value = 30;
                traySlider.ApplyUserScroll();
                if (!bothModes.Checked || dim.Value != 30 || shades.Count == 0) Environment.Exit(10);
                ((ToolStripMenuItem)trayMenu.Items[0]).PerformClick();
                if (dim.Value != 100 || shades.Count != 0) Environment.Exit(11);
                if (!colorApplied || !combinedApplied || !colorRestored || shades.Count != 0)
                    Environment.ExitCode = 4;
                pictureMode.Checked = true;
                colorMode.Checked = true;
                trayMode.SelectedIndex = 1;
                restoringSelections = true;
                hardwareMode.Checked = true;
                overlayMode.Checked = true;
                trayMode.SelectedIndex = 0;
                RestoreSelections();
                if (!pictureMode.Checked || !colorMode.Checked || trayMode.SelectedIndex != 1)
                    Environment.ExitCode = 12;
                File.Delete(settingsPath);
                Close();
            };
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    void RestoreSelections()
    {
        if (settingsPath == null) return;
        restoringSelections = true;
        try
        {
            var values = File.ReadAllLines(settingsPath);
            if (values.Length != 3) return;
            pictureMode.Checked = values[0] == "picture";
            bothModes.Checked = values[0] == "both";
            hardwareMode.Checked = !pictureMode.Checked && !bothModes.Checked;
            colorMode.Checked = values[1] == "color";
            combinedMode.Checked = values[1] == "combined";
            overlayMode.Checked = !colorMode.Checked && !combinedMode.Checked;
            trayMode.SelectedIndex = values[2] == "picture" ? 1 : 0;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { restoringSelections = false; }
    }

    void SaveSelections()
    {
        if (settingsPath == null || restoringSelections) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            File.WriteAllLines(settingsPath, new[] {
                bothModes.Checked ? "both" : pictureMode.Checked ? "picture" : "hardware",
                combinedMode.Checked ? "combined" : colorMode.Checked ? "color" : "overlay",
                trayMode.SelectedIndex == 1 ? "picture" : "hardware"
            });
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    void ConfigureTray()
    {
        var renderer = new TrayRenderer();
        trayMenu.Renderer = renderer;
        trayPopup.Renderer = renderer;
        foreach (var popup in new ToolStripDropDown[] { trayMenu, trayPopup })
            popup.SizeChanged += delegate {
                if (popup.Width < 2 || popup.Height < 2) return;
                using (var outline = TrayRenderer.Rounded(popup.ClientRectangle, 15))
                    popup.Region = new Region(outline);
            };
        trayMenu.Font = trayFont;
        trayMenu.ShowImageMargin = false;
        trayMenu.Padding = new Padding(8);
        trayPopup.BackColor = SystemColors.Window;
        trayPopup.Padding = new Padding(16, 14, 16, 12);
        trayMode.Font = trayFont;
        traySlider.BackColor = trayPopup.BackColor;
        trayMode.SelectedIndex = 0;
        trayPopup.Items.Add(new ToolStripControlHost(trayMode));
        trayPopup.Items.Add(new ToolStripControlHost(traySlider));
        trayMode.SelectedIndexChanged += delegate { SyncTray(); SaveSelections(); };
        trayPopup.Opening += delegate { SyncTray(); };
        trayMenu.Items.Add("恢复原始画面", null, delegate { dim.Value = 100; });
        trayMenu.Items.Add("打开主窗口", null, delegate {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        });
        trayMenu.Items.Add("退出", null, delegate { Close(); });
        traySlider.Scroll += delegate {
            int value = traySlider.Value;
            if (trayMode.SelectedIndex == 0)
            {
                hardware.Value = value;
                QueueHardwareBrightness();
            }
            else
            {
                if (hardwareMode.Checked && value != 100)
                {
                    dim.Value = 100;
                    bothModes.Checked = true;
                }
                dim.Value = value;
            }
        };
        foreach (ToolStripItem item in trayMenu.Items)
        {
            if (item is ToolStripSeparator) continue;
            item.AutoSize = false;
            item.Size = new Size(248, 44);
            item.TextAlign = ContentAlignment.MiddleLeft;
            item.Padding = new Padding(16, 0, 16, 0);
        }
        tray.Icon = SystemIcons.Application;
        tray.Text = "屏幕亮度";
        tray.ContextMenuStrip = trayMenu;
        tray.MouseClick += delegate(object sender, MouseEventArgs args) {
            if (args.Button == MouseButtons.Left)
                trayPopup.Show(Cursor.Position, ToolStripDropDownDirection.AboveLeft);
        };
        tray.Visible = true;
        Resize += delegate { if (WindowState == FormWindowState.Minimized) Hide(); };
    }

    void SyncTray()
    {
        bool adjustHardware = trayMode.SelectedIndex == 0;
        traySlider.Minimum = adjustHardware ? hardware.Minimum : dim.Minimum;
        traySlider.Maximum = adjustHardware ? hardware.Maximum : dim.Maximum;
        traySlider.Value = adjustHardware ? hardware.Value : hardwareMode.Checked ? 100 : dim.Value;
    }

    async Task ReadHardwareBrightness()
    {
        List<int> levels;
        try { levels = await Task.Run(() => Brightness.Read()); }
        catch (Exception) { levels = new List<int>(); }
        if (IsDisposed || hardwareAdjusted) return;

        if (levels.Count == 0)
        {
            hardwareValue.Text = "当前值未知";
            status.Text = "未能读取当前硬件亮度，仍可拖动滑条尝试设置。";
            return;
        }

        int sum = 0;
        bool different = false;
        foreach (int level in levels)
        {
            sum += level;
            different |= level != levels[0];
        }
        hardware.Value = (int)Math.Round(sum / (double)levels.Count);
        hardwareValue.Text = different ? "各屏不同" : hardware.Value + "%";
        if (different)
            status.Text = "滑条显示已读取屏幕的平均值，拖动后统一设置。";
        SyncTray();
    }

    void QueueHardwareBrightness()
    {
        hardwareAdjusted = true;
        hardwarePending = true;
        hardwareValue.Text = hardware.Value + "%";
        status.Text = "等待应用…";
        SyncTray();
        hardwareDelay.Stop();
        hardwareDelay.Start();
    }

    void AddPreset(FlowLayoutPanel panel, string label, int value)
    {
        var button = new Button { Text = label, AutoSize = true };
        button.Click += delegate {
            if (hardwareMode.Checked && value > 0) bothModes.Checked = true;
            dim.Value = 100 - value;
        };
        panel.Controls.Add(button);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (key == Keys.Escape)
        {
            dim.Value = 100;
            return true;
        }
        return base.ProcessCmdKey(ref message, key);
    }

    void DisplayChanged(object sender, EventArgs args)
    {
        if (!IsHandleCreated) return;
        try { BeginInvoke((Action)delegate { ClearShades(); UpdateShades(); }); }
        catch (InvalidOperationException) { }
    }

    void ClearShades()
    {
        foreach (var shade in shades) shade.Dispose();
        shades.Clear();
    }

    void UpdateMethod()
    {
        methodDescription.Text = hardwareMode.Checked
            ? "直接调节显示器自身的亮度，可用范围由显示器决定。"
            : pictureMode.Checked
                ? "调整显示的画面。全屏色彩支持调暗和提亮。"
                : "同时使用硬件亮度和画面亮度，两项可以分别调节。";
        hardwareControls.Visible = !pictureMode.Checked;
        pictureControls.Visible = !hardwareMode.Checked;
        UpdateShades();
    }

    void UpdateShades()
    {
        int level = hardwareMode.Checked ? 100 : dim.Value;
        int amount = 100 - level;
        SyncTray();
        bool wantsColor = colorMode.Checked || combinedMode.Checked;
        dimLabel.Text = level == 100 ? "100% · 原始画面" : "画面亮度 " + level + "%";
        modeStatus.Text = combinedMode.Checked ? "两种效果叠加，滑条同时调节两者。"
            : colorMode.Checked ? "调整所有屏幕的颜色输出。超过 100% 可提亮画面。"
            : "在画面上加一层可点击穿透的暗层，只能调暗。";

        bool colorApplied = amount != 0 && wantsColor && desktopColor.TrySetBrightness(level);
        if (!colorApplied)
            desktopColor.Dispose();
        if (amount != 0 && wantsColor && !colorApplied)
            modeStatus.Text = amount > 0 ? "全屏色彩暂不可用，当前使用遮罩。" : "全屏色彩暂不可用，无法应用画面提亮。";

        if (amount <= 0 || (colorMode.Checked && colorApplied))
        {
            ClearShades();
            return;
        }

        if (shades.Count == 0)
            foreach (var screen in Screen.AllScreens)
            {
                var shade = new Shade(screen.Bounds) { Opacity = amount / 100.0 };
                shades.Add(shade);
                shade.Show();
            }
        foreach (var shade in shades) shade.Opacity = amount / 100.0;
    }

    async Task ApplyBrightness()
    {
        int value = hardware.Value;
        applyingHardware = true;
        hardwarePending = false;
        status.Text = "正在应用硬件亮度…";
        try
        {
            int changed = await Task.Run(() => Brightness.Apply(value));
            if (IsDisposed || hardwarePending) return;
            status.Text = changed == 0
                ? "未能调整硬件亮度。外接屏可检查显示器菜单中的 DDC/CI。"
                : string.Format("已向 {0} 台显示器应用 {1}% 硬件亮度。", changed, value);
        }
        catch (Exception)
        {
            if (!IsDisposed && !hardwarePending)
                status.Text = "应用硬件亮度时发生错误，请重试。";
        }
        finally
        {
            applyingHardware = false;
            if (!IsDisposed && hardwarePending && !hardwareDelay.Enabled)
                hardwareDelay.Start();
        }
    }
}

sealed class TrayRenderer : ToolStripRenderer
{
    internal static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static void Fill(Graphics graphics, Rectangle bounds, int radius, Color color)
    {
        using (var path = Rounded(bounds, radius))
        using (var brush = new SolidBrush(color))
            graphics.FillPath(brush, path);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        e.Graphics.Clear(SystemColors.Window);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Control strip = e.ToolStrip;
        var bounds = new Rectangle(0, 0, strip.Width - 1, strip.Height - 1);
        using (var outline = Rounded(bounds, 15))
        using (var pen = new Pen(SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(211, 220, 233)))
            e.Graphics.DrawPath(pen, outline);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = Rectangle.Inflate(new Rectangle(Point.Empty, e.Item.Size), -3, -3);
        Fill(e.Graphics, bounds, 9, SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(226, 237, 255));
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = SystemInformation.HighContrast && e.Item.Selected ? SystemColors.HighlightText : SystemColors.WindowText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using (var pen = new Pen(SystemColors.InactiveBorder))
            e.Graphics.DrawLine(pen, 12, e.Item.Height / 2, e.Item.Width - 12, e.Item.Height / 2);
    }
}

sealed class TrayModeSwitch : Control
{
    int selectedIndex;
    public event EventHandler SelectedIndexChanged;

    public TrayModeSwitch()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = true;
        AccessibleRole = AccessibleRole.PageTabList;
        Cursor = Cursors.Hand;
    }

    public int SelectedIndex
    {
        get { return selectedIndex; }
        set
        {
            if (selectedIndex == value) return;
            selectedIndex = value;
            Invalidate();
            var handler = SelectedIndexChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        bool highContrast = SystemInformation.HighContrast;
        TrayRenderer.Fill(e.Graphics, ClientRectangle, 14,
            highContrast ? SystemColors.Control : Color.FromArgb(236, 241, 248));
        int half = Width / 2;
        for (int index = 0; index < 2; index++)
        {
            var segment = new Rectangle(index * half + 4, 4, half - 8, Height - 8);
            bool selected = index == selectedIndex;
            if (selected)
                TrayRenderer.Fill(e.Graphics, segment, 11,
                    highContrast ? SystemColors.Highlight : Color.FromArgb(37, 99, 235));
            TextRenderer.DrawText(e.Graphics, index == 0 ? "硬件亮度" : "画面亮度", Font, segment,
                selected ? (highContrast ? SystemColors.HighlightText : Color.White) : SystemColors.WindowText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (selected && Focused)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(segment, -4, -4));
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        SelectedIndex = e.X < Width / 2 ? 0 : 1;
    }

    protected override bool IsInputKey(Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        return key == Keys.Left || key == Keys.Right || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
        {
            SelectedIndex = e.KeyCode == Keys.Left ? 0 : 1;
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

sealed class TraySlider : Control
{
    int value;
    int minimum;
    int maximum = 100;
    public event EventHandler Scroll;

    public TraySlider()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = true;
        AccessibleRole = AccessibleRole.Slider;
        Cursor = Cursors.Hand;
    }

    public int Minimum
    {
        get { return minimum; }
        set { minimum = value; Value = this.value; }
    }

    public int Maximum
    {
        get { return maximum; }
        set { maximum = value; Value = this.value; Invalidate(); }
    }

    public int Value
    {
        get { return value; }
        set { this.value = Math.Max(minimum, Math.Min(maximum, value)); Invalidate(); }
    }

    int Inset { get { return Math.Max(10, Height / 4); } }
    int TrackLength { get { return Math.Max(1, Width - 2 * Inset); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var graphics = e.Graphics;
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        bool highContrast = SystemInformation.HighContrast;
        Color track = highContrast ? SystemColors.GrayText : Color.FromArgb(218, 222, 230);
        Color accent = highContrast ? SystemColors.Highlight : Color.FromArgb(37, 99, 235);
        int center = Height / 2;
        float thumb = Inset + TrackLength * (Value - Minimum) / (float)(Maximum - Minimum);
        float diameter = Inset * 1.7F;
        using (var rail = new Pen(track, Math.Max(4, Height / 6)))
        using (var fill = new Pen(accent, rail.Width))
        using (var knob = new SolidBrush(accent))
        using (var rim = new Pen(BackColor, Math.Max(1, Height / 20)))
        {
            rail.StartCap = rail.EndCap = System.Drawing.Drawing2D.LineCap.Round;
            fill.StartCap = fill.EndCap = System.Drawing.Drawing2D.LineCap.Round;
            graphics.DrawLine(rail, Inset, center, Inset + TrackLength, center);
            if (Value > Minimum) graphics.DrawLine(fill, Inset, center, thumb, center);
            var circle = new RectangleF(thumb - diameter / 2, center - diameter / 2, diameter, diameter);
            graphics.FillEllipse(knob, circle);
            graphics.DrawEllipse(rim, circle);
        }
        if (Focused) ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(ClientRectangle, -2, -2));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        Capture = true;
        SetFromPointer(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture && e.Button == MouseButtons.Left) SetFromPointer(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Capture = false;
    }

    protected override bool IsInputKey(Keys keyData)
    {
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
            case Keys.Home: case Keys.End: return true;
            default: return base.IsInputKey(keyData);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Left: case Keys.Down: SetUserValue(Value - 1); break;
            case Keys.Right: case Keys.Up: SetUserValue(Value + 1); break;
            case Keys.Home: SetUserValue(Minimum); break;
            case Keys.End: SetUserValue(Maximum); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    void SetFromPointer(int x)
    {
        SetUserValue(Minimum + (int)Math.Round((x - Inset) * (Maximum - Minimum) / (double)TrackLength));
    }

    void SetUserValue(int requested)
    {
        int previous = Value;
        Value = requested;
        if (Value != previous) ApplyUserScroll();
    }

    internal void ApplyUserScroll()
    {
        var handler = Scroll;
        if (handler != null) handler(this, EventArgs.Empty);
    }
}

sealed class BrightnessSlider : TrackBar
{

    protected override void WndProc(ref Message message)
    {
        const int MouseWheel = 0x020A;
        if (message.Msg == MouseWheel)
        {
            long position = message.LParam.ToInt64();
            var pointer = PointToClient(new Point(unchecked((short)position), unchecked((short)(position >> 16))));
            if (!WheelTarget().Contains(pointer))
            {
                message.Result = IntPtr.Zero;
                return;
            }
        }
        base.WndProc(ref message);
    }

    Rectangle WheelTarget()
    {
        const int GetThumbRect = 0x0419, GetChannelRect = 0x041A;
        NativeRectangle thumb, channel;
        SendMessage(Handle, GetThumbRect, IntPtr.Zero, out thumb);
        SendMessage(Handle, GetChannelRect, IntPtr.Zero, out channel);
        var target = Rectangle.Union(thumb.Bounds, channel.Bounds);
        return Rectangle.Intersect(ClientRectangle, target);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRectangle
    {
        public int Left, Top, Right, Bottom;
        public Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr parameter, out NativeRectangle rectangle);
}

sealed class DesktopColor : IDisposable
{
    ColorEffect original;
    bool applied;
    bool initialized;

    public bool IsApplied { get { return applied; } }

    public bool TrySetBrightness(int level)
    {
        if (!initialized)
        {
            if (!MagInitialize()) return false;
            initialized = true;
            if (!MagGetFullscreenColorEffect(out original))
            {
                Dispose();
                return false;
            }
        }

        var adjusted = new ColorEffect { Values = (float[])original.Values.Clone() };
        float multiplier = level / 100F;
        // Scale the three output RGB columns, including any existing color offsets.
        for (int row = 0; row < 5; row++)
            for (int channel = 0; channel < 3; channel++)
                adjusted.Values[row * 5 + channel] *= multiplier;

        if (!MagSetFullscreenColorEffect(ref adjusted)) return false;
        applied = true;
        return true;
    }

    public void Dispose()
    {
        if (!initialized) return;
        if (applied) MagSetFullscreenColorEffect(ref original);
        MagUninitialize();
        applied = false;
        initialized = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ColorEffect
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)]
        public float[] Values;
    }

    [DllImport("Magnification.dll")] static extern bool MagInitialize();
    [DllImport("Magnification.dll")] static extern bool MagUninitialize();
    [DllImport("Magnification.dll")] static extern bool MagGetFullscreenColorEffect(out ColorEffect effect);
    [DllImport("Magnification.dll")] static extern bool MagSetFullscreenColorEffect(ref ColorEffect effect);
}

sealed class Shade : Form
{
    public Shade(Rectangle bounds)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = bounds;
        BackColor = Color.Black;
        ShowInTaskbar = false;
        TopMost = true;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            const int Transparent = 0x20, Layered = 0x80000, NoActivate = 0x08000000, ToolWindow = 0x80;
            var parameters = base.CreateParams;
            parameters.ExStyle |= Transparent | Layered | NoActivate | ToolWindow;
            return parameters;
        }
    }
}

static class Brightness
{
    internal static int Apply(int value)
    {
        int changed = ApplyWmi(value);
        VisitDdcBrightness((handle, min, current, max) => {
            if (SetMonitorBrightness(handle, Scale(min, max, value))) changed++;
        });
        return changed;
    }

    internal static List<int> Read()
    {
        var levels = new List<int>();
        try
        {
            using (var search = new ManagementObjectSearcher(@"root\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE"))
            using (var monitors = search.Get())
                foreach (ManagementObject monitor in monitors)
                    using (monitor)
                    {
                        object level = monitor["CurrentBrightness"];
                        if (level is byte && (byte)level <= 100) levels.Add((byte)level);
                    }
        }
        catch (ManagementException) { }
        catch (COMException) { }
        catch (UnauthorizedAccessException) { }

        VisitDdcBrightness((handle, min, current, max) => {
            if (max > min && current >= min && current <= max)
                levels.Add((int)Math.Round(100.0 * (current - min) / (max - min)));
        });
        return levels;
    }

    static void VisitDdcBrightness(Action<IntPtr, uint, uint, uint> visit)
    {
        foreach (var screen in Screen.AllScreens)
        {
            var bounds = screen.Bounds;
            IntPtr monitor = MonitorFromPoint(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2), 0);
            uint count;
            if (monitor == IntPtr.Zero || !GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out count) || count == 0)
                continue;
            var monitors = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, monitors)) continue;
            try
            {
                foreach (var physical in monitors)
                {
                    uint min, current, max;
                    if (GetMonitorBrightness(physical.Handle, out min, out current, out max)
                        && max >= min)
                        visit(physical.Handle, min, current, max);
                }
            }
            finally { DestroyPhysicalMonitors(count, monitors); }
        }
    }

    static uint Scale(uint minimum, uint maximum, int value)
    {
        return minimum + (uint)Math.Round((maximum - minimum) * (value / 100.0));
    }

    static int ApplyWmi(int value)
    {
        int changed = 0;
        try
        {
            using (var search = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE"))
            using (var monitors = search.Get())
                foreach (ManagementObject monitor in monitors)
                    using (monitor)
                    {
                        try
                        {
                            var result = monitor.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, (byte)value });
                            if (result is uint && (uint)result == 0) changed++;
                        }
                        catch (ManagementException) { }
                        catch (COMException) { }
                    }
        }
        catch (ManagementException) { }
        catch (COMException) { }
        catch (UnauthorizedAccessException) { }
        return changed;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PhysicalMonitor
    {
        public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
    [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PhysicalMonitor[] physical);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint count, [In] PhysicalMonitor[] physical);
    [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);
    [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr monitor, uint value);
}
