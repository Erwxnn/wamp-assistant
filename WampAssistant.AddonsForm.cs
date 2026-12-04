using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class PhpAddonsForm : Form
{
    private readonly WampInstallation wamp;
    private readonly Version version;
    private readonly string php;
    private readonly DataGridView grid = new DataGridView();
    private readonly Label status = DialogStyle.Label("");
    private readonly Label count = DialogStyle.Label("Aucun complément choisi");
    private readonly Button apply = DialogStyle.Button("Appliquer la sélection", true);
    private readonly Button project = DialogStyle.Button("Vérifier un projet Composer");
    private readonly ComboBox category = new ComboBox { Width = 155, DropDownStyle = ComboBoxStyle.DropDownList,
        AccessibleName = "Filtrer par type de complément" };
    private readonly TextBox search = new TextBox { Width = 162, AccessibleName = "Rechercher un complément" };
    private bool busy;
    internal string SpecialAction;

    internal PhpAddonsForm(WampInstallation wamp, Version version, bool allowSql)
    {
        this.wamp = wamp;
        this.version = version;
        php = WampOptions.PhpRoot(wamp, version);
        DialogStyle.SetUp(this, "Compléments PHP " + version, new Size(710, 485), new Size(620, 405));
        var layout = DialogStyle.Stack(SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize,
            SizeType.AutoSize, SizeType.AutoSize);
        layout.Padding = new Padding(16);
        Controls.Add(layout);
        layout.Controls.Add(DialogStyle.Label("Compléments PHP  ·  " + version, 19, true), 0, 0);

        var filters = DialogStyle.Actions();
        filters.Margin = new Padding(0, 4, 0, 8);
        var searchLabel = DialogStyle.Label("Rechercher");
        searchLabel.Margin = new Padding(0, 5, 5, 0);
        search.Margin = new Padding(0, 1, 10, 0);
        category.Items.AddRange(new object[] { "Tous", "Paquets externes", "Fournis par PHP", "Sélectionnés" });
        category.SelectedIndex = 0;
        filters.Controls.AddRange(new Control[] { searchLabel, search, category });
        layout.Controls.Add(filters, 0, 1);

        grid.Dock = DockStyle.Fill;
        grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.MultiSelect = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.BackgroundColor = Color.White;
        grid.GridColor = DialogStyle.Line;
        grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersDefaultCellStyle.BackColor = DialogStyle.Tint;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = DialogStyle.Ink;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = DialogStyle.Tint;
        grid.ColumnHeadersHeight = 32;
        grid.RowTemplate.Height = 30;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.DefaultCellStyle.SelectionBackColor = DialogStyle.Tint;
        grid.DefaultCellStyle.SelectionForeColor = DialogStyle.Ink;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(251, 249, 254);
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Choix", MinimumWidth = 52, FillWeight = 40,
            SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Complément", ReadOnly = true, FillWeight = 110 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Disponibilité", ReadOnly = true, FillWeight = 120 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "CLI", ReadOnly = true, FillWeight = 60 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "INI Apache", ReadOnly = true, FillWeight = 70 });
        layout.Controls.Add(grid, 0, 2);
        var buttons = DialogStyle.Actions();
        buttons.Margin = new Padding(0, 8, 0, 3);
        var certificate = DialogStyle.Button("Configurer cacert.pem");
        var sql = DialogStyle.Button("Pilotes SQL Server");
        sql.Enabled = allowSql;
        certificate.Click += (sender, e) => Choose("certificate");
        sql.Click += (sender, e) => Choose("sql");
        apply.Click += async (sender, e) => await InstallAsync();
        project.Click += async (sender, e) => await InspectProjectAsync();
        buttons.Controls.AddRange(new Control[] { certificate, sql, project });
        layout.Controls.Add(buttons, 0, 3);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 4, 0, 4) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        count.Anchor = AnchorStyles.Left;
        apply.Margin = new Padding(0);
        footer.Controls.Add(count, 0, 0);
        footer.Controls.Add(apply, 1, 0);
        layout.Controls.Add(footer, 0, 4);
        status.MaximumSize = new Size(560, 0);
        layout.Controls.Add(status, 0, 5);
        search.TextChanged += (sender, e) => FilterRows();
        category.SelectedIndexChanged += (sender, e) => FilterRows();
        grid.CurrentCellDirtyStateChanged += (sender, e) => {
            if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.CellValueChanged += (sender, e) => {
            if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
            UpdateCount();
            if (category.SelectedIndex == 3 && IsHandleCreated) BeginInvoke(new Action(FilterRows));
        };
        apply.Enabled = project.Enabled = false;
        Shown += async (sender, e) => await WorkAsync("Lecture des configurations PHP…", RefreshAsync);
        FormClosing += (sender, e) => { if (busy) e.Cancel = true; };
    }

    private void Choose(string action)
    {
        if (busy) return;
        SpecialAction = action;
        DialogResult = DialogResult.OK;
    }

    private async Task RefreshAsync()
    {
        var modules = await Task.Run(() => new[] { PhpAddons.ReadModules(php, "php.ini"), PhpAddons.ReadModules(php, "phpForApache.ini") });
        grid.Rows.Clear();
        foreach (var item in PhpAddons.Catalog.OrderBy(addon => addon.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            bool composer = item.Id == "composer";
            bool available = item.IsOracle || item.Release != null ? PhpAddons.CanInstallManually(item, version, php) :
                File.Exists(Path.Combine(php, "ext", item.Dll)) || modules.All(set => set.Contains(item.Module));
            string source = item.IsOracle ? (available ? "Client Oracle requis" : item.Id == "pdo_oci" ? "DLL de PHP 8.3 requise" : "PHP 8.2/8.3 requis") :
                available ? (item.Release == null ? "Fourni par PHP" : "Paquet " + item.Release) :
                (item.Release == null ? "DLL absente" : composer ? "PHP 7.2 minimum" : "PHP 8.2/8.3 requis");
            string cli = composer ? (File.Exists(PhpAddons.ComposerPath(php)) ? "Installé" : "Absent") :
                modules[0].Contains(item.Module) ? "Chargé" : "Absent";
            string apache = composer ? "—" : modules[1].Contains(item.Module) ? "Chargé" : "Absent";
            int index = grid.Rows.Add(false, item.Title, source, cli, apache);
            var row = grid.Rows[index];
            row.Tag = item;
            row.Cells[0].ReadOnly = !available;
            if (!available) row.DefaultCellStyle.ForeColor = Color.DimGray;
        }
        FilterRows();
        status.Text = "L’état Apache provient de phpForApache.ini.";
    }

    private void FilterRows()
    {
        grid.CurrentCell = null;
        string query = search.Text.Trim();
        foreach (DataGridViewRow row in grid.Rows)
        {
            var item = (PhpAddon)row.Tag;
            bool external = item.Release != null || item.IsOracle;
            row.Visible = item.Title.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0 &&
                (category.SelectedIndex == 0 || (category.SelectedIndex == 1 && external) ||
                (category.SelectedIndex == 2 && !external) || (category.SelectedIndex == 3 && Equals(row.Cells[0].Value, true)));
        }
        UpdateCount();
    }

    private void UpdateCount()
    {
        int chosen = grid.Rows.Cast<DataGridViewRow>().Count(row => Equals(row.Cells[0].Value, true));
        count.Text = chosen == 0 ? "Aucun complément choisi" : chosen + (chosen == 1 ? " complément choisi" : " compléments choisis");
        apply.Enabled = !busy && chosen != 0;
    }

    private async Task InstallAsync()
    {
        if (busy) return;
        grid.EndEdit();
        var selected = grid.Rows.Cast<DataGridViewRow>().Where(row => Equals(row.Cells[0].Value, true))
            .Select(row => (PhpAddon)row.Tag).ToList();
        if (selected.Count == 0) { status.Text = "Coche les compléments à appliquer."; return; }
        if (MessageBox.Show(this, "Appliquer à PHP " + version + " ?\n\n" + String.Join(", ", selected),
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (selected.Any(item => item.IsOracle) && !ExternalToolsForm.ConfirmOracle(this)) return;
        await WorkAsync("Installation et tests PHP…", async () => {
            await Task.Run(() => PhpAddons.Apply(wamp, version, selected.Select(item => item.Id), true));
            await RefreshAsync();
            status.Text = "Configuration vérifiée. Recharge les services WampServer pour appliquer les réglages web.";
        });
    }

    private async Task InspectProjectAsync()
    {
        using (var folder = new FolderBrowserDialog { Description = "Choisis le projet qui contient composer.lock." })
        {
            if (folder.ShowDialog(this) != DialogResult.OK) return;
            string path = folder.SelectedPath;
            await WorkAsync("Contrôle des prérequis Composer…", async () => {
                string output = await Task.Run(() => PhpAddons.CheckProject(php, path));
                using (var dialog = new Form { Text = "Prérequis du projet", Icon = Program.AppIcon,
                    StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(570, 300) })
                {
                    dialog.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both,
                        Dock = DockStyle.Fill, Text = output.Replace("\r\n", "\n").Replace("\n", "\r\n") });
                    dialog.ShowDialog(this);
                }
                status.Text = "Contrôle Composer terminé.";
            });
        }
    }

    private async Task WorkAsync(string message, Func<Task> work)
    {
        if (busy) return;
        busy = true;
        grid.Enabled = apply.Enabled = project.Enabled = false;
        status.Text = message;
        try { await work(); }
        catch (Exception error) { status.Text = "Action interrompue."; MessageBox.Show(this, error.Message, Text); }
        finally
        {
            busy = false;
            grid.Enabled = true;
            UpdateCount();
            project.Enabled = File.Exists(PhpAddons.ComposerPath(php));
        }
    }
}
