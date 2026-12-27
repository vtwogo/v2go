using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using V2Go.App.Services;
using V2Go.Core;

namespace V2Go.App.Pages;

/// <summary>How many people use the app, for the owner of the project.</summary>
public sealed partial class UsersPanel : UserControl
{
    readonly Action _forgotten;

    public UsersPanel() : this(null, () => { }) { }

    /// <param name="numbers">Null if they could not be read.</param>
    /// <param name="forgotten">The user does not want to see them on this device any more.</param>
    public UsersPanel(UserNumbers? numbers, Action forgotten)
    {
        InitializeComponent();
        _forgotten = forgotten;
        Trouble.IsVisible = numbers is null;
        if (numbers is null) return;
        static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
        (Today.Text, Week.Text, Month.Text, All.Text) = (N(numbers.Today), N(numbers.Week), N(numbers.Month), N(numbers.All));
        (Mac.Text, Windows.Text, Android.Text) = (N(numbers.Mac), N(numbers.Windows), N(numbers.Android));
        Most.Text = Strings.Get("usersMost", N(numbers.Days.DefaultIfEmpty().Max()));
        Days.Show(numbers.Days);
    }

    void ForgetPassword(object? sender, RoutedEventArgs e) => _forgotten();
}
