using System;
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
    private readonly DataGridView grid = new DataGridView();
    private readonly NumericUpDown hour = new NumericUpDown { Minimum = 0, Maximum = 23, Value = 3, Width = 55 };
    private readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(660, 0) };
    private readonly Button save = new Button { Text = "Enregistrer les règles", AutoSize = true };

    internal AutomaticPhpForm(string root)
    {
        this.root = root;
        Text = "Mises à jour PHP automatiques";
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(710, 460);
        MinimumSize = SizeFromClientSize(new Size(610, 390));
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(245, 244, 250);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text = root, AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, 0, 0);
        layout.Controls.Add(new Label { Text = "Coche les branches à mettre à jour sans confirmation. La bascule change le PHP global et peut redémarrer Apache.", AutoSize = true, MaximumSize = new Size(660, 0), Margin = new Padding(0, 6, 0, 10) }, 0, 1);
        grid.Dock = DockStyle.Fill;
        grid.Margin = new Padding(0);
        grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(238, 231, 251);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Branche PHP", ReadOnly = true, FillWeight = 87 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Auto", FillWeight = 43 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "cacert.pem", FillWeight = 78 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "SQL Server", FillWeight = 78 });
        grid.Columns.Add(new DataGridViewComboBoxColumn { HeaderText = "Activation après mise à jour", FillWeight = 205, Items = { Keep, Current, Always } });
        layout.Controls.Add(grid, 0, 2);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 9, 0, 0) };
        actions.Controls.Add(new Label { Text = "Heure locale (tous les jours)", AutoSize = true, Margin = new Padding(0, 5, 3, 0) });
        actions.Controls.Add(hour);
        actions.Controls.Add(save);
        var journal = new Button { Text = "Voir le journal", AutoSize = true };
        journal.Click += (sender, e) => ShowJournal();
        actions.Controls.Add(journal);
        layout.Controls.Add(actions, 0, 3);
        layout.Controls.Add(status, 0, 4);
        save.Click += async (sender, e) => await SaveAsync();
        LoadRules();
    }

    private void LoadRules()
    {
        var settings = new AutoPhpSettings { Root = root };
        if (File.Exists(AutomaticPhp.Settings))
        {
            TrustedPaths.Verify(AutomaticPhp.Home, true);
            TrustedPaths.Verify(AutomaticPhp.Settings);
            settings = AutoPhpSettings.Read(AutomaticPhp.Settings);
            if (!String.Equals(settings.Root, root, StringComparison.OrdinalIgnoreCase))
                status.Text = "Les règles proviennent de " + settings.Root + ". Enregistrer les déplacera vers " + root + ".";
        }
        hour.Value = settings.Hour;
        var branches = Enumerable.Range(0, 7).Select(minor => new Version(8, minor)).Concat(new[] { new Version(7, 4) });
        var detected = WampInstallation.Read(root).Installed("PHP").Select(version => new Version(version.Major, version.Minor));
        foreach (var branch in branches.Concat(detected).Concat(settings.Rules.Select(rule => rule.Branch)).Distinct().OrderBy(v => v))
        {
            var rule = settings.Rules.FirstOrDefault(item => item.Branch == branch);
            grid.Rows.Add(branch.ToString(), rule != null,
                rule != null && rule.Certificate, rule != null && rule.SqlServer,
                rule == null || rule.Activation == PhpActivation.Keep ? Keep : rule.Activation == PhpActivation.CurrentBranch ? Current : Always);
        }
    }

    private async Task SaveAsync()
    {
        grid.EndEdit();
        var settings = new AutoPhpSettings { Root = root, Hour = (int)hour.Value };
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (!(bool)row.Cells[1].Value) continue;
            string selection = (string)row.Cells[4].Value;
            settings.Rules.Add(new PhpRule {
                Branch = Version.Parse((string)row.Cells[0].Value),
                Certificate = (bool)row.Cells[2].Value, SqlServer = (bool)row.Cells[3].Value,
                Activation = selection == Always ? PhpActivation.Always : selection == Current ? PhpActivation.CurrentBranch : PhpActivation.Keep
            });
        }
        save.Enabled = grid.Enabled = hour.Enabled = false;
        status.Text = "Enregistrement…";
        try
        {
            await Task.Run(() => AutomaticPhp.Configure(settings, Application.ExecutablePath));
            status.Text = settings.Rules.Count == 0 ? "Mises à jour automatiques désactivées." :
                "Règles enregistrées. Prochaine vérification selon l’horaire choisi.";
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { save.Enabled = grid.Enabled = hour.Enabled = true; }
    }

    private void ShowJournal()
    {
        try
        {
            using (var dialog = new Form { Text = "Journal des mises à jour PHP", ClientSize = new Size(620, 340), StartPosition = FormStartPosition.CenterParent })
            {
                string document = "Aucune exécution enregistrée.";
                if (File.Exists(AutomaticPhp.Journal))
                {
                    TrustedPaths.Verify(AutomaticPhp.Home, true);
                    TrustedPaths.Verify(AutomaticPhp.Journal);
                    document = String.Join(Environment.NewLine, File.ReadAllLines(AutomaticPhp.Journal).Reverse().Take(150).Reverse());
                }
                dialog.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, Text = document });
                dialog.ShowDialog(this);
            }
        }
        catch (Exception error) { status.Text = error.Message; }
    }
}
