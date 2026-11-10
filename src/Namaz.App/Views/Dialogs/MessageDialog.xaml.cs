using System.Windows;
using System.Windows.Input;
using Namaz.App.Infrastructure;

namespace Namaz.App.Views.Dialogs;

public partial class MessageDialog : Window
{
    public MessageDialog()
    {
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        WindowMotion.Attach(this);
    }

    public static void Show(Window? owner, string title, string message, string okText = "OK")
    {
        var dialog = Create(owner, title, message, okText, confirm: false, danger: false);
        dialog.ShowDialog();
    }

    public static bool Confirm(
        Window? owner,
        string title,
        string message,
        string confirmText = "Confirm",
        bool danger = false,
        string cancelText = "Cancel")
    {
        var dialog = Create(owner, title, message, confirmText, confirm: true, danger, cancelText);
        return dialog.ShowDialog() == true;
    }

    private static MessageDialog Create(
        Window? owner,
        string title,
        string message,
        string okText,
        bool confirm,
        bool danger,
        string cancelText = "Cancel")
    {
        var dialog = new MessageDialog
        {
            Owner = owner is { IsVisible: true } ? owner : null,
            WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
        };
        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.OkButton.Content = okText;
        if (confirm)
        {
            dialog.CancelButton.Content = cancelText;
            dialog.CancelButton.Visibility = Visibility.Visible;
            if (danger)
            {
                dialog.OkButton.Style = (Style)dialog.FindResource("DangerButton");
            }
        }

        return dialog;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
