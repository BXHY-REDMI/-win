namespace MagicControl;

public sealed class MainForm : Form
{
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
            Location = new Point(32, 28)
        };

        var status = new Label
        {
            Text = "Device discovery foundation — hardware detection is not yet implemented.",
            AutoSize = true,
            ForeColor = Color.FromArgb(170, 178, 190),
            Location = new Point(36, 88)
        };

        var panel = new Panel
        {
            Location = new Point(32, 136),
            Size = new Size(800, 180),
            BackColor = Color.FromArgb(29, 33, 41),
            BorderStyle = BorderStyle.FixedSingle
        };

        var panelTitle = new Label
        {
            Text = "Connected Apple devices",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 13F, FontStyle.Bold),
            Location = new Point(20, 20)
        };

        var emptyState = new Label
        {
            Text = "No device scan has been run yet.",
            AutoSize = true,
            ForeColor = Color.FromArgb(170, 178, 190),
            Location = new Point(20, 68)
        };

        panel.Controls.Add(panelTitle);
        panel.Controls.Add(emptyState);
        Controls.Add(title);
        Controls.Add(status);
        Controls.Add(panel);
    }
}
