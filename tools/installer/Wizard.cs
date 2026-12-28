using System.Drawing.Drawing2D;

namespace TodayPanelSetup;

static class Wizard
{
    public static readonly Color Ink = Color.FromArgb(27, 53, 62);
    public static readonly Color Muted = Color.FromArgb(82, 106, 114);
    public static readonly Color Teal = Color.FromArgb(12, 104, 103);

    public static void Prepare(Form form, string caption, int width, int height)
    {
        form.AutoScaleDimensions = new SizeF(96, 96);
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.Text = caption;
        form.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        form.FormBorderStyle = FormBorderStyle.FixedSingle;
        form.MaximizeBox = false;
        form.StartPosition = FormStartPosition.CenterScreen;
        form.Font = new Font("Microsoft YaHei UI", 9.5f);
        form.BackColor = Color.White;
        form.ForeColor = Ink;
        form.ClientSize = new Size(width, height);
    }

    public static Label Caption(string text, int x, int y, float size, bool bold = false) => new()
    {
        Text = text, Location = new Point(x, y), AutoSize = true,
        Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = bold ? Ink : Muted
    };

    public static Button Action(string title, int x, int y, int width, bool primary = false)
    {
        var button = new Button
        {
            Text = title, Location = new Point(x, y), Size = new Size(width, 36),
            ForeColor = primary ? Color.White : Ink, BackColor = primary ? Teal : Color.White,
            FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(204, 219, 221);
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(9, 86, 87) : Color.Honeydew;
        return button;
    }

    public static bool Confirm(Form owner)
    {
        using var card = new Form();
        Prepare(card, Program.AppName, 436, 232);
        card.StartPosition = FormStartPosition.CenterParent;
        card.ShowInTaskbar = card.MinimizeBox = false;
        var back = Action("返回", 184, 164, 86);
        var next = Action("开始安装", 280, 164, 124, true);
        next.DialogResult = DialogResult.OK;
        back.DialogResult = DialogResult.Cancel;
        card.Controls.AddRange([new Landscape(144, 232, false),
            Caption("生日快乐！", 175, 32, 20, true),
            Caption("愿新的一岁，有忙碌的充实，", 178, 88, 10),
            Caption("也有留给自己的好时光。", 178, 113, 10), next, back]);
        card.AcceptButton = next;
        card.CancelButton = back;
        return card.ShowDialog(owner) == DialogResult.OK;
    }
}

sealed class Landscape : Control
{
    readonly bool _title;

    public Landscape(int width, int height, bool title)
    {
        _title = title;
        Size = new Size(width, height);
        DoubleBuffered = true;
        TabStop = false;
        SetStyle(ControlStyles.Selectable, false);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.ScaleTransform(Width / 246f, Height / 420f);
        using var sky = new LinearGradientBrush(new Rectangle(0, 0, 246, 420),
            Color.FromArgb(16, 62, 79), Color.FromArgb(255, 219, 164), 90f);
        sky.InterpolationColors = new ColorBlend
        {
            Colors = [Color.FromArgb(12, 54, 69), Color.FromArgb(49, 126, 137),
                Color.FromArgb(255, 226, 176), Color.FromArgb(247, 161, 112)],
            Positions = [0, .38f, .65f, 1]
        };
        g.FillRectangle(sky, 0, 0, 246, 420);
        using var orbit = new Pen(Color.FromArgb(65, Color.White), 1);
        foreach (int r in new[] { 65, 94, 127 })
            g.DrawEllipse(orbit, 157 - r, 242 - r, r * 2, r * 2);
        using var sun = new SolidBrush(Color.FromArgb(255, 244, 203));
        g.FillEllipse(sun, 119, 204, 76, 76);
        foreach (var (x, y) in new[] { (40, 175), (203, 86), (184, 137), (64, 229), (213, 174), (110, 151) })
            g.FillEllipse(sun, x, y, 2, 2);

        void Ridge(int rgb, params Point[] points)
        {
            using var brush = new SolidBrush(Color.FromArgb(255, Color.FromArgb(rgb)));
            g.FillPolygon(brush, points);
        }
        Ridge(0x679696, new(0,236), new(29,248), new(62,228), new(79,242), new(89,239),
            new(147,275), new(195,247), new(206,250), new(246,222), new(246,420), new(0,420));
        Ridge(0x367579, new(0,217), new(53,256), new(73,259), new(150,301), new(246,327), new(246,420), new(0,420));
        Ridge(0x185562, new(0,347), new(86,307), new(164,284), new(181,273), new(198,270),
            new(246,247), new(246,420), new(0,420));
        Ridge(0x0d3948, new(0,283), new(54,307), new(122,348), new(246,369), new(246,420), new(0,420));
        var random = new Random(12);
        for (int x = 0; x < 246; x += 4)
        {
            int y = 385 - x / 4, h = random.Next(9, 27) + x / 9;
            for (int k = 1; k <= 3; k++)
            {
                int w = k * h / 13, b = y - h + k * h / 3;
                Ridge(0x092f3d, new(x-w,b), new(x,b-h/2), new(x+w,b), new(x+w,420), new(x-w,420));
            }
        }
        if (!_title) return;
        using var name = new Font("Microsoft YaHei UI", 30, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString("T O D A Y   /   P A N E L", small, Brushes.White, 28, 37);
        g.DrawString(Program.AppName, name, Brushes.White, 24, 60);
        g.DrawString($"v{Program.AppVersion}    ·    Windows x64", small, Brushes.White, 28, 373);
    }
}
