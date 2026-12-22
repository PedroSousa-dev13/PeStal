using Avalonia.Controls;

namespace PeStalUI.Views;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    public void SetState(string text) => StateText.Text = text;
}