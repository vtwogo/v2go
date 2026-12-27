using Avalonia.Controls;

namespace V2Go.App;

/// <summary>The window of the desktop systems, shaped like a phone app.</summary>
public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Closed += (_, _) => View.End();
    }
}
