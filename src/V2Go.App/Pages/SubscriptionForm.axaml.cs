using Avalonia.Controls;
using V2Go.Core;

namespace V2Go.App.Pages;

public sealed partial class SubscriptionForm : UserControl
{
    public SubscriptionForm() : this(null) { }

    public SubscriptionForm(Subscription? sub)
    {
        InitializeComponent();
        (Url.Text, NameBox.Text) = (sub?.Url, sub?.Name);
        AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Url.Focus());
    }
}
