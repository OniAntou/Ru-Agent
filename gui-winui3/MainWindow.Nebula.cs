using System.Numerics;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using RuApp.Controls;
using RuApp.Services;

namespace RuApp;

public sealed partial class MainWindow
{
    private void InitializeNebula()
    {
        NebulaSky.LayoutProvider = ReadNebulaLayout;
        NebulaSky.CanvasProvider = () =>
            ((SolidColorBrush)Microsoft.UI.Xaml.Application.Current.Resources["RuCanvasBrush"]).Color;
        NebulaSky.PresenceChanged += (_, _) => ApplySurfaceOpacity();
        ContentFrame.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => NebulaSky.Refresh());
        ContentFrame.SizeChanged += (_, _) => NebulaSky.Refresh();
        VisibilityChanged += (_, args) => NebulaSky.SetWindowVisible(args.Visible);
    }

    /// <summary>
    /// The sky shows behind an empty conversation under the Nebula theme. A background the
    /// user chose wins over it.
    /// </summary>
    private NebulaLayout? ReadNebulaLayout()
    {
        if (CurrentTheme != UiTheme.Nebula || AppearanceBackdrop.IsShowing || _chatView is null
            || !ReferenceEquals(ContentFrame.Content, _chatView) || !_chatView.IsEmptyConversation
            || ContentFrame.ActualWidth < 64 || ContentFrame.ActualHeight < 64)
        {
            return null;
        }

        var origin = ContentFrame.TransformToVisual(NebulaSky).TransformPoint(default);
        var area = new Vector2((float)ContentFrame.ActualWidth, (float)ContentFrame.ActualHeight);
        var calm = new Vector2(area.X / 2, area.Y * 0.39f);
        var half = new Vector2(380, 70);
        if (_chatView.GreetingBounds(ContentFrame) is { } greeting)
        {
            calm = new Vector2((float)(greeting.X + greeting.Width / 2), (float)(greeting.Y + greeting.Height / 2));
            half = new Vector2((float)System.Math.Max(260, greeting.Width * 0.7), (float)System.Math.Max(60, greeting.Height));
        }

        return new NebulaLayout(new Vector2((float)origin.X, (float)origin.Y), area, calm, half);
    }
}
