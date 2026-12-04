using System.Drawing;
using System.Windows.Forms;

internal static class DialogStyle
{
    internal static readonly Color Canvas = Color.FromArgb(245, 244, 250);
    internal static readonly Color Ink = Color.FromArgb(35, 29, 52);
    internal static readonly Color Muted = Color.FromArgb(99, 91, 117);
    internal static readonly Color Accent = Color.FromArgb(99, 65, 170);
    internal static readonly Color Tint = Color.FromArgb(238, 231, 251);
    internal static readonly Color Line = Color.FromArgb(230, 224, 240);

    internal static void SetUp(Form form, string title, Size size, Size minimum)
    {
        form.Text = title;
        form.Icon = Program.AppIcon;
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.AutoScaleDimensions = new SizeF(96, 96);
        form.Font = new Font("Segoe UI", 9.5f);
        form.ClientSize = size;
        form.MinimumSize = minimum;
        form.StartPosition = FormStartPosition.CenterParent;
        form.BackColor = Canvas;
        form.ForeColor = Ink;
    }

    internal static Label Label(string text, float size = 9.5f, bool bold = false)
    {
        return new Label { Text = text, AutoSize = true, ForeColor = bold ? Ink : Muted,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            Margin = new Padding(0, 0, 0, 5) };
    }

    internal static Button Button(string text, bool primary = false)
    {
        var button = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat,
            Padding = new Padding(10, 3, 10, 3), MinimumSize = new Size(0, 32),
            Margin = new Padding(0, 0, 8, 0), BackColor = primary ? Accent : Color.White,
            ForeColor = primary ? Color.White : Ink };
        button.FlatAppearance.BorderColor = primary ? Accent : Line;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(83, 51, 149) : Tint;
        return button;
    }

    internal static FlowLayoutPanel Actions(bool right = false)
    {
        return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
            FlowDirection = right ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, Margin = new Padding(0) };
    }

    internal static TableLayoutPanel Stack(params SizeType[] rows)
    {
        var panel = new TableLayoutPanel { ColumnCount = 1, RowCount = rows.Length, Dock = DockStyle.Fill, Margin = new Padding(0) };
        foreach (SizeType row in rows) panel.RowStyles.Add(new RowStyle(row, row == SizeType.Percent ? 100 : 0));
        return panel;
    }
}
