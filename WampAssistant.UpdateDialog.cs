using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal sealed class UpdateDialog : Form
{
    private readonly TableLayoutPanel layout;
    private readonly FlowLayoutPanel actions = DialogStyle.Actions(true);

    private UpdateDialog(string title, int height, IWin32Window owner)
    {
        DialogStyle.SetUp(this, title, new Size(545, height), new Size(505, 215));
        if (owner == null) StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = owner == null;
        layout = DialogStyle.Stack(SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize);
        layout.Padding = new Padding(16);
        layout.Controls.Add(DialogStyle.Label(title, 17, true), 0, 0);
        actions.Margin = new Padding(0, 10, 0, 0);
        layout.Controls.Add(actions, 0, 2);
        Controls.Add(layout);
    }

    internal static DialogResult ShowAvailable(IReadOnlyList<WampPackage> packages)
    {
        using (var dialog = new UpdateDialog("Mises à jour disponibles", 183 + Math.Min(packages.Count, 7) * 31, null))
        {
            var content = DialogStyle.Stack(SizeType.AutoSize, SizeType.Percent);
            content.Controls.Add(DialogStyle.Label(packages.Count == 1 ? "1 mise à jour WampServer disponible." :
                packages.Count + " mises à jour WampServer disponibles."), 0, 0);
            var versions = new DataGridView {
                Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0), ReadOnly = true, MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, GridColor = DialogStyle.Line,
                EnableHeadersVisualStyles = false, AccessibleName = "Paquets et versions disponibles"
            };
            versions.ColumnHeadersDefaultCellStyle.BackColor = DialogStyle.Tint;
            versions.ColumnHeadersDefaultCellStyle.ForeColor = DialogStyle.Ink;
            versions.ColumnHeadersDefaultCellStyle.SelectionBackColor = DialogStyle.Tint;
            versions.DefaultCellStyle.SelectionBackColor = DialogStyle.Tint;
            versions.DefaultCellStyle.SelectionForeColor = DialogStyle.Ink;
            versions.RowTemplate.Height = 30;
            versions.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Paquet", FillWeight = 68, SortMode = DataGridViewColumnSortMode.NotSortable });
            versions.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Version", FillWeight = 32, SortMode = DataGridViewColumnSortMode.NotSortable });
            foreach (var package in packages) versions.Rows.Add(package.DisplayName, package.Version.ToString());
            dialog.Shown += (sender, e) => versions.ClearSelection();
            content.Controls.Add(versions, 0, 1);
            dialog.layout.Controls.Add(content, 0, 1);
            dialog.AddAction("Ouvrir l’assistant", DialogResult.Yes, true);
            dialog.AddAction("Plus tard", DialogResult.Cancel);
            dialog.AddAction("Ignorer ces versions", DialogResult.No);
            return dialog.ShowDialog();
        }
    }

    internal static bool Confirm(IWin32Window owner, string title, string message, string approve, string cancel = "Annuler")
    {
        return ShowMessage(owner, title, message, approve, cancel) == DialogResult.Yes;
    }

    internal static void Notice(IWin32Window owner, string title, string message)
    {
        ShowMessage(owner, title, message, null, "Fermer");
    }

    private static DialogResult ShowMessage(IWin32Window owner, string title, string message, string approve, string cancel)
    {
        int textHeight = TextRenderer.MeasureText(message, SystemFonts.MessageBoxFont, new Size(440, 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        using (var dialog = new UpdateDialog(title, Math.Min(365, Math.Max(195, textHeight + 122)), owner))
        {
            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White, Margin = new Padding(0, 3, 0, 0) };
            var detail = DialogStyle.Label(message, 10);
            detail.ForeColor = DialogStyle.Ink;
            detail.Location = new Point(12, 10);
            body.SizeChanged += (sender, e) => detail.MaximumSize = new Size(Math.Max(1, body.ClientSize.Width - 40), 0);
            body.Controls.Add(detail);
            dialog.layout.Controls.Add(body, 0, 1);
            if (approve != null) dialog.AddAction(approve, DialogResult.Yes, true);
            dialog.AddAction(cancel, DialogResult.Cancel, approve == null);
            return owner == null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        }
    }

    private void AddAction(string text, DialogResult result, bool primary = false)
    {
        var button = DialogStyle.Button(text, primary);
        button.DialogResult = result;
        actions.Controls.Add(button);
        if (result == DialogResult.Yes) AcceptButton = button;
        if (result == DialogResult.Cancel)
        {
            CancelButton = button;
            Shown += (sender, e) => button.Focus();
        }
    }
}
