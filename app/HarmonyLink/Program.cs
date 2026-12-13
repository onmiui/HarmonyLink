using System;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace HarmonyLink;

public static class Program
{
    private static MainWindow? window;
    private static TrayIcon? tray;

    public static TrayIcon? Tray => tray;
    private static Mutex? single;

    [STAThread]
    private static void Main(string[] args)
    {
        // Files dropped on us by the Explorer verb / SendTo arrive as plain arguments; capture
        // them before the single-instance check so a running copy can pick them up.
        var shellFiles = Array.FindAll(args, System.IO.File.Exists);
        if (Array.Exists(args, a => a.Equals("--dialogtest", StringComparison.OrdinalIgnoreCase)))
        {
            App.Log("dialogtest: start");
            try
            {
                var files = NativeDialogs.PickFiles(IntPtr.Zero, "HarmonyLink dialog test");
                App.Log($"dialogtest: picked {(files?.Length ?? -1)} file(s)");
            }
            catch (Exception ex)
            {
                App.Log("dialogtest: failed " + ex);
            }

            return;
        }

        // --restart is used by the "run as administrator" fallback: wait for the old copy to exit.
        var restart = Array.Exists(args, a => a.Equals("--restart", StringComparison.OrdinalIgnoreCase));
        // Sandbox testing needs several copies side by side.
        var multi = Environment.GetEnvironmentVariable("HARMONYLINK_MULTI") == "1";
        single = new Mutex(true, @"Local\HarmonyLink.SingleInstance", out var first);
        if (multi) first = true;
        if (!first)
        {
            if (!restart)
            {
                // A killed instance leaves the mutex behind in an abandoned state; in that
                // case nobody answers and we are the only copy, so take ownership and go on.
                var owned = false;
                try
                {
                    owned = single.WaitOne(0);
                }
                catch (AbandonedMutexException)
                {
                    owned = true;
                    App.Log("start: took over an abandoned single-instance mutex");
                }

                if (!owned)
                {
                    if (shellFiles.Length > 0)
                    {
                        try
                        {
                            var qdir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarmonyLink");
                            System.IO.Directory.CreateDirectory(qdir);
                            System.IO.File.WriteAllLines(System.IO.Path.Combine(qdir, "queue.txt"), shellFiles);
                            App.Log("queue: wrote " + shellFiles.Length);
                        }
                        catch (Exception ex) { App.Log("queue: " + ex.Message); }
                    }
                    if (shellFiles.Length > 0) { App.Log("copydata: push " + shellFiles.Length); TrayIcon.PushFiles(shellFiles); }
                    TrayIcon.SignalExisting();
                    return;
                }
            }

            App.Log("restart: waiting for the previous instance to exit");
            try
            {
                single.WaitOne(TimeSpan.FromSeconds(15));
            }
            catch (AbandonedMutexException)
            {
                // The old copy died without releasing the mutex; that is exactly what we wanted.
                App.Log("restart: previous instance was killed");
            }
        }

        var background = Array.Exists(args, a => a.Equals("--background", StringComparison.OrdinalIgnoreCase));
        var firstRun = !System.IO.File.Exists(SettingsStore.FilePath);
        var show = !background || firstRun
                   || Environment.GetEnvironmentVariable("HARMONYLINK_SHOW_ON_START") == "1";

        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(p =>
            {
                var queue = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));

                App.Log($"start: building window; home={SettingsStore.Folder}; settings={SettingsStore.FilePath}; exists={System.IO.File.Exists(SettingsStore.FilePath)}");
                App.Log("app: build 110 (standalone cards)");
                App.Log("start: " + Integrity.Describe());
                window = new MainWindow();
                shellFiles = Array.FindAll(args, System.IO.File.Exists);
                if (shellFiles.Length > 0)
                {
                    queue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                    {
                        window?.QueueShellFiles(shellFiles);
                        window?.ShowPopup();
                    });
                }
                App.Log("start: window ready");

                TrayIcon.FilesDropped += files => DispatcherQueue.GetForCurrentThread()?.TryEnqueue(() =>
                {
                    App.Log("copydata: " + files.Length);
                    window?.QueueShellFiles(files);
                    window?.ShowPopup();
                });
                tray = new TrayIcon("鸿蒙星河互联");
                tray.OpenRequested += (_, _) => ShowAfterMenu(() => window?.TogglePopup());
                tray.MenuRequested += (_, _) => window?.ShowTrayMenu();
                tray.SettingsRequested += (_, _) => ShowAfterMenu(() => window?.ShowSettings());
                tray.ShowRequested += (_, _) => ShowAfterMenu(() => { window?.ConsumeQueue(); window?.ShowPopup(); });

                tray.ExitRequested += (_, _) =>
                {
                    App.Log("exit: requested from tray");
                    tray?.Dispose();
                    tray = null;
                    Application.Current.Exit();
                };
                App.Log("start: tray ready");


                // Explorer can refuse Shell_NotifyIcon right after login (ERROR_ACCESS_DENIED);
                // keep retrying quietly so the icon shows up once the shell is ready.
                var attempts = 0;
                var retry = queue.CreateTimer();
                retry.Interval = TimeSpan.FromSeconds(2);
                retry.Tick += (_, _) =>
                {
                    if (tray is null || tray.Added || ++attempts > 15) retry.Stop();
                    else tray.Retry();
                };
                retry.Start();

                if (!tray.Added)
                {
                    queue.TryEnqueue(DispatcherQueuePriority.Low, () => window?.ShowTrayHint(Integrity.IsLow()));
                }

                if (show)
                {
                    queue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                    {
                        if (Environment.GetEnvironmentVariable("HARMONYLINK_SHOW_SETTINGS") == "1") window?.ShowSettings();
                        else window?.ShowPopup();
                    });
                }

                if (firstRun)
                {
                    // A silent tray app is easy to miss on the very first start.
                    queue.TryEnqueue(DispatcherQueuePriority.Low, () =>
                        tray?.ShowBalloon("鸿蒙星河互联 已在托盘运行", "点击托盘图标打开，右键可退出。"));
                }
            });
        }
        catch (Exception ex)
        {
            App.Log("fatal: " + ex);
            throw;
        }
    }

    private static void ShowAfterMenu(Action show)
    {
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        if (queue is null) { show(); return; }
        var timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(160);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            show();
        };
        timer.Start();
    }
}

/// <summary>
/// Hand-off for "open with HarmonyLink" while a copy is already in the tray: the second process
/// cannot talk to the XAML window, so it drops paths here and the running one picks them up.
/// </summary>
internal static class PendingFiles
{
    private static string PathFile => System.IO.Path.Combine(SettingsStore.Folder, "pending.txt");

    public static void Add(System.Collections.Generic.IEnumerable<string> files)
    {
        try
        {
            System.IO.Directory.CreateDirectory(SettingsStore.Folder);
            System.IO.File.AppendAllLines(PathFile, files);
        }
        catch (Exception ex)
        {
            App.Log("pending: " + ex.Message);
        }
    }

    public static string[] Take()
    {
        try
        {
            var file = PathFile;
            if (!System.IO.File.Exists(file)) return Array.Empty<string>();
            var lines = System.IO.File.ReadAllLines(file);
            System.IO.File.Delete(file);
            return lines;
        }
        catch (Exception ex)
        {
            App.Log("pending: " + ex.Message);
            return Array.Empty<string>();
        }
    }
}
