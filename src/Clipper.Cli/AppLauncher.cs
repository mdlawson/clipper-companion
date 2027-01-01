using System.Runtime.InteropServices;

namespace Clipper.Cli;

/// <summary>Starts the app that this tool was installed with, or brings its window to the front, and gives it a file to show.</summary>
internal static class AppLauncher
{
    private const int MaxNameLength = 65;

    /// <param name="arguments">For the app's command line.</param>
    /// <returns>Why it didn't work, or null.</returns>
    public static string? Open(string arguments)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "The app only runs on Windows.";
        }

        // The app is asked for through Windows, and not started as a child: a child would end together with the agent's terminal.
        char[] name = new char[MaxNameLength];
        int length = name.Length;
        if (GetCurrentPackageFamilyName(ref length, name) != 0)
        {
            return "This copy of the tool was not installed with the app, so it doesn't know which app to open. Use the clipper-profile command that the installed app adds, or open the file in the app with More, \"Open a profile file\".";
        }

        try
        {
            var windows = (IApplicationActivationManager)new ApplicationActivationManager();
            Marshal.ThrowExceptionForHR(windows.ActivateApplication($"{new string(name, 0, length - 1)}!App", arguments, 0, out _));
            return null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException or FileNotFoundException)
        {
            return $"Windows could not open the app. {e.Message}";
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref int length, [Out] char[] name);

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        [PreserveSig]
        int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string app, [MarshalAs(UnmanagedType.LPWStr)] string arguments, int options, out uint processId);
    }

    [ComImport, Guid("45ba127d-10a8-46ea-8ab7-56ea9078943c")]
    private class ApplicationActivationManager;
}
