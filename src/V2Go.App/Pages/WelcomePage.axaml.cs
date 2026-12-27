using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using V2Go.App.Services;

namespace V2Go.App.Pages;

/// <summary>The first run: asks for the language, with that of the system already chosen.</summary>
public sealed partial class WelcomePage : UserControl
{
    public IReadOnlyList<LanguageChoice> Languages { get; } = LanguageChoice.All();

    public WelcomePage()
    {
        InitializeComponent();
        DataContext = this;
        List.SelectedItem = Languages.First(l => l.Code == Strings.Language);
        ShowTexts();
        if (Look.Tv) List.MaxWidth = Continue.MaxWidth = 366; // stretched over a television they would be bars
        // OK on the remote control takes the language it is on
        if (Look.Tv) List.AddHandler(KeyDownEvent, (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; Done(null, new()); } }, RoutingStrategies.Tunnel);
    }

    /// <summary>Where the remote control starts.</summary>
    public Control? First => List.ContainerFromIndex(List.SelectedIndex);

    void Chosen(object? sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not LanguageChoice choice) return;
        Strings.Use(choice.Code);
        ShowTexts();
    }

    void ShowTexts()
    {
        Head.FlowDirection = Strings.Direction;
        (Heading.Text, Hint.Text, Continue.Content) = (Strings.Get("chooseLanguage"), Strings.Get("chooseLanguageHint"), Strings.Get("continue"));
    }

    void Done(object? sender, RoutedEventArgs e)
    {
        App.Controller.Settings.Language = Strings.Language;
        App.Controller.Save();
        App.Current.RebuildWindow(typeof(HomePage));
    }
}
