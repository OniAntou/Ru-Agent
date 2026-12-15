using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using RuAgent.Protocol;

namespace RuAgent.Broker.Tools.Computer;

/// <summary>
/// UI Automation reads for <c>inspect</c> (ADR 0031, amended 2026-11-05). This layer
/// only reads raw elements of one window's control view; visibility, grants and bounds
/// are decided by <see cref="ComputerUseService"/>. The vtable prefixes below follow
/// UIAutomationClient.h (Windows SDK 10.0.26100.0) slot for slot.
/// </summary>
public sealed partial class WindowsDesktopController
{
    // A hung target can block a cross-process UIA call indefinitely, and COM calls
    // ignore cancellation, so the read runs on its own thread with a deadline.
    private static readonly TimeSpan InspectTimeout = TimeSpan.FromSeconds(8);
    private const int MaxElementsRead = 4000;
    private const int TreeScopeChildren = 0x2;
    private const int MaxWalkDepth = 64;
    private const int RuntimeIdPropertyId = 30000;
    private const int BoundingRectanglePropertyId = 30001;
    private const int ControlTypePropertyId = 30003;
    private const int NamePropertyId = 30005;
    private const int IsEnabledPropertyId = 30010;
    private const int IsOffscreenPropertyId = 30022;
    private const int IsExpandCollapsePatternAvailablePropertyId = 30028;
    private const int IsInvokePatternAvailablePropertyId = 30031;
    private const int IsRangeValuePatternAvailablePropertyId = 30033;
    private const int IsScrollItemPatternAvailablePropertyId = 30035;
    private const int IsSelectionItemPatternAvailablePropertyId = 30036;
    private const int IsTogglePatternAvailablePropertyId = 30041;
    private const int RangeValueValuePropertyId = 30047;
    private const int RangeValueIsReadOnlyPropertyId = 30048;
    private const int RangeValueMinimumPropertyId = 30049;
    private const int RangeValueMaximumPropertyId = 30050;
    private const int ExpandCollapseStatePropertyId = 30070;
    private const int ToggleStatePropertyId = 30086;
    private const int FirstControlTypeId = 50000;

    private static readonly string[] ControlTypeNames =
    [
        "Button", "Calendar", "CheckBox", "ComboBox", "Edit", "Hyperlink", "Image", "ListItem", "List", "Menu",
        "MenuBar", "MenuItem", "ProgressBar", "RadioButton", "ScrollBar", "Slider", "Spinner", "StatusBar", "Tab",
        "TabItem", "Text", "ToolBar", "ToolTip", "Tree", "TreeItem", "Custom", "Group", "Thumb", "DataGrid",
        "DataItem", "Document", "SplitButton", "Window", "Pane", "Header", "HeaderItem", "Table", "TitleBar",
        "Separator", "SemanticZoom", "AppBar",
    ];

    public IReadOnlyList<DesktopElement> Elements(nint window, CancellationToken cancellationToken, Func<DesktopElement, bool>? readActions = null) =>
        OperatingSystem.IsWindows()
            ? ElementsOnReaderThread(window, readActions, cancellationToken)
            : throw new ComputerUseException("computer_inspect_failed", "UI Automation needs Windows.");

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<DesktopElement> ElementsOnReaderThread(
        nint window, Func<DesktopElement, bool>? readActions, CancellationToken cancellationToken) =>
        OnAutomationThread<IReadOnlyList<DesktopElement>>(
            () => ReadElements(window, readActions, cancellationToken),
            new ComputerUseException("computer_inspect_timeout", "The app did not answer UI Automation in time; take a screenshot or try again."),
            new ComputerUseException("computer_inspect_failed", "UI Automation could not read the window."),
            cancellationToken) ?? [];

