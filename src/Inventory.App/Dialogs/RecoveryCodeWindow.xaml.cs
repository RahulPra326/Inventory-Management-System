using System.ComponentModel;
using System.Windows;

namespace Inventory.App.Dialogs;

/// <summary>Shows a newly created recovery code once, and asks the owner to confirm they saved it.</summary>
public partial class RecoveryCodeWindow : Window
{
    public RecoveryCodeWindow(string code, string intro)
    {
        InitializeComponent();
        CodeText.Text = code;
        IntroText.Text = intro;
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(CodeText.Text);
            CopyText.Text = "Copied";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            Ui.Error("Could not copy. Please write the code down instead.");
        }
    }

    private void SavedBox_Changed(object sender, RoutedEventArgs e) => DoneButton.IsEnabled = SavedBox.IsChecked == true;

    private void Done_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (SavedBox.IsChecked != true &&
            !Ui.Confirm("Close without saving the recovery code? You can create a new one later in Settings > Users."))
            e.Cancel = true;
        base.OnClosing(e);
    }
}
