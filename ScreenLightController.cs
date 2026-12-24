using System;
using System.Drawing;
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
    readonly TrackBar dim = new BrightnessSlider { AutoSize = false, Minimum = 0, Maximum = 85, TickStyle = TickStyle.None, Dock = DockStyle.Fill };
    readonly TrackBar hardware = new BrightnessSlider { AutoSize = false, Minimum = 0, Maximum = 100, Value = 50, TickStyle = TickStyle.None, Dock = DockStyle.Fill, Height = 35 };
    readonly Timer hardwareDelay = new Timer { Interval = 350 };
    readonly Label hardwareValue = new Label { AutoSize = true, Text = "拖动以设置亮度" };
    bool applyingHardware;
    bool hardwarePending;
    readonly Label dimLabel = new Label { AutoSize = true };
    readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(440, 0), Text = "适用于支持硬件调节的屏幕。" };

    public Controller(bool smokeTest)
    {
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
            effect.CheckedChanged += delegate { if (effect.Checked) UpdateShades(); };
        pictureControls.Controls.Add(dimLabel);
        dim.Height = 35;
        dim.AccessibleName = "画面调暗强度";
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
            method.CheckedChanged += delegate { if (method.Checked) UpdateMethod(); };

        dim.ValueChanged += delegate { UpdateShades(); };
        hardware.Scroll += delegate {
            hardwarePending = true;
            hardwareValue.Text = hardware.Value + "%";
            status.Text = "等待应用…";
            hardwareDelay.Stop();
            hardwareDelay.Start();
        };
        hardwareDelay.Tick += async delegate {
            hardwareDelay.Stop();
            if (!applyingHardware && hardwarePending)
                await ApplyBrightness();
        };
        UpdateMethod();
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        FormClosed += delegate {
            SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            hardwareDelay.Dispose();
            desktopColor.Dispose();
            ClearShades();
        };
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
                dim.Value = 55;
                var outsideSlider = dim.PointToScreen(new Point(dim.Width / 2, dim.Height + 12));
                int wheelPosition = (outsideSlider.X & 0xffff) | ((outsideSlider.Y & 0xffff) << 16);
                SendMessage(dim.Handle, 0x020A, new IntPtr(120 << 16), new IntPtr(wheelPosition));
                if (dim.Value != 55) Environment.Exit(9);
                if (shades.Count != Screen.AllScreens.Length || shades.Exists(s => !s.Visible || s.Opacity != 0.55))
                    Environment.Exit(2);
                dim.Value = 0;
                if (shades.Count != 0)
                    Environment.Exit(3);
                colorMode.Checked = true;
                dim.Value = 25;
                bool colorApplied = shades.Count == 0 && desktopColor.IsApplied;
                combinedMode.Checked = true;
                bool combinedApplied = shades.Count == Screen.AllScreens.Length && desktopColor.IsApplied;
                overlayMode.Checked = true;
                bool colorRestored = !desktopColor.IsApplied;
                hardwareMode.Checked = true;
                if (!colorApplied || !combinedApplied || !colorRestored || shades.Count != 0)
                    Environment.ExitCode = 4;
                Close();
            };
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    void AddPreset(FlowLayoutPanel panel, string label, int value)
    {
        var button = new Button { Text = label, AutoSize = true };
        button.Click += delegate {
            if (hardwareMode.Checked && value > 0) bothModes.Checked = true;
            dim.Value = value;
        };
        panel.Controls.Add(button);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (key == Keys.Escape)
        {
            dim.Value = 0;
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
                ? "调整显示的画面。即使硬件亮度已到最低，也可以继续压暗。"
                : "同时使用硬件亮度和画面亮度，两项可以分别调节。";
        hardwareControls.Visible = !pictureMode.Checked;
        pictureControls.Visible = !hardwareMode.Checked;
        UpdateShades();
    }

    void UpdateShades()
    {
        int amount = hardwareMode.Checked ? 0 : dim.Value;
        bool wantsColor = colorMode.Checked || combinedMode.Checked;
        dimLabel.Text = amount == 0 ? "原始画面" : "调暗 " + amount + "%";
        modeStatus.Text = combinedMode.Checked ? "两种效果叠加，滑条同时调节两者。"
            : colorMode.Checked ? "通过 Windows 调整颜色输出，作用于所有屏幕。"
            : "在画面上加一层可点击穿透的暗层，只能调暗。";

        bool colorApplied = amount > 0 && wantsColor && desktopColor.TryDim(amount);
        if (!colorApplied)
            desktopColor.Dispose();
        if (amount > 0 && wantsColor && !colorApplied)
            modeStatus.Text = "全屏色彩暂不可用，当前使用遮罩。";

        if (amount == 0 || (colorMode.Checked && colorApplied))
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

    public bool TryDim(int amount)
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
        float multiplier = 1F - amount / 100F;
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
                        && max >= min && SetMonitorBrightness(physical.Handle, Scale(min, max, value)))
                        changed++;
                }
            }
            finally { DestroyPhysicalMonitors(count, monitors); }
        }
        return changed;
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