    /// <summary>
    /// Runs UI Automation work on its own MTA thread with a deadline: a hung target can block a
    /// cross-process call indefinitely and COM calls ignore cancellation. A timed-out call may keep
    /// its thread until the target answers.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static T? OnAutomationThread<T>(Func<T> work, ComputerUseException timeout, ComputerUseException failed,
        CancellationToken cancellationToken)
    {
        T? result = default;
        Exception? failure = null;
        var reader = new Thread(() =>
        {
            try
            {
                using var dpi = DpiScope.Enter();
                result = work();
            }
            catch (Exception error)
            {
                failure = error;
            }
        })
        {
            IsBackground = true,
            Name = "Ru computer UI Automation",
        };
        reader.SetApartmentState(ApartmentState.MTA);
        reader.Start();
        var deadline = Task.Delay(InspectTimeout, cancellationToken);
        while (!reader.Join(TimeSpan.FromMilliseconds(50)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (deadline.IsCompleted) throw timeout;
        }

        if (failure is OperationCanceledException or ComputerUseException) throw failure;
        if (failure is not null) throw failed;
        return result;
    }

    [SupportedOSPlatform("windows")]
    private static List<DesktopElement> ReadElements(nint window, Func<DesktopElement, bool>? readActions, CancellationToken cancellationToken)
    {
        var automation = (IUIAutomation)new CUIAutomation();
        var found = new List<DesktopElement>();
        var condition = automation.ControlViewCondition;
        try
        {
            var root = automation.ElementFromHandle(window);
            try
            {
                Walk(root, condition, depth: 0, found, readActions, cancellationToken);
            }
            finally
            {
                Marshal.ReleaseComObject(root);
            }
        }
        catch (COMException)
        {
            // An element that vanished mid-read ends the walk with what was read.
        }
        finally
        {
            Marshal.Release(condition);
            Marshal.ReleaseComObject(automation);
        }

        return found;
    }

    /// <summary>
    /// Reads children one level at a time and never descends below an offscreen element:
    /// a browser's background tabs keep documents with the same bounds as the visible one,
    /// and their descendants are not reliably flagged offscreen themselves.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static void Walk(IUIAutomationElement parent, nint condition, int depth, List<DesktopElement> found,
        Func<DesktopElement, bool>? readActions, CancellationToken cancellationToken)
    {
        if (depth >= MaxWalkDepth || found.Count >= MaxElementsRead) return;
        var children = parent.FindAll(TreeScopeChildren, condition);
        try
        {
            var count = children.Length;
            for (var index = 0; index < count && found.Count < MaxElementsRead; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                IUIAutomationElement child;
                try
                {
                    child = children.GetElement(index);
                }
                catch (COMException)
                {
                    continue;
                }

                try
                {
                    var read = Read(child);
                    if (read is { Offscreen: true }) continue;
                    if (read is not null)
                        found.Add(readActions is not null && readActions(read) ? read with { Actions = ReadActions(child) } : read);
                    Walk(child, condition, depth + 1, found, readActions, cancellationToken);
                }
                catch (COMException)
                {
                    // A child that vanished mid-read is skipped with its subtree.
                }
                finally
                {
                    Marshal.ReleaseComObject(child);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(children);
        }
    }

    private static DesktopElement? Read(IUIAutomationElement element)
    {
        try
        {
            // Offscreen is read first so an offscreen element without bounds still prunes its subtree.
            if (element.GetCurrentPropertyValue(IsOffscreenPropertyId) is true)
                return new DesktopElement("Unknown", "", default, Offscreen: true, Enabled: false);
            if (element.GetCurrentPropertyValue(BoundingRectanglePropertyId) is not double[] { Length: 4 } rect
                || double.IsInfinity(rect[0]) || rect[2] <= 0 || rect[3] <= 0)
                return null;
            var bounds = new PixelRect(
                (int)Math.Round(rect[0]), (int)Math.Round(rect[1]),
                (int)Math.Round(rect[0] + rect[2]), (int)Math.Round(rect[1] + rect[3]));
            var typeId = element.GetCurrentPropertyValue(ControlTypePropertyId) is int type ? type : 0;
            var role = typeId - FirstControlTypeId is var slot && slot >= 0 && slot < ControlTypeNames.Length
                ? ControlTypeNames[slot]
                : "Unknown";
            var name = element.GetCurrentPropertyValue(NamePropertyId) as string ?? "";
            var enabled = element.GetCurrentPropertyValue(IsEnabledPropertyId) is not false;
            // The runtime id identifies the element across reads while it exists (ADR 0067 decision 2).
            var runtimeId = element.GetCurrentPropertyValue(RuntimeIdPropertyId) is int[] { Length: > 0 } ids
                ? string.Join('.', ids)
                : null;
            return new DesktopElement(role, name, bounds, Offscreen: false, enabled, runtimeId);
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>
    /// The operations an element offers now, read from its pattern-availability properties, which
    /// cost one cross-process call each and create no pattern objects (ADR 0068 decision 2).
    /// </summary>
    private static ElementActions? ReadActions(IUIAutomationElement element)
    {
        try
        {
            var operations = new List<string>();
            bool? toggled = null, expanded = null;
            double? minimum = null, maximum = null, value = null;
            if (element.GetCurrentPropertyValue(IsInvokePatternAvailablePropertyId) is true) operations.Add(ComputerOperations.Invoke);
            if (element.GetCurrentPropertyValue(IsTogglePatternAvailablePropertyId) is true)
            {
                operations.Add(ComputerOperations.Toggle);
                // 0 is off, 1 on, 2 indeterminate.
                toggled = element.GetCurrentPropertyValue(ToggleStatePropertyId) is int state && state != 2 ? state == 1 : null;
            }

            if (element.GetCurrentPropertyValue(IsSelectionItemPatternAvailablePropertyId) is true) operations.Add(ComputerOperations.Select);
            if (element.GetCurrentPropertyValue(IsExpandCollapsePatternAvailablePropertyId) is true
                && element.GetCurrentPropertyValue(ExpandCollapseStatePropertyId) is int expansion and not 3)
            {
                // 0 is collapsed, 1 expanded, 2 partially expanded, 3 a leaf that cannot expand.
                expanded = expansion != 0;
                if (expansion != 1) operations.Add(ComputerOperations.Expand);
                if (expansion != 0) operations.Add(ComputerOperations.Collapse);
            }

            if (element.GetCurrentPropertyValue(IsScrollItemPatternAvailablePropertyId) is true) operations.Add(ComputerOperations.ScrollIntoView);
            if (element.GetCurrentPropertyValue(IsRangeValuePatternAvailablePropertyId) is true
                && element.GetCurrentPropertyValue(RangeValueIsReadOnlyPropertyId) is false
                && element.GetCurrentPropertyValue(RangeValueMinimumPropertyId) is double low
                && element.GetCurrentPropertyValue(RangeValueMaximumPropertyId) is double high
                && double.IsFinite(low) && double.IsFinite(high) && low <= high)
            {
                operations.Add(ComputerOperations.SetRange);
                (minimum, maximum) = (low, high);
                value = element.GetCurrentPropertyValue(RangeValueValuePropertyId) is double current && double.IsFinite(current) ? current : null;
            }

            return operations.Count == 0 ? null : new ElementActions(operations, toggled, expanded, minimum, maximum, value);
        }
        catch (COMException)
        {
            return null;
        }
    }

    [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    private class CUIAutomation
    {
    }

    /// <summary>IUIAutomation, slots 3 to 18 (through get_ControlViewCondition).</summary>
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        IUIAutomationElement ElementFromHandle(nint hwnd);
        void ElementFromPoint();
        void GetFocusedElement();
        void GetRootElementBuildCache();
        void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache();
        void GetFocusedElementBuildCache();
        void CreateTreeWalker();
        void get_ControlViewWalker();
        void get_ContentViewWalker();
        void get_RawViewWalker();
        void get_RawViewCondition();
        nint ControlViewCondition { get; }
    }

    /// <summary>IUIAutomationElement, slots 3 to 16 (through GetCurrentPattern).</summary>
    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        void FindFirst();
        IUIAutomationElementArray FindAll(int scope, nint condition);
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValue(int propertyId);
        void GetCurrentPropertyValueEx();
        void GetCachedPropertyValue();
        void GetCachedPropertyValueEx();
        void GetCurrentPatternAs();
        void GetCachedPatternAs();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object? GetCurrentPattern(int patternId);
    }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElementArray
    {
        int Length { get; }
        IUIAutomationElement GetElement(int index);
    }
}
