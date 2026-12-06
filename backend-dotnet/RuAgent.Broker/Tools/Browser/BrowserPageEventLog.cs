namespace RuAgent.Broker.Tools.Browser;

/// <summary>
/// One page's bounded console and network history and the popups it opened, shared by
/// every engine. Engines translate their own protocol events (CDP, WebDriver BiDi) into
/// these calls; the limits and eviction order are the same for both.
/// </summary>
internal sealed class BrowserPageEventLog
{
    private const int MaxBufferedEvents = 200;
    private const int MaxConsoleTextChars = 2000;
    private const int MaxNetworkUrlChars = 2048;

    private readonly object _gate = new();
    private readonly LinkedList<BrowserConsoleEntry> _console = new();
    private readonly List<BrowserNetworkEntry> _network = [];
    private readonly List<string> _networkIds = [];
    private readonly Dictionary<string, int> _networkIndex = new(StringComparer.Ordinal);
    private readonly List<BrowserPageHandle> _opened = [];

    public static string BoundUrl(string url) => url.Length <= MaxNetworkUrlChars ? url : url[..MaxNetworkUrlChars];

    public void AddConsole(string level, string text)
    {
        if (text.Length > MaxConsoleTextChars) text = text[..MaxConsoleTextChars];
        lock (_gate)
        {
            _console.AddLast(new BrowserConsoleEntry(level.Length == 0 ? "log" : level, text));
            while (_console.Count > MaxBufferedEvents) _console.RemoveFirst();
        }
    }

    /// <summary>Adds the request, or replaces the entry already kept under <paramref name="requestId"/>.</summary>
    public void RecordRequest(string requestId, BrowserNetworkEntry entry)
    {
        if (requestId.Length == 0) return;
        lock (_gate)
        {
            if (_networkIndex.TryGetValue(requestId, out var existing))
            {
                _network[existing] = entry;
                return;
            }

            if (_network.Count >= MaxBufferedEvents)
            {
                _network.RemoveAt(0);
                _networkIds.RemoveAt(0);
                _networkIndex.Clear();
                for (var index = 0; index < _networkIds.Count; index++)
                {
                    _networkIndex[_networkIds[index]] = index;
                }
            }

            _network.Add(entry);
            _networkIds.Add(requestId);
            _networkIndex[requestId] = _network.Count - 1;
        }
    }

    /// <summary>Sets the status of a kept request; false when no request is kept under that id.</summary>
    public bool TrySetStatus(string requestId, int? status)
    {
        lock (_gate)
        {
            if (!_networkIndex.TryGetValue(requestId, out var index)) return false;
            _network[index] = _network[index] with { Status = status };
            return true;
        }
    }

    public IReadOnlyList<BrowserConsoleEntry> RecentConsole(int max)
    {
        lock (_gate)
        {
            return _console.Skip(Math.Max(0, _console.Count - max)).ToArray();
        }
    }

    public IReadOnlyList<BrowserNetworkEntry> RecentNetwork(int max)
    {
        lock (_gate)
        {
            return _network.Skip(Math.Max(0, _network.Count - max)).ToArray();
        }
    }

    public void AddOpened(BrowserPageHandle popup)
    {
        lock (_gate) _opened.Add(popup);
    }

    public IReadOnlyList<BrowserPageHandle> TakeOpened()
    {
        lock (_gate)
        {
            if (_opened.Count == 0) return [];
            var taken = _opened.ToArray();
            _opened.Clear();
            return taken;
        }
    }
}
