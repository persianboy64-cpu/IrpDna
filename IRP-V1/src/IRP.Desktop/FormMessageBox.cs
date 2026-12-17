using System.Drawing;
using System.Windows.Forms;

namespace AryaContractorManagement;

/// <summary>
/// A reusable Persian, right-to-left replacement for the native Windows message box.
/// All desktop confirmation and notification dialogs should use this component.
/// </summary>
public static partial class FormMessageBox
{
    public static string PersianDigits(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
        return value.Replace('0', '۰').Replace('1', '۱').Replace('2', '۲').Replace('3', '۳')
            .Replace('4', '۴').Replace('5', '۵').Replace('6', '۶').Replace('7', '۷')
            .Replace('8', '۸').Replace('9', '۹');
    }

    public static DialogResult Show(
        string text,
        string caption = "آریا",
        MessageBoxButtons buttons = MessageBoxButtons.OK,
        MessageBoxIcon icon = MessageBoxIcon.Information)
        => Show(null, text, caption, buttons, icon);

    public static DialogResult Show(
        IWin32Window? owner,
        string text,
        string caption = "آریا",
        MessageBoxButtons buttons = MessageBoxButtons.OK,
        MessageBoxIcon icon = MessageBoxIcon.Information)
    {
        using var dialog = new PersianMessageDialog(PersianDigits(text), PersianDigits(caption ?? "آریا"), buttons, icon);
        return owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
    }
}

internal sealed class PersianMessageDialog : Form
{
    private readonly FlowLayoutPanel _buttonPanel = new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.RightToLeft,
        WrapContents = false,
        Dock = DockStyle.Fill,
        Padding = new Padding(0, 12, 0, 0),
        RightToLeft = RightToLeft.Yes
    };

    public PersianMessageDialog(string message, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        Text = caption;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        HelpButton = false;
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimumSize = new Size(440, 0);
        MaximumSize = new Size(700, 0);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        KeyPreview = true;

        var layout = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(22, 18, 22, 16),
            BackColor = SystemColors.Window,
            RightToLeft = RightToLeft.Yes
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var content = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Dock = DockStyle.Fill,
            RightToLeft = RightToLeft.Yes,
            BackColor = SystemColors.Window,
            Margin = Padding.Empty
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var iconLabel = new Label
        {
            AutoSize = true,
            Text = IconGlyph(icon),
            Font = new Font("Segoe UI Symbol", 28f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = IconColor(icon),
            TextAlign = ContentAlignment.MiddleCenter,
            Anchor = AnchorStyles.Top,
            Margin = new Padding(0, 0, 18, 0),
            MinimumSize = new Size(48, 48)
        };
        var messageLabel = new Label
        {
            AutoSize = true,
            Text = message,
            Font = Font,
            ForeColor = SystemColors.WindowText,
            MaximumSize = new Size(560, 0),
            MinimumSize = new Size(300, 0),
            TextAlign = ContentAlignment.MiddleRight,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Margin = new Padding(0, 5, 0, 5),
            UseMnemonic = false
        };
        content.Controls.Add(iconLabel, 0, 0);
        content.Controls.Add(messageLabel, 1, 0);

        layout.Controls.Add(content, 0, 0);
        layout.Controls.Add(_buttonPanel, 0, 1);
        Controls.Add(layout);

        BuildButtons(buttons);
        AcceptButton = FindAcceptButton(buttons);
        CancelButton = FindCancelButton(buttons);
        if (AcceptButton is null && _buttonPanel.Controls.Count > 0)
            AcceptButton = _buttonPanel.Controls[0] as IButtonControl;

        Shown += (_, _) =>
        {
            if (AcceptButton is Control accept) accept.Focus();
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape && CancelButton is not null)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };
    }

    private void BuildButtons(MessageBoxButtons buttons)
    {
        var results = buttons switch
        {
            MessageBoxButtons.OK => new[] { DialogResult.OK },
            MessageBoxButtons.OKCancel => new[] { DialogResult.OK, DialogResult.Cancel },
            MessageBoxButtons.YesNo => new[] { DialogResult.Yes, DialogResult.No },
            MessageBoxButtons.YesNoCancel => new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel },
            MessageBoxButtons.RetryCancel => new[] { DialogResult.Retry, DialogResult.Cancel },
            MessageBoxButtons.AbortRetryIgnore => new[] { DialogResult.Abort, DialogResult.Retry, DialogResult.Ignore },
            _ => new[] { DialogResult.OK }
        };

        foreach (var result in results)
        {
            var button = new Button
            {
                Text = ButtonText(result),
                DialogResult = result,
                AutoSize = false,
                Size = new Size(104, 36),
                Margin = new Padding(0, 0, 9, 0),
                Font = new Font(Font, FontStyle.Regular),
                FlatStyle = FlatStyle.Flat,
                BackColor = result is DialogResult.Yes or DialogResult.OK or DialogResult.Retry
                    ? SystemColors.Highlight
                    : SystemColors.Control,
                ForeColor = result is DialogResult.Yes or DialogResult.OK or DialogResult.Retry
                    ? SystemColors.HighlightText
                    : SystemColors.ControlText,
                UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = SystemColors.ControlDark;
            button.Click += (_, _) => { DialogResult = result; Close(); };
            _buttonPanel.Controls.Add(button);
        }
    }

    private IButtonControl? FindAcceptButton(MessageBoxButtons buttons)
    {
        var preferred = buttons is MessageBoxButtons.YesNo or MessageBoxButtons.YesNoCancel
            ? DialogResult.Yes
            : buttons is MessageBoxButtons.RetryCancel ? DialogResult.Retry
            : buttons is MessageBoxButtons.AbortRetryIgnore ? DialogResult.Retry
            : DialogResult.OK;
        return _buttonPanel.Controls.OfType<Button>().FirstOrDefault(b => b.DialogResult == preferred);
    }

    private IButtonControl? FindCancelButton(MessageBoxButtons buttons)
    {
        var preferred = buttons switch
        {
            MessageBoxButtons.OKCancel or MessageBoxButtons.YesNoCancel or MessageBoxButtons.RetryCancel => DialogResult.Cancel,
            MessageBoxButtons.YesNo => DialogResult.No,
            MessageBoxButtons.AbortRetryIgnore => DialogResult.Ignore,
            _ => DialogResult.None
        };
        return _buttonPanel.Controls.OfType<Button>().FirstOrDefault(b => b.DialogResult == preferred);
    }

    private static string ButtonText(DialogResult result) => result switch
    {
        DialogResult.OK => "تأیید",
        DialogResult.Cancel => "انصراف",
        DialogResult.Yes => "بله",
        DialogResult.No => "خیر",
        DialogResult.Retry => "تلاش مجدد",
        DialogResult.Abort => "توقف",
        DialogResult.Ignore => "نادیده گرفتن",
        _ => "تأیید"
    };

    private static string IconGlyph(MessageBoxIcon icon) => icon switch
    {
        MessageBoxIcon.Error or MessageBoxIcon.Hand or MessageBoxIcon.Stop => "✖",
        MessageBoxIcon.Warning or MessageBoxIcon.Exclamation => "⚠",
        MessageBoxIcon.Question => "؟",
        _ => "ⓘ"
    };

    private static Color IconColor(MessageBoxIcon icon) => icon switch
    {
        MessageBoxIcon.Error or MessageBoxIcon.Hand or MessageBoxIcon.Stop => Color.Firebrick,
        MessageBoxIcon.Warning or MessageBoxIcon.Exclamation => Color.DarkOrange,
        MessageBoxIcon.Question => Color.SteelBlue,
        _ => Color.RoyalBlue
    };
}
