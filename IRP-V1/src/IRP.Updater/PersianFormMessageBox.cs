using System.Drawing;
using System.Windows.Forms;

internal static class PersianFormMessageBox
{
    public static DialogResult Show(
        string message,
        string title,
        MessageBoxButtons buttons,
        MessageBoxIcon icon,
        string? yesButtonText = null,
        string? noButtonText = null)
    {
        using var form = new Form
        {
            Text = title,
            RightToLeft = RightToLeft.Yes,
            RightToLeftLayout = true,
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            ShowInTaskbar = false,
            MinimizeBox = false,
            MaximizeBox = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(420, 0),
            MaximumSize = new Size(680, 0),
            Font = new Font("Segoe UI", 9.5f),
            BackColor = SystemColors.Window
        };
        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(22, 18, 22, 16),
            RightToLeft = RightToLeft.Yes
        };
        var label = new Label
        {
            AutoSize = true,
            Text = message,
            MaximumSize = new Size(560, 0),
            MinimumSize = new Size(340, 0),
            TextAlign = ContentAlignment.MiddleRight,
            Dock = DockStyle.Fill,
            UseMnemonic = false
        };
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            RightToLeft = RightToLeft.Yes,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 12, 0, 0)
        };
        var results = buttons switch
        {
            MessageBoxButtons.YesNo => new[] { DialogResult.Yes, DialogResult.No },
            MessageBoxButtons.YesNoCancel => new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel },
            MessageBoxButtons.OKCancel => new[] { DialogResult.OK, DialogResult.Cancel },
            _ => new[] { DialogResult.OK }
        };
        foreach (var result in results)
        {
            var text = result switch
            {
                DialogResult.Yes => yesButtonText ?? "بله",
                DialogResult.No => noButtonText ?? "خیر",
                DialogResult.Cancel => "انصراف",
                _ => "تأیید"
            };
            var button = new Button
            {
                Text = text,
                DialogResult = result,
                Size = new Size(154, 36),
                Margin = new Padding(0, 0, 9, 0),
                BackColor = result is DialogResult.Yes or DialogResult.OK ? SystemColors.Highlight : SystemColors.Control,
                ForeColor = result is DialogResult.Yes or DialogResult.OK ? SystemColors.HighlightText : SystemColors.ControlText,
                UseVisualStyleBackColor = false
            };
            panel.Controls.Add(button);
        }
        layout.Controls.Add(label, 0, 0);
        layout.Controls.Add(panel, 0, 1);
        form.Controls.Add(layout);
        form.AcceptButton = panel.Controls.OfType<Button>().FirstOrDefault(b => b.DialogResult is DialogResult.Yes or DialogResult.OK);
        form.CancelButton = panel.Controls.OfType<Button>().FirstOrDefault(b => b.DialogResult is DialogResult.No or DialogResult.Cancel);
        _ = icon;
        return form.ShowDialog();
    }
}
