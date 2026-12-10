namespace LookLeap.App;

/// <summary>Runs something on the user-interface thread a moment from now, once.</summary>
internal static class Later
{
    public static void Run(double seconds, Action action)
    {
        var timer = new System.Windows.Forms.Timer { Interval = Math.Max((int)Math.Round(seconds * 1000), 1) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            action();
        };
        timer.Start();
    }
}
