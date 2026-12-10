using Xunit.Abstractions;

namespace LookLeap.Vision.Tests;

/// <summary>
/// Measurements the tests print, so that a person (or a build log) can read what
/// the library saw. The project file asks `dotnet test` to show them.
/// </summary>
internal static class Report
{
    public static void Line(ITestOutputHelper output, string text)
    {
        output.WriteLine(text);
    }
}
