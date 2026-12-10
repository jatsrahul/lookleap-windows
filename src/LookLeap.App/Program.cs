using System.Text;

namespace LookLeap.App;

// LookLeap: look at another display and the cursor is already there.
//
//   LookLeap              run as a tray app
//   LookLeap --version    print the version
//   LookLeap --selftest   check displays, cursor and face analysis without a camera, print a report
//
// Developer switches, for running the real app on a machine with one display,
// no camera and nobody at the keyboard (they may be combined):
//
//   LookLeap --show-panel            open the control panel right after launch
//   LookLeap --test-layout split     treat the two halves of the primary display as two displays
//   LookLeap --replay <folder>       use recorded footage in place of the camera
//   LookLeap --autotest <folder>     run the whole user journey by itself, write pictures and a
//                                    report to the folder, exit 0 (passed), 1 (failed) or
//                                    2 (took too long); needs the two switches above
internal static class Program
{
    /// <summary>One per signed-in user: a second copy would fight the first one over the cursor.</summary>
    private const string InstanceName = @"Local\LookLeap.SingleInstance";
    /// <summary>Raised by a second start to make the running copy show its panel.</summary>
    private const string ShowPanelSignalName = @"Local\LookLeap.ShowPanel";

    [STAThread]
    private static int Main(string[] arguments)
    {
        if (arguments.Contains("--version"))
        {
            ConsoleOutput.Prepare();
            ConsoleOutput.WriteLine(AppInfo.VersionText);
            return 0;
        }
        if (arguments.Contains("--selftest"))
        {
            ConsoleOutput.Prepare();
            return SelfTest.Run();
        }
        var launch = LaunchOptions.Parse(arguments);
        // The plain tray app prints nothing and must not hold on to the console
        // it was started from: closing that console window would take the app
        // with it. Only a run with developer switches borrows the console.
        if (launch.IsActive || launch.Problems.Count > 0) ConsoleOutput.Prepare();
        if (TestMode.Activate(launch) is { } problem)
        {
            // A developer switch that cannot do what was asked: say so and
            // stop, rather than run as if it had not been given. 64 is the
            // usual exit code for a wrong command line.
            ConsoleOutput.WriteError($"LookLeap: {problem}");
            return 64;
        }

        using var instance = new Mutex(initiallyOwned: true, InstanceName, out var first);
        if (!first)
        {
            if (TestMode.Options.AutotestFolder is { } folder)
            {
                // Exiting quietly would look like a run that passed.
                return AutoTest.Abandon("Another copy of LookLeap is running. Exit it and run the test again.", folder);
            }
            // LookLeap is running already (its eye is in the tray). Starting it
            // again, from the Start menu say, shows the running copy's panel.
            try
            {
                NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
                using var signal = EventWaitHandle.OpenExisting(ShowPanelSignalName);
                signal.Set();
            }
            catch (Exception)
            {
                // The running copy is just starting or just leaving; nothing to show.
            }
            return 0;
        }
        try
        {
            return RunApp();
        }
        finally
        {
            instance.ReleaseMutex();
        }
    }

    private static int RunApp()
    {
        // Declared in the manifest too; said again here for Windows Forms' own bookkeeping.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportError(e.ExceptionObject as Exception);
        // Readings from the camera's threads are handed to this thread through this.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        if (!TestMode.Options.IsActive) Updater.RemoveLeftovers();

        using var context = new ApplicationContext();
        using var coordinator = new AppCoordinator(context.ExitThread);
        coordinator.Start();

        // A second start of the program raises this signal; the panel is then shown here.
        var ui = SynchronizationContext.Current!;
        using var showPanel = new EventWaitHandle(false, EventResetMode.AutoReset, ShowPanelSignalName);
        var waiting = ThreadPool.RegisterWaitForSingleObject(
            showPanel, (_, _) => ui.Post(_ => coordinator.ShowPanelOnRequest(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        try
        {
            Application.Run(context);
        }
        finally
        {
            waiting.Unregister(null);
        }
        coordinator.PrepareToQuit();
        return 0;
    }

    /// <summary>
    /// Something went wrong that nobody expected. Nothing is sent anywhere:
    /// the details are written to a small file on this PC, for the user to
    /// look at or pass on if they choose. An automated run stops at once,
    /// with the details in its results folder.
    /// </summary>
    private static void ReportError(Exception? error)
    {
        var text = $"{DateTimeOffset.Now:u}  LookLeap {AppInfo.VersionText} on {AppInfo.SystemDescription}\n{error}\n";
        try
        {
            if (TestMode.Options.AutotestFolder is { } results)
            {
                File.WriteAllText(Path.Combine(results, "crash.txt"), text, new UTF8Encoding(false));
            }
            else
            {
                var folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "last-error.txt"), text, new UTF8Encoding(false));
            }
        }
        catch (Exception)
        {
            // Not even that worked; carry on.
        }
        ConsoleOutput.WriteError(text);
        if (TestMode.Options.AutotestFolder is not null)
        {
            TestMode.RemoveTemporaryState();
            Environment.Exit(1);
        }
    }
}
