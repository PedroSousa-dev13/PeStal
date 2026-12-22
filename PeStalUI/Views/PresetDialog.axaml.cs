using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace PeStalUI.Views;

public partial class PresetDialog : Window
{
    readonly TaskCompletionSource<string?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public PresetDialog()
    {
        InitializeComponent();

        OkButton.Click += (_, _) => Finish(NameBox.Text?.Trim());
        CancelButton.Click += (_, _) => Finish(null);

        NameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Finish(NameBox.Text?.Trim());
            if (e.Key == Key.Escape) Finish(null);
        };

        Closed += (_, _) => completion.TrySetResult(null);
        NameBox.TextChanged += (_, _) => OkButton.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text);
        OkButton.IsEnabled = false;
        Loaded += (_, _) => NameBox.Focus();
    }

    /// <summary>Asks for a name over the given window; the task completes with null when cancelled.</summary>
    public static Task<string?> AskNameAsync(string prompt, string? prefill = null, Window? owner = null)
    {
        PresetDialog dialog = new() { Title = prompt };
        dialog.PromptText.Text = prompt;

        if (prefill != null)
        {
            dialog.NameBox.Text = prefill;
            dialog.NameBox.SelectionStart = 0;
            dialog.NameBox.SelectionEnd = prefill.Length;
        }

        dialog.OkButton.Content = prompt.StartsWith("Rename") ? "Rename" : "Save";
        _ = dialog.ShowDialog(owner ?? MessageDialog.MainWindow!);

        return dialog.completion.Task;
    }

    void Finish(string? name)
    {
        completion.TrySetResult(string.IsNullOrEmpty(name) ? null : name);
        Close();
    }
}