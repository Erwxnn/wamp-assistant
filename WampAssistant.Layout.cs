using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed partial class AssistantForm
{
    private static readonly Color Canvas = Color.FromArgb(245, 244, 250);
    private static readonly Color Ink = Color.FromArgb(35, 29, 52);
    private static readonly Color Muted = Color.FromArgb(99, 91, 117);
    private static readonly Color Accent = Color.FromArgb(99, 65, 170);
    private static readonly Color Tint = Color.FromArgb(238, 231, 251);
    private static readonly Color Line = Color.FromArgb(230, 224, 240);

    private readonly Label summary = TextLabel("Détection de WampServer…", 10, Muted);
    private readonly Label inventoryBadge = TextLabel("Détection", 9, Accent, true);
    private readonly Label status = TextLabel("Démarrage de l’assistant…", 9, Muted);
    private readonly Label packageCount = TextLabel("", 9, Muted);
    private readonly Label emptyPackages = TextLabel("Recherche des versions disponibles…", 11, Muted);
    private readonly Label managerVersion = TextLabel("—", 18, Ink, true);
    private readonly Label phpVersion = TextLabel("—", 18, Ink, true);
    private readonly Label apacheVersion = TextLabel("—", 18, Ink, true);
    private readonly Label watchStatus = TextLabel("Vérification de la veille…", 9, Muted);
    private readonly Label phpContext = TextLabel("Choisis la version à configurer.", 9, Muted);
    private readonly ListBox list = new ListBox {
        Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None,
        DrawMode = DrawMode.OwnerDrawFixed, BackColor = Color.White, AccessibleName = "Paquets disponibles"
    };
    private readonly ComboBox php = new ComboBox {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, FlatStyle = FlatStyle.Flat,
        BackColor = Canvas, ForeColor = Ink, AccessibleName = "Version PHP à configurer"
    };
    private readonly CheckBox branches = new CheckBox { Text = "Afficher les autres branches PHP", AutoSize = true, ForeColor = Muted };
    private readonly SoftButton refresh = new SoftButton("Actualiser", true);
    private readonly SoftButton browse = new SoftButton("Choisir un dossier");
    private readonly SoftButton install = new SoftButton("Installer le paquet", true);
    private readonly SoftButton certificate = new SoftButton("Configurer cacert.pem");
    private readonly SoftButton sql = new SoftButton("Ajouter les pilotes SQL Server");
    private readonly SoftButton schedule = new SoftButton("Activer la veille");
    private readonly SoftButton automatic = new SoftButton("Règles automatiques PHP");
    private readonly ProgressBar activity = new ProgressBar { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 28, Size = new Size(72, 6) };
    private readonly LinkLabel cancelResume = new LinkLabel { Text = "Annuler la reprise", AutoSize = true, LinkColor = Accent };

    private void BuildLayout()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(850, 565);
        MinimumSize = SizeFromClientSize(new Size(750, 525));
        BackColor = Canvas;
        ForeColor = Ink;
        Font = new Font("Segoe UI", 9.5f);

        var layout = Stack();
        layout.Dock = DockStyle.Fill;
        layout.Padding = new Padding(18, 15, 18, 11);
        Controls.Add(layout);
        layout.Controls.Add(BuildHeader(), 0, 0);
        layout.Controls.Add(BuildMetrics(), 0, 1);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowCount = 4;

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 255));
        content.Controls.Add(BuildPackages(), 0, 0);
        var aside = Stack(3);
        aside.Dock = DockStyle.Fill;
        aside.Margin = new Padding(0);
        aside.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        aside.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        aside.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        aside.Controls.Add(BuildPhp(), 0, 0);
        aside.Controls.Add(BuildWatch(), 0, 1);
        content.Controls.Add(aside, 1, 0);
        layout.Controls.Add(content, 0, 2);

        var footer = Pair(status, Flow(cancelResume, activity));
        footer.Margin = new Padding(0, 7, 0, 0);
        status.Dock = DockStyle.Fill;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.AutoEllipsis = true;
        status.AutoSize = false;
        status.Height = 20;
        activity.Anchor = AnchorStyles.Right;
        layout.Controls.Add(footer, 0, 3);
        list.DrawItem += DrawPackage;
        list.HandleCreated += (sender, e) => {
            using (var graphics = list.CreateGraphics()) list.ItemHeight = (int)Math.Round(34 * graphics.DpiY / 96);
        };
    }

    private Control BuildHeader()
    {
        var heading = Stack();
        heading.Controls.Add(TextLabel("WampAssistant", 21, Ink, true));
        var location = Flow();
        inventoryBadge.BackColor = Tint;
        inventoryBadge.Padding = new Padding(8, 3, 8, 3);
        inventoryBadge.Margin = new Padding(0, 2, 10, 0);
        summary.Margin = new Padding(0, 5, 0, 0);
        summary.AutoEllipsis = true;
        summary.AutoSize = false;
        summary.Size = new Size(255, 21);
        location.Controls.AddRange(new Control[] { inventoryBadge, summary });
        heading.Controls.Add(location);

        var header = Pair(heading, Flow(browse, refresh));
        header.Margin = new Padding(0, 0, 0, 12);
        return header;
    }

    private Control BuildMetrics()
    {
        var metrics = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 0, 0, 11) };
        for (int column = 0; column < 3; column++) metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
        metrics.Controls.Add(Metric("Wampmanager", managerVersion, new Padding(0, 0, 8, 0)));
        metrics.Controls.Add(Metric("PHP actif", phpVersion, new Padding(4, 0, 4, 0)));
        metrics.Controls.Add(Metric("Apache actif", apacheVersion, new Padding(8, 0, 0, 0)));
        return metrics;
    }

    private static Control Metric(string name, Label value, Padding margin)
    {
        var card = new SoftCard { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(12, 7, 12, 7), Margin = margin };
        var stack = Stack();
        stack.Dock = DockStyle.Top;
        stack.Controls.Add(TextLabel(name, 9, Muted, true));
        stack.Controls.Add(value);
        card.Controls.Add(stack);
        return card;
    }

    private Control BuildPackages()
    {
        var card = new SoftCard { Dock = DockStyle.Fill, Padding = new Padding(13), Margin = new Padding(0, 0, 11, 0) };
        var layout = Stack(4);
        layout.Dock = DockStyle.Fill;
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = Stack();
        title.Controls.Add(TextLabel("Paquets WampServer", 14, Ink, true));
        title.Controls.Add(packageCount);
        layout.Controls.Add(title, 0, 0);
        branches.Margin = new Padding(0, 8, 0, 6);
        layout.Controls.Add(branches, 0, 1);

        var listArea = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Canvas, Padding = new Padding(1) };
        emptyPackages.AutoSize = false;
        emptyPackages.TextAlign = ContentAlignment.MiddleCenter;
        emptyPackages.Dock = DockStyle.Fill;
        emptyPackages.Padding = new Padding(12);
        listArea.Controls.Add(list);
        listArea.Controls.Add(emptyPackages);
        layout.Controls.Add(listArea, 0, 2);
        var actions = Pair(MakeLink("Catalogue officiel", () => Open(WampCatalog.Home.ToString())), Flow(automatic, install));
        actions.Margin = new Padding(0, 8, 0, 0);
        layout.Controls.Add(actions, 0, 3);
        card.Controls.Add(layout);
        return card;
    }

    private Control BuildPhp()
    {
        var card = new SoftCard { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(13), Margin = new Padding(0, 0, 0, 9) };
        var stack = Stack();
        stack.Dock = DockStyle.Top;
        stack.Controls.Add(TextLabel("Configuration PHP", 14, Ink, true));
        phpContext.Margin = new Padding(0, 2, 0, 8);
        stack.Controls.Add(phpContext);
        php.Margin = new Padding(0, 0, 0, 8);
        stack.Controls.Add(php);
        certificate.Dock = sql.Dock = DockStyle.Top;
        certificate.Margin = new Padding(0, 0, 0, 6);
        sql.Margin = new Padding(0, 0, 0, 6);
        stack.Controls.Add(certificate);
        stack.Controls.Add(sql);
        stack.Controls.Add(MakeLink("Aide SQL Server", () => Open(WampOptions.DriverDocs)));
        card.Controls.Add(stack);
        return card;
    }

    private Control BuildWatch()
    {
        var card = new SoftCard { AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(13), Margin = new Padding(0) };
        var stack = Stack();
        stack.Dock = DockStyle.Top;
        stack.Controls.Add(TextLabel("Veille quotidienne", 14, Ink, true));
        watchStatus.Margin = new Padding(0, 2, 0, 8);
        stack.Controls.Add(watchStatus);
        schedule.Dock = DockStyle.Top;
        schedule.Margin = new Padding(0);
        stack.Controls.Add(schedule);
        card.Controls.Add(stack);
        return card;
    }

    private void DrawPackage(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count) return;
        var package = (WampPackage)list.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var brush = new SolidBrush(selected ? Tint : Color.White))
            e.Graphics.FillRectangle(brush, e.Bounds);
        float scale = e.Graphics.DpiX / 96f;
        int space = (int)(14 * scale);
        int versionWidth = (int)(80 * scale);
        var name = Rectangle.FromLTRB(e.Bounds.Left + space, e.Bounds.Top, e.Bounds.Right - versionWidth - space, e.Bounds.Bottom);
        var version = Rectangle.FromLTRB(name.Right, e.Bounds.Top, e.Bounds.Right - space, e.Bounds.Bottom);
        var common = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics, package.Component, e.Font, name, Ink, common | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(e.Graphics, package.Version.ToString(), e.Font, version, selected ? Accent : Muted, common | TextFormatFlags.Right);
        using (var pen = new Pen(Line))
            e.Graphics.DrawLine(pen, e.Bounds.Left + space, e.Bounds.Bottom - 1, e.Bounds.Right - space, e.Bounds.Bottom - 1);
        if ((e.State & DrawItemState.Focus) != 0)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(e.Bounds, -2, -2), Accent, Tint);
    }

    private void ShowInventory(string message = null)
    {
        bool found = wamp != null;
        inventoryBadge.Text = found ? "Installation détectée" : inventoryReady ? "Première installation" : "Installation";
        inventoryBadge.BackColor = found ? Color.FromArgb(226, 244, 236) : Tint;
        inventoryBadge.ForeColor = found ? Color.FromArgb(31, 101, 73) : Accent;
        summary.Text = message ?? (found ? wamp.Root : "Aucune installation WampServer x64 détectée.");
        managerVersion.Text = found ? wamp.Manager.ToString() : "—";
        phpVersion.Text = found ? wamp.Php.ToString() : "—";
        apacheVersion.Text = found ? wamp.Apache.ToString() : "—";
        phpContext.Text = found ? "Choisis la version à configurer." : "Disponible après installation.";
    }

    private void ShowPackageState(string emptyText)
    {
        bool hasItems = list.Items.Count > 0;
        packageCount.Text = hasItems ? list.Items.Count + (list.Items.Count == 1 ? " paquet disponible" : " paquets disponibles") : "";
        emptyPackages.Text = emptyText;
        emptyPackages.Visible = !hasItems;
        list.Visible = hasItems;
    }

    private static Label TextLabel(string text, float size, Color color, bool bold = false)
    {
        return new Label {
            Text = text, ForeColor = color, AutoSize = true, Margin = new Padding(0),
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
        };
    }

    private static LinkLabel MakeLink(string text, Action action)
    {
        var link = new LinkLabel { Text = text, AutoSize = true, LinkColor = Accent, ActiveLinkColor = Ink, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        link.LinkClicked += (sender, e) => action();
        return link;
    }

    private static TableLayoutPanel Stack(int rows = 0)
    {
        return new TableLayoutPanel { AutoSize = rows == 0, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = rows, Margin = new Padding(0) };
    }

    private static TableLayoutPanel Pair(Control left, Control right)
    {
        var row = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2, Margin = new Padding(0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(left, 0, 0);
        row.Controls.Add(right, 1, 0);
        right.Anchor = AnchorStyles.Right;
        return row;
    }

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
        row.Controls.AddRange(controls);
        return row;
    }

    private static GraphicsPath Rounded(RectangleF area, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Min(radius * 2, Math.Min(area.Width, area.Height));
        path.AddArc(area.Left, area.Top, diameter, diameter, 180, 90);
        path.AddArc(area.Right - diameter, area.Top, diameter, diameter, 270, 90);
        path.AddArc(area.Right - diameter, area.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(area.Left, area.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class SoftCard : Panel
    {
        internal SoftCard() { DoubleBuffered = true; BackColor = Color.White; }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Canvas);
            if (Width < 2 || Height < 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Rounded(new RectangleF(.5f, .5f, Width - 1, Height - 1), 14 * e.Graphics.DpiX / 96))
            using (var fill = new SolidBrush(Color.White))
            using (var edge = new Pen(Line))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(edge, path);
            }
        }
    }

    private sealed class SoftButton : Button
    {
        private readonly bool primary;
        private bool hovered, pressed;

        internal SoftButton(string text, bool primary = false)
        {
            this.primary = primary;
            Text = text;
            FlatStyle = FlatStyle.Flat;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(9, 4, 9, 4);
            MinimumSize = new Size(0, 30);
            Margin = new Padding(4, 0, 0, 0);
            DoubleBuffered = true;
            MouseEnter += (sender, e) => { hovered = true; Invalidate(); };
            MouseLeave += (sender, e) => { hovered = pressed = false; Invalidate(); };
            MouseDown += (sender, e) => { pressed = e.Button == MouseButtons.Left; Invalidate(); };
            MouseUp += (sender, e) => { pressed = false; Invalidate(); };
            GotFocus += (sender, e) => Invalidate();
            LostFocus += (sender, e) => Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Canvas : Parent.BackColor);
            if (Width < 2 || Height < 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var fill = !Enabled ? Canvas : primary ? (hovered || pressed ? Color.FromArgb(82, 52, 148) : Accent) : (hovered || pressed ? Tint : Color.White);
            var ink = !Enabled ? Muted : primary ? Color.White : Accent;
            using (var path = Rounded(new RectangleF(.5f, .5f, Width - 1, Height - 1), 8 * e.Graphics.DpiX / 96))
            using (var brush = new SolidBrush(fill))
            using (var edge = new Pen(Focused && Enabled ? Accent : primary && Enabled ? fill : Line))
            {
                e.Graphics.FillPath(brush, path);
                e.Graphics.DrawPath(edge, path);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, Rectangle.Inflate(ClientRectangle, -6, 0), ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -4, -4), ink, fill);
        }
    }
}
