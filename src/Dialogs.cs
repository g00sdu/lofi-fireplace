using System.Drawing;
using System.Windows.Forms;

namespace LofiFireplaceTray;

/// <summary>Тёмный однострочный диалог ввода в стиле приложения.</summary>
public static class InputBox
{
    public static DialogResult Show(
        string title,
        string promptText,
        ref string value,
        IWin32Window? owner = null
    )
    {
        using var form = new Form
        {
            Text = title,
            Font = UiFonts.Dialog,
            BackColor = UiColors.Background,
            ForeColor = Color.White,
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            TopMost = true,
            AutoScaleMode = AutoScaleMode.None,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(UiKit.S(460), 0),
            Padding = new Padding(UiKit.S(12)),
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = UiColors.Background,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        var label = new Label
        {
            Text = promptText,
            ForeColor = Color.White,
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, UiKit.S(8)),
            MaximumSize = new Size(UiKit.S(436), 0),
        };

        var textBox = new TextBox
        {
            Text = value,
            BackColor = UiColors.Input,
            ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, UiKit.S(12)),
        };

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = false,
            BackColor = UiColors.Background,
        };

        var btnCancel = new FitButton
        {
            Text = "Отмена",
            Font = UiFonts.ButtonSmall,
            DialogResult = DialogResult.Cancel,
            Width = UiKit.S(96),
            Height = UiKit.S(30),
        };
        var btnOk = new FitButton
        {
            Text = "Сохранить",
            Font = UiFonts.ButtonSmall,
            BackColor = UiColors.Accent,
            ForeColor = Color.Black,
            DialogResult = DialogResult.OK,
            Width = UiKit.S(104),
            Height = UiKit.S(30),
        };
        btnOk.FlatAppearance.MouseOverBackColor = UiColors.AccentHover;

        buttons.Controls.Add(btnCancel);
        buttons.Controls.Add(btnOk);

        layout.Controls.Add(label, 0, 0);
        layout.Controls.Add(textBox, 0, 1);
        layout.Controls.Add(buttons, 0, 2);
        form.Controls.Add(layout);

        form.AcceptButton = btnOk;
        form.CancelButton = btnCancel;

        var result = owner != null ? form.ShowDialog(owner) : form.ShowDialog();
        value = textBox.Text;
        return result;
    }
}
