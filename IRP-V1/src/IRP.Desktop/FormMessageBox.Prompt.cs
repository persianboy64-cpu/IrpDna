using System.Drawing;
using System.Windows.Forms;

namespace AryaContractorManagement;

public static partial class FormMessageBox
{
    public static bool Prompt(IWin32Window? owner, string message, string caption, string defaultValue, out string value)
    {
        using var dialog = new PersianInputDialog(message, caption, defaultValue);
        var result = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        value = result == DialogResult.OK ? dialog.InputValue : string.Empty;
        return result == DialogResult.OK;
    }
}

internal sealed class PersianInputDialog : Form
{
    private readonly TextBox _input = new()
    {
        Dock = DockStyle.Fill,
        RightToLeft = RightToLeft.Yes,
        TextAlign = HorizontalAlignment.Right,
        BorderStyle = BorderStyle.FixedSingle
    };

    public string InputValue => _input.Text;

    public PersianInputDialog(string message, string caption, string defaultValue)
    {
        Text = caption;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimumSize = new Size(440, 0);
        MaximumSize = new Size(680, 0);
        Font = new Font("Segoe UI", 9.5f);
        BackColor = SystemColors.Window;

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(22, 18, 22, 16),
            RightToLeft = RightToLeft.Yes
        };
        var label = new Label
        {
            AutoSize = true,
            Text = message,
            MaximumSize = new Size(560, 0),
            TextAlign = ContentAlignment.MiddleRight,
            Dock = DockStyle.Fill,
            UseMnemonic = false
        };
        _input.Text = defaultValue;
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            RightToLeft = RightToLeft.Yes,
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 10, 0, 0)
        };
        var ok = new Button
        {
            Text = "تأیید",
            DialogResult = DialogResult.OK,
            Size = new Size(104, 36),
            BackColor = SystemColors.Highlight,
            ForeColor = SystemColors.HighlightText,
            UseVisualStyleBackColor = false
        };
        var cancel = new Button { Text = "انصراف", DialogResult = DialogResult.Cancel, Size = new Size(104, 36) };
        panel.Controls.Add(ok);
        panel.Controls.Add(cancel);
        layout.Controls.Add(label, 0, 0);
        layout.Controls.Add(_input, 0, 1);
        layout.Controls.Add(panel, 0, 2);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        Shown += (_, _) => { _input.Focus(); _input.SelectAll(); };
    }
}
