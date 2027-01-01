using System;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using RuApp.Services;
using RuApp.ViewModels;

namespace RuApp;

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;
    private Window? _window;
    public App()
    {
        InitializeComponent();
        this.UnhandledException += (s, e) =>
        {
            // Only swallow exceptions that are recoverable; let truly fatal
            // failures crash so bugs are not hidden behind an empty UI.
            e.Handled = AppUnhandledExceptionPolicy.Handle(
                e.Exception,
                exception => Services.GuiDiagnosticWriter.WriteCrashEvent(exception));
        };

        // A fail-fast inside the XAML framework never reaches UnhandledException, so
        // the crash log stayed empty and a report could name only a fault module and
        // an offset. This domain handler runs as the process tears down and is the
        // only chance to record what actually threw.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                Services.GuiDiagnosticWriter.WriteCrashEvent(e.ExceptionObject as Exception);
            }
            catch
            {
                // Nothing left to report to: the process is already terminating.
            }
        };
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        RuAppComposition composition = RuAppComposition.FromArguments(
            ResolveLaunchArguments(args.Arguments));
        const string mutexName = "RuApp_WinUI3_SingleInstance";
        // Zero-wait acquisition: the old initiallyOwned constructor *blocks*
        // until it owns a mutex another process holds, so a second launch hung
        // silently instead of bringing the running window forward. An
        // abandoned mutex (previous instance crashed) is adopted.
        bool ownsSingleInstance;
        try
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: false, name: mutexName, out _);
            try
            {
                ownsSingleInstance = _singleInstanceMutex.WaitOne(TimeSpan.Zero, exitContext: false);
            }
            catch (AbandonedMutexException)
            {
                ownsSingleInstance = true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            ownsSingleInstance = false;
        }

        if (!ownsSingleInstance)
        {
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
            if (!composition.IsHarness)
            {
                ActivateExistingInstance();
            }

            composition.Dispose();
            Environment.Exit(0);
            return;
        }

        // Boot the Host before the window's XAML/appearance work starts; the startup
        // path later awaits this same attempt through Shell.StartAsync. A failed start
        // resolves to null and is reported there, never thrown from this task.
        Task<BackendSession?>? prestartedBackend = null;
        if (!composition.IsHarness)
        {
            string? projectRoot = HostShellBackend.LocateProjectRoot();
            if (!string.IsNullOrWhiteSpace(projectRoot))
            {
                prestartedBackend = composition.BackendProvider.StartAsync(projectRoot, CancellationToken.None);
            }
        }

        // Fonts and corner radii are StaticResource lookups, so the user's choices
        // must be in the resources before the first view is built.
        // A preference that cannot be applied must not keep Ru from starting: the stock
        // look is the recovery, and Settings can still change or reset it.
        try
        {
            AppearanceResources.ApplyAtStartup(Resources, AppearanceState.Instance.StartupPreferences);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Appearance] Startup fonts/corners not applied: {ex.GetType().Name}");
        }
        Localization.Instance.SetLanguage(AppearanceState.Instance.StartupPreferences.Language);
        Resources["Loc"] = Localization.Instance;
        _window = new MainWindow(composition, prestartedBackend);
        _window.Closed += (_, _) =>
        {
            try { _singleInstanceMutex?.ReleaseMutex(); }
            catch (Exception ex)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[App] Mutex release failed: {ex.Message}");
            }
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
        };
        _window.Activate();
    }

    private static string ResolveLaunchArguments(string? activatedArguments)
    {
        if (!string.IsNullOrWhiteSpace(activatedArguments))
        {
            return activatedArguments;
        }

        string[] processArguments = Environment.GetCommandLineArgs();
        for (int index = 1; index < processArguments.Length - 1; index++)
        {
            if (string.Equals(processArguments[index], "--ru-harness-session", StringComparison.Ordinal))
            {
                return $"--ru-harness-session \"{processArguments[index + 1]}\"";
            }
        }

        return string.Empty;
    }

    private static void ActivateExistingInstance()
    {
        try
        {
            var currentProcess = System.Diagnostics.Process.GetCurrentProcess();
            var processes = System.Diagnostics.Process.GetProcessesByName("RuApp");
            IntPtr targetHwnd = IntPtr.Zero;

            foreach (var proc in processes)
            {
                if (proc.Id != currentProcess.Id && proc.MainWindowHandle != IntPtr.Zero)
                {
                    targetHwnd = proc.MainWindowHandle;
                    break;
                }
            }

            if (targetHwnd == IntPtr.Zero)
            {
                targetHwnd = FindWindowW("WinUIDesktopWin32WindowClass", null);
                if (targetHwnd == IntPtr.Zero)
                {
                    targetHwnd = FindWindowW(null, "Ru — Conversational Runtime");
                }
            }

            if (targetHwnd != IntPtr.Zero)
            {
                ShowWindow(targetHwnd, 9); // SW_RESTORE
                SetForegroundWindow(targetHwnd);
            }
        }
        catch (Exception ex)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[App] Activate existing instance failed: {ex.Message}");
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
