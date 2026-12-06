using Microsoft.UI.Xaml.Controls;
using RuApp.Controls;
using RuApp.Models;

namespace RuApp.Views;

public sealed partial class ChatView
{
    /// <summary>One batch per frame or so, which leaves the window free to paint and take input.</summary>
    private void OnTurnProcessOpening(object? sender, EventArgs e)
    {
        if (sender is not TurnProcessDisclosure { Tag: ChatMessageItem message } || !message.BeginReveal()) return;
        StartReveal(message);
    }

    /// <summary>A long verbose turn is already cut into batches when its row appears.</summary>
    private void StartPendingReveal(ChatMessageItem message)
    {
        if (!message.RevealPending) return;
        message.RevealPending = false;
        StartReveal(message);
    }

    private void StartReveal(ChatMessageItem message)
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (source, _) =>
        {
            if (!message.RevealMore()) source.Stop();
        };
        message.RevealRestarted = timer.Start;
        timer.Start();
    }
}
