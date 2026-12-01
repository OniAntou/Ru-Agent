using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using RuApp.Models;

namespace RuApp.Controls;

public sealed partial class ToolImageCardControl : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(
        nameof(Item), typeof(AgentActivityItem), typeof(ToolImageCardControl),
        new PropertyMetadata(null, (sender, _) => ((ToolImageCardControl)sender).Bindings.Update()));

    public ToolImageCardControl() => InitializeComponent();

    public AgentActivityItem? Item
    {
        get => (AgentActivityItem?)GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    /// <summary>The card was clicked: the view opens the full image it belongs to.</summary>
    public event EventHandler<AgentActivityItem>? OpenRequested;

    /// <summary>The link is inert until there is an image to open.</summary>
    public bool HasPreview(BitmapImage? preview) => preview is not null;

    /// <summary>The card asked to read the image again after a final failure.</summary>
    public event EventHandler<AgentActivityItem>? RetryRequested;

    /// <summary>The status line takes space only when it has something to say.</summary>
    public Visibility StatusVisibility(string? status) =>
        string.IsNullOrEmpty(status) ? Visibility.Collapsed : Visibility.Visible;

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        if (Item is { } item)
        {
            RetryRequested?.Invoke(this, item);
        }
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (Item is { } item)
        {
            OpenRequested?.Invoke(this, item);
        }
    }
}
