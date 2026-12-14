using System.Drawing.Drawing2D;

namespace MagicControl;

internal sealed class ProductIllustrationPanel : Panel
{
    private readonly string _kind;

    public ProductIllustrationPanel(string kind)
    {
        _kind = kind;
        BackColor = Color.White;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.Clear(BackColor);
        if (_kind == "mouse")
            DrawMouse(graphics);
        else if (_kind == "keyboard")
            DrawKeyboard(graphics);
        else
            DrawTrackpad(graphics);
    }

    private void DrawMouse(Graphics graphics)
    {
        var width = Math.Min(150, ClientSize.Width * 0.38f);
        var height = Math.Min(320, ClientSize.Height * 0.88f);
        var rect = new RectangleF((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
        using var shadow = new SolidBrush(Color.FromArgb(25, 35, 43, 52));
        graphics.FillEllipse(shadow, rect.X - 7, rect.Y + height - 16, width + 14, 24);
        using var path = Rounded(rect, width * 0.44f);
        using var fill = new LinearGradientBrush(rect, Color.White, Color.FromArgb(229, 232, 235), LinearGradientMode.Horizontal);
        using var outline = new Pen(Color.FromArgb(165, 168, 171), 2f);
        graphics.FillPath(fill, path);
        graphics.DrawPath(outline, path);
        using var split = new Pen(Color.FromArgb(182, 185, 188), 1.2f);
        graphics.DrawLine(split, rect.Left + 2, rect.Top + height * 0.23f, rect.Right - 2, rect.Top + height * 0.23f);
        using var logo = new SolidBrush(Color.FromArgb(188, 191, 194));
        var center = new PointF(rect.Left + width / 2, rect.Top + height * 0.75f);
        graphics.FillEllipse(logo, center.X - 12, center.Y - 11, 19, 20);
        graphics.FillEllipse(Brushes.White, center.X + 2, center.Y - 17, 12, 12);
        graphics.FillEllipse(logo, center.X + 4, center.Y - 14, 7, 7);
    }

    private void DrawTrackpad(Graphics graphics)
    {
        var width = Math.Min(ClientSize.Width * 0.74f, 520);
        var height = Math.Min(ClientSize.Height * 0.54f, 300);
        var rect = new RectangleF((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
        using var path = Rounded(rect, 20);
        using var fill = new LinearGradientBrush(rect, Color.White, Color.FromArgb(232, 234, 236), LinearGradientMode.Vertical);
        using var outline = new Pen(Color.FromArgb(164, 168, 172), 2f);
        graphics.FillPath(fill, path);
        graphics.DrawPath(outline, path);
        using var line = new Pen(Color.FromArgb(209, 211, 213), 1f);
        graphics.DrawLine(line, rect.Left + 10, rect.Bottom - 26, rect.Right - 10, rect.Bottom - 26);
    }

    private void DrawKeyboard(Graphics graphics)
    {
        var width = Math.Min(ClientSize.Width - 20, 720f);
        var height = Math.Min(ClientSize.Height - 20, 290f);
        if (width <= 0 || height <= 0)
            return;
        var x = (ClientSize.Width - width) / 2;
        var y = (ClientSize.Height - height) / 2;
        using var body = Rounded(new RectangleF(x, y, width, height), 8);
        using var bodyFill = new SolidBrush(Color.FromArgb(237, 238, 239));
        using var bodyOutline = new Pen(Color.FromArgb(135, 139, 143), 2f);
        graphics.FillPath(bodyFill, body);
        graphics.DrawPath(bodyOutline, body);

        var rows = new[]
        {
            "ESC F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12",
            "§ 1 2 3 4 5 6 7 8 9 0 - = DELETE",
            "TAB Q W E R T Y U I O P [ ] \\\\",
            "CAPS A S D F G H J K L ; ' RETURN",
            "SHIFT Z X C V B N M , . / SHIFT",
            "FN CTRL ALT CMD SPACE CMD ALT ◀ ▲ ▼"
        };
        var gap = Math.Max(2f, width / 180f);
        var keyHeight = (height - 20 - gap * (rows.Length - 1)) / rows.Length;
        for (var row = 0; row < rows.Length; row++)
        {
            var keys = rows[row].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var keyWidth = (width - 20 - gap * (keys.Length - 1)) / keys.Length;
            var total = keys.Length * keyWidth + (keys.Length - 1) * gap;
            var left = x + (width - total) / 2;
            for (var col = 0; col < keys.Length; col++)
            {
                var keyRect = new RectangleF(left + col * (keyWidth + gap), y + 9 + row * (keyHeight + gap), keyWidth, keyHeight);
                using var keyPath = Rounded(keyRect, 3);
                using var keyFill = new SolidBrush(Color.White);
                using var keyOutline = new Pen(Color.FromArgb(150, 153, 156), 0.8f);
                graphics.FillPath(keyFill, keyPath);
                graphics.DrawPath(keyOutline, keyPath);
                if (keyWidth > 17)
                {
                    using var text = new SolidBrush(Color.FromArgb(86, 89, 92));
                    using var font = new Font("Segoe UI", Math.Max(4f, Math.Min(7f, keyHeight * 0.3f)), FontStyle.Regular);
                    graphics.DrawString(keys[col], font, text, keyRect, new StringFormat
                    {
                        Alignment = StringAlignment.Center,
                        LineAlignment = StringAlignment.Center,
                        Trimming = StringTrimming.EllipsisCharacter,
                        FormatFlags = StringFormatFlags.NoWrap
                    });
                }
            }
        }
    }

    private static GraphicsPath Rounded(RectangleF rectangle, float radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Max(1, radius * 2);
        path.AddArc(rectangle.X, rectangle.Y, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Y, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.X, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}
