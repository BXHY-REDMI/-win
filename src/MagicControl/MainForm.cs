using MagicControl.Models;
using MagicControl.Services;

namespace MagicControl;

public sealed class MainForm : Form
{
    private readonly HidDeviceDiscoveryService _discovery = new();
    private readonly HidInputReportReader _inputReader = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly ListView _deviceList = new();
    private readonly Label _status = new();
    private readonly Label _diagnosticStatus = new();
    private readonly Button _scanButton = new();
    private readonly Button _startDiagnosticsButton = new();
    private readonly Button _stopDiagnosticsButton = new();
    private readonly NotifyIcon _trayIcon = new();
    private readonly ToolStripMenuItem _startupMenuItem = new("Start with Windows");
    private readonly ToolStripMenuItem _minimizeMenuItem = new("Close to notification area");
    private bool _diagnosticsRunning;
    private bool _allowClose;
    private bool _shutdownStarted;
    private readonly bool _startHidden;

    public MainForm(bool startHidden = false)
    {
        _startHidden = startHidden;
        Text = "Magic Control";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(980, 680);
        BackColor = Color.FromArgb(18, 20, 25);
        ForeColor = Color.FromArgb(238, 240, 244);
        Font = new Font("Segoe UI", 10F);

        var title = new Label
        {
            Text = "Magic Control",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 22F, FontStyle.Bold),
            Location = new Point(32, 24)
        };

        _status.AutoSize = true;
        _status.ForeColor = Color.FromArgb(170, 178, 190);
        _status.Location = new Point(36, 78);
        _status.Text = "Ready. Connect an Apple device and scan.";

        ConfigureButton(_scanButton, "Scan devices", new Point(32, 116), 150);
        _scanButton.BackColor = Color.FromArgb(48, 104, 190);
        _scanButton.Click += async (_, _) => await ScanDevicesAsync();

        ConfigureButton(_startDiagnosticsButton, "Start input test", new Point(198, 116), 160);
        _startDiagnosticsButton.Click += async (_, _) => await StartDiagnosticsAsync();

        ConfigureButton(_stopDiagnosticsButton, "Stop", new Point(372, 116), 100);
        _stopDiagnosticsButton.BackColor = Color.FromArgb(75, 79, 88);
        _stopDiagnosticsButton.Enabled = false;
        _stopDiagnosticsButton.Click += async (_, _) => await StopDiagnosticsAsync();

        _deviceList.Location = new Point(32, 174);
        _deviceList.Size = new Size(900, 350);
        _deviceList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _deviceList.View = View.Details;
        _deviceList.FullRowSelect = true;
        _deviceList.GridLines = true;
        _deviceList.MultiSelect = false;
        _deviceList.BackColor = Color.FromArgb(29, 33, 41);
        _deviceList.ForeColor = Color.FromArgb(238, 240, 244);
        _deviceList.Columns.Add("Device", 220);
        _deviceList.Columns.Add("Collection", 180);
        _deviceList.Columns.Add("VID:PID", 100);
        _deviceList.Columns.Add("HID Usage", 160);
        _deviceList.Columns.Add("Report bytes (in/out/feature)", 220);
        _deviceList.SelectedIndexChanged += (_, _) => UpdateDiagnosticButtons();

        _diagnosticStatus.AutoSize = true;
        _diagnosticStatus.ForeColor = Color.FromArgb(170, 190, 210);
        _diagnosticStatus.Location = new Point(36, 540);
        _diagnosticStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _diagnosticStatus.Text = "Input test is idle. Select a mouse or trackpad collection to begin.";

        var note = new Label
        {
            Text = "The input test counts read operations and byte lengths only. Raw reports are discarded; keyboard input is never captured.",
            AutoSize = true,
            ForeColor = Color.FromArgb(170, 178, 190),
            Location = new Point(36, 578),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left
        };

        Controls.Add(title);
        Controls.Add(_status);
        Controls.Add(_scanButton);
        Controls.Add(_startDiagnosticsButton);
        Controls.Add(_stopDiagnosticsButton);
        Controls.Add(_deviceList);
        Controls.Add(_diagnosticStatus);
        Controls.Add(note);

        InitializeTrayIcon();
        _inputReader.ReportRead += InputReader_ReportRead;
        _inputReader.ReadError += InputReader_ReadError;
        FormClosing += MainForm_FormClosing;
        Shown += (_, _) =>
        {
            if (_startHidden)
                HideToTray();
        };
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
                _startupMenuItem.CheckedChanged -= StartupMenuItem_CheckedChangedPlaceholder;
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

    // Placeholder used only to keep the event handler declaration compile-time explicit.
    private void StartupMenuItem_CheckedChangedPlaceholder(object? sender, EventArgs e) { }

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
        await _inputReader.DisposeAsync();
        _allowClose = true;
        _trayIcon.Visible = false;
        Close();
    }

    private static void ConfigureButton(Button button, string text, Point location, int width)
    {
        button.Text = text;
        button.Location = location;
        button.Size = new Size(width, 38);
        button.FlatStyle = FlatStyle.Flat;
        button.BackColor = Color.FromArgb(48, 104, 190);
        button.ForeColor = Color.White;
        button.FlatAppearance.BorderSize = 0;
    }

    private async Task ScanDevicesAsync()
    {
        _scanButton.Enabled = false;
        _startDiagnosticsButton.Enabled = false;
        _status.Text = "Scanning Windows HID interfaces…";
        _deviceList.Items.Clear();

        try
        {
            await _inputReader.StopAsync();
            _diagnosticsRunning = false;
            _stopDiagnosticsButton.Enabled = false;

            var devices = await Task.Run(_discovery.ScanAppleDevices);
            foreach (var device in devices)
                AddDevice(device);

            _status.Text = devices.Count == 0
                ? "Scan complete. No Apple HID devices were found."
                : $"Scan complete. Found {devices.Count} Apple HID interface(s).";
            _diagnosticStatus.Text = "Input test is idle. Select a mouse or trackpad collection to begin.";
        }
        catch (Exception ex)
        {
            _status.Text = $"Device scan failed: {ex.Message}";
        }
        finally
        {
            _scanButton.Enabled = true;
            UpdateDiagnosticButtons();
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
            await _inputReader.StartAsync(device);
            _diagnosticsRunning = true;
            _diagnosticStatus.Text = "Input test running. Move or touch the selected device.";
            _stopDiagnosticsButton.Enabled = true;
        }
        catch (Exception ex)
        {
            _diagnosticsRunning = false;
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
        await _inputReader.StopAsync();
        _diagnosticsRunning = false;
        _diagnosticStatus.Text = "Input test stopped. Raw reports were not stored.";
        UpdateDiagnosticButtons();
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
                    _diagnosticStatus.Text =
                        $"Input test running · reads: {e.ReadOperations:N0} · latest read: {e.BytesRead} bytes · {e.Timestamp:HH:mm:ss}";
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
        _stopDiagnosticsButton.Enabled = _diagnosticsRunning;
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
        await _inputReader.DisposeAsync();
        _allowClose = true;
        _trayIcon.Visible = false;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        base.Dispose(disposing);
    }
}
