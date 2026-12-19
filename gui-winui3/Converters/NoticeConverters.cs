using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace RuApp.Converters;

/// <summary>A transcript notice's colour: danger for an error, muted for anything else.</summary>
public sealed class NoticeColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => Application.Current.Resources[value is true ? "RuDangerBrush" : "RuMutedBrush"];

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => DependencyProperty.UnsetValue;
}

/// <summary>A transcript notice's mark: an error badge or an information mark.</summary>
public sealed class NoticeGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
        => value is true ? "\uE783" : "\uE946";

    public object ConvertBack(object value, Type targetType, object parameter, string language)
        => DependencyProperty.UnsetValue;
}
