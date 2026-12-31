using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ClipperCompanion;

/// <summary>
/// Which program is in front. It asks Windows for the window in front and for the file of its process, and never looks into another program or puts
/// anything in it.
/// </summary>
internal sealed class ProgramInFront
{
    private const uint LimitedInformation = 0x1000;

    private nint _window;
    private uint _process;
    private string? _path;

    /// <summary>The full path of its file, or null when Windows doesn't say. Only looked up again when another window is in front.</summary>
    public string? Find()
    {
        nint window = GetForegroundWindow();
        _ = GetWindowThreadProcessId(window, out uint process);
        if (window != _window || process != _process || _path is null)
        {
            (_window, _process, _path) = (window, process, process == 0 ? null : PathOf(process));
        }

        return _path;
    }

    /// <summary>The other programs that have a window now.</summary>
    public static IReadOnlyList<string> Running()
    {
        var paths = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id != Environment.ProcessId && process.MainWindowHandle != 0 && PathOf((uint)process.Id) is { } path)
                {
                    paths.Add(path);
                }
            }
        }

        return [.. paths.OrderBy(Path.GetFileNameWithoutExtension, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static string? PathOf(uint process)
    {
        nint handle = OpenProcess(LimitedInformation, false, process);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            var path = new StringBuilder(1024);
            uint length = (uint)path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder path, ref uint length);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
