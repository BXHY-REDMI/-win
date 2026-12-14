using System.Diagnostics;
using MagicControl.Models;
using MagicControl.Protocol;
using MagicControl.Services;

namespace MagicControl;

public sealed class MainForm : Form
{
    private const int WmInputDeviceChange = 0x00FE;
    private const int DeviceArrival = 1;
    private const int DeviceRemoval = 2;

    private readonly HidDeviceDiscoveryService _discovery = new();
    private readonly HidInputReportReader _inputReader = new();
    private readonly WindowsInputSettingsService _inputSettings = new();
    private readonly BluetoothBatteryService _batteryService = new();
    private readonly MagicMouseModeService _mouseModeService = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly ListView _deviceList = new();
    private readonly Label _status = new();
    private readonly Label _diagnosticStatus = new();
    private readonly Label _mouseDriverStatus = new();
    private readonly Label _trackpadDriverStatus = new();
    private readonly Label _batteryStatus = new();
    private readonly Label _deviceSummary = new();
    private readonly Button _refreshBatteryButton = new();
    private readonly Button _scanButton = new();
    private readonly Button _startDiagnosticsButton = new();
    private readonly Button _stopDiagnosticsButton = new();
    private readonly CheckBox _enableGestureActions = new();
    private readonly NumericUpDown _verticalScrollLines = new();
    private readonly NumericUpDown _horizontalScrollLines = new();
    private readonly NumericUpDown _pointerSpeed = new();
    private readonly CheckBox _swapMouseButtons = new();
    private readonly CheckBox _twoButtonClick = new();
    private readonly Button _applyMouseSettings = new();
    private readonly Button _mouseDriverGuideButton = new();
    private readonly Button _enableA1657Multitouch = new();
    private readonly Button _trackpadDriverButton = new();
    private readonly Button _openTouchpadSettings = new();
    private readonly Button _applyKeyboardLayout = new();
    private readonly Button _restoreKeyboardLayout = new();
    private readonly NotifyIcon _trayIcon = new();
    private readonly ToolStripMenuItem _startupMenuItem = new("登录 Windows 时启动");
    private readonly ToolStripMenuItem _minimizeMenuItem = new("关闭时最小化到托盘");
    private readonly System.Windows.Forms.Timer _deviceRefreshTimer = new() { Interval = 750 };
    private readonly System.Windows.Forms.Timer _batteryRefreshTimer = new() { Interval = 60000 };
    private bool _diagnosticsRunning;
    private bool _modeCommandRunning;
    private bool _scanRunning;
    private bool _batteryRefreshRunning;
    private long _diagnosticsSessionId;
    private HidDeviceInfo? _diagnosticsDevice;
    private HidDeviceInfo? _pendingReconnectDevice;
    private bool _allowClose;
    private bool _shutdownStarted;
    private string? _lastTouchText;
    private string? _lastGestureText;
    private readonly bool _startHidden;

