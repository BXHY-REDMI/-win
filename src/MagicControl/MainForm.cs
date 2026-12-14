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
    private readonly ToolStripMenuItem _startupMenuItem = new("Start with Windows");
    private readonly ToolStripMenuItem _minimizeMenuItem = new("Close to notification area");
    private readonly System.Windows.Forms.Timer _deviceRefreshTimer = new() { Interval = 750 };
    private readonly System.Windows.Forms.Timer _batteryRefreshTimer = new() { Interval = 60000 };
    private bool _diagnosticsRunning;
    private bool _modeCommandRunning;
    private bool _scanRunning;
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
        Text = "Magic Control";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1060, 800);
        ClientSize = new Size(1100, 900);
        BackColor = Color.FromArgb(18, 20, 25);
        ForeColor = Color.FromArgb(238, 240, 244);
        Font = new Font("Segoe UI", 9.5F);

        var title = new Label
        {
            Text = "Magic Control",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 22F, FontStyle.Bold),
            Location = new Point(28, 18)
        };

        _status.AutoSize = true;
        _status.ForeColor = Color.FromArgb(170, 178, 190);
        _status.Location = new Point(32, 62);
        _status.Text = "Ready. Connect an Apple device and scan.";

        ConfigureButton(_scanButton, "Scan devices", new Point(28, 92), 140);
        _scanButton.Click += async (_, _) => await ScanDevicesAsync();
        ConfigureButton(_startDiagnosticsButton, "Start input test", new Point(182, 92), 150);
        _startDiagnosticsButton.Click += async (_, _) => await StartDiagnosticsAsync();
        ConfigureButton(_stopDiagnosticsButton, "Stop test", new Point(346, 92), 100);
        _stopDiagnosticsButton.Enabled = false;
        _stopDiagnosticsButton.BackColor = Color.FromArgb(75, 79, 88);
        _enableGestureActions.Text = "Enable Windows gesture actions";
        _enableGestureActions.AutoSize = true;
        _enableGestureActions.Location = new Point(470, 100);
        _enableGestureActions.Checked = _settings.EnableGestureActions;
        _enableGestureActions.ForeColor = Color.FromArgb(210, 218, 230);
        _enableGestureActions.CheckedChanged += (_, _) =>
        {
            _settings.EnableGestureActions = _enableGestureActions.Checked;
            try { _settings.Save(); }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Unable to save gesture preference",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        var gestureTip = new ToolTip();
        gestureTip.SetToolTip(_enableGestureActions,
            "When enabled: swipes switch virtual desktops / Task View / Show Desktop; two-finger movement scrolls; pinch zooms with Ctrl+wheel.");
        
        _deviceList.Location = new Point(28, 146);
        _deviceList.Size = new Size(1040, 250);
        _deviceList.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _deviceList.View = View.Details;
        _deviceList.FullRowSelect = true;
        _deviceList.GridLines = true;
        _deviceList.MultiSelect = false;
        _deviceList.BackColor = Color.FromArgb(29, 33, 41);
        _deviceList.ForeColor = Color.FromArgb(238, 240, 244);
        _deviceList.Columns.Add("Device", 250);
        _deviceList.Columns.Add("Collection", 180);
        _deviceList.Columns.Add("VID:PID", 100);
        _deviceList.Columns.Add("HID Usage", 170);
        _deviceList.Columns.Add("Report bytes (in/out/feature)", 260);
        _deviceList.SelectedIndexChanged += (_, _) => UpdateDiagnosticButtons();

        var mouseGroup = CreateGroup("Magic Mouse", new Point(28, 414), new Size(500, 208));
        _mouseDriverStatus.AutoSize = true;
        _mouseDriverStatus.Location = new Point(16, 28);
        _mouseDriverStatus.MaximumSize = new Size(460, 0);
        mouseGroup.Controls.Add(_mouseDriverStatus);

        AddLabel(mouseGroup, "Vertical scroll lines", new Point(16, 66));
        ConfigureNumeric(_verticalScrollLines, new Point(160, 62), 0, 100);
        _verticalScrollLines.Value = Math.Clamp(_inputSettings.VerticalScrollLines, 0, 100);
        mouseGroup.Controls.Add(_verticalScrollLines);
        AddLabel(mouseGroup, "Horizontal scroll", new Point(260, 66));
        ConfigureNumeric(_horizontalScrollLines, new Point(390, 62), 0, 100);
        _horizontalScrollLines.Value = Math.Clamp(_inputSettings.HorizontalScrollCharacters, 0, 100);
        mouseGroup.Controls.Add(_horizontalScrollLines);

        _twoButtonClick.Text = "Enable Apple two-button click (Boot Camp driver)";
        _twoButtonClick.AutoSize = true;
        _twoButtonClick.Location = new Point(16, 104);
        _twoButtonClick.Checked = _inputSettings.IsAppleTwoButtonClickEnabled;
        _twoButtonClick.Enabled = _inputSettings.IsAppleWirelessMouseDriverInstalled;
        mouseGroup.Controls.Add(_twoButtonClick);
        ConfigureButton(_applyMouseSettings, "Apply mouse settings", new Point(330, 100), 150);
        mouseGroup.Controls.Add(_applyMouseSettings);
        _applyMouseSettings.Click += (_, _) => ApplyMouseSettings();
        AddLabel(mouseGroup, "Pointer speed", new Point(16, 140));
        ConfigureNumeric(_pointerSpeed, new Point(160, 136), 1, 20);
        _pointerSpeed.Value = Math.Clamp(_inputSettings.PointerSpeed, 1, 20);
        mouseGroup.Controls.Add(_pointerSpeed);
        _swapMouseButtons.Text = "Swap left/right buttons (all mice)";
        _swapMouseButtons.AutoSize = true;
        _swapMouseButtons.Location = new Point(260, 140);
        _swapMouseButtons.Checked = _inputSettings.AreMouseButtonsSwapped;
        mouseGroup.Controls.Add(_swapMouseButtons);
        ConfigureButton(_mouseDriverGuideButton, "Open Windows mouse settings", new Point(16, 172), 190);
        mouseGroup.Controls.Add(_mouseDriverGuideButton);
        _mouseDriverGuideButton.Click += (_, _) => OpenExternal("ms-settings:mouse");
        ConfigureButton(_enableA1657Multitouch, "Enable A1657 multi-touch", new Point(216, 172), 260);
        _enableA1657Multitouch.BackColor = Color.FromArgb(78, 91, 115);
        mouseGroup.Controls.Add(_enableA1657Multitouch);
        _enableA1657Multitouch.Click += async (_, _) => await EnableA1657MultitouchAsync();
        var modeTip = new ToolTip();
        modeTip.SetToolTip(_enableA1657Multitouch,
            "Sends the documented F1 02 01 feature report only to the exact A1657 Bluetooth HID collection. It does not install a driver and does not prove touch reports are available.");

        var trackpadGroup = CreateGroup("Magic Trackpad", new Point(548, 414), new Size(520, 168));
        _trackpadDriverStatus.AutoSize = true;
        _trackpadDriverStatus.Location = new Point(16, 28);
        _trackpadDriverStatus.MaximumSize = new Size(480, 0);
        trackpadGroup.Controls.Add(_trackpadDriverStatus);
        ConfigureButton(_openTouchpadSettings, "Configure Windows gestures", new Point(16, 100), 220);
        trackpadGroup.Controls.Add(_openTouchpadSettings);
        _openTouchpadSettings.Click += (_, _) => WindowsInputSettingsService.OpenTouchpadSettings();
        ConfigureButton(_trackpadDriverButton, "Install signed PTP driver", new Point(250, 100), 220);
        trackpadGroup.Controls.Add(_trackpadDriverButton);
        _trackpadDriverButton.Click += async (_, _) => await InstallTrackpadDriverAsync();

        var keyboardGroup = CreateGroup("Magic Keyboard", new Point(28, 638), new Size(500, 150));
        AddLabel(keyboardGroup, "Apple modifier layout: swaps Command/Option behavior (Win/Alt).", new Point(16, 28));
        AddLabel(keyboardGroup, "Windows applies this to ALL keyboards; sign out or restart afterward.", new Point(16, 52));
        ConfigureButton(_applyKeyboardLayout, "Apply Apple modifier layout", new Point(16, 92), 220);
        ConfigureButton(_restoreKeyboardLayout, "Restore previous layout", new Point(250, 92), 220);
        keyboardGroup.Controls.Add(_applyKeyboardLayout);
        keyboardGroup.Controls.Add(_restoreKeyboardLayout);
        _applyKeyboardLayout.Click += async (_, _) => await ApplyKeyboardLayoutAsync();
        _restoreKeyboardLayout.Click += async (_, _) => await RestoreKeyboardLayoutAsync();

        var batteryGroup = CreateGroup("Battery", new Point(548, 638), new Size(520, 150));
        _batteryStatus.AutoSize = true;
        _batteryStatus.MaximumSize = new Size(480, 0);
        _batteryStatus.Location = new Point(16, 28);
        _batteryStatus.Text = "Checking Windows battery information…";
        batteryGroup.Controls.Add(_batteryStatus);

        _diagnosticStatus.AutoSize = true;
        _diagnosticStatus.ForeColor = Color.FromArgb(170, 190, 210);
        _diagnosticStatus.Location = new Point(32, 820);
        _diagnosticStatus.Text = "Input test is idle. Select a mouse or trackpad collection to begin.";

        Controls.Add(title);
        Controls.Add(_status);
        Controls.Add(_scanButton);
        Controls.Add(_startDiagnosticsButton);
        Controls.Add(_stopDiagnosticsButton);
        Controls.Add(_enableGestureActions);
        Controls.Add(_deviceList);
        Controls.Add(mouseGroup);
        Controls.Add(trackpadGroup);
        Controls.Add(keyboardGroup);
        Controls.Add(batteryGroup);
        Controls.Add(_diagnosticStatus);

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
                _status.Text = "Device connection changed. Refreshing device list…";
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
            _status.Text = "Automatic device notifications unavailable for: " + string.Join(", ", failures);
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
                MessageBox.Show(this, ex.Message, "Startup setting failed",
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
        menu.Items.Add("Open Magic Control", null, (_, _) => RestoreFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_startupMenuItem);
        menu.Items.Add(_minimizeMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, async (_, _) => await ExitApplicationAsync());

        _trayIcon.Icon = SystemIcons.Application;
        _trayIcon.Text = "Magic Control";
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.Visible = true;
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
    }

    private static GroupBox CreateGroup(string title, Point location, Size size)
    {
        return new GroupBox
        {
            Text = title,
            Location = location,
            Size = size,
            ForeColor = Color.FromArgb(220, 226, 236),
            BackColor = Color.FromArgb(23, 26, 32),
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
            ? "Apple mouse driver detected. This app can adjust Windows-wide pointer and wheel settings; raw touch exposure and A1657 gesture support have not been verified. Apple right-click preference is available only when the Boot Camp preference exists."
            : "Apple mouse driver not detected. Windows pointer and wheel settings remain available. A1657 touch gestures remain unverified until Windows exposes and the app decodes the device's 0x12 touch report.";
        _twoButtonClick.Enabled = mouseDriver;

        var ptp = _inputSettings.IsPrecisionTouchpadEnabled;
        _trackpadDriverStatus.Text = ptp
            ? "Windows Precision Touchpad is enabled on this PC. If the Magic Trackpad is using a PTP driver, configure native multi-finger gestures below."
            : "Windows Precision Touchpad is not enabled on this PC. A compatible signed Magic Trackpad PTP driver is required for native multi-finger gestures.";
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
                "A single supported A1657 Bluetooth vendor collection with a 3-byte feature report is required. No command was sent.",
                "A1657 multi-touch unavailable", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var answer = MessageBox.Show(this,
            "Send the documented A1657 Bluetooth feature report F1 02 01 to the matching A1657 HID collection? This is an explicit, one-shot device command. It does not install or replace a driver. Windows accepting the request does not prove multi-touch mode is active; an A1657 input report with ID 0x12 must be observed afterward. Continue?",
            "Enable A1657 multi-touch mode", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes)
            return;

        _modeCommandRunning = true;
        UpdateDiagnosticButtons();
        _status.Text = "Sending the one-shot A1657 multi-touch feature report…";
        try
        {
            var result = await _mouseModeService.EnableA1657MultitouchAsync(devices);
            _status.Text = result.Message;
            var detail = result.WasAccepted
                ? result.Message + Environment.NewLine + Environment.NewLine +
                  "Next: start the input test for the A1657 mouse collection. Multi-touch is active only after a real 0x12 touch report is decoded."
                : result.Message + (result.NativeErrorCode is int code
                    ? Environment.NewLine + $"Windows error: {code}."
                    : string.Empty);

            MessageBox.Show(this, detail,
                result.WasAccepted ? "A1657 command accepted by Windows HID" : "A1657 multi-touch request not confirmed",
                MessageBoxButtons.OK,
                result.WasAccepted ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            _status.Text = "A1657 multi-touch request failed.";
            MessageBox.Show(this, ex.Message, "A1657 multi-touch request failed",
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
                "Windows scroll speed, pointer speed and left/right button order were updated. These Windows settings affect all mice on this PC. Apple two-button click is stored in the Boot Camp driver preferences. A1657 multi-touch gesture support remains unconfirmed until its 0x12 touch input report is observed.",
                "Mouse settings applied", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to apply mouse settings",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task ApplyKeyboardLayoutAsync()
    {
        var answer = MessageBox.Show(this,
            "This changes the Windows Scancode Map for the entire PC, not just the Magic Keyboard. It swaps the Windows and Alt modifier keys on every keyboard and requires sign-out or restart. Your previous mapping will be backed up for restoration. Continue?",
            "Apply system-wide keyboard layout", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes)
            return;

        try
        {
            using var worker = AppleKeyboardLayoutService.StartElevatedWorker("--apply-apple-keymap");
            await worker.WaitForExitAsync();
            if (worker.ExitCode != 0)
                throw new InvalidOperationException("Windows rejected the keyboard layout change. The previous mapping remains backed up.");
            MessageBox.Show(this, "The Apple modifier layout was applied. Sign out or restart Windows for it to take effect.",
                "Keyboard layout", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user cancelled the UAC prompt.
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Keyboard mapping failed",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task RestoreKeyboardLayoutAsync()
    {
        if (MessageBox.Show(this,
            "Restore the keyboard mapping that was saved before Magic Control changed it? This also affects every keyboard and requires sign-out or restart.",
            "Restore keyboard layout", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        try
        {
            using var worker = AppleKeyboardLayoutService.StartElevatedWorker("--restore-apple-keymap");
            await worker.WaitForExitAsync();
            if (worker.ExitCode != 0)
                throw new InvalidOperationException("Windows could not restore the saved keyboard mapping.");
            MessageBox.Show(this, "The previous mapping was restored. Sign out or restart Windows for it to take effect.",
                "Keyboard layout", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // The user cancelled the UAC prompt.
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Keyboard restore failed",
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
            MessageBox.Show(ex.Message, "Unable to open web page",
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
        _status.Text = "Scanning Windows HID interfaces…";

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

            if (deviceToRecover is not null)
                await TryRecoverDiagnosticsAsync(deviceToRecover, devices);

            _status.Text = devices.Count == 0
                ? "Scan complete. No Apple HID devices were found."
                : $"Scan complete. Found {devices.Count} Apple HID collection(s).";
            if (deviceToRecover is null)
                _diagnosticStatus.Text = "Input test is idle. Select a mouse or trackpad collection to begin.";
            RefreshFeatureStatus();
        }
        catch (Exception ex)
        {
            _status.Text = $"Device scan failed: {ex.Message}";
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
            .Any(device => device.DeviceType.Contains("Trackpad", StringComparison.OrdinalIgnoreCase));

        var prompt = hasTrackpad
            ? "Magic Trackpad detected. Magic Control will download the upstream Windows 11 AMD64 Microsoft-signed Precision Touchpad driver, verify its catalog signature, then ask Windows for administrator approval to install it.\n\nIf Magic Utilities, Trackpad++, or an older Apple trackpad driver is installed, remove the conflicting driver first. The upstream driver is GPL-2.0 and is downloaded directly; it is not bundled with Magic Control. Continue?"
            : "No Magic Trackpad collection is currently detected. You can still install the upstream Windows 11 AMD64 Microsoft-signed Precision Touchpad driver. It will only bind to supported hardware. The installer will verify the catalog signature and ask for administrator approval. Remove conflicting Magic Utilities, Trackpad++, or older Apple trackpad drivers first. Continue?";

        if (MessageBox.Show(this, prompt, "Install signed Magic Trackpad driver",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        _trackpadDriverButton.Enabled = false;
        try
        {
            var progress = new Progress<string>(message => _trackpadDriverStatus.Text = message);
            var installer = new TrackpadDriverInstaller();
            var prepared = await installer.DownloadAndPrepareAsync(progress);

            _trackpadDriverStatus.Text = $"Driver {prepared.Version} verified. Requesting administrator approval…";
            using var worker = TrackpadDriverInstaller.StartElevatedInstall(prepared.InfPath);
            await worker.WaitForExitAsync();

            if (worker.ExitCode != 0 && worker.ExitCode != 3010)
                throw new InvalidOperationException($"Windows PnPUtil failed with exit code {worker.ExitCode}.");

            _trackpadDriverStatus.Text = worker.ExitCode == 3010
                ? "Driver installed. Windows requested a restart to finish activation."
                : "Signed driver installed. Reconnect the Magic Trackpad if gestures are not active yet.";

            MessageBox.Show(this,
                worker.ExitCode == 3010
                    ? "The signed Magic Trackpad driver was installed. Restart Windows to complete activation."
                    : "The signed Magic Trackpad driver was installed. Reconnect the trackpad, then configure gestures in Windows Settings.",
                "Trackpad driver installed", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshFeatureStatus();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            _trackpadDriverStatus.Text = "Driver installation was cancelled at the Windows administrator prompt.";
        }
        catch (Exception ex)
        {
            _trackpadDriverStatus.Text = $"Driver installation failed: {ex.Message}";
            MessageBox.Show(this, ex.Message, "Trackpad driver installation failed",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _trackpadDriverButton.Enabled = true;
        }
    }

    private async Task RefreshBatteryStatusAsync()
    {
        if (_shutdownStarted)
            return;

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
                ? "No battery percentage is currently exposed. A1657 report 0x90 is an experimental read-only Bluetooth probe; USB-C Magic Mouse (2024, PID 0323) uses a separately characterised report."
                : string.Join(Environment.NewLine, batteries
                    .GroupBy(x => x.DeviceName, StringComparer.OrdinalIgnoreCase)
                    .Select(x => $"{x.First().DeviceName}: {x.First().Percentage}%"));
        }
        catch (Exception ex)
        {
            _batteryStatus.Text = $"Battery status unavailable: {ex.Message}";
        }
    }

    private async Task StartDiagnosticsAsync()
    {
        if (_deviceList.SelectedItems.Count == 0 ||
            _deviceList.SelectedItems[0].Tag is not HidDeviceInfo device)
            return;

        _startDiagnosticsButton.Enabled = false;
        _scanButton.Enabled = false;
        _diagnosticStatus.Text = "Opening selected HID collection…";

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
                    ? "A1657 decoder active through the optional kernel-filter capture path. Waiting for report 0x12 frames."
                    : "A1657 decoder active through direct HID reads. Waiting for report 0x12 frames; the optional signed filter is not available."
                : "Input test running. Raw reports are counted and discarded for this device.";
            _stopDiagnosticsButton.Enabled = true;
        }
        catch (Exception ex)
        {
            _diagnosticsRunning = false;
            _diagnosticsDevice = null;
            _pendingReconnectDevice = null;
            Interlocked.Exchange(ref _diagnosticsSessionId, 0);
            _diagnosticStatus.Text = $"Input test could not start: {ex.Message}";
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
        _diagnosticStatus.Text = "Stopping input test…";
        Interlocked.Exchange(ref _diagnosticsSessionId, 0);
        await _inputReader.StopAsync();
        _diagnosticsRunning = false;
        _diagnosticsDevice = null;
        _pendingReconnectDevice = null;
        _diagnosticStatus.Text = "Input test stopped. Raw reports were not stored.";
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
            _diagnosticStatus.Text = "Selected device is disconnected or ambiguous. Waiting for its exact HID collection to return.";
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
                    ? "A1657 input diagnostics resumed after reconnect; waiting for report 0x12 frames."
                    : "A1657 direct HID diagnostics resumed after reconnect; waiting for report 0x12 frames."
                : "Input diagnostics resumed for the same uniquely matched HID collection.";
            _stopDiagnosticsButton.Enabled = true;
        }
        catch (Exception ex)
        {
            _diagnosticsDevice = previousDevice;
            _pendingReconnectDevice = previousDevice;
            _diagnosticsRunning = false;
            _stopDiagnosticsButton.Enabled = true;
            _diagnosticStatus.Text = $"Automatic reconnect detected, but input recovery failed: {ex.Message}";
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
                        ? $" · A1657 decode: {e.TouchReportsDecoded:N0} touch / {e.TouchReportsRejected:N0} other"
                        : string.Empty;
                    _diagnosticStatus.Text =
                        $"Input test running · reads: {e.ReadOperations:N0} · latest read: {e.BytesRead} bytes · {e.Timestamp:HH:mm:ss}" +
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
        var contactText = $"decoded touch contacts: {e.Frame.Touches.Count(t => t.IsTouching)}";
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
            GestureKind.TwoFingerScroll => $"gesture: two-finger scroll ({gesture.DeltaX:0}, {gesture.DeltaY:0})",
            GestureKind.PinchIn or GestureKind.PinchOut => $"gesture: {gesture.Kind} ({gesture.ScaleDelta:P0})",
            _ => $"gesture: {gesture.Kind}"
        };
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                _lastGestureText = gestureText;
                _diagnosticStatus.Text = $"A1657 touch gesture recognized · {gestureText}";
                if (_enableGestureActions.Checked)
                {
                    try { GestureActionExecutor.Execute(gesture); }
                    catch (Exception ex) { _status.Text = $"Gesture action failed: {ex.Message}"; }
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
                _diagnosticStatus.Text = $"Input read stopped: {e.Exception.Message}";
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
        _stopDiagnosticsButton.Text = _pendingReconnectDevice is null ? "Stop test" : "Cancel reconnect";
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
