using System;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HarmonyLink;

public sealed class App : Application
{
    public static Window? Main { get; private set; }

    public App()
    {
        UnhandledException += (_, e) => Log("UnhandledException: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("AppDomain: " + e.ExceptionObject);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("HARMONYLINK_MINIMAL") == "1")
            {
                Main = new Window { Title = "HarmonyLink bare" };
                Main.Activate();
                return;
            }
            Main = new MainWindow();
            Main.Activate();
        }
        catch (Exception ex)
        {
            Log("OnLaunched: " + ex);
            throw;
        }
    }

    internal static void Log(string text)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(AppContext.BaseDirectory, "startup.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Logging is best effort.
        }
    }
}

