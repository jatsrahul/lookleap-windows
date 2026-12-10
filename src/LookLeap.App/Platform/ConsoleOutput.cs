namespace LookLeap.App;

/// <summary>
/// LookLeap is a windowed program and has no console of its own. For
/// "LookLeap --version" and "LookLeap --selftest" the answer should still
/// appear where the command was typed. When the output is being captured
/// (a pipe or a file, as the build machine does) it already goes there;
/// otherwise the program borrows the console it was started from.
/// </summary>
internal static class ConsoleOutput
{
    public static void Prepare()
    {
        try
        {
            var handle = NativeMethods.GetStdHandle(NativeMethods.STD_OUTPUT_HANDLE);
            var captured = handle != IntPtr.Zero && handle != new IntPtr(-1);
            if (!captured) NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS);
            // The reports use a few characters beyond plain ASCII ("·", "…").
            Console.OutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }
        catch (Exception)
        {
            // No console to be had: the report is still written, just not seen.
        }
    }

    /// <summary>Writes a line and makes sure it has left the program before the program exits.</summary>
    public static void WriteLine(string text)
    {
        try
        {
            Console.Out.WriteLine(text);
            Console.Out.Flush();
        }
        catch (Exception)
        {
            // Nowhere to write to.
        }
    }

    public static void WriteError(string text)
    {
        try
        {
            Console.Error.WriteLine(text);
            Console.Error.Flush();
        }
        catch (Exception)
        {
            // Nowhere to write to.
        }
    }
}
