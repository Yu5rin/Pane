using System.Diagnostics;
using System.Text;
using Pane.Update;

namespace Pane;

/// <summary>
/// 適用する役(展開した新版の exe)が使う Windows の機能。ここでは Logger と AppDataPaths を使わない
/// (一時フォルダの exe の隣に data フォルダを作ってしまうため)。
/// </summary>
internal sealed class WindowsApplierHost : IUpdateApplierHost
{
    private readonly string _logPath;

    private WindowsApplierHost(string dataFolder)
    {
        _logPath = dataFolder.Length > 0 ? Path.Combine(dataFolder, "logs", "update.log") : "";
    }

    public static int Run(UpdateApplierArgs args)
    {
        Application.EnableVisualStyles();
        var host = new WindowsApplierHost(args.DataFolder);
        return UpdateApplier.Run(args, Path.GetDirectoryName(Environment.ProcessPath!)!, host);
    }

    public IDisposable? TryAcquireLock(string installDirectory)
    {
        var mutex = new Mutex(false, SingleInstance.UpdateMutexName(installDirectory));
        try
        {
            if (mutex.WaitOne(0)) return new Held(mutex);
        }
        catch (AbandonedMutexException)
        {
            return new Held(mutex); // 前の適用する役が落ちた。錠は取れている
        }
        mutex.Dispose();
        return null;
    }

    private sealed class Held(Mutex mutex) : IDisposable
    {
        private Mutex? _mutex = mutex;

        public void Dispose()
        {
            if (_mutex is null) return;
            _mutex.ReleaseMutex();
            _mutex.Dispose();
            _mutex = null;
        }
    }

    public void SignalReady(string eventName)
    {
        using EventWaitHandle ready = EventWaitHandle.OpenExisting(eventName);
        ready.Set();
    }

    public bool WaitForExit(int processId, TimeSpan timeout)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return process.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (ArgumentException)
        {
            return true; // もう終わっている
        }
    }

    public IReadOnlyList<string> ProcessesRunningFrom(string directory)
    {
        string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        var found = new List<string>();
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;
                // 管理者として動いている・別の利用者のプロセスは場所を読めない。数えずに飛ばす
                string? path;
                try { path = process.MainModule?.FileName; }
                catch { continue; }
                if (path is not null && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    found.Add(Path.GetFileName(path));
            }
        }
        return found;
    }

    public void Start(string exePath, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
        };
        foreach (string a in arguments) start.ArgumentList.Add(a);
        using Process? started = Process.Start(start);
        // 旧版から受け取った「前に出る権利」を、起動した Pane へ渡す
        if (started is not null) AllowSetForegroundWindow(started.Id);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    public void Notify(string message) =>
        MessageBox.Show(message, "Pane の更新", MessageBoxButtons.OK, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly);

    public void Sleep(TimeSpan duration) => Thread.Sleep(duration);

    public void Log(string message)
    {
        if (_logPath.Length == 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 1024 * 1024) File.Delete(_logPath);
            File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
