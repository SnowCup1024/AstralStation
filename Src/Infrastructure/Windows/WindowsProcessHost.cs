using System.Diagnostics;
using System.Runtime.InteropServices;


namespace AstralStation.Launch;

public sealed class WindowsProcessHost : ILaunchProcesses
{
    public sealed record ProcessEntry(int Id, int ParentId, string Name);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size, Usage, ProcessId;
        public UIntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    public List<ProcessEntry> Snapshot()
    {
        var handle = CreateToolhelp32Snapshot(2, 0);
        if (handle == new IntPtr(-1)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>(), ExeFile = "" };
            if (!Process32FirstW(handle, ref entry)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            List<ProcessEntry> result = [];
            do
            {
                result.Add(new((int)entry.ProcessId, (int)entry.ParentProcessId, LaunchTask.Normalize(entry.ExeFile)));
            } while (Process32NextW(handle, ref entry));
            int error = Marshal.GetLastWin32Error();
            if (error != 18) throw new System.ComponentModel.Win32Exception(error);
            return result;
        }
        finally { CloseHandle(handle); }
    }
    public void Launch(string path) { using var process = Start(path, false); }
    public void Launch(LaunchTask task) { using var process = Start(task.Path, false, task.Arguments, task.WorkingDirectory); }
    internal static Process? Start(string path, bool hidden, string arguments = "", string directory = "")
    {
        if (!File.Exists(path)) throw new FileNotFoundException("目标文件不存在：" + path);
        path = System.IO.Path.GetFullPath(path);
        directory = string.IsNullOrWhiteSpace(directory) ? System.IO.Path.GetDirectoryName(path)! : System.IO.Path.GetFullPath(directory);
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("工作目录不存在。");
        var info = new ProcessStartInfo(path) { UseShellExecute = true, Arguments = arguments, WorkingDirectory = directory, WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal };
        switch (System.IO.Path.GetExtension(path).ToLowerInvariant())
        {
            case ".ps1":
                info.FileName = System.IO.Path.Combine(Environment.SystemDirectory, "WindowsPowerShell/v1.0/powershell.exe");
                info.Arguments = "-NoLogo -NoProfile -ExecutionPolicy Bypass " + (hidden ? "-WindowStyle Hidden " : "") + "-File \"" + path + "\" " + arguments;
                break;
            case ".bat": case ".cmd":
                info.FileName = Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe";
                info.Arguments = "/d /s /c \"\"" + path + "\" " + arguments + "\"";
                break;
        }
        return Process.Start(info);
    }
}
