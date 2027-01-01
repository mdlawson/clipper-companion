using System.Diagnostics;

namespace Tombo.Core;

/// <summary>Finds programs that may be using the keyboard. A web page only shows here while its tab is in front.</summary>
public static class OtherPrograms
{
    public static IReadOnlyList<string> Find()
    {
        var found = new SortedSet<string>();
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (Describe(process.ProcessName, process.MainWindowTitle) is { } name)
                    {
                        found.Add(name);
                    }
                }
                catch (InvalidOperationException)
                {
                    // It has just ended.
                }
            }
        }

        return [.. found];
    }

    internal static string? Describe(string process, string title) =>
        process.Contains("iCUE", StringComparison.OrdinalIgnoreCase) || process.StartsWith("Corsair", StringComparison.OrdinalIgnoreCase) ? process
        : process.Equals("Clipper.App", StringComparison.OrdinalIgnoreCase) ? "Clipper Companion" // this app before it was called Tombo
        : title.Contains("Web Hub", StringComparison.OrdinalIgnoreCase) ? $"Web Hub in {process}"
        : null;
}
