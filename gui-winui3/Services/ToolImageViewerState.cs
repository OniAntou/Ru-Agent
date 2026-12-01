using System;

namespace RuApp.Services;

/// <summary>
/// Which of a message's tool images the viewer shows, and how far it is zoomed. Free of WinUI
/// types so the stepping rules can be tested without activating the runtime.
/// </summary>
internal sealed class ToolImageViewerState
{
    internal const double MinimumZoom = 0.25;
    internal const double MaximumZoom = 8.0;
    internal const double ZoomStep = 1.25;

    internal ToolImageViewerState(int count, int startIndex)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        Count = count;
        Index = Math.Clamp(startIndex, 0, count - 1);
    }

    /// <summary>How many images the viewer can step through.</summary>
    internal int Count { get; }

    /// <summary>The image being shown, zero based.</summary>
    internal int Index { get; private set; }

    /// <summary>True while the image is fitted to the window; false at its own pixel size.</summary>
    internal bool FitToWindow { get; private set; } = true;

    internal bool CanGoPrevious => Index > 0;

    internal bool CanGoNext => Index < Count - 1;

    /// <summary>"2 of 5" for a series, and nothing for a lone image.</summary>
    internal string CounterText => Count > 1 ? $"{Index + 1} of {Count}" : string.Empty;

    /// <summary>Steps back one image. Stepping resets the view to fit, since a new image starts fresh.</summary>
    internal bool Previous()
    {
        if (!CanGoPrevious)
        {
            return false;
        }

        Index--;
        FitToWindow = true;
        return true;
    }

    internal bool Next()
    {
        if (!CanGoNext)
        {
            return false;
        }

        Index++;
        FitToWindow = true;
        return true;
    }

    internal void Fit() => FitToWindow = true;

    internal void ActualSize() => FitToWindow = false;

    /// <summary>The zoom after one step in or out, kept inside the allowed range.</summary>
    internal static double NextZoom(double current, bool zoomIn)
    {
        var next = zoomIn ? current * ZoomStep : current / ZoomStep;
        return Math.Clamp(next, MinimumZoom, MaximumZoom);
    }
}
