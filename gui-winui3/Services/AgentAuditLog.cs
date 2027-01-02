using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Dispatching;

namespace RuApp.Services;

public sealed class AgentAuditLog : INotifyPropertyChanged, IDisposable
{
    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly DispatcherQueue? _dispatcher;
    private long _sequence;

    public ObservableCollection<AgentEventModel> Entries { get; } = new();

    public AgentAuditLog(int capacity = 500, DispatcherQueue? dispatcher = null)
    {
        _capacity = capacity > 0 ? capacity : 500;
        _dispatcher = dispatcher ?? TryGetCurrentDispatcher();
    }

    private static DispatcherQueue? TryGetCurrentDispatcher()
    {
        try
        {
            return DispatcherQueue.GetForCurrentThread();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or TypeInitializationException)
        {
            return null;
        }
    }

    public long LastSequence
    {
        get { lock (_gate) return _sequence; }
    }

    public void Record(AgentEventModel model)
    {
        if (model is null)
        {
            return;
        }

        if (_dispatcher is { } dispatcher && !dispatcher.HasThreadAccess)
        {
            dispatcher.TryEnqueue(() => Record(model));
            return;
        }

        lock (_gate)
        {
            _sequence++;
            if (Entries.Count >= _capacity)
            {
                Entries.RemoveAt(0);
            }

            Entries.Add(model);
        }

        OnPropertyChanged(nameof(LastSequence));
    }

    public void Clear()
    {
        if (_dispatcher is { } dispatcher && !dispatcher.HasThreadAccess)
        {
            dispatcher.TryEnqueue(Clear);
            return;
        }

        lock (_gate)
        {
            _sequence = 0;
            Entries.Clear();
        }

        OnPropertyChanged(nameof(LastSequence));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
    }
}
