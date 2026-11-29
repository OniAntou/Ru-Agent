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

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (Item is { } item)
        {
            OpenRequested?.Invoke(this, item);
        }
    }
}
