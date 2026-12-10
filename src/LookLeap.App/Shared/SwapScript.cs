using System.Text;

namespace LookLeap.App;

/// <summary>
/// The tiny command script that finishes an update.
///
/// A running program cannot be overwritten on Windows. So the new version is
/// unpacked into a staging folder beside the app, and this script, started
/// just before the app exits, waits for the app to be gone, moves the old
/// files aside, moves the new ones in, starts the app again and deletes
/// itself. If a file cannot be moved, everything is put back as it was.
///
/// How it knows the app is gone: the app keeps one file open, for itself
/// alone, until its process ends. While it runs the script cannot delete
/// that file; the moment it has exited, it can.
///
/// The folders are handed over as arguments and never pasted into the
/// script's text, so a folder name cannot change what the script does.
/// </summary>
internal static class SwapScript
{
    public const string ProgramName = "LookLeap.exe";
    /// <summary>The folders inside the app's folder that an update uses and removes again.</summary>
    public const string StagingFolderName = "update-staging";
    public const string OldFolderName = "update-old";
    public const string LockFileName = "update.lock";

    /// <summary>
    /// %1 the app's folder, %2 the staging folder with the new files,
    /// %3 a folder for the old files, %4 the file the running app keeps open.
    /// </summary>
    private const string Text = """
        @echo off
        setlocal DisableDelayedExpansion
        set "APP=%~1"
        set "STAGE=%~2"
        set "OLD=%~3"
        set "LOCK=%~4"
        if "%APP%"=="" goto finish
        if not exist "%STAGE%\LookLeap.exe" goto finish

        rem Wait until the running app is gone, at most about half a minute.
        rem While it runs it keeps the lock file open and the file cannot be deleted.
        set /a TRIES=0
        :wait
        if not exist "%LOCK%" goto gone
        del /F /Q "%LOCK%" >nul 2>&1
        if not exist "%LOCK%" goto gone
        set /a TRIES+=1
        if %TRIES% GEQ 30 goto finish
        ping -n 2 127.0.0.1 >nul
        goto wait

        :gone
        rem One more second, so that Windows has let go of everything the app held.
        ping -n 2 127.0.0.1 >nul
        if exist "%OLD%" rmdir /S /Q "%OLD%"
        mkdir "%OLD%"
        if errorlevel 1 goto restart

        rem Every file and folder the new version brings replaces the one of that name.
        for /F "delims=" %%N in ('dir /B /A "%STAGE%"') do (
            if exist "%APP%\%%N" move /Y "%APP%\%%N" "%OLD%\%%N" >nul
            if exist "%APP%\%%N" goto rollback
            move /Y "%STAGE%\%%N" "%APP%\%%N" >nul
            if not exist "%APP%\%%N" goto rollback
        )
        goto restart

        :rollback
        rem Something could not be moved: put the old files back where they were.
        for /F "delims=" %%N in ('dir /B /A "%OLD%"') do (
            if exist "%APP%\%%N\" rmdir /S /Q "%APP%\%%N"
            if exist "%APP%\%%N" del /F /Q "%APP%\%%N"
            move /Y "%OLD%\%%N" "%APP%\%%N" >nul
        )

        :restart
        start "" "%APP%\LookLeap.exe"

        :finish
        if exist "%STAGE%" rmdir /S /Q "%STAGE%"
        if exist "%OLD%" rmdir /S /Q "%OLD%"
        rem Delete this script. The odd first half makes the interpreter let go of the file first.
        (goto) 2>nul & del "%~f0"

        """;

    /// <summary>The script as it is written to disk: plain ASCII with Windows line endings, which the interpreter needs for its labels.</summary>
    public static byte[] FileContent => Encoding.ASCII.GetBytes(Text.ReplaceLineEndings("\r\n"));

    /// <summary>
    /// True when a folder name can be handed to the script safely. A percent
    /// sign or a quotation mark would be read by the command interpreter as
    /// something else; such a folder is refused rather than risked.
    /// </summary>
    public static bool IsSafePath(string path) =>
        path.Length > 0 && path.All(c => c >= ' ' && c != '%' && c != '"');

    /// <summary>
    /// The arguments for cmd.exe that run the script with its four values.
    /// With /s the interpreter removes exactly the outermost pair of
    /// quotation marks and runs what is inside as it stands.
    /// </summary>
    public static string CommandLine(
        string scriptPath, string appFolder, string stagingFolder, string oldFolder, string lockFile)
    {
        // A backslash before the closing quotation mark would be taken with it by some programs.
        static string Quoted(string path) => "\"" + path.TrimEnd('\\') + "\"";
        return $"/d /s /c \"{Quoted(scriptPath)} {Quoted(appFolder)} {Quoted(stagingFolder)} "
            + $"{Quoted(oldFolder)} {Quoted(lockFile)}\"";
    }
}
