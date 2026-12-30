using Avalonia.Controls;
using Avalonia.Input;

namespace PeStalUI.Views;

public partial class MessageDialog : Window
{
    /// <summary>What dialogs open over: the app's window, once there is one.</summary>
    internal static Window? MainWindow { get; set; }

    public MessageDialog()
    {
        InitializeComponent();
        OkButton.Click += (_, _) => Close(true);
        DiscardButton.Click += (_, _) => Close("discard");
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

    /// <summary>Save (true), don't (false), or stay (null).</summary>
    public static async Task<bool?> AskToSaveAsync(string message, Window? owner = null)
    {
        MessageDialog dialog = new() { Title = "Save your changes?" };
        dialog.Heading.Text = dialog.Title;
        dialog.MessageText.Text = message;
        dialog.CancelButton.IsVisible = dialog.DiscardButton.IsVisible = true;
        dialog.OkButton.Content = "Save";
        return await dialog.ShowDialog<object?>(owner ?? MainWindow!) switch { true => true, "discard" => false, _ => null };
    }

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
