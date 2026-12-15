using System.Text.Json.Nodes;
using RuAgent.Protocol;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// Inspected elements by ID and changes-only inspect (ADR 0067 decisions 2 and 3). Each inspected
/// window has one ID map, keyed by the app and the window handle and kept apart from the
/// coordinate frames. An element keeps its ID across inspects of the same window while UI
/// Automation reports the same runtime id; the map is dropped when the window handle changes or
/// the run releases control.
/// </summary>
public sealed partial class ComputerUseService
{
    private readonly Dictionary<string, ElementMap> _elementMaps = new(StringComparer.Ordinal);

    private sealed class ElementMap(nint handle)
    {
        private int _next;

        public nint Handle { get; } = handle;
        public string? FrameKey { get; set; }
        public Dictionary<string, JsonObject>? Last { get; set; }
        public Dictionary<string, string> IdByKey { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> KeyById { get; } = new(StringComparer.Ordinal);

        public string IdFor(string key)
        {
            if (IdByKey.TryGetValue(key, out var id)) return id;
            id = "e" + ++_next;
            IdByKey[key] = id;
            KeyById[id] = key;
            return id;
        }
    }

    // Apps that report no runtime id get a key from what was read; it changes when the element moves.
    private static string ElementKey(DesktopElement element) =>
        element.RuntimeId ?? $"{element.Role}|{element.Name}|{element.Bounds.Left},{element.Bounds.Top},{element.Bounds.Right},{element.Bounds.Bottom}";

    /// <summary>
    /// The elements an inspect may list, so their actions are read and no others (ADR 0068 decision
    /// 2). It mirrors <see cref="ListElements"/>'s filter and stops after twice the listing limit,
    /// because duplicates are dropped only when the list is built.
    /// </summary>
    private static Func<DesktopElement, bool> ListingCandidates(Func<int, int, bool> visible)
    {
        var count = 0;
        return element =>
        {
            if (element.Offscreen || element.Bounds.IsEmpty || !IsWorthListing(element)) return false;
            if (!visible(element.Bounds.Left + element.Bounds.Width / 2, element.Bounds.Top + element.Bounds.Height / 2)) return false;
            return ++count <= ComputerLimits.MaxInspectElements * 2;
        };
    }

    private static bool ChangesOnly(JsonObject arguments) =>
        arguments["changes"] is JsonValue value && value.TryGetValue<bool>(out var changes) && changes;

    /// <summary>Whether all four corners of <paramref name="bounds"/> are visible.</summary>
    private static bool FullyVisible(PixelRect bounds, Func<int, int, bool> visible) =>
        visible(bounds.Left, bounds.Top) && visible(bounds.Right - 1, bounds.Top)
        && visible(bounds.Left, bounds.Bottom - 1) && visible(bounds.Right - 1, bounds.Bottom - 1);

    /// <summary>
    /// Lists the visible elements worth listing with their IDs into <paramref name="output"/>, in
    /// the given frame. With <paramref name="changesOnly"/>, returns the elements added, changed or
    /// removed since the window's latest inspect instead, unless there is no comparable earlier
    /// read or the change list would be longer than half the full list.
    /// </summary>
    private void ListElements(
        JsonObject output, string app, nint handle, IReadOnlyList<DesktopElement> elements, Func<int, int, bool> visible,
        PixelRect frameBounds, int frameWidth, int frameHeight, bool changesOnly)
    {
        ElementMap map;
        lock (_gate)
        {
            if (!_elementMaps.TryGetValue(app, out map!) || map.Handle != handle)
                _elementMaps[app] = map = new ElementMap(handle);
        }

        var listed = new List<(string Id, JsonObject Entry)>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<(string, PixelRect)>();
        var visibleCount = 0;
        foreach (var element in elements)
        {
            if (element.Offscreen || element.Bounds.IsEmpty || !IsWorthListing(element)) continue;
            var x = element.Bounds.Left + element.Bounds.Width / 2;
            var y = element.Bounds.Top + element.Bounds.Height / 2;
            if (!visible(x, y)) continue;
            var name = Bound(element.Name.Trim(), ComputerLimits.MaxElementNameChars);
            if (!seen.Add((name, element.Bounds))) continue;
            string id;
            lock (_gate) id = map.IdFor(ElementKey(element));
            if (!ids.Add(id)) continue;
            visibleCount++;
            if (listed.Count >= ComputerLimits.MaxInspectElements) continue;
            var (shotX, shotY) = ComputerGeometry.ToShot(frameBounds, frameWidth, frameHeight, x, y);
            var entry = new JsonObject
            {
                ["id"] = id,
                ["role"] = element.Role,
                ["name"] = name,
                ["x"] = shotX,
                ["y"] = shotY,
                ["w"] = Math.Max(1, (int)Math.Round((double)element.Bounds.Width * frameWidth / frameBounds.Width)),
                ["h"] = Math.Max(1, (int)Math.Round((double)element.Bounds.Height * frameHeight / frameBounds.Height)),
            };
            if (!element.Enabled) entry["enabled"] = false;
            if (element.Actions is { } actions)
            {
                // scroll_into_view is listed only where it can help: part of the element is out of view.
                var operations = actions.Operations.Where(operation =>
                    operation != ComputerOperations.ScrollIntoView || !FullyVisible(element.Bounds, visible)).ToArray();
                if (operations.Length > 0) entry["actions"] = new JsonArray(operations.Select(operation => (JsonNode)operation).ToArray());
                if (actions.Toggled is { } toggled) entry["toggled"] = toggled;
                if (actions.Expanded is { } expanded) entry["expanded"] = expanded;
                if (actions.Minimum is { } minimum && actions.Maximum is { } maximum)
                {
                    entry["min"] = minimum;
                    entry["max"] = maximum;
                    if (actions.Value is { } value) entry["value"] = value;
                }
            }

            listed.Add((id, entry));
        }

        var frameKey = $"{frameBounds}|{frameWidth}x{frameHeight}";
        var current = listed.ToDictionary(item => item.Id, item => (JsonObject)item.Entry.DeepClone(), StringComparer.Ordinal);
        JsonObject? changes = null;
        lock (_gate)
        {
            if (changesOnly && map.FrameKey == frameKey && map.Last is { } previous)
            {
                var added = listed.Where(item => !previous.ContainsKey(item.Id)).ToList();
                var changed = listed.Where(item => previous.TryGetValue(item.Id, out var before)
                    && before.ToJsonString() != item.Entry.ToJsonString()).ToList();
                var removed = previous.Keys.Where(id => !current.ContainsKey(id)).Order(StringComparer.Ordinal).ToList();
                if ((added.Count + changed.Count + removed.Count) * 2 <= listed.Count)
                {
                    changes = new JsonObject
                    {
                        ["added"] = new JsonArray(added.Select(item => (JsonNode)item.Entry).ToArray()),
                        ["changed"] = new JsonArray(changed.Select(item => (JsonNode)item.Entry).ToArray()),
                        ["removed"] = new JsonArray(removed.Select(id => (JsonNode)id).ToArray()),
                    };
                }
            }

            map.Last = current;
            map.FrameKey = frameKey;
        }

        if (changes is not null)
        {
            output["changes"] = changes;
            output["full"] = false;
        }
        else
        {
            output["elements"] = new JsonArray(listed.Select(item => (JsonNode)item.Entry).ToArray());
            if (changesOnly) output["full"] = true;
        }

        if (visibleCount > listed.Count) output["truncated_from"] = visibleCount;
    }

