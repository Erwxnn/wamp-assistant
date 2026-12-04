using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class AutomaticPhpForm : Form
{
    private const string Keep = "Conserver la version active";
    private const string Current = "Si la branche est active";
    private const string Always = "Toujours activer";
    private readonly string root;
    private readonly bool background;
    private readonly ListBox branchesList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None };
    private readonly CheckBox automatic = new CheckBox { Text = "Installer automatiquement les mises à jour", AutoSize = true };
    private readonly CheckBox certificate = new CheckBox { Text = "Configurer cacert.pem", AutoSize = true };
    private readonly CheckBox sql = new CheckBox { Text = "Pilotes SQL Server et ODBC", AutoSize = true };
    private readonly ComboBox activation = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top,
        AccessibleName = "Version active après mise à jour" };
    private readonly CheckedListBox addons = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true,
        IntegralHeight = false, BorderStyle = BorderStyle.None, AccessibleName = "Compléments de la branche PHP" };
    private readonly Label branchTitle = DialogStyle.Label("", 14, true);
    private readonly TableLayoutPanel options = new TableLayoutPanel { ColumnCount = 2, RowCount = 1,
        Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
    private readonly List<BranchSettings> drafts = new List<BranchSettings>();
    private BranchSettings selected;
    private bool saving;
    internal string SavedMessage { get; private set; }
    private readonly NumericUpDown hour = new NumericUpDown { Minimum = 0, Maximum = 23, Value = 3, Width = 55 };
    private readonly Label status = DialogStyle.Label("");
    private readonly Button save = DialogStyle.Button("Enregistrer les règles", true);

    internal AutomaticPhpForm(string root, bool background)
    {
        this.root = root;
        this.background = background;
        DialogStyle.SetUp(this, "Règles automatiques PHP", new Size(690, 505), new Size(625, 455));
        StartPosition = FormStartPosition.CenterScreen;

        var layout = DialogStyle.Stack(SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize);
        layout.Padding = new Padding(17);
        Controls.Add(layout);
        layout.Controls.Add(DialogStyle.Label("Règles automatiques PHP", 19, true), 0, 0);
        var schedule = DialogStyle.Actions();
        schedule.Margin = new Padding(0, 4, 0, 10);
        var mode = DialogStyle.Label((background ? "Sans session" : "Session Windows") + "  ·  " + root, 10, true);
        mode.AutoSize = false;
        mode.AutoEllipsis = true;
        mode.Size = new Size(330, 22);
        mode.Margin = new Padding(0, 4, 14, 0);
        var hourLabel = DialogStyle.Label("Tous les jours à (heure locale)");
        hourLabel.Margin = new Padding(0, 5, 4, 0);
        hour.AccessibleName = "Heure locale de vérification (0 à 23)";
        schedule.Controls.AddRange(new Control[] { mode, hourLabel, hour });
        layout.Controls.Add(schedule, 0, 1);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 146));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var navigation = DialogStyle.Stack(SizeType.AutoSize, SizeType.Percent);
        navigation.BackColor = DialogStyle.Tint;
        navigation.Padding = new Padding(10);
        navigation.Margin = new Padding(0, 0, 10, 0);
        navigation.Controls.Add(DialogStyle.Label("Branches PHP", 10, true), 0, 0);
        branchesList.AccessibleName = "Branches PHP";
        branchesList.BackColor = DialogStyle.Tint;
        branchesList.ForeColor = DialogStyle.Ink;
        branchesList.Font = new Font("Segoe UI", 11);
        navigation.Controls.Add(branchesList, 0, 1);
        body.Controls.Add(navigation, 0, 0);

        var branch = DialogStyle.Stack(SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent);
        branch.BackColor = Color.White;
        branch.Padding = new Padding(14, 10, 14, 8);
        branch.Controls.Add(branchTitle, 0, 0);
        automatic.Margin = new Padding(0, 0, 0, 6);
        branch.Controls.Add(automatic, 0, 1);
        activation.Items.AddRange(new object[] { Keep, Current, Always });
        activation.Margin = new Padding(0, 0, 0, 7);
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
        var installOptions = DialogStyle.Stack(SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize,
            SizeType.AutoSize, SizeType.Percent);
        installOptions.Margin = new Padding(0, 0, 10, 0);
        installOptions.Controls.Add(DialogStyle.Label("Après la mise à jour", 9.5f, true), 0, 0);
        installOptions.Controls.Add(activation, 0, 1);
        var pilotLabel = DialogStyle.Label("Certificats et pilotes", 9.5f, true);
        pilotLabel.Margin = new Padding(0, 6, 0, 5);
        installOptions.Controls.Add(pilotLabel, 0, 2);
        installOptions.Controls.Add(certificate, 0, 3);
        installOptions.Controls.Add(sql, 0, 4);
        options.Controls.Add(installOptions, 0, 0);
        var addonOptions = DialogStyle.Stack(SizeType.AutoSize, SizeType.Percent);
        addonOptions.BackColor = DialogStyle.Canvas;
        addonOptions.Padding = new Padding(8);
        addonOptions.Controls.Add(DialogStyle.Label("Compléments à appliquer", 9.5f, true), 0, 0);
        addons.BackColor = DialogStyle.Canvas;
        addonOptions.Controls.Add(addons, 0, 1);
        options.Controls.Add(addonOptions, 1, 0);
        branch.Controls.Add(options, 0, 2);
        body.Controls.Add(branch, 1, 0);
        layout.Controls.Add(body, 0, 2);

        var actions = DialogStyle.Actions();
        actions.Margin = new Padding(0, 10, 0, 2);
        actions.Controls.Add(save);
        var journal = DialogStyle.Button("Voir le journal");
        journal.Click += (sender, e) => ShowJournal();
        actions.Controls.Add(journal);
        if (!background)
        {
            var advanced = new LinkLabel { Text = "Mode sans session", AutoSize = true, Margin = new Padding(3, 7, 0, 0),
                LinkColor = DialogStyle.Accent };
            advanced.LinkClicked += (sender, e) => OpenBackground();
            actions.Controls.Add(advanced);
        }
        layout.Controls.Add(actions, 0, 3);
        status.MaximumSize = new Size(565, 0);
        status.Text = background ? "Le dossier WampServer doit être protégé. L’activation peut redémarrer Apache."
            : "Windows peut demander des droits administrateur. L’activation peut redémarrer Apache.";
        layout.Controls.Add(status, 0, 4);
        save.Click += async (sender, e) => await SaveAsync();
        automatic.CheckedChanged += (sender, e) => {
            options.Enabled = automatic.Checked;
            if (selected != null && selected.Enabled != automatic.Checked)
            {
                selected.Enabled = automatic.Checked;
                branchesList.Refresh();
            }
        };
        branchesList.DrawMode = DrawMode.OwnerDrawFixed;
        branchesList.ItemHeight = 27;
        branchesList.DrawItem += DrawBranch;
        branchesList.SelectedIndexChanged += (sender, e) => SwitchBranch();
        FormClosing += (sender, e) => { if (saving) e.Cancel = true; };
        LoadRules();
    }

    private void LoadRules()
    {
        var settings = new AutoPhpSettings { Root = root };
        string profile = background ? AutomaticPhp.Settings : DesktopPhp.Settings;
        if (File.Exists(profile))
        {
            if (background)
            {
                TrustedPaths.Verify(AutomaticPhp.Home, true);
                TrustedPaths.Verify(profile);
            }
            settings = AutoPhpSettings.Read(profile);
            if (!String.Equals(settings.Root, root, StringComparison.OrdinalIgnoreCase))
                status.Text = "Les règles proviennent de " + settings.Root + ". Enregistrer les déplacera vers " + root + ".";
        }
        hour.Value = settings.Hour;
        var branches = Enumerable.Range(0, 7).Select(minor => new Version(8, minor)).Concat(new[] { new Version(7, 4) });
        var wamp = WampInstallation.Read(root);
        if (wamp == null) throw new DirectoryNotFoundException("Installation WampServer introuvable dans " + root);
        var detected = wamp.Installed("PHP").Select(version => new Version(version.Major, version.Minor));
        foreach (var branch in branches.Concat(detected).Concat(settings.Rules.Select(rule => rule.Branch)).Distinct().OrderBy(v => v))
        {
            var rule = settings.Rules.FirstOrDefault(item => item.Branch == branch);
            var draft = new BranchSettings { Rule = rule ?? new PhpRule { Branch = branch }, Enabled = rule != null };
            drafts.Add(draft);
            branchesList.Items.Add(draft);
        }
        var active = new Version(wamp.Php.Major, wamp.Php.Minor);
        var initial = drafts.FindIndex(draft => draft.Rule.Branch == active);
        branchesList.SelectedIndex = initial >= 0 ? initial : drafts.Count - 1;
    }

    private async Task SaveAsync()
    {
        if (saving) return;
        CaptureBranch();
        var settings = new AutoPhpSettings { Root = root, Hour = (int)hour.Value };
        settings.Rules.AddRange(drafts.Where(draft => draft.Enabled).Select(draft => draft.Rule));
        saving = true;
        save.Enabled = branchesList.Enabled = hour.Enabled = automatic.Enabled = options.Enabled = false;
        status.Text = "Enregistrement…";
        try
        {
            await Task.Run(() => {
                if (background) AutomaticPhp.Configure(settings, Application.ExecutablePath);
                else DesktopPhp.Configure(settings, Application.ExecutablePath);
            });
        }
        catch (Exception error)
        {
            status.Text = error.Message;
            return;
        }
        finally
        {
            saving = false;
            save.Enabled = branchesList.Enabled = hour.Enabled = automatic.Enabled = true;
            options.Enabled = automatic.Checked;
        }
        SavedMessage = settings.Rules.Count == 0 ? "Mises à jour automatiques désactivées." :
            "Règles enregistrées. Prochaine vérification selon l’horaire choisi.";
        DialogResult = DialogResult.OK;
        Close();
    }

    private void CaptureBranch()
    {
        if (selected == null) return;
        selected.Rule.Certificate = certificate.Checked;
        selected.Rule.SqlServer = sql.Checked;
        selected.Rule.Activation = activation.SelectedIndex == 2 ? PhpActivation.Always :
            activation.SelectedIndex == 1 ? PhpActivation.CurrentBranch : PhpActivation.Keep;
        selected.Rule.Addons = addons.CheckedItems.Cast<PhpAddon>().Select(addon => addon.Id).ToArray();
    }

    private void SwitchBranch()
    {
        CaptureBranch();
        selected = (BranchSettings)branchesList.SelectedItem;
        if (selected == null) return;
        var rule = selected.Rule;
        branchTitle.Text = "PHP " + rule.Branch;
        automatic.Checked = selected.Enabled;
        options.Enabled = selected.Enabled;
        certificate.Checked = rule.Certificate;
        sql.Checked = rule.SqlServer;
        activation.SelectedIndex = rule.Activation == PhpActivation.Always ? 2 : rule.Activation == PhpActivation.CurrentBranch ? 1 : 0;
        addons.BeginUpdate();
        addons.Items.Clear();
        foreach (var addon in PhpAddons.Catalog.Where(item => PhpAddons.CanSelect(item, rule.Branch)).OrderBy(item => item.Title))
            addons.Items.Add(addon, rule.Addons.Contains(addon.Id));
        addons.EndUpdate();
    }

    private void DrawBranch(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var item = (BranchSettings)branchesList.Items[e.Index];
        bool highlighted = (e.State & DrawItemState.Selected) != 0;
        using (var brush = new SolidBrush(highlighted ? Color.White : DialogStyle.Tint))
            e.Graphics.FillRectangle(brush, e.Bounds);
        var bounds = Rectangle.Inflate(e.Bounds, -6, 0);
        var formatting = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics, "PHP " + item.Rule.Branch, e.Font, bounds, DialogStyle.Ink, formatting);
        if (item.Enabled) TextRenderer.DrawText(e.Graphics, "Auto", Font, bounds, DialogStyle.Accent, formatting | TextFormatFlags.Right);
        if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
    }

    private sealed class BranchSettings
    {
        internal PhpRule Rule;
        internal bool Enabled;
        public override string ToString() { return "PHP " + Rule.Branch; }
    }

    private void OpenBackground()
    {
        try
        {
            using (Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                "--configure-auto \"" + root.TrimEnd('\\') + "\"") { UseShellExecute = true, Verb = "runas" })) { }
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            if (error.NativeErrorCode != 1223) status.Text = error.Message;
        }
    }

    private void ShowJournal()
    {
        try
        {
            using (var dialog = new Form { Text = "Journal des mises à jour PHP", ClientSize = new Size(620, 340), StartPosition = FormStartPosition.CenterParent })
            {
                string document = "Aucune exécution enregistrée.";
                string log = background ? AutomaticPhp.Journal : DesktopPhp.Journal(root);
                if (File.Exists(log))
                {
                    TrustedPaths.VerifyAncestors(log);
                    TrustedPaths.Verify(log);
                    document = String.Join(Environment.NewLine, File.ReadAllLines(log).Reverse().Take(150).Reverse());
                }
                if (!background && File.Exists(DesktopPhp.LastCheck))
                    document = File.ReadAllText(DesktopPhp.LastCheck) + Environment.NewLine + Environment.NewLine + document;
                dialog.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, Text = document });
                dialog.ShowDialog(this);
            }
        }
        catch (Exception error) { status.Text = error.Message; }
    }
}
