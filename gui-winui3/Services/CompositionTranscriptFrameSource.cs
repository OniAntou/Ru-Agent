using System;
using System.Diagnostics;
using Microsoft.UI.Xaml.Media;

namespace RuApp.Services;

/// <summary>
/// Subscribes to <see cref="CompositionTarget.Rendering"/> only while the scroll
/// controller needs frames, and reports real elapsed time so interpolation stays
/// independent of the display refresh rate.
/// </summary>
public sealed class CompositionTranscriptFrameSource : ITranscriptFrameSource
{
    private Action<TimeSpan>? _onFrame;
    private long _lastTimestamp;

    public void Subscribe(Action<TimeSpan> onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        Unsubscribe();
        _onFrame = onFrame;
        _lastTimestamp = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRendering;
    }

    public void Unsubscribe()
    {
        if (_onFrame is null) return;
        _onFrame = null;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, object e)
    {
        if (_onFrame is not { } callback)
        {
            CompositionTarget.Rendering -= OnRendering;
            return;
        }

        long now = Stopwatch.GetTimestamp();
        double seconds = (now - _lastTimestamp) / (double)Stopwatch.Frequency;
        _lastTimestamp = now;
        callback(TimeSpan.FromSeconds(Math.Max(0, seconds)));
    }
}