    /// <summary>
    /// Resolves <c>element</c> to the element's current centre in physical pixels, reading the
    /// window again and matching it by its key. Fails with <c>computer_element_stale</c>, sending
    /// nothing, when the element is gone, offscreen or disabled, or in foreground mode no longer
    /// visible. A covered element is allowed in background mode.
    /// </summary>
    private (DesktopWindow Target, int X, int Y, DesktopElement Element) ElementPoint(
        string sessionId, bool fullAccess, JsonObject arguments, string action, bool background, CancellationToken cancellationToken)
    {
        if (!ComputerActions.TakesElement(action))
            throw new ComputerUseException("computer_arguments_invalid", "element works with click, scroll and set_value.");
        if (arguments.ContainsKey("x") || arguments.ContainsKey("y"))
            throw new ComputerUseException("computer_arguments_invalid", "Pass element or x and y, not both.");
        var id = Text(arguments, "element");
        if (string.IsNullOrEmpty(id) || id.Length > ComputerLimits.MaxElementIdChars)
            throw new ComputerUseException("computer_arguments_invalid", "element must be an id from the latest inspect, such as e12.");
        var app = Text(arguments, "app") is null
            ? throw new ComputerUseException("computer_arguments_invalid", "element needs app, the app whose inspect listed it.")
            : RequiredApp(arguments, action);
        var target = background ? BackgroundTarget(sessionId, fullAccess, app) : GrantedTopWindow(sessionId, fullAccess, app);
        string? key = null;
        lock (_gate)
        {
            if (_elementMaps.TryGetValue(app, out var map) && map.Handle == target.Handle) map.KeyById.TryGetValue(id, out key);
        }

        if (key is null) throw Stale(app, id);
        var element = _desktop.Elements(target.Handle, cancellationToken, candidate => ElementKey(candidate) == key)
            .FirstOrDefault(candidate => ElementKey(candidate) == key);
        cancellationToken.ThrowIfCancellationRequested();
        if (element is null || element.Offscreen || !element.Enabled || element.Bounds.IsEmpty) throw Stale(app, id);
        var x = element.Bounds.Left + element.Bounds.Width / 2;
        var y = element.Bounds.Top + element.Bounds.Height / 2;
        if (background)
        {
            if (!target.Bounds.Contains(x, y)) throw Stale(app, id);
            return (target, x, y, element);
        }

        var monitor = _desktop.Monitors().FirstOrDefault(candidate => candidate.Bounds.Contains(x, y)) ?? throw Stale(app, id);
        var visible = ComputerGeometry.VisibleAllowedRegions(_desktop.Windows(), window => window.Handle == target.Handle, monitor.Bounds);
        if (!visible.Any(region => region.Contains(x, y)))
            throw new ComputerUseException("computer_element_stale",
                $"Element {id} of {app} is covered, so foreground input would reach another window; use mode=background, or inspect {app} again.");
        return (target, x, y, element);
    }

    private static ComputerUseException Stale(string app, string id) => new("computer_element_stale",
        $"Element {id} of {app} is gone, hidden or disabled; inspect {app} again and use an id from that list.");
}
