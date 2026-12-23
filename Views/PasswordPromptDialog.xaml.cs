using System.Windows;
using System.Windows.Input;

namespace FlowZip.Views;

public partial class PasswordPromptDialog : Window
{
    public string EnteredPassword => PwdBox.Password;
    public bool SaveToCodebook => SavePwdCheck.IsChecked == true;

    public PasswordPromptDialog(string archiveName)
    {
        InitializeComponent();
        ArchiveNameText.Text = $"文件：{archiveName}（常用密码本均未匹配）";
        Loaded += (_, _) => PwdBox.Focus();
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnPwdKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnOkClick(sender, e);
        else if (e.Key == Key.Escape) OnCancelClick(sender, e);
    }
}