    public MainForm(bool startHidden = false)
    {
        _startHidden = startHidden;
        Text = "Magic Control 妙控设备管理器";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 700);
        ClientSize = new Size(1180, 940);
        BackColor = Color.FromArgb(13, 17, 23);
        ForeColor = Color.FromArgb(238, 240, 244);
        Font = new Font("Microsoft YaHei UI", 9.5F);
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;

        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = BackColor,
            ColumnCount = 1,
            Padding = new Padding(24, 20, 24, 24),
            RowCount = 5
        };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 108));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 292));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 272));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 105));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = BackColor };
        var title = new Label
        {
            Text = "Magic Control",
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 21F, FontStyle.Bold),
            ForeColor = Color.FromArgb(247, 249, 252),
            Location = new Point(2, 0)
        };
        var subtitle = new Label
        {
            Text = "妙控设备管理器   ·   为 Windows 管理 Apple 妙控鼠标、妙控板和键盘",
            AutoSize = true,
            ForeColor = Color.FromArgb(154, 166, 184),
            Location = new Point(4, 42)
        };
        header.Controls.Add(title);
        header.Controls.Add(subtitle);

        _status.AutoSize = true;
        _status.ForeColor = Color.FromArgb(176, 189, 208);
        _status.Location = new Point(4, 76);
        _status.Text = "就绪。连接 Apple 妙控设备后，点击“扫描设备”。";
        header.Controls.Add(_status);

        ConfigureButton(_scanButton, "扫描设备", new Point(0, 0), 124);
        _scanButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _scanButton.Location = new Point(0, 8);
        _scanButton.Click += async (_, _) => await ScanDevicesAsync();
        header.Controls.Add(_scanButton);
        ConfigureButton(_startDiagnosticsButton, "开始诊断", new Point(0, 0), 108);
        _startDiagnosticsButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _startDiagnosticsButton.Location = new Point(0, 52);
        _startDiagnosticsButton.Click += async (_, _) => await StartDiagnosticsAsync();
        header.Controls.Add(_startDiagnosticsButton);
        ConfigureButton(_stopDiagnosticsButton, "停止诊断", new Point(0, 0), 108);
        _stopDiagnosticsButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _stopDiagnosticsButton.Location = new Point(0, 52);
        _stopDiagnosticsButton.Enabled = false;
        _stopDiagnosticsButton.BackColor = Color.FromArgb(75, 79, 88);
        header.Controls.Add(_stopDiagnosticsButton);
        _enableGestureActions.Text = "启用手势操作";
        _enableGestureActions.AutoSize = true;
        _enableGestureActions.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _enableGestureActions.Location = new Point(0, 61);
        _enableGestureActions.Checked = _settings.EnableGestureActions;
        _enableGestureActions.ForeColor = Color.FromArgb(210, 218, 230);
        _enableGestureActions.CheckedChanged += (_, _) =>
        {
            _settings.EnableGestureActions = _enableGestureActions.Checked;
            try { _settings.Save(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"保存手势设置失败：{ex.Message}", "设置保存失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        var gestureTip = new ToolTip();
        gestureTip.SetToolTip(_enableGestureActions,
            "开启后：单指滑动切换虚拟桌面或显示任务视图；双指移动滚动页面；捏合通过 Ctrl+滚轮缩放。需设备提供可识别的触控报告。");
        header.Controls.Add(_enableGestureActions);
        header.Resize += (_, _) =>
        {
            _scanButton.Left = header.ClientSize.Width - _scanButton.Width;
            _stopDiagnosticsButton.Left = header.ClientSize.Width - _stopDiagnosticsButton.Width;
            _startDiagnosticsButton.Left = _stopDiagnosticsButton.Left - _startDiagnosticsButton.Width - 8;
            _enableGestureActions.Left = _startDiagnosticsButton.Left - _enableGestureActions.Width - 18;
        };
        
        var deviceCard = CreateCard("已连接设备", "选择妙控鼠标或触控板集合后，可开始实时输入诊断。键盘集合为保护输入安全不会打开。", 292);
        deviceCard.Dock = DockStyle.Fill;
        _deviceSummary.Text = "扫描后显示设备型号、连接方式和 HID 能力";
        _deviceSummary.AutoSize = true;
        _deviceSummary.ForeColor = Color.FromArgb(158, 171, 190);
        _deviceSummary.Location = new Point(20, 56);
        deviceCard.Controls.Add(_deviceSummary);
        _deviceList.Location = new Point(16, 82);
        _deviceList.Size = new Size(1080, 190);
        _deviceList.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _deviceList.View = View.Details;
        _deviceList.FullRowSelect = true;
        _deviceList.GridLines = true;
        _deviceList.MultiSelect = false;
        _deviceList.BackColor = Color.FromArgb(17, 23, 32);
        _deviceList.ForeColor = Color.FromArgb(229, 235, 244);
        _deviceList.Columns.Add("设备型号", 250);
        _deviceList.Columns.Add("HID 集合", 180);
        _deviceList.Columns.Add("VID:PID", 100);
        _deviceList.Columns.Add("HID 用途", 170);
        _deviceList.Columns.Add("报告长度（输入/输出/特性）", 260);
        _deviceList.SelectedIndexChanged += (_, _) => UpdateDiagnosticButtons();
        deviceCard.Controls.Add(_deviceList);

        var featuresRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = BackColor,
            Margin = new Padding(0, 12, 0, 12)
        };
        featuresRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        featuresRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var mouseGroup = CreateGroup("妙控鼠标", new Point(0, 0), new Size(1, 1));
        mouseGroup.Dock = DockStyle.Fill;
        mouseGroup.Margin = new Padding(0, 0, 8, 0);
        _mouseDriverStatus.AutoSize = true;
        _mouseDriverStatus.Location = new Point(16, 28);
        _mouseDriverStatus.MaximumSize = new Size(480, 0);
        mouseGroup.Controls.Add(_mouseDriverStatus);

        AddLabel(mouseGroup, "垂直滚动行数", new Point(16, 66));
        ConfigureNumeric(_verticalScrollLines, new Point(160, 62), 0, 100);
        _verticalScrollLines.Value = Math.Clamp(_inputSettings.VerticalScrollLines, 0, 100);
        mouseGroup.Controls.Add(_verticalScrollLines);
        AddLabel(mouseGroup, "水平滚动字符", new Point(260, 66));
        ConfigureNumeric(_horizontalScrollLines, new Point(390, 62), 0, 100);
        _horizontalScrollLines.Value = Math.Clamp(_inputSettings.HorizontalScrollCharacters, 0, 100);
        mouseGroup.Controls.Add(_horizontalScrollLines);

        _twoButtonClick.Text = "启用 Apple 双指辅助点按（需 Boot Camp 驱动）";
        _twoButtonClick.AutoSize = true;
        _twoButtonClick.Location = new Point(16, 104);
        _twoButtonClick.Checked = _inputSettings.IsAppleTwoButtonClickEnabled;
        _twoButtonClick.Enabled = _inputSettings.IsAppleWirelessMouseDriverInstalled;
        mouseGroup.Controls.Add(_twoButtonClick);
        ConfigureButton(_applyMouseSettings, "应用鼠标设置", new Point(330, 100), 150);
        mouseGroup.Controls.Add(_applyMouseSettings);
        _applyMouseSettings.Click += (_, _) => ApplyMouseSettings();
        AddLabel(mouseGroup, "指针速度", new Point(16, 140));
        ConfigureNumeric(_pointerSpeed, new Point(160, 136), 1, 20);
        _pointerSpeed.Value = Math.Clamp(_inputSettings.PointerSpeed, 1, 20);
        mouseGroup.Controls.Add(_pointerSpeed);
        _swapMouseButtons.Text = "交换左右键（影响所有鼠标）";
        _swapMouseButtons.AutoSize = true;
        _swapMouseButtons.Location = new Point(260, 140);
        _swapMouseButtons.Checked = _inputSettings.AreMouseButtonsSwapped;
        mouseGroup.Controls.Add(_swapMouseButtons);
        ConfigureButton(_mouseDriverGuideButton, "打开 Windows 鼠标设置", new Point(16, 172), 190);
        mouseGroup.Controls.Add(_mouseDriverGuideButton);
        _mouseDriverGuideButton.Click += (_, _) => OpenExternal("ms-settings:mouse");
        ConfigureButton(_enableA1657Multitouch, "尝试启用 A1657 多点触控", new Point(216, 172), 260);
        _enableA1657Multitouch.BackColor = Color.FromArgb(78, 91, 115);
        mouseGroup.Controls.Add(_enableA1657Multitouch);
        _enableA1657Multitouch.Click += async (_, _) => await EnableA1657MultitouchAsync();
        var modeTip = new ToolTip();
        modeTip.SetToolTip(_enableA1657Multitouch,
            "仅向唯一匹配的 A1657 蓝牙 HID 集合发送已记录的 F1 02 01 特性报告。不会安装驱动；Windows 接受命令也不代表触控数据已可用。");

        var trackpadGroup = CreateGroup("妙控板", new Point(0, 0), new Size(1, 1));
        trackpadGroup.Dock = DockStyle.Fill;
        trackpadGroup.Margin = new Padding(8, 0, 0, 0);
        _trackpadDriverStatus.AutoSize = true;
        _trackpadDriverStatus.Location = new Point(16, 28);
        _trackpadDriverStatus.MaximumSize = new Size(480, 0);
        trackpadGroup.Controls.Add(_trackpadDriverStatus);
        ConfigureButton(_openTouchpadSettings, "配置 Windows 触控板手势", new Point(16, 100), 220);
        trackpadGroup.Controls.Add(_openTouchpadSettings);
        _openTouchpadSettings.Click += (_, _) => WindowsInputSettingsService.OpenTouchpadSettings();
        ConfigureButton(_trackpadDriverButton, "安装已签名触控板驱动", new Point(250, 100), 220);
        trackpadGroup.Controls.Add(_trackpadDriverButton);
        _trackpadDriverButton.Click += async (_, _) => await InstallTrackpadDriverAsync();
        featuresRow.Controls.Add(mouseGroup, 0, 0);
        featuresRow.Controls.Add(trackpadGroup, 1, 0);

        var lowerRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = BackColor,
            Margin = new Padding(0, 0, 0, 12)
        };
        lowerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        lowerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var keyboardGroup = CreateGroup("妙控键盘", new Point(0, 0), new Size(1, 1));
        keyboardGroup.Dock = DockStyle.Fill;
        keyboardGroup.Margin = new Padding(0, 0, 8, 0);
        AddLabel(keyboardGroup, "交换 Command / Option 与 Win / Alt 修饰键行为。", new Point(16, 36));
        AddLabel(keyboardGroup, "Windows 全局设置，会影响本机所有键盘；需注销或重启。", new Point(16, 62));
        ConfigureButton(_applyKeyboardLayout, "应用 Apple 键盘布局", new Point(16, 102), 220);
        ConfigureButton(_restoreKeyboardLayout, "恢复更改前的布局", new Point(250, 102), 220);
        keyboardGroup.Controls.Add(_applyKeyboardLayout);
        keyboardGroup.Controls.Add(_restoreKeyboardLayout);
        _applyKeyboardLayout.Click += async (_, _) => await ApplyKeyboardLayoutAsync();
        _restoreKeyboardLayout.Click += async (_, _) => await RestoreKeyboardLayoutAsync();

        var batteryGroup = CreateGroup("电池状态", new Point(0, 0), new Size(1, 1));
        batteryGroup.Dock = DockStyle.Fill;
        batteryGroup.Margin = new Padding(8, 0, 0, 0);
        _batteryStatus.AutoSize = true;
        _batteryStatus.MaximumSize = new Size(480, 0);
        _batteryStatus.Location = new Point(16, 40);
        _batteryStatus.Text = "正在读取 Windows 提供的电池信息…";
        batteryGroup.Controls.Add(_batteryStatus);
        ConfigureButton(_refreshBatteryButton, "刷新电量", new Point(16, 105), 128);
        batteryGroup.Controls.Add(_refreshBatteryButton);
        _refreshBatteryButton.Click += async (_, _) => await RefreshBatteryStatusAsync();
        lowerRow.Controls.Add(keyboardGroup, 0, 0);
        lowerRow.Controls.Add(batteryGroup, 1, 0);

        _diagnosticStatus.AutoSize = true;
        _diagnosticStatus.ForeColor = Color.FromArgb(170, 190, 210);
        _diagnosticStatus.Location = new Point(18, 48);
        _diagnosticStatus.Text = "诊断未启动。选择鼠标或触控板集合后即可开始。";
        var diagnosticsCard = CreateCard("实时诊断", "触控帧、识别手势和断连恢复状态", 92);
        diagnosticsCard.Dock = DockStyle.Fill;
        diagnosticsCard.Controls.Add(_diagnosticStatus);

        page.Controls.Add(header, 0, 0);
        page.Controls.Add(deviceCard, 0, 1);
        page.Controls.Add(featuresRow, 0, 2);
        page.Controls.Add(lowerRow, 0, 3);
        page.Controls.Add(diagnosticsCard, 0, 4);
        Controls.Add(page);

        InitializeTrayIcon();
        RefreshFeatureStatus();
        _inputReader.ReportRead += InputReader_ReportRead;
        _inputReader.ReadError += InputReader_ReadError;
        _inputReader.TouchFrameReceived += InputReader_TouchFrameReceived;
        _inputReader.GestureRecognized += InputReader_GestureRecognized;
        _deviceRefreshTimer.Tick += async (_, _) =>
        {
            _deviceRefreshTimer.Stop();
            if (!_shutdownStarted && !_scanRunning)
            {
                _status.Text = "检测到设备连接变化，正在刷新列表…";
                await ScanDevicesAsync(deviceChange: true);
            }
            else if (!_shutdownStarted && _scanRunning)
            {
                _deviceRefreshTimer.Start();
            }
        };
        _batteryRefreshTimer.Tick += async (_, _) => await RefreshBatteryStatusAsync();
        _batteryRefreshTimer.Start();
        FormClosing += MainForm_FormClosing;
        Shown += async (_, _) =>
        {
            if (_startHidden)
                HideToTray();
            await ScanDevicesAsync();
            await RefreshBatteryStatusAsync();
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var failures = RawInputDeviceNotifications.Register(Handle);
        if (failures.Count > 0)
            _status.Text = "部分设备自动通知注册失败：" + string.Join("，", failures);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmInputDeviceChange &&
            (m.WParam.ToInt32() == DeviceArrival || m.WParam.ToInt32() == DeviceRemoval))
        {
            if (_diagnosticsDevice is not null)
                _pendingReconnectDevice = _diagnosticsDevice;
            _deviceRefreshTimer.Stop();
            _deviceRefreshTimer.Start();
        }

        base.WndProc(ref m);
    }

    private void InitializeTrayIcon()
    {
        _startupMenuItem.Checked = StartupManager.IsEnabled();
        _startupMenuItem.CheckOnClick = true;
        _startupMenuItem.CheckedChanged += (_, _) =>
        {
            try
            {
                StartupManager.SetEnabled(_startupMenuItem.Checked);
                _settings.StartWithWindows = _startupMenuItem.Checked;
                _settings.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"启动设置失败：{ex.Message}", "启动设置失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                _startupMenuItem.Checked = StartupManager.IsEnabled();
            }
        };

        _minimizeMenuItem.Checked = _settings.MinimizeToTrayOnClose;
        _minimizeMenuItem.CheckOnClick = true;
        _minimizeMenuItem.CheckedChanged += (_, _) =>
        {
            _settings.MinimizeToTrayOnClose = _minimizeMenuItem.Checked;
            _settings.Save();
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开妙控设备管理器", null, (_, _) => RestoreFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_startupMenuItem);
        menu.Items.Add(_minimizeMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, async (_, _) => await ExitApplicationAsync());

        _trayIcon.Icon = SystemIcons.Application;
        _trayIcon.Text = "妙控设备管理器";
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.Visible = true;
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
    }

    private static Panel CreateCard(string title, string description, int height)
    {
        var card = new Panel
        {
            Height = height,
            BackColor = Color.FromArgb(22, 28, 38),
            Margin = new Padding(0, 0, 0, 12),
            Padding = new Padding(16)
        };
        card.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold),
            ForeColor = Color.FromArgb(240, 244, 250),
            Location = new Point(16, 12)
        });
        card.Controls.Add(new Label
        {
            Text = description,
            AutoSize = true,
            ForeColor = Color.FromArgb(150, 164, 184),
            Location = new Point(18, 37)
        });
        return card;
    }

    private static GroupBox CreateGroup(string title, Point location, Size size)
    {
        return new GroupBox
        {
            Text = title,
            Location = location,
            Size = size,
            ForeColor = Color.FromArgb(220, 226, 236),
            BackColor = Color.FromArgb(22, 28, 38),
            Anchor = AnchorStyles.Top | AnchorStyles.Left
        };
    }

    private static void AddLabel(Control parent, string text, Point location)
    {
        parent.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = Color.FromArgb(180, 188, 200),
            Location = location
        });
    }

    private static void ConfigureNumeric(NumericUpDown control, Point location, int minimum, int maximum)
    {
        control.Location = location;
        control.Size = new Size(76, 26);
        control.Minimum = minimum;
        control.Maximum = maximum;
    }

    private static void ConfigureButton(Button button, string text, Point location, int width)
    {
        button.Text = text;
        button.Location = location;
        button.Size = new Size(width, 34);
        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = Color.FromArgb(48, 104, 190);
        button.ForeColor = Color.White;
        button.FlatAppearance.BorderSize = 0;
    }

    private void RefreshFeatureStatus()
    {
        var mouseDriver = _inputSettings.IsAppleWirelessMouseDriverInstalled;
        _mouseDriverStatus.Text = mouseDriver
            ? "已检测到 Apple 鼠标驱动。下方设置作用于所有鼠标；A1657 手势需真实触控帧验证。"
            : "可调整 Windows 全局鼠标设置；A1657 手势需 Windows 提供真实触控帧后验证。";
        _twoButtonClick.Enabled = mouseDriver;

        var ptp = _inputSettings.IsPrecisionTouchpadEnabled;
        _trackpadDriverStatus.Text = ptp
            ? "本机已启用 Windows 精确式触控板。若妙控板使用兼容的 PTP 驱动，可在下方配置 Windows 原生多指手势。"
            : "本机尚未启用 Windows 精确式触控板。使用原生多指手势需要兼容且已签名的妙控板 PTP 驱动。";
        _restoreKeyboardLayout.Enabled = AppleKeyboardLayoutService.IsAppleLayoutBackupAvailable;
    }

    private async Task EnableA1657MultitouchAsync()
    {
        var devices = _deviceList.Items.Cast<ListViewItem>()
            .Select(item => item.Tag)
            .OfType<HidDeviceInfo>()
            .ToArray();

        if (devices.Count(device => MagicMouseModeService.TryBuildA1657MultitouchEnableReport(device, out _)) != 1)
        {
            MessageBox.Show(this,
                "需要且只能有一个符合条件的 A1657 蓝牙特性集合（特性报告长度为 3 字节）。没有发送任何命令。",
                "A1657 多点触控不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var answer = MessageBox.Show(this,
            "是否向唯一匹配的 A1657 蓝牙 HID 集合发送已记录的 F1 02 01 特性报告？这是一次性设备命令，不会安装或替换驱动。Windows 接受命令不代表模式已切换；还需实际观察到报告 ID 为 0x12 的触控数据。是否继续？",
            "启用 A1657 多点触控", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes)
            return;

        _modeCommandRunning = true;
        UpdateDiagnosticButtons();
        _status.Text = "正在发送 A1657 一次性多点触控命令…";
        try
        {
            var result = await _mouseModeService.EnableA1657MultitouchAsync(devices);
            _status.Text = result.Message;
            var detail = result.WasAccepted
                ? result.Message + Environment.NewLine + Environment.NewLine +
                  "下一步：选择 A1657 鼠标集合并开始输入诊断。只有实际解析到 0x12 触控报告，才表示触控数据可用。"
                : result.Message + (result.NativeErrorCode is int code
                    ? Environment.NewLine + $"Windows 错误码：{code}。"
                    : string.Empty);

            MessageBox.Show(this, detail,
                result.WasAccepted ? "Windows HID 已接受 A1657 命令" : "尚未确认 A1657 多点触控状态",
                MessageBoxButtons.OK,
                result.WasAccepted ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            _status.Text = "A1657 多点触控命令失败。";
            MessageBox.Show(this, $"A1657 多点触控命令失败：{ex.Message}", "命令发送失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _modeCommandRunning = false;
            UpdateDiagnosticButtons();
        }
    }

    private void ApplyMouseSettings()
    {
        try
        {
            _inputSettings.SetVerticalScrollLines((int)_verticalScrollLines.Value);
            _inputSettings.SetHorizontalScrollCharacters((int)_horizontalScrollLines.Value);
            _inputSettings.SetPointerSpeed((int)_pointerSpeed.Value);
            _inputSettings.SetMouseButtonsSwapped(_swapMouseButtons.Checked);
            if (_inputSettings.IsAppleWirelessMouseDriverInstalled)
                _inputSettings.SetAppleTwoButtonClick(_twoButtonClick.Checked);

            MessageBox.Show(this,
                "鼠标设置已更新。Windows 滚动速度、指针速度和左右键顺序会影响本机所有鼠标。Apple 双指辅助点按仅在检测到 Boot Camp 驱动偏好设置时写入。A1657 手势仍需观察到真实 0x12 触控报告才能确认。",
                "鼠标设置已应用", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"无法应用鼠标设置：{ex.Message}", "应用鼠标设置失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task ApplyKeyboardLayoutAsync()
    {
        var answer = MessageBox.Show(this,
            "此设置修改整台电脑的 Windows 扫描码映射，不只影响妙控键盘。它会交换所有键盘上的 Windows 与 Alt 修饰键，并需注销或重启后生效。原有映射会先备份以便恢复。是否继续？",
            "应用系统级 Apple 键盘布局", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes)
            return;

        try
        {
            using var worker = AppleKeyboardLayoutService.StartElevatedWorker("--apply-apple-keymap");
            await worker.WaitForExitAsync();
            if (worker.ExitCode != 0)
                throw new InvalidOperationException("Windows 拒绝了键盘布局更改。原有映射备份仍保留，可稍后恢复。");
            MessageBox.Show(this, "Apple 修饰键布局已应用。请注销或重启 Windows 后生效。",
                "键盘布局", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user cancelled the UAC prompt.
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"键盘映射失败：{ex.Message}", "键盘设置失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task RestoreKeyboardLayoutAsync()
    {
        if (MessageBox.Show(this,
            "是否恢复 Magic Control 修改前保存的键盘映射？恢复操作同样影响本机所有键盘，并需注销或重启后生效。",
            "恢复键盘布局", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        try
        {
            using var worker = AppleKeyboardLayoutService.StartElevatedWorker("--restore-apple-keymap");
            await worker.WaitForExitAsync();
            if (worker.ExitCode != 0)
                throw new InvalidOperationException("Windows 无法恢复已保存的键盘映射。");
            MessageBox.Show(this, "已恢复之前的键盘映射。请注销或重启 Windows 后生效。",
                "键盘布局", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user cancelled the UAC prompt.
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"恢复键盘映射失败：{ex.Message}", "恢复失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void OpenExternal(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法打开页面：{ex.Message}", "打开页面失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
        _trayIcon.Visible = true;
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private async Task ExitApplicationAsync()
    {
        if (_allowClose)
            return;

        _shutdownStarted = true;
        Enabled = false;
        _deviceRefreshTimer.Stop();
        _batteryRefreshTimer.Stop();
        await _inputReader.DisposeAsync();
        _allowClose = true;
        _trayIcon.Visible = false;
        Close();
    }

    private async Task ScanDevicesAsync(bool deviceChange = false)
    {
        if (_scanRunning || _shutdownStarted)
            return;

        if (!deviceChange)
        {
            _diagnosticsDevice = null;
            _pendingReconnectDevice = null;
        }
        var deviceToRecover = deviceChange ? _pendingReconnectDevice : null;

        _scanRunning = true;
        _scanButton.Enabled = false;
        _startDiagnosticsButton.Enabled = false;
        _status.Text = "正在扫描 Windows HID 设备…";

        try
        {
            Interlocked.Exchange(ref _diagnosticsSessionId, 0);
            await _inputReader.StopAsync();
            _diagnosticsRunning = false;
            _stopDiagnosticsButton.Enabled = false;
            var devices = await Task.Run(_discovery.ScanAppleDevices);
            _deviceList.BeginUpdate();
            _deviceList.Items.Clear();
            foreach (var device in devices)
                AddDevice(device);
            _deviceList.EndUpdate();
            _deviceSummary.Text = devices.Count == 0
                ? "未发现设备 · 请确认蓝牙已开启、设备已配对且电量充足，然后重新扫描。"
                : $"发现 {devices.Count} 个 HID 集合 · 同一设备可能显示多个接口；选择鼠标或触控板集合查看输入诊断。";

            if (deviceToRecover is not null)
                await TryRecoverDiagnosticsAsync(deviceToRecover, devices);

            _status.Text = devices.Count == 0
                ? "扫描完成：未发现 Apple 妙控设备。"
                : $"扫描完成：发现 {devices.Count} 个 Apple HID 集合。";
            if (deviceToRecover is null)
                _diagnosticStatus.Text = "诊断未启动。选择鼠标或触控板集合后即可开始。";
            RefreshFeatureStatus();
        }
        catch (Exception ex)
        {
            _status.Text = $"扫描设备失败：{ex.Message}";
        }
        finally
        {
            _scanRunning = false;
            _scanButton.Enabled = true;
            UpdateDiagnosticButtons();
        }
    }

    private async Task InstallTrackpadDriverAsync()
    {
        var hasTrackpad = _deviceList.Items.Cast<ListViewItem>()
            .Select(item => item.Tag)
            .OfType<HidDeviceInfo>()
            .Any(device => device.UsagePage == 0x0D && device.Usage == 0x05);

        var prompt = hasTrackpad
            ? "已发现妙控板。程序将从上游下载 Windows 11 AMD64 微软签名的精确式触控板驱动，验证目录签名后，再由 Windows 请求管理员授权安装。\n\n如已安装 Magic Utilities、Trackpad++ 或旧版 Apple 触控板驱动，请先处理冲突。此 GPL-2.0 驱动由上游直接下载，不包含在本程序中。是否继续？"
            : "目前未发现妙控板集合。仍可下载 Windows 11 AMD64 微软签名的精确式触控板驱动；它只会绑定到受支持的硬件。安装前会验证目录签名并请求管理员授权。如已安装 Magic Utilities、Trackpad++ 或旧版 Apple 触控板驱动，请先处理冲突。是否继续？";

        if (MessageBox.Show(this, prompt, "安装已签名的妙控板驱动",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        _trackpadDriverButton.Enabled = false;
        try
        {
            var progress = new Progress<string>(message => _trackpadDriverStatus.Text = message);
            var installer = new TrackpadDriverInstaller();
            var prepared = await installer.DownloadAndPrepareAsync(progress);

            _trackpadDriverStatus.Text = $"驱动 {prepared.Version} 已通过签名验证，正在请求管理员授权…";
            using var worker = TrackpadDriverInstaller.StartElevatedInstall(prepared.InfPath);
            await worker.WaitForExitAsync();

            if (worker.ExitCode != 0 && worker.ExitCode != 3010)
                throw new InvalidOperationException($"Windows PnPUtil 安装失败，退出代码 {worker.ExitCode}。");

            _trackpadDriverStatus.Text = worker.ExitCode == 3010
                ? "驱动已安装。Windows 要求重启以完成启用。"
                : "已安装签名驱动。如手势尚未启用，请重新连接妙控板。";

            MessageBox.Show(this,
                worker.ExitCode == 3010
                    ? "已安装签名妙控板驱动。请重启 Windows 完成启用。"
                    : "已安装签名妙控板驱动。请重新连接设备，再到 Windows 设置中配置手势。",
                "妙控板驱动已安装", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            _trackpadDriverStatus.Text = "你在 Windows 管理员授权提示中取消了驱动安装。";
        }
        catch (Exception ex)
        {
            _trackpadDriverStatus.Text = $"驱动安装失败：{ex.Message}";
            MessageBox.Show(this, $"触控板驱动安装失败：{ex.Message}", "驱动安装失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _trackpadDriverButton.Enabled = true;
        }
    }

    private async Task RefreshBatteryStatusAsync()
    {
        if (_shutdownStarted || _batteryRefreshRunning)
            return;

        _batteryRefreshRunning = true;
        _refreshBatteryButton.Enabled = false;
        try
        {
            var batteries = (await Task.Run(_batteryService.ReadAppleDeviceBatteries)).ToList();
            var hidDevices = _deviceList.Items.Cast<ListViewItem>()
                .Select(item => item.Tag)
                .OfType<HidDeviceInfo>()
                .ToArray();

            var mouse2Battery = await _batteryService.TryReadMagicMouse2BatteryAsync(hidDevices);
            if (mouse2Battery is not null)
                batteries.Add(mouse2Battery);

            var mouse2024Battery = await _batteryService.TryReadMagicMouse2024BatteryAsync(hidDevices);
            if (mouse2024Battery is not null)
                batteries.Add(mouse2024Battery);

            _batteryStatus.Text = batteries.Count == 0
                ? "Windows 未提供可用电量。A1657 和 USB‑C 妙控鼠标读取仍属实验性；未确认型号不会显示估算值。"
                : string.Join(Environment.NewLine, batteries
                    .GroupBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase)
                    .Select(x => $"{LocalizeBatteryDeviceName(x.First().DeviceName)}：{x.First().Percentage}%"));
        }
        catch (Exception ex)
        {
            _batteryStatus.Text = $"电池状态暂不可用：{ex.Message}";
        }
        finally
        {
            _batteryRefreshRunning = false;
            _refreshBatteryButton.Enabled = true;
        }
    }

    private async Task StartDiagnosticsAsync()
    {
        if (_deviceList.SelectedItems.Count == 0 ||
            _deviceList.SelectedItems[0].Tag is not HidDeviceInfo device)
            return;

        _startDiagnosticsButton.Enabled = false;
        _scanButton.Enabled = false;
        _diagnosticStatus.Text = "正在打开所选 HID 集合…";

        try
        {
            _lastTouchText = null;
            _lastGestureText = null;
            await _inputReader.StartAsync(device);
            Interlocked.Exchange(ref _diagnosticsSessionId, _inputReader.SessionId);
            _diagnosticsDevice = device;
            _pendingReconnectDevice = null;
            _diagnosticsRunning = true;
            _diagnosticStatus.Text = MagicMouseTouchProcessor.IsSupportedDevice(device)
                ? _inputReader.IsUsingFilterCapture
                    ? "A1657 触控解析已启动（筛选驱动采集路径），等待 0x12 报告。"
                    : "A1657 触控解析已启动（直接 HID 读取），等待 0x12 报告；签名筛选驱动不可用。"
                : "输入诊断运行中：只统计报告长度并立即丢弃原始数据。";
            _stopDiagnosticsButton.Enabled = true;
        }
        catch (Exception ex)
        {
            _diagnosticsRunning = false;
            _diagnosticsDevice = null;
            _pendingReconnectDevice = null;
            Interlocked.Exchange(ref _diagnosticsSessionId, 0);
            _diagnosticStatus.Text = $"无法启动输入诊断：{ex.Message}";
            _stopDiagnosticsButton.Enabled = false;
        }
        finally
        {
            _scanButton.Enabled = true;
            UpdateDiagnosticButtons();
        }
    }

    private async Task StopDiagnosticsAsync()
    {
        _stopDiagnosticsButton.Enabled = false;
        _diagnosticStatus.Text = "正在停止输入诊断…";
        Interlocked.Exchange(ref _diagnosticsSessionId, 0);
        await _inputReader.StopAsync();
        _diagnosticsRunning = false;
        _diagnosticsDevice = null;
        _pendingReconnectDevice = null;
        _diagnosticStatus.Text = "输入诊断已停止。原始报告未保存。";
        UpdateDiagnosticButtons();
    }

    private async Task TryRecoverDiagnosticsAsync(
        HidDeviceInfo previousDevice,
        IReadOnlyList<HidDeviceInfo> presentDevices)
    {
        var replacement = HidDeviceRecoveryMatcher.FindUniqueMatch(previousDevice, presentDevices);
        if (replacement is null)
        {
            _diagnosticsDevice = previousDevice;
            _pendingReconnectDevice = previousDevice;
            _stopDiagnosticsButton.Enabled = true;
            _diagnosticStatus.Text = "所选设备已断开或匹配不唯一。正在等待原 HID 集合重新出现。";
            return;
        }

        try
        {
            await _inputReader.StartAsync(replacement);
            Interlocked.Exchange(ref _diagnosticsSessionId, _inputReader.SessionId);
            _diagnosticsDevice = replacement;
            _pendingReconnectDevice = null;
            _diagnosticsRunning = true;
            var item = _deviceList.Items.Cast<ListViewItem>()
                .FirstOrDefault(candidate => ReferenceEquals(candidate.Tag, replacement));
            if (item is not null)
            {
                item.Selected = true;
                item.Focused = true;
            }
            _diagnosticStatus.Text = MagicMouseTouchProcessor.IsSupportedDevice(replacement)
                ? _inputReader.IsUsingFilterCapture
                    ? "A1657 已重新连接，触控诊断已恢复，等待 0x12 报告。"
                    : "A1657 已重新连接，直接 HID 诊断已恢复，等待 0x12 报告。"
                : "已重新打开唯一匹配的原 HID 集合，输入诊断已恢复。";
            _stopDiagnosticsButton.Enabled = true;
        }
        catch (Exception ex)
        {
            _diagnosticsDevice = previousDevice;
            _pendingReconnectDevice = previousDevice;
            _diagnosticsRunning = false;
            _stopDiagnosticsButton.Enabled = true;
            _diagnosticStatus.Text = $"检测到设备重连，但恢复输入诊断失败：{ex.Message}";
        }
    }

    private void InputReader_ReportRead(object? sender, HidInputReportEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed)
                {
                    var isA1657 = _deviceList.SelectedItems.Count > 0 &&
                        _deviceList.SelectedItems[0].Tag is HidDeviceInfo selected &&
                        MagicMouseTouchProcessor.IsSupportedDevice(selected);
                    var decodeStats = isA1657
                        ? $" · A1657 触控报告：已解析 {e.TouchReportsDecoded:N0}，已忽略 {e.TouchReportsRejected:N0}"
                        : string.Empty;
                    _diagnosticStatus.Text =
                        $"诊断运行中 · 已读 {e.ReadOperations:N0} 次 · 最近报告 {e.BytesRead} 字节 · {e.Timestamp:HH:mm:ss}" +
                        decodeStats +
                        (_lastTouchText is null ? string.Empty : $" · {_lastTouchText}") +
                        (_lastGestureText is null ? string.Empty : $" · {_lastGestureText}");
                }
            }));
        }
        catch (InvalidOperationException) { }
    }

    private void InputReader_TouchFrameReceived(object? sender, MagicMouseTouchFrameEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        var contactText = $"识别到触点：{e.Frame.Touches.Count(t => t.IsTouching)}";
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed) _lastTouchText = contactText;
            }));
        }
        catch (InvalidOperationException) { }
    }

    private void InputReader_GestureRecognized(object? sender, MagicMouseGestureEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        var gesture = e.Gesture;
        var gestureText = gesture.Kind switch
        {
            GestureKind.TwoFingerScroll => $"双指滚动（{gesture.DeltaX:0}，{gesture.DeltaY:0}）",
            GestureKind.PinchIn => $"捏合缩小（{gesture.ScaleDelta:P0}）",
            GestureKind.PinchOut => $"捏合放大（{gesture.ScaleDelta:P0}）",
            GestureKind.SwipeLeft => "向左滑动",
            GestureKind.SwipeRight => "向右滑动",
            GestureKind.SwipeUp => "向上滑动",
            GestureKind.SwipeDown => "向下滑动",
            _ => "未知手势"
        };
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                _lastGestureText = gestureText;
                _diagnosticStatus.Text = $"A1657 已识别手势：{gestureText}";
                if (_enableGestureActions.Checked)
                {
                    try { GestureActionExecutor.Execute(gesture); }
                    catch (Exception ex) { _status.Text = $"手势操作失败：{ex.Message}"; }
                }
            }));
        }
        catch (InvalidOperationException) { }
    }

    private void InputReader_ReadError(object? sender, HidInputReadErrorEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(new Action(() =>
            {
                if (e.SessionId != Interlocked.Read(ref _diagnosticsSessionId))
                    return;
                if (IsDisposed)
                    return;

                _diagnosticsRunning = false;
                _stopDiagnosticsButton.Enabled = false;
                _diagnosticStatus.Text = $"输入读取已停止：{e.Exception.Message}";
                UpdateDiagnosticButtons();
            }));
        }
        catch (InvalidOperationException) { }
    }

    private void UpdateDiagnosticButtons()
    {
        var selectedCanRead = _deviceList.SelectedItems.Count > 0 &&
            _deviceList.SelectedItems[0].Tag is HidDeviceInfo device &&
            device.SupportsInputDiagnostics;

        _startDiagnosticsButton.Enabled = selectedCanRead && !_diagnosticsRunning;
        _stopDiagnosticsButton.Enabled = _diagnosticsRunning || _pendingReconnectDevice is not null;
        _stopDiagnosticsButton.Text = _pendingReconnectDevice is null ? "停止诊断" : "取消自动重连";
        var supportedA1657Collections = _deviceList.Items.Cast<ListViewItem>()
            .Select(item => item.Tag)
            .OfType<HidDeviceInfo>()
            .Count(device => MagicMouseModeService.TryBuildA1657MultitouchEnableReport(device, out _));
        _enableA1657Multitouch.Enabled =
            supportedA1657Collections == 1 && !_modeCommandRunning && !_scanRunning && !_shutdownStarted;
    }

    private void AddDevice(HidDeviceInfo device)
    {
        var item = new ListViewItem(device.DisplayName);
        item.SubItems.Add(device.DeviceType);
        item.SubItems.Add($"{device.VendorId:X4}:{device.ProductId:X4}");
        item.SubItems.Add(device.UsageDescription);
        item.SubItems.Add($"{device.InputReportLength}/{device.OutputReportLength}/{device.FeatureReportLength}");
        item.Tag = device;
        _deviceList.Items.Add(item);
    }

    private static string LocalizeBatteryDeviceName(string name) => name switch
    {
        "Magic Mouse USB-C (2024)" => "妙控鼠标（USB‑C，2024）",
        "Magic Mouse 2 (A1657)" => "妙控鼠标 2（A1657）",
        _ when name.Contains("Magic Mouse", StringComparison.OrdinalIgnoreCase) => "妙控鼠标",
        _ when name.Contains("Magic Trackpad", StringComparison.OrdinalIgnoreCase) => "妙控板",
        _ when name.Contains("Magic Keyboard", StringComparison.OrdinalIgnoreCase) => "妙控键盘",
        _ => name
    };

    private async void MainForm_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_allowClose)
            return;

        if (_settings.MinimizeToTrayOnClose && !_shutdownStarted)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        if (_shutdownStarted)
            return;

        e.Cancel = true;
        _shutdownStarted = true;
        Enabled = false;
        _deviceRefreshTimer.Stop();
        _batteryRefreshTimer.Stop();
        await _inputReader.DisposeAsync();
        _allowClose = true;
        _trayIcon.Visible = false;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _deviceRefreshTimer.Dispose();
            _batteryRefreshTimer.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        base.Dispose(disposing);
    }
}
