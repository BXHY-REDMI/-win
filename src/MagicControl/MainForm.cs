using System.Diagnostics;
using System.Drawing.Drawing2D;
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
    private readonly ComboBox _deviceSelector = new();
    private readonly Panel _pageHost = new();
    private readonly ToolStripMenuItem _startDiagnosticsMenuItem = new("开始输入诊断");
    private readonly ToolStripMenuItem _stopDiagnosticsMenuItem = new("停止输入诊断");
    private readonly ToolStripMenuItem _refreshBatteryMenuItem = new("刷新设备电量");
    private Control? _mousePage;
    private Control? _keyboardPage;
    private Control? _trackpadPage;
    private readonly Label _selectedDeviceName = new();
    private readonly Label _selectedModel = new();
    private readonly Label _connectionState = new();
    private readonly List<Label> _batteryLabels = new();
    private readonly Label _status = new();
    private readonly Label _diagnosticStatus = new();
    private readonly Label _mouseDriverStatus = new();
    private readonly Label _trackpadDriverStatus = new();
    private readonly Label _keyboardDeviceName = new();
    private readonly Label _keyboardModelInfo = new();
    private readonly Label _keyboardConnectionInfo = new();
    private readonly Label _keyboardDriverStatus = new();
    private readonly Label _batteryStatus = new();
    private readonly Button _scanButton = new();
    private readonly CheckBox _enableGestureActions = new();
    private readonly CheckBox _enableSwipeNavigation = new();
    private readonly CheckBox _invertSwipeNavigation = new();
    private readonly CheckBox _enableDesktopSwipeActions = new();
    private readonly CheckBox _singleFingerTapClick = new();
    private readonly CheckBox _twoFingerTapClick = new();
    private readonly CheckBox _threeFingerTapClick = new();
    private readonly TrackBar _gestureSensitivity = new() { Minimum = 1, Maximum = 10, TickFrequency = 1, Width = 260 };
    private readonly NumericUpDown _verticalScrollLines = new();
    private readonly NumericUpDown _horizontalScrollLines = new();
    private readonly NumericUpDown _pointerSpeed = new();
    private readonly CheckBox _swapMouseButtons = new();
    private readonly CheckBox _twoButtonClick = new();
    private readonly Button _applyMouseSettings = new();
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
        MinimumSize = new Size(1050, 780);
        ClientSize = new Size(1450, 1040);
        BackColor = Color.FromArgb(246, 247, 248);
        ForeColor = Color.FromArgb(38, 42, 47);
        Font = new Font("Microsoft YaHei UI", 9.5F);
        AutoScaleMode = AutoScaleMode.Dpi;

        var menu = BuildMainMenu();
        var quickBar = BuildQuickBar();
        ConfigureDeviceList();
        _deviceList.Visible = false;

        _pageHost.Dock = DockStyle.Fill;
        _pageHost.BackColor = BackColor;
        _mousePage = BuildMousePage();
        _keyboardPage = BuildKeyboardPage();
        _trackpadPage = BuildTrackpadPage();
        _pageHost.Controls.Add(_mousePage);
        _pageHost.Controls.Add(_keyboardPage);
        _pageHost.Controls.Add(_trackpadPage);
        ShowDevicePage(DevicePage.Mouse);

        var footer = BuildFooter();
        Controls.Add(_pageHost);
        Controls.Add(footer);
        Controls.Add(quickBar);
        Controls.Add(menu);
        Controls.Add(_deviceList);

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
                _status.Text = "设备连接发生变化，正在重新扫描…";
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

    private enum DevicePage { Mouse, Keyboard, Trackpad }

    private ToolStrip BuildMainMenu()
    {
        var menu = new MenuStrip { Dock = DockStyle.Top, BackColor = SystemColors.Control };
        var exit = new ToolStripMenuItem("退出");
        exit.Click += async (_, _) => await ExitApplicationAsync();
        menu.Items.Add(exit);

        var view = new ToolStripMenuItem("查看");
        view.DropDownItems.Add("重新扫描设备", null, async (_, _) => await ScanDevicesAsync());
        view.DropDownItems.Add("输入诊断说明", null, (_, _) => OpenDeviceDiagnostics());
        _startDiagnosticsMenuItem.Click += async (_, _) =>
        {
            SelectFirstDiagnosticDevice();
            await StartDiagnosticsAsync();
        };
        _stopDiagnosticsMenuItem.Click += async (_, _) => await StopDiagnosticsAsync();
        _stopDiagnosticsMenuItem.Enabled = false;
        view.DropDownItems.Add(_startDiagnosticsMenuItem);
        view.DropDownItems.Add(_stopDiagnosticsMenuItem);
        view.DropDownItems.Add(_refreshBatteryMenuItem);
        _refreshBatteryMenuItem.Click += async (_, _) => await RefreshBatteryStatusAsync();
        menu.Items.Add(view);

        var drivers = new ToolStripMenuItem("驱动程序");
        drivers.DropDownItems.Add("查看驱动状态", null, (_, _) => ShowDriverSummary());
        drivers.DropDownItems.Add("安装妙控板兼容驱动", null, async (_, _) => await InstallTrackpadDriverAsync());
        menu.Items.Add(drivers);

        var settings = new ToolStripMenuItem("设置");
        settings.DropDownItems.Add("鼠标", null, (_, _) => OpenExternal("ms-settings:mouse"));
        settings.DropDownItems.Add("键盘", null, (_, _) => OpenExternal("ms-settings:easeofaccess-keyboard"));
        settings.DropDownItems.Add("触控板", null, (_, _) => WindowsInputSettingsService.OpenTouchpadSettings());
        menu.Items.Add(settings);

        AddPageMenu(menu, "鼠标", DevicePage.Mouse);
        AddPageMenu(menu, "键盘", DevicePage.Keyboard);
        AddPageMenu(menu, "触控板", DevicePage.Trackpad);

        var license = new ToolStripMenuItem("许可");
        license.Click += (_, _) => MessageBox.Show(this,
            "Magic Control 是独立开发的设备管理工具，不包含 Magic Utilities 许可证、代码或驱动。",
            "许可信息", MessageBoxButtons.OK, MessageBoxIcon.Information);
        menu.Items.Add(license);
        var windows = new ToolStripMenuItem("Windows");
        windows.DropDownItems.Add("系统设置", null, (_, _) => OpenExternal("ms-settings:"));
        menu.Items.Add(windows);
        var help = new ToolStripMenuItem("帮助");
        help.Click += (_, _) => ShowHelp();
        menu.Items.Add(help);
        return menu;
    }

    private void AddPageMenu(MenuStrip menu, string text, DevicePage page)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => ShowDevicePage(page);
        menu.Items.Add(item);
    }

    private Control BuildQuickBar()
    {
        var bar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 42,
            BackColor = Color.FromArgb(239, 241, 243),
            Padding = new Padding(10, 5, 10, 5)
        };
        _status.Text = "正在查找已连接的 Apple 妙控设备…";
        _status.AutoSize = true;
        _status.Location = new Point(8, 11);
        _status.ForeColor = Color.FromArgb(67, 73, 80);
        bar.Controls.Add(_status);

        _deviceSelector.DropDownStyle = ComboBoxStyle.DropDownList;
        _deviceSelector.FormattingEnabled = true;
        _deviceSelector.Size = new Size(390, 28);
        _deviceSelector.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _deviceSelector.Format += (_, e) =>
        {
            if (e.ListItem is HidDeviceInfo item)
                e.Value = $"{item.DisplayName}  ·  {item.DeviceType}";
        };
        _deviceSelector.SelectedIndexChanged += (_, _) => SelectDeviceFromPicker();
        bar.Controls.Add(_deviceSelector);
        ConfigureButton(_scanButton, "扫描设备", Point.Empty, 100);
        _scanButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _scanButton.Click += async (_, _) => await ScanDevicesAsync();
        bar.Controls.Add(_scanButton);
        bar.Resize += (_, _) =>
        {
            _scanButton.Left = bar.ClientSize.Width - _scanButton.Width - 4;
            _deviceSelector.Left = _scanButton.Left - _deviceSelector.Width - 10;
        };
        return bar;
    }

    private Control BuildFooter()
    {
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 54,
            BackColor = Color.FromArgb(239, 241, 243),
            Padding = new Padding(12, 8, 12, 8)
        };
        var help = new Button { Text = "？ 帮助", Location = new Point(8, 5), Size = new Size(82, 34), UseVisualStyleBackColor = true };
        help.Click += (_, _) => ShowHelp();
        footer.Controls.Add(help);
        var feedback = new Button { Text = "✉ 反馈", Location = new Point(98, 5), Size = new Size(100, 34), UseVisualStyleBackColor = true };
        feedback.Click += (_, _) => MessageBox.Show(this,
            "反馈入口尚未接入。请通过项目 GitHub Issues 提交问题。",
            "发送反馈", MessageBoxButtons.OK, MessageBoxIcon.Information);
        footer.Controls.Add(feedback);
        var keyboard = new Button { Text = "⌨ 键盘设置", Location = new Point(206, 5), Size = new Size(128, 34), UseVisualStyleBackColor = true };
        keyboard.Click += (_, _) => ShowDevicePage(DevicePage.Keyboard);
        footer.Controls.Add(keyboard);
        _diagnosticStatus.Text = "诊断未启动。原始报告只在内存中处理，不写入文件。";
        _diagnosticStatus.AutoSize = false;
        _diagnosticStatus.Location = new Point(350, 9);
        _diagnosticStatus.Size = new Size(680, 30);
        _diagnosticStatus.ForeColor = Color.FromArgb(82, 88, 96);
        footer.Controls.Add(_diagnosticStatus);
        var hide = new Button
        {
            Text = "隐藏到托盘  ▾",
            Size = new Size(136, 34),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            UseVisualStyleBackColor = true
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("立即隐藏", null, (_, _) => HideToTray());
        menu.Items.Add(_minimizeMenuItem);
        hide.Click += (_, _) => menu.Show(hide, new Point(0, hide.Height));
        footer.Controls.Add(hide);
        footer.Resize += (_, _) => hide.Left = footer.ClientSize.Width - hide.Width - 4;
        return footer;
    }

    private void ConfigureDeviceList()
    {
        _deviceList.View = View.Details;
        _deviceList.FullRowSelect = true;
        _deviceList.MultiSelect = false;
        _deviceList.Columns.Add("设备型号", 260);
        _deviceList.Columns.Add("HID 集合", 170);
        _deviceList.Columns.Add("VID:PID", 90);
        _deviceList.Columns.Add("HID 用途", 180);
        _deviceList.Columns.Add("报告长度", 120);
        _deviceList.SelectedIndexChanged += (_, _) => UpdateDiagnosticButtons();
    }

    private void SelectDeviceFromPicker()
    {
        if (_deviceSelector.SelectedItem is not HidDeviceInfo selected)
            return;
        var item = _deviceList.Items.Cast<ListViewItem>()
            .FirstOrDefault(candidate => ReferenceEquals(candidate.Tag, selected));
        if (item is null)
            return;
        _deviceList.SelectedItems.Clear();
        item.Selected = true;
        item.Focused = true;
        _selectedDeviceName.Text = selected.DisplayName;
        _selectedModel.Text = $"VID:PID {selected.VendorId:X4}:{selected.ProductId:X4}  ·  {selected.DeviceType}";
        _connectionState.Text = "设备已连接";
        if (selected.DeviceType.Contains("键盘", StringComparison.Ordinal))
            ShowDevicePage(DevicePage.Keyboard);
        else if (selected.DeviceType.Contains("触控板", StringComparison.Ordinal))
            ShowDevicePage(DevicePage.Trackpad);
        else
            ShowDevicePage(DevicePage.Mouse);
        UpdateDiagnosticButtons();
    }

    private void RefreshDevicePicker()
    {
        var devices = _deviceList.Items.Cast<ListViewItem>()
            .Select(item => item.Tag).OfType<HidDeviceInfo>().ToArray();
        _deviceSelector.BeginUpdate();
        _deviceSelector.Items.Clear();
        foreach (var device in devices)
            _deviceSelector.Items.Add(device);
        _deviceSelector.EndUpdate();
        if (devices.Length > 0)
            _deviceSelector.SelectedItem = devices.FirstOrDefault(d => d.SupportsInputDiagnostics) ?? devices[0];
        else
        {
            _selectedDeviceName.Text = "未连接妙控设备";
            _selectedModel.Text = "连接设备后显示型号和 HID 状态";
            _connectionState.Text = "未检测到设备";
        }
    }

    private void SelectFirstDiagnosticDevice()
    {
        if (_deviceList.SelectedItems.Count > 0 &&
            _deviceList.SelectedItems[0].Tag is HidDeviceInfo current &&
            current.SupportsInputDiagnostics)
            return;
        var item = _deviceList.Items.Cast<ListViewItem>()
            .FirstOrDefault(candidate => candidate.Tag is HidDeviceInfo device && device.SupportsInputDiagnostics);
        if (item is null)
            return;
        item.Selected = true;
        item.Focused = true;
        _deviceSelector.SelectedItem = item.Tag;
    }

    private void ShowDevicePage(DevicePage page)
    {
        Text = page switch
        {
            DevicePage.Keyboard => "Magic Control 妙控键盘",
            DevicePage.Trackpad => "Magic Control 妙控板",
            _ => "Magic Control 妙控鼠标"
        };
        var target = page switch
        {
            DevicePage.Mouse => _mousePage,
            DevicePage.Keyboard => _keyboardPage,
            _ => _trackpadPage
        };
        target?.BringToFront();
    }

    private Control BuildMousePage()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 10, 12, 10),
            BackColor = BackColor,
            ColumnCount = 3,
            RowCount = 1
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(0, 0, 12, 0) };
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 72));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
        var device = CreateGroup("设备信息", Point.Empty, Size.Empty);
        var deviceStack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(12) };
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        _selectedDeviceName.Text = "未连接妙控设备";
        _selectedDeviceName.TextAlign = ContentAlignment.MiddleCenter;
        _selectedDeviceName.Dock = DockStyle.Fill;
        _selectedDeviceName.Font = new Font(Font, FontStyle.Bold);
        _selectedModel.Text = "连接设备后显示型号与连接状态";
        _selectedModel.TextAlign = ContentAlignment.MiddleCenter;
        _selectedModel.Dock = DockStyle.Fill;
        _selectedModel.ForeColor = Color.DimGray;
        var drawing = new ProductIllustrationPanel("mouse") { Dock = DockStyle.Fill, Margin = new Padding(28, 4, 28, 4) };
        _connectionState.Text = "未检测到设备";
        _connectionState.TextAlign = ContentAlignment.MiddleCenter;
        _connectionState.Dock = DockStyle.Fill;
        _connectionState.ForeColor = Color.DimGray;
        _batteryStatus.Text = "正在读取 Windows 提供的电池信息…";
        _batteryStatus.Dock = DockStyle.Fill;
        _batteryStatus.TextAlign = ContentAlignment.MiddleCenter;
        _batteryStatus.ForeColor = Color.FromArgb(76, 82, 89);
        deviceStack.Controls.Add(_selectedDeviceName, 0, 0);
        deviceStack.Controls.Add(_selectedModel, 0, 1);
        deviceStack.Controls.Add(drawing, 0, 2);
        deviceStack.Controls.Add(_connectionState, 0, 3);
        deviceStack.Controls.Add(_batteryStatus, 0, 4);
        device.Controls.Add(deviceStack);

        var about = CreateGroup("Magic Control 状态", Point.Empty, Size.Empty);
        var aboutLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 2 };
        aboutLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        aboutLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        aboutLayout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(2),
            TextAlign = ContentAlignment.MiddleLeft,
            Text = "开发版 0.1.0\r\n当前版本不包含 Magic Utilities 许可。\r\n指针、滚轮和左右键设置作用于本机所有鼠标；设备级触控仍需 A1657 专用驱动。",
            ForeColor = Color.FromArgb(76, 82, 89)
        }, 0, 0);
        _mouseDriverStatus.Dock = DockStyle.Fill;
        _mouseDriverStatus.TextAlign = ContentAlignment.MiddleLeft;
        _mouseDriverStatus.ForeColor = Color.FromArgb(76, 82, 89);
        aboutLayout.Controls.Add(_mouseDriverStatus, 0, 1);
        about.Controls.Add(aboutLayout);
        left.Controls.Add(device, 0, 0);
        left.Controls.Add(about, 0, 1);

        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(0, 0, 12, 0) };
        center.RowStyles.Add(new RowStyle(SizeType.Percent, 59));
        center.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        center.RowStyles.Add(new RowStyle(SizeType.Percent, 16));
        var scrollGroup = CreateGroup("滚动", Point.Empty, Size.Empty);
        var scroll = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2, RowCount = 8 };
        scroll.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        scroll.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
        for (var i = 0; i < 8; i++)
            scroll.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 8));
        var scrollEnabled = new CheckBox { Text = "启用滚动", AutoSize = true, Checked = _inputSettings.VerticalScrollLines > 0 };
        scroll.Controls.Add(scrollEnabled, 0, 0);
        scroll.SetColumnSpan(scrollEnabled, 2);
        AddSettingsLabel(scroll, "垂直滚动行数", 1);
        ConfigureNumeric(_verticalScrollLines, Point.Empty, 0, 100);
        _verticalScrollLines.Value = Math.Clamp(_inputSettings.VerticalScrollLines, 0, 100);
        scroll.Controls.Add(_verticalScrollLines, 1, 1);
        AddSettingsLabel(scroll, "水平滚动字符", 2);
        ConfigureNumeric(_horizontalScrollLines, Point.Empty, 0, 100);
        _horizontalScrollLines.Value = Math.Clamp(_inputSettings.HorizontalScrollCharacters, 0, 100);
        scroll.Controls.Add(_horizontalScrollLines, 1, 2);
        AddSettingsLabel(scroll, "全局滚轮速度", 3);
        var wheelSpeed = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Value = Math.Clamp(_inputSettings.VerticalScrollLines, 0, 100), Dock = DockStyle.Fill };
        wheelSpeed.ValueChanged += (_, _) => _verticalScrollLines.Value = wheelSpeed.Value;
        _verticalScrollLines.ValueChanged += (_, _) =>
        {
            var synchronizedValue = Math.Clamp((int)_verticalScrollLines.Value, wheelSpeed.Minimum, wheelSpeed.Maximum);
            if (wheelSpeed.Value != synchronizedValue)
                wheelSpeed.Value = synchronizedValue;
        };
        scroll.Controls.Add(wheelSpeed, 1, 3);
        AddSettingsLabel(scroll, "指针速度", 4);
        ConfigureNumeric(_pointerSpeed, Point.Empty, 1, 20);
        _pointerSpeed.Value = Math.Clamp(_inputSettings.PointerSpeed, 1, 20);
        var pointerSpeed = new TrackBar { Minimum = 1, Maximum = 20, TickFrequency = 2, Value = (int)_pointerSpeed.Value, Dock = DockStyle.Fill };
        pointerSpeed.ValueChanged += (_, _) => _pointerSpeed.Value = pointerSpeed.Value;
        scroll.Controls.Add(pointerSpeed, 1, 4);
        _swapMouseButtons.Text = "交换主键和次键（全部鼠标）";
        _swapMouseButtons.AutoSize = true;
        _swapMouseButtons.Checked = _inputSettings.AreMouseButtonsSwapped;
        scroll.Controls.Add(_swapMouseButtons, 0, 5);
        scroll.SetColumnSpan(_swapMouseButtons, 2);
        _twoButtonClick.Text = "Apple 双指辅助点按";
        _twoButtonClick.AutoSize = true;
        _twoButtonClick.Checked = _inputSettings.IsAppleTwoButtonClickEnabled;
        _twoButtonClick.Enabled = _inputSettings.IsAppleWirelessMouseDriverInstalled;
        scroll.Controls.Add(_twoButtonClick, 0, 6);
        scroll.SetColumnSpan(_twoButtonClick, 2);
        ConfigureButton(_applyMouseSettings, "应用 Windows 设置", Point.Empty, 188);
        _applyMouseSettings.Anchor = AnchorStyles.Left;
        scroll.Controls.Add(_applyMouseSettings, 0, 7);
        scroll.SetColumnSpan(_applyMouseSettings, 2);
        scrollEnabled.CheckedChanged += (_, _) =>
        {
            if (!scrollEnabled.Checked)
                _verticalScrollLines.Value = 0;
            else if (_verticalScrollLines.Value == 0)
                _verticalScrollLines.Value = 3;
        };
        scrollGroup.Controls.Add(scroll);
        _applyMouseSettings.Click += (_, _) => ApplyMouseSettings();

        var clickGroup = CreateGroup("点击与轻点", Point.Empty, Size.Empty);
        var clickFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
        ConfigureTapOption(_singleFingerTapClick, "单指轻点：左键", _settings.EnableSingleFingerTapClick);
        ConfigureTapOption(_twoFingerTapClick, "双指轻点：右键", _settings.EnableTwoFingerTapRightClick);
        ConfigureTapOption(_threeFingerTapClick, "三指轻点：中键", _settings.EnableThreeFingerTapMiddleClick);
        clickFlow.Controls.Add(_singleFingerTapClick);
        clickFlow.Controls.Add(_twoFingerTapClick);
        clickFlow.Controls.Add(_threeFingerTapClick);
        clickGroup.Controls.Add(clickFlow);

        var modeGroup = CreateGroup("触控功能", Point.Empty, Size.Empty);
        var modeFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
        ConfigureButton(_enableA1657Multitouch, "尝试启用 A1657 多点触控", Point.Empty, 230);
        _enableA1657Multitouch.Click += async (_, _) => await EnableA1657MultitouchAsync();
        modeFlow.Controls.Add(_enableA1657Multitouch);
        modeFlow.Controls.Add(CreateUnavailableOption("流畅像素级滚动", "需要 A1657 专用 HID 过滤驱动。"));
        modeGroup.Controls.Add(modeFlow);
        center.Controls.Add(scrollGroup, 0, 0);
        center.Controls.Add(clickGroup, 0, 1);
        center.Controls.Add(modeGroup, 0, 2);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 47));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        var singleGestureGroup = CreateGroup("单指手势", Point.Empty, Size.Empty);
        var singleGestureFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
        _enableSwipeNavigation.Text = "快速左右滑动：后退 / 前进";
        _enableSwipeNavigation.AutoSize = true;
        _enableSwipeNavigation.Checked = _settings.EnableSwipeNavigation;
        _enableSwipeNavigation.CheckedChanged += (_, _) => SaveGestureSettings();
        _invertSwipeNavigation.Text = "交换滑动方向";
        _invertSwipeNavigation.AutoSize = true;
        _invertSwipeNavigation.Checked = _settings.InvertSwipeNavigation;
        _invertSwipeNavigation.CheckedChanged += (_, _) => SaveGestureSettings();
        singleGestureFlow.Controls.Add(_enableSwipeNavigation);
        singleGestureFlow.Controls.Add(_invertSwipeNavigation);
        singleGestureFlow.Controls.Add(new Label { Text = "灵敏度", AutoSize = true, Padding = new Padding(4, 8, 0, 0) });
        _gestureSensitivity.Value = Math.Clamp(_settings.GestureSensitivity, 1, 10);
        _gestureSensitivity.ValueChanged += (_, _) => SaveGestureSettings();
        singleGestureFlow.Controls.Add(_gestureSensitivity);
        singleGestureGroup.Controls.Add(singleGestureFlow);
        right.Controls.Add(singleGestureGroup, 0, 0);
        var twoFinger = CreateGroup("双指手势", Point.Empty, Size.Empty);
        var twoFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
        _enableGestureActions.Text = "启用已识别手势的系统操作";
        _enableGestureActions.AutoSize = true;
        _enableGestureActions.Checked = _settings.EnableGestureActions;
        _enableGestureActions.CheckedChanged += (_, _) =>
        {
            _settings.EnableGestureActions = _enableGestureActions.Checked;
            try { _settings.Save(); }
            catch (Exception ex) { MessageBox.Show(this, $"保存手势设置失败：{ex.Message}", "设置保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        twoFlow.Controls.Add(_enableGestureActions);
        _enableDesktopSwipeActions.Text = "启用上下滑动的 Windows 桌面 / 任务视图操作";
        _enableDesktopSwipeActions.AutoSize = true;
        _enableDesktopSwipeActions.Checked = _settings.EnableDesktopSwipeActions;
        _enableDesktopSwipeActions.CheckedChanged += (_, _) => SaveGestureSettings();
        twoFlow.Controls.Add(_enableDesktopSwipeActions);
        twoFlow.Controls.Add(CreateUnavailableOption("滑动与键盘动画", "当前版本未实现动画层。"));
        twoFinger.Controls.Add(twoFlow);
        right.Controls.Add(twoFinger, 0, 1);
        var options = CreateGroup("鼠标选项", Point.Empty, Size.Empty);
        var optionFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
        optionFlow.Controls.Add(CreateUnavailableOption("静默点击 / 拖动模式", "尚无设备级输入处理。"));
        optionFlow.Controls.Add(CreateUnavailableOption("按设备调整灵敏度", "当前仅支持 Windows 全局指针设置。"));
        options.Controls.Add(optionFlow);
        right.Controls.Add(options, 0, 2);

        grid.Controls.Add(left, 0, 0);
        grid.Controls.Add(center, 1, 0);
        grid.Controls.Add(right, 2, 0);
        return grid;
    }

    private void SaveGestureSettings()
    {
        _settings.EnableSwipeNavigation = _enableSwipeNavigation.Checked;
        _settings.InvertSwipeNavigation = _invertSwipeNavigation.Checked;
        _settings.EnableDesktopSwipeActions = _enableDesktopSwipeActions.Checked;
        _settings.GestureSensitivity = _gestureSensitivity.Value;
        _settings.EnableSingleFingerTapClick = _singleFingerTapClick.Checked;
        _settings.EnableTwoFingerTapRightClick = _twoFingerTapClick.Checked;
        _settings.EnableThreeFingerTapMiddleClick = _threeFingerTapClick.Checked;
        try { _settings.Save(); }
        catch (Exception ex) { MessageBox.Show(this, $"保存手势设置失败：{ex.Message}", "设置保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void ConfigureTapOption(CheckBox control, string text, bool isChecked)
    {
        control.Text = text;
        control.AutoSize = true;
        control.Checked = isChecked;
        control.CheckedChanged += (_, _) => SaveGestureSettings();
    }

    private GestureEngineOptions CreateGestureOptions()
    {
        var sensitivity = Math.Clamp(_settings.GestureSensitivity, 1, 10);
        var factor = (11 - sensitivity) / 6.0;
        return new GestureEngineOptions(
            SwipeThreshold: 90 * factor,
            ScrollThreshold: 18 * factor,
            PinchDistanceThreshold: 24 * factor);
    }

    private static void AddSettingsLabel(TableLayoutPanel panel, string text, int row)
    {
        panel.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.FromArgb(49, 54, 59)
        }, 0, row);
    }

    private Control BuildKeyboardPage()
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14, 10, 14, 10),
            BackColor = BackColor,
            ColumnCount = 2,
            RowCount = 1
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(0, 0, 14, 0) };
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 30));

        var device = CreateGroup("设备信息", Point.Empty, Size.Empty);
        var deviceStack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(12) };
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Percent, 68));
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        deviceStack.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        _keyboardDeviceName.Text = "未连接妙控键盘";
        _keyboardDeviceName.TextAlign = ContentAlignment.MiddleCenter;
        _keyboardDeviceName.Dock = DockStyle.Fill;
        _keyboardDeviceName.Font = new Font(Font, FontStyle.Bold);
        _keyboardModelInfo.Text = "连接设备后读取型号与布局信息";
        _keyboardModelInfo.TextAlign = ContentAlignment.MiddleCenter;
        _keyboardModelInfo.Dock = DockStyle.Fill;
        _keyboardModelInfo.ForeColor = Color.DimGray;
        var deviceName = _keyboardDeviceName;
        var deviceModel = _keyboardModelInfo;
        var keyboardDrawing = new ProductIllustrationPanel("keyboard") { Dock = DockStyle.Fill, Margin = new Padding(12, 4, 12, 4) };
        _keyboardConnectionInfo.Text = "键盘集合不会被输入诊断器打开";
        _keyboardConnectionInfo.TextAlign = ContentAlignment.MiddleCenter;
        _keyboardConnectionInfo.Dock = DockStyle.Fill;
        _keyboardConnectionInfo.ForeColor = Color.DimGray;
        var connection = _keyboardConnectionInfo;
        var keyboardBattery = CreateBatteryLabel();
        deviceStack.Controls.Add(deviceName, 0, 0);
        deviceStack.Controls.Add(deviceModel, 0, 1);
        deviceStack.Controls.Add(keyboardDrawing, 0, 2);
        deviceStack.Controls.Add(connection, 0, 3);
        deviceStack.Controls.Add(keyboardBattery, 0, 4);
        device.Controls.Add(deviceStack);

        var about = CreateGroup("软件与驱动", Point.Empty, Size.Empty);
        _keyboardDriverStatus.Dock = DockStyle.Fill;
        _keyboardDriverStatus.Padding = new Padding(18);
        _keyboardDriverStatus.ForeColor = Color.FromArgb(76, 82, 89);
        _keyboardDriverStatus.TextAlign = ContentAlignment.MiddleLeft;
        about.Controls.Add(_keyboardDriverStatus);
        left.Controls.Add(device, 0, 0);
        left.Controls.Add(about, 0, 1);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 22));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 42));

        var functionKeys = CreateGroup("F 键映射", Point.Empty, Size.Empty);
        var functionLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 2 };
        functionLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        functionLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        functionLayout.Controls.Add(new Label { Text = "按下 F1 至 F12 键时：", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        functionLayout.Controls.Add(new Label { Text = "A1644 专用驱动未实现", AutoSize = true, Anchor = AnchorStyles.Right, ForeColor = Color.Gray }, 1, 0);
        var fnMode = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, Enabled = false };
        fnMode.Items.AddRange(new object[] { "使用标准 F 键", "使用 Apple 特殊功能键" });
        fnMode.SelectedIndex = 0;
        functionLayout.Controls.Add(fnMode, 0, 1);
        functionLayout.SetColumnSpan(fnMode, 2);
        functionKeys.Controls.Add(functionLayout);

        var otherKeys = CreateGroup("其他键位映射", Point.Empty, Size.Empty);
        var otherLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 3, RowCount = 3 };
        otherLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        otherLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        otherLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        otherLayout.Controls.Add(new Label { Text = "⏏  映射为", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        var ejectMap = new ComboBox { Dock = DockStyle.Fill, Enabled = false };
        ejectMap.Items.AddRange(new object[] { "删除", "Insert", "Home", "End" });
        ejectMap.SelectedIndex = 0;
        otherLayout.Controls.Add(ejectMap, 1, 0);
        otherLayout.Controls.Add(new Label { Text = "尚未实现", AutoSize = true, Anchor = AnchorStyles.Right, ForeColor = Color.Gray }, 2, 0);
        var swap = new CheckBox { Text = "交换已交换的键位", AutoSize = true, Enabled = false };
        otherLayout.Controls.Add(swap, 0, 1);
        otherLayout.SetColumnSpan(swap, 3);
        var emoji = new CheckBox { Text = "按下 Fn 键输入表情符号", AutoSize = true, Enabled = false };
        otherLayout.Controls.Add(emoji, 0, 2);
        otherLayout.SetColumnSpan(emoji, 3);
        otherKeys.Controls.Add(otherLayout);

        var modifiers = CreateGroup("修饰键映射", Point.Empty, Size.Empty);
        var modifierLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
        modifierLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        modifierLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        modifierLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        modifierLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        modifierLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        modifierLayout.Controls.Add(CreateModifierRow("Caps Lock", "（暂不支持）"), 0, 0);
        modifierLayout.Controls.Add(CreateModifierRow("Shift", "（暂不支持）"), 0, 1);
        var modifierStrip = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true
        };
        foreach (var key in new[] { "fn", "Ctrl", "Alt", "Win", "空格键", "Win", "Alt" })
        {
            var combo = new ComboBox { Text = key, Enabled = false, Width = key == "空格键" ? 110 : 68, DropDownStyle = ComboBoxStyle.DropDownList };
            combo.Items.Add(key);
            combo.SelectedIndex = 0;
            modifierStrip.Controls.Add(combo);
        }
        modifierLayout.Controls.Add(modifierStrip, 0, 2);
        modifierLayout.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "可切换 Windows 与 Alt 修饰键布局。\r\n该设置影响本机所有键盘，需要注销或重启后生效。",
            ForeColor = Color.FromArgb(76, 82, 89),
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 3);
        var keyboardButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        ConfigureButton(_applyKeyboardLayout, "交换 A1644 Win / Alt", Point.Empty, 190);
        ConfigureButton(_restoreKeyboardLayout, "恢复 A1644 默认映射", Point.Empty, 190);
        _applyKeyboardLayout.Click += async (_, _) => await ApplyKeyboardLayoutAsync();
        _restoreKeyboardLayout.Click += async (_, _) => await RestoreKeyboardLayoutAsync();
        keyboardButtons.Controls.Add(_applyKeyboardLayout);
        keyboardButtons.Controls.Add(_restoreKeyboardLayout);
        modifierLayout.Controls.Add(keyboardButtons, 0, 4);
        modifiers.Controls.Add(modifierLayout);

        right.Controls.Add(functionKeys, 0, 0);
        right.Controls.Add(otherKeys, 0, 1);
        right.Controls.Add(modifiers, 0, 2);
        grid.Controls.Add(left, 0, 0);
        grid.Controls.Add(right, 1, 0);
        return grid;
    }

    private static Control CreateModifierRow(string key, string value)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        row.Controls.Add(new Label { Text = key, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        row.Controls.Add(new ComboBox { Text = value, Enabled = false, Dock = DockStyle.Left, Width = 180 }, 1, 0);
        return row;
    }

    private Control BuildTrackpadPage()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 2, RowCount = 1, BackColor = BackColor };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
        var device = CreateGroup("设备信息", Point.Empty, Size.Empty);
        var drawing = new ProductIllustrationPanel("trackpad") { Dock = DockStyle.Fill, Padding = new Padding(80, 100, 80, 100) };
        device.Controls.Add(drawing);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12, 0, 0, 0) };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
        var driverStatus = CreateGroup("触控板驱动", Point.Empty, Size.Empty);
        _trackpadDriverStatus.AutoSize = true;
        _trackpadDriverStatus.MaximumSize = new Size(650, 0);
        _trackpadDriverStatus.Location = new Point(18, 42);
        driverStatus.Controls.Add(_trackpadDriverStatus);

        var gesture = CreateGroup("手势与设置", Point.Empty, Size.Empty);
        var gestureFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(18) };
        ConfigureButton(_openTouchpadSettings, "打开 Windows 触控板设置", Point.Empty, 240);
        _openTouchpadSettings.Click += (_, _) => WindowsInputSettingsService.OpenTouchpadSettings();
        gestureFlow.Controls.Add(_openTouchpadSettings);
        gestureFlow.Controls.Add(CreateUnavailableOption("三指拖动、轻点与滚动", "由 Windows 精确式触控板驱动提供。"));
        gesture.Controls.Add(gestureFlow);

        var safeInstall = CreateGroup("安全安装", Point.Empty, Size.Empty);
        var installFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(18) };
        ConfigureButton(_trackpadDriverButton, "下载并安装已签名驱动", Point.Empty, 240);
        _trackpadDriverButton.Click += async (_, _) => await InstallTrackpadDriverAsync();
        installFlow.Controls.Add(_trackpadDriverButton);
        safeInstall.Controls.Add(installFlow);

        right.Controls.Add(driverStatus, 0, 0);
        right.Controls.Add(gesture, 0, 1);
        right.Controls.Add(safeInstall, 0, 2);
        grid.Controls.Add(device, 0, 0);
        grid.Controls.Add(right, 1, 0);
        return grid;
    }

    private Label CreateBatteryLabel()
    {
        var label = new Label
        {
            Text = "正在读取设备电量…",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(76, 82, 89)
        };
        _batteryLabels.Add(label);
        return label;
    }

    private static Control CreateUnavailableOption(string text, string reason)
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 4, 0, 4)
        };
        var option = new CheckBox { Text = text, AutoSize = true, Enabled = false };
        new ToolTip().SetToolTip(option, reason);
        row.Controls.Add(option);
        return row;
    }

    private static Control CreateGestureGroup(string title, string[] items)
    {
        var group = CreateGroup(title, Point.Empty, Size.Empty);
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) };
        foreach (var item in items)
            flow.Controls.Add(CreateUnavailableOption(item, "需要 A1657 专用触控驱动和设备级手势设置，目前未实现。"));
        flow.Controls.Add(new Label { Text = "手势灵敏度（需专用驱动）", AutoSize = true, ForeColor = Color.Gray, Padding = new Padding(4, 8, 0, 0) });
        group.Controls.Add(flow);
        return group;
    }

    private void ShowDriverSummary()
    {
        var mouse = _inputSettings.IsAppleWirelessMouseDriverInstalled ? "已检测到 Apple 鼠标驱动" : "未检测到 Apple 鼠标驱动";
        var touchpad = _inputSettings.IsPrecisionTouchpadEnabled ? "Windows 精确式触控板已启用" : "Windows 精确式触控板未启用";
        MessageBox.Show(this, $"{mouse}\r\n{touchpad}\r\nMagic Control 自有 A1657/A1644 过滤驱动尚未签名或部署。",
            "驱动状态", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ShowHelp()
    {
        MessageBox.Show(this,
            "通过菜单切换妙控鼠标、键盘和触控板页面。上方设备列表可切换已发现的 HID 集合。\r\n灰色选项表示当前版本尚未实现或缺少设备级驱动支持。",
            "Magic Control 帮助", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OpenDeviceDiagnostics()
    {
        var answer = MessageBox.Show(this,
            "输入诊断只读取鼠标或触控板 HID 集合。不会打开键盘集合，也不会保存原始报告。",
            "输入诊断", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        if (answer == DialogResult.OK)
        {
            SelectFirstDiagnosticDevice();
            _ = StartDiagnosticsAsync();
        }
    }

    private async Task ToggleDiagnosticsAsync()
    {
        if (_diagnosticsRunning)
            await StopDiagnosticsAsync();
        else
        {
            SelectFirstDiagnosticDevice();
            await StartDiagnosticsAsync();
        }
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
            ForeColor = Color.FromArgb(52, 57, 63),
            BackColor = Color.White,
            Dock = DockStyle.Fill
        };
    }

    private static void AddLabel(Control parent, string text, Point location)
    {
        parent.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = Color.FromArgb(65, 70, 76),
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
        button.UseVisualStyleBackColor = true;
        button.ForeColor = Color.FromArgb(38, 42, 47);
    }

    private void RefreshFeatureStatus()
    {
        var keyboard = _deviceList.Items.Cast<ListViewItem>()
            .Select(item => item.Tag)
            .OfType<HidDeviceInfo>()
            .FirstOrDefault(device => device.VendorId is 0x004C or 0x05AC &&
                device.ProductId == 0x0267 && device.UsagePage == 0x01 && device.Usage == 0x06);
        if (keyboard is null)
        {
            _keyboardDeviceName.Text = "未连接妙控键盘";
            _keyboardModelInfo.Text = "连接妙控键盘后显示设备信息";
            _keyboardConnectionInfo.Text = "键盘 HID 集合未出现";
        }
        else
        {
            _keyboardDeviceName.Text = "妙控键盘 · English U.S. 布局";
            _keyboardModelInfo.Text = $"A1644（2015）· VID:PID {keyboard.VendorId:X4}:{keyboard.ProductId:X4} · 可充电 · Lightning 接口";
            _keyboardConnectionInfo.Text = "已连接 · 键盘集合不会被输入诊断器打开";
        }

        var keyboardFilterAvailable = false;
        string? keyboardFilterError = null;
        try
        {
            using var keyboardFilter = new MagicKeyboardFilterClient();
            keyboardFilterAvailable = keyboardFilter.TryOpen();
            if (keyboardFilterAvailable && _settings.EnableA1644AppleModifierMap)
                keyboardFilter.SetRules(CreateA1644AppleModifierMap());
        }
        catch (Exception ex) { keyboardFilterError = ex.Message; }
        _applyKeyboardLayout.Enabled = keyboard is not null && keyboardFilterAvailable;
        _restoreKeyboardLayout.Enabled = keyboard is not null && keyboardFilterAvailable;
        _keyboardDriverStatus.Text = keyboard is null
            ? "A1644 未连接。专用键盘过滤器只匹配 A1644，不会改变其他键盘。"
            : keyboardFilterAvailable
                ? keyboardFilterError is null
                    ? "A1644 专用键盘过滤器已连接。设备级 Win / Alt 映射会在下次启动 Magic Control 时恢复。Fn 媒体键协议仍在验证。"
                    : $"A1644 过滤器已连接，但映射设置失败：{keyboardFilterError}"
                : "已检测到 A1644。专用键盘过滤器尚未签名部署；当前 Windows 键盘输入栈不会被修改。";

        var mouseDriver = _inputSettings.IsAppleWirelessMouseDriverInstalled;
        _mouseDriverStatus.Text = mouseDriver
            ? "已检测到 Apple 鼠标驱动。下方设置作用于所有鼠标；A1657 手势需真实触控帧验证。"
            : "可调整 Windows 全局鼠标设置；A1657 手势需 Windows 提供真实触控帧后验证。";
        _twoButtonClick.Enabled = mouseDriver;

        var ptp = _inputSettings.IsPrecisionTouchpadEnabled;
        _trackpadDriverStatus.Text = ptp
            ? "本机已启用 Windows 精确式触控板。若妙控板使用兼容的 PTP 驱动，可在下方配置 Windows 原生多指手势。"
            : "本机尚未启用 Windows 精确式触控板。使用原生多指手势需要兼容且已签名的妙控板 PTP 驱动。";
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

    private Task ApplyKeyboardLayoutAsync()
    {
        try
        {
            using var filter = new MagicKeyboardFilterClient();
            if (!filter.TryOpen())
                throw new InvalidOperationException("A1644 专用过滤器尚未签名并部署，未修改任何键盘设置。");
            filter.SetRules(CreateA1644AppleModifierMap());
            _settings.EnableA1644AppleModifierMap = true;
            _settings.Save();
            _status.Text = "已向 A1644 键盘过滤器应用 Win / Alt 映射。";
            MessageBox.Show(this, "A1644 专用 Win / Alt 映射已应用；其他键盘不受影响。",
                "A1644 键盘映射", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"键盘映射失败：{ex.Message}", "键盘设置失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        return Task.CompletedTask;
    }

    private Task RestoreKeyboardLayoutAsync()
    {
        try
        {
            using var filter = new MagicKeyboardFilterClient();
            if (!filter.TryOpen())
                throw new InvalidOperationException("A1644 专用过滤器尚未签名并部署，未修改任何键盘设置。");
            filter.SetRules(Array.Empty<MagicKeyboardMapRule>());
            _settings.EnableA1644AppleModifierMap = false;
            _settings.Save();
            MessageBox.Show(this, "已清除 A1644 专用映射，其他键盘不受影响。",
                "A1644 键盘映射", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"恢复键盘映射失败：{ex.Message}", "恢复失败",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        return Task.CompletedTask;
    }

    private static IReadOnlyList<MagicKeyboardMapRule> CreateA1644AppleModifierMap() => new[]
    {
        new MagicKeyboardMapRule(0x5B, 0x38, 0x0002, 0x0000),
        new MagicKeyboardMapRule(0x38, 0x5B, 0x0000, 0x0002),
        new MagicKeyboardMapRule(0x5C, 0x38, 0x0002, 0x0002),
        new MagicKeyboardMapRule(0x38, 0x5C, 0x0002, 0x0002)
    };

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
        _status.Text = "正在扫描 Windows HID 设备…";

        try
        {
            Interlocked.Exchange(ref _diagnosticsSessionId, 0);
            await _inputReader.StopAsync();
            _diagnosticsRunning = false;
            var devices = await Task.Run(_discovery.ScanAppleDevices);
            _deviceList.BeginUpdate();
            _deviceList.Items.Clear();
            foreach (var device in devices)
                AddDevice(device);
            _deviceList.EndUpdate();
            RefreshDevicePicker();

            if (deviceToRecover is not null)
                await TryRecoverDiagnosticsAsync(deviceToRecover, devices);
            else if (!_diagnosticsRunning)
            {
                var supportedMice = devices
                    .Where(MagicMouseTouchProcessor.IsSupportedDevice)
                    .ToArray();
                // Keep the A1657 read pump active so configured gestures work
                // without requiring the user to open the diagnostic command.
                // Ambiguous devices still require explicit user selection.
                if (supportedMice.Length == 1)
                {
                    var item = _deviceList.Items.Cast<ListViewItem>()
                        .FirstOrDefault(candidate => candidate.Tag is HidDeviceInfo device &&
                            string.Equals(device.DevicePath, supportedMice[0].DevicePath, StringComparison.OrdinalIgnoreCase));
                    if (item is not null)
                    {
                        item.Selected = true;
                        item.Focused = true;
                        _deviceSelector.SelectedItem = supportedMice[0];
                        await StartDiagnosticsAsync();
                    }
                }
            }

            _status.Text = devices.Count == 0
                ? "未发现 Apple 妙控设备。请确认蓝牙已开启、设备已配对。"
                : $"已连接 {devices.Count} 个 Apple HID 集合。";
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
        _refreshBatteryMenuItem.Enabled = false;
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

            var mouseBatteryText = FormatBatteryStatus(
                batteries.Where(x => x.DeviceName.Contains("Mouse", StringComparison.OrdinalIgnoreCase)),
                "Windows 未提供鼠标电量。A1657 与 USB‑C 妙控鼠标仅在读取到有效报告时显示。");
            var keyboardBatteryText = FormatBatteryStatus(
                batteries.Where(x => x.DeviceName.Contains("Keyboard", StringComparison.OrdinalIgnoreCase)),
                "Windows 未提供键盘电量。");
            _batteryStatus.Text = mouseBatteryText;
            foreach (var label in _batteryLabels)
                label.Text = keyboardBatteryText;
        }
        catch (Exception ex)
        {
            _batteryStatus.Text = $"电池状态暂不可用：{ex.Message}";
            foreach (var label in _batteryLabels)
                label.Text = $"电池状态暂不可用：{ex.Message}";
        }
        finally
        {
            _batteryRefreshRunning = false;
            _refreshBatteryMenuItem.Enabled = true;
        }
    }

    private static string FormatBatteryStatus(
        IEnumerable<DeviceBatteryStatus> statuses, string unavailableText)
    {
        var values = statuses
            .GroupBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .Select(status => $"{LocalizeBatteryDeviceName(status.DeviceName)}：{status.Percentage}%")
            .ToArray();
        return values.Length == 0 ? unavailableText : string.Join(Environment.NewLine, values);
    }

    private async Task StartDiagnosticsAsync()
    {
        if (_deviceList.SelectedItems.Count == 0 ||
            _deviceList.SelectedItems[0].Tag is not HidDeviceInfo device ||
            !device.SupportsInputDiagnostics)
        {
            MessageBox.Show(this, "未发现可诊断的鼠标或触控板 HID 集合。键盘集合不会打开。",
                "无法开始诊断", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _scanButton.Enabled = false;
        _diagnosticStatus.Text = "正在打开所选 HID 集合…";

        try
        {
            _lastTouchText = null;
            _lastGestureText = null;
            await _inputReader.StartAsync(device, gestureOptions: CreateGestureOptions());
            Interlocked.Exchange(ref _diagnosticsSessionId, _inputReader.SessionId);
            _diagnosticsDevice = device;
            _pendingReconnectDevice = null;
            _diagnosticsRunning = true;
            _diagnosticStatus.Text = MagicMouseTouchProcessor.IsSupportedDevice(device)
                ? _inputReader.IsUsingFilterCapture
                    ? "A1657 触控解析已启动（筛选驱动采集路径），等待 0x12 报告。"
                    : "A1657 触控解析已启动（直接 HID 读取），等待 0x12 报告；签名筛选驱动不可用。"
                : "输入诊断运行中：只统计报告长度并立即丢弃原始数据。";
        }
        catch (Exception ex)
        {
            _diagnosticsRunning = false;
            _diagnosticsDevice = null;
            _pendingReconnectDevice = null;
            Interlocked.Exchange(ref _diagnosticsSessionId, 0);
            _diagnosticStatus.Text = $"无法启动输入诊断：{ex.Message}";
        }
        finally
        {
            _scanButton.Enabled = true;
            UpdateDiagnosticButtons();
        }
    }

    private async Task StopDiagnosticsAsync()
    {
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
            _diagnosticStatus.Text = "所选设备已断开或匹配不唯一。正在等待原 HID 集合重新出现。";
            return;
        }

        try
        {
            await _inputReader.StartAsync(replacement, gestureOptions: CreateGestureOptions());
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
        }
        catch (Exception ex)
        {
            _diagnosticsDevice = previousDevice;
            _pendingReconnectDevice = previousDevice;
            _diagnosticsRunning = false;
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
            GestureKind.SingleFingerTap => "单指轻点",
            GestureKind.TwoFingerTap => "双指轻点",
            GestureKind.ThreeFingerTap => "三指轻点",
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
                    try
                    {
                        if (gesture.Kind == GestureKind.SingleFingerTap && _singleFingerTapClick.Checked)
                            GestureActionExecutor.ExecuteClick(MouseClickButton.Left);
                        else if (gesture.Kind == GestureKind.TwoFingerTap && _twoFingerTapClick.Checked)
                            GestureActionExecutor.ExecuteClick(MouseClickButton.Right);
                        else if (gesture.Kind == GestureKind.ThreeFingerTap && _threeFingerTapClick.Checked)
                            GestureActionExecutor.ExecuteClick(MouseClickButton.Middle);
                        else if (gesture.Kind is GestureKind.SwipeLeft or GestureKind.SwipeRight)
                        {
                            if (_enableSwipeNavigation.Checked)
                            {
                                var back = gesture.Kind == GestureKind.SwipeLeft;
                                if (_invertSwipeNavigation.Checked) back = !back;
                                GestureActionExecutor.ExecuteBrowserNavigation(back);
                            }
                        }
                        else if (gesture.Kind is GestureKind.SwipeUp or GestureKind.SwipeDown)
                        {
                            if (_enableDesktopSwipeActions.Checked)
                                GestureActionExecutor.Execute(gesture);
                        }
                        else
                        {
                            GestureActionExecutor.Execute(gesture);
                        }
                    }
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

        _startDiagnosticsMenuItem.Enabled = selectedCanRead && !_diagnosticsRunning;
        _stopDiagnosticsMenuItem.Enabled = _diagnosticsRunning || _pendingReconnectDevice is not null;
        _stopDiagnosticsMenuItem.Text = _pendingReconnectDevice is null ? "停止输入诊断" : "取消自动重连";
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
