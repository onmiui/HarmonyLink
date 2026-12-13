using System;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace HarmonyLink;

/// <summary>
/// A Win11-flavoured context menu drawn as a tiny borderless window. It is a real top-level
/// window (not a XAML popup inside a 1x1 host), so it can be positioned next to the tray icon
/// without fighting the shell's foreground rules the way TrackPopupMenu does.
/// </summary>
public sealed class TrayMenuWindow : Window
{
    private const int Width = 202;
    private static readonly Color Ink = Color.FromArgb(255, 28, 32, 38);
    private static readonly Color Sub = Color.FromArgb(255, 106, 112, 122);
    private static readonly Color Line = Color.FromArgb(255, 232, 234, 238);
    private static readonly Color Hover = Color.FromArgb(255, 243, 245, 248);
    private static readonly Color Danger = Color.FromArgb(255, 190, 62, 62);

    private readonly StackPanel rows = new() { Spacing = 0 };
    private bool placed;

    public event EventHandler? OpenRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ExitRequested;

    public TrayMenuWindow()
    {
        Title = "鸿蒙星河互联";
        var card = new Border
        {
            Background = new SolidColorBrush(Colors.White),
            BorderBrush = new SolidColorBrush(Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4),
            Child = rows,
        };
        Content = card;

        rows.Children.Add(Row("打开 鸿蒙星河互联", false, () => OpenRequested?.Invoke(this, EventArgs.Empty)));
        rows.Children.Add(Row("设置", false, () => SettingsRequested?.Invoke(this, EventArgs.Empty)));
        rows.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(8, 4, 8, 4),
            Background = new SolidColorBrush(Line),
        });
        rows.Children.Add(Row("退出", true, () => ExitRequested?.Invoke(this, EventArgs.Empty)));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        HideFromTaskbar();

        // Park it off-screen and keep the card transparent until it is positioned: the first
        // frame otherwise paints at the window's default origin (top-left of the screen).
        card.Opacity = 0;
        Park();
        if (WinRT.Interop.WindowNative.GetWindowHandle(this) is var mh && mh != IntPtr.Zero) WindowFx.MakeTransparent(mh);

        AppWindow.Resize(new SizeInt32(Width, 116));
        Activated += (_, e) =>
        {
            App.Log($"menu: activated state={e.WindowActivationState}");
            if (!placed)
            {
                placed = true;
                RoundCorners(this);
                Place();
            }

            // The pointer leaving the menu is the reliable "dismiss" signal; deactivation is not,
            // because the shell tray window keeps the foreground.
            StartIdleClose();
        };

        Card = card;
    }

    private Border? Card { get; }

    private FrameworkElement Row(string text, bool danger, Action action)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 13,
            Foreground = new SolidColorBrush(Ink),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var row = new Border
        {
            Height = 32,
            CornerRadius = new CornerRadius(4),
            Child = label,
            Padding = new Thickness(10, 0, 10, 0),
        };
        row.PointerEntered += (_, _) =>
        {
            row.Background = new SolidColorBrush(Hover);
            if (danger) label.Foreground = new SolidColorBrush(Danger);
        };
        row.PointerExited += (_, _) =>
        {
            row.Background = new SolidColorBrush(Colors.Transparent);
            label.Foreground = new SolidColorBrush(Ink);
        };
        row.Tapped += (_, _) =>
        {
            Close();
            action();
        };
        return row;
    }

    private DispatcherTimer? idle;
    private int outsideTicks;

    private void StartIdleClose()
    {
        idle ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        idle.Tick -= OnIdleTick;
        idle.Tick += OnIdleTick;
        outsideTicks = 0;
        idle.Start();
    }

    private void StopIdleClose() => idle?.Stop();

    /// <summary>Closes as soon as the pointer has been off the menu for ~360ms.</summary>
    private int tickLog;

    private void OnIdleTick(object? sender, object e)
    {
        if (tickLog++ < 4) App.Log($"menu: tick {tickLog} over={OverMenu()}");
        if (OverMenu())
        {
            outsideTicks = 0;
            return;
        }

        if (++outsideTicks >= 3)
        {
            App.Log("menu: closing (pointer left)");
            idle?.Stop();
            Close();
        }
    }

    private void HideFromTaskbar()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;
            var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            _ = SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style | WsExToolWindow));
            _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x27);
        }
        catch (Exception ex)
        {
            App.Log("menu: toolwindow " + ex.Message);
        }
    }

    private bool OverMenu()
    {
        if (!GetCursorPos(out var point)) return false;
        GetWindowRect(WinRT.Interop.WindowNative.GetWindowHandle(this), out var rect);
        // Inflate: the pointer stays on the tray icon right below the menu after the click, and a
        // strict hit test would dismiss the menu before the user can even move to it.
        const int Slack = 48;
        return point.X >= rect.Left - Slack && point.X <= rect.Right + Slack
               && point.Y >= rect.Top - Slack && point.Y <= rect.Bottom + Slack;
    }

    private void Park()
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (hwnd == IntPtr.Zero) return;
        _ = SetWindowPos(hwnd, IntPtr.Zero, -20000, -20000, 0, 0, 0x0015 /* NOSIZE|NOZORDER|NOACTIVATE */);
    }

    private void Place()
    {
        var scale = (Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1.0;
        var width = (int)(Width * scale);
        var height = (int)(116 * scale);
        AppWindow.Resize(new SizeInt32(width, height));

        GetCursorPos(out var point);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var x = Math.Min(point.X, area.X + area.Width - width - 8);
        var y = point.Y - height - 8;
        if (y < area.Y + 8) y = point.Y + 8;
        AppWindow.Move(new PointInt32(x, y));
        if (Card is not null) Card.Opacity = 1;
        WindowFx.MakeOpaque(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    private static void RoundCorners(Window window)
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (hwnd == IntPtr.Zero) return;
            var none = 0xFFFFFFFEu;
            _ = DwmSetWindowAttribute(hwnd, 34, ref none, sizeof(uint));
            var round = 2u;
            _ = DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(uint));
        }
        catch (Exception ex)
        {
            App.Log("menu: corners " + ex.Message);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
}
