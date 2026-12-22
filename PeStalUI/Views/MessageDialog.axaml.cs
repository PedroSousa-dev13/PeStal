using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;

namespace PeStalUI.Views;

public partial class MessageDialog : Window
{
    internal static Window? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    public MessageDialog()
    {
        InitializeComponent();
        OkButton.Click += (_, _) => Close(true);
        CancelButton.Click += (_, _) => Close(false);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close(false);
        };
        Loaded += (_, _) => (CancelButton.IsVisible ? CancelButton : OkButton).Focus();
    }

    public static Task ShowAsync(string title, string message, Window? owner = null)
        => ShowMessage(title, message, null, owner);

    public static Task<bool> ConfirmAsync(string title, string message, string action, Window? owner = null)
        => ShowMessage(title, message, action, owner);

    static Task<bool> ShowMessage(string title, string message, string? action, Window? owner)
    {
        MessageDialog dialog = new() { Title = title };
        dialog.Heading.Text = title;
        dialog.MessageText.Text = message;
        dialog.CancelButton.IsVisible = action != null;
        dialog.OkButton.Content = action ?? "OK";
        return dialog.ShowDialog<bool>(owner ?? MainWindow!);
    }
}
