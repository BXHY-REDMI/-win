using MagicControl.Models;
using MagicControl.Services;

namespace MagicControl;

public sealed class MainForm : Form
{
    private readonly HidDeviceDiscoveryService _discovery = new();
    private readonly ListView _deviceList = new();
    private readonly Label _status = new();
    private readonly Button _scanButton = new();

    public MainForm()
    {
        Text = "Magic Control";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 600);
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

        _scanButton.Text = "Scan devices";
        _scanButton.Location = new Point(32, 116);
        _scanButton.Size = new Size(150, 38);
        _scanButton.FlatStyle = FlatStyle.Flat;
        _scanButton.BackColor = Color.FromArgb(48, 104, 190);
        _scanButton.ForeColor = Color.White;
        _scanButton.FlatAppearance.BorderSize = 0;
        _scanButton.Click += async (_, _) => await ScanDevicesAsync();

        _deviceList.Location = new Point(32, 174);
        _deviceList.Size = new Size(820, 330);
        _deviceList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _deviceList.View = View.Details;
        _deviceList.FullRowSelect = true;
        _deviceList.GridLines = true;
        _deviceList.BackColor = Color.FromArgb(29, 33, 41);
        _deviceList.ForeColor = Color.FromArgb(238, 240, 244);
        _deviceList.Columns.Add("Device", 260);
        _deviceList.Columns.Add("Category", 180);
        _deviceList.Columns.Add("Vendor ID", 110);
        _deviceList.Columns.Add("Product ID", 110);
        _deviceList.Columns.Add("Manufacturer", 140);

        var note = new Label
        {
            Text = "Discovery only: input reports, gestures, battery data and device control are not implemented yet.",
            AutoSize = true,
            ForeColor = Color.FromArgb(170, 178, 190),
            Location = new Point(36, 520),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left
        };

        Controls.Add(title);
        Controls.Add(_status);
        Controls.Add(_scanButton);
        Controls.Add(_deviceList);
        Controls.Add(note);
    }

    private async Task ScanDevicesAsync()
    {
        _scanButton.Enabled = false;
        _status.Text = "Scanning Windows HID interfaces…";
        _deviceList.Items.Clear();

        try
        {
            var devices = await Task.Run(_discovery.ScanAppleDevices);
            foreach (var device in devices)
                AddDevice(device);

            _status.Text = devices.Count == 0
                ? "Scan complete. No Apple HID devices were found."
                : $"Scan complete. Found {devices.Count} Apple HID interface(s).";
        }
        catch (Exception ex)
        {
            _status.Text = $"Device scan failed: {ex.Message}";
        }
        finally
        {
            _scanButton.Enabled = true;
        }
    }

    private void AddDevice(HidDeviceInfo device)
    {
        var item = new ListViewItem(device.DisplayName);
        item.SubItems.Add(device.DeviceType);
        item.SubItems.Add($"0x{device.VendorId:X4}");
        item.SubItems.Add($"0x{device.ProductId:X4}");
        item.SubItems.Add(string.IsNullOrWhiteSpace(device.Manufacturer) ? "Unknown" : device.Manufacturer);
        item.Tag = device;
        _deviceList.Items.Add(item);
    }
}
