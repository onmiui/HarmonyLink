using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace HarmonyLink;

/// <summary>
/// A small, borderless "incoming files" card that pops up over the tray corner,
/// styled like the rest of HarmonyLink instead of a stock ContentDialog.
/// </summary>
public sealed class ReceiveWindow : Window
{
    private static readonly Color Accent = Color.FromArgb(255, 10, 89, 247);
    private static readonly Color Ink = Color.FromArgb(255, 36, 42, 50);
    private static readonly Color Sub = Color.FromArgb(255, 118, 124, 134);
    private static readonly Color Line = Color.FromArgb(255, 233, 235, 240);

    private readonly TaskCompletionSource<bool?> decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<bool?> Decision => decision.Task;

    public ReceiveWindow(string sender, long count, long total)
    {
        Title = "鸿蒙星河互联 接收文件";
        var card = new Border
        {
            Background = new SolidColorBrush(Colors.White),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(16, 12, 16, 12),
        };

        var title = new TextBlock
        {
            Text = "接收文件",
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Ink),
        };

        var who = new TextBlock
        {
            Text = sender,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Ink),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 10, 0, 0),
        };

        var detail = new TextBlock
        {
            Text = $"想发送 {count} 个文件（{Size(total)}）",
            FontSize = 12,
            Foreground = new SolidColorBrush(Sub),
            Margin = new Thickness(0, 3, 0, 0),
        };

        var accept = Button("接收", Accent, Colors.White);
        accept.Tapped += (_, _) => Finish(true);

        var decline = Button("拒绝", Color.FromArgb(255, 242, 243, 246), Ink);
        decline.Tapped += (_, _) => Finish(false);

        var buttons = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 14, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(accept, 0);
        Grid.SetColumn(decline, 1);
        buttons.Children.Add(accept);
        buttons.Children.Add(decline);

        card.Child = new StackPanel { Children = { title, who, detail, buttons } };
        var host = new Border { Padding = new Thickness(0), Background = new SolidColorBrush(Colors.White), Child = card };
        Content = host;

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        AppWindow.Resize(new SizeInt32(372, 120));

        // Done cards dismiss themselves; hovering pauses the countdown.
        var autoClose = DispatcherQueue.CreateTimer();
        autoClose.Interval = TimeSpan.FromSeconds(6);
        autoClose.IsRepeating = false;
        autoClose.Tick += (_, _) => Close();
        Content.PointerEntered += (_, _) => autoClose.Stop();
        Content.PointerExited += (_, _) => autoClose.Start();
        CardShell.HideFromTaskbar(WinRT.Interop.WindowNative.GetWindowHandle(this));

        Activated += (_, _) =>
        {
            autoClose.Start();
            WindowFit.Fit(this, 372);
            // Stay transparent until the card has been moved/resized, then fade in: doing it in
            // the activation frame showed the card once at its default position.

        };

        Closed += (_, _) => decision.TrySetResult(null);
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (handle != IntPtr.Zero)
        {
            CardShell.HideFromTaskbar(handle);
        }
    }

    private void Finish(bool accept)
    {
        decision.TrySetResult(accept);
        Close();
    }

    private static Border Button(string text, Color fill, Color fore)
    {
        var brush = new SolidColorBrush(fill);
        var label = new TextBlock
        {
            Text = text,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(fore),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        };
        var border = new Border
        {
            Height = 34,
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(10),
            Background = brush,
            Child = label,
        };
        var hover = new SolidColorBrush(fill == Accent ? Color.FromArgb(255, 8, 76, 214) : Color.FromArgb(255, 232, 234, 238));
        border.PointerEntered += (_, _) => border.Background = hover;
        border.PointerExited += (_, _) => border.Background = brush;
        return border;
    }

    private static string Size(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / 1024.0 / 1024 / 1024:0.0} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / 1024.0 / 1024:0.0} MB";
        if (bytes >= 1024) return $"{bytes / 1024.0:0} KB";
        return $"{bytes} B";
    }
}

/// <summary>Shown when a batch finished: says where it went and can open the folder.</summary>
public sealed class DoneWindow : Window
{
    private static readonly Color Accent = Color.FromArgb(255, 10, 89, 247);
    private static readonly Color Ink = Color.FromArgb(255, 36, 42, 50);
    private static readonly Color Sub = Color.FromArgb(255, 118, 124, 134);
    private static readonly Color Line = Color.FromArgb(255, 233, 235, 240);

    public DoneWindow(int count, string folder)
    {
        Title = "鸿蒙星河互联 接收完成";
        var card = new Border
        {
            Background = new SolidColorBrush(Colors.White),
            CornerRadius = new CornerRadius(0),
            Padding = new Thickness(16, 12, 16, 12),
        };

        var title = new TextBlock
        {
            Text = $"已接收 {count} 个文件",
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Ink),
        };
        var path = new TextBlock
        {
            Text = folder,
            FontSize = 12,
            Foreground = new SolidColorBrush(Sub),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 6, 0, 0),
        };

        var open = Button("打开文件夹", Accent, Colors.White);
        open.Tapped += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + folder + "\"")
                {
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                App.Log("open folder: " + ex.Message);
            }

            Close();
        };
        var close = Button("关闭", Color.FromArgb(255, 242, 243, 246), Ink);
        close.Tapped += (_, _) => Close();

        var buttons = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 16, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(open, 0);
        Grid.SetColumn(close, 1);
        buttons.Children.Add(open);
        buttons.Children.Add(close);

        card.Child = new StackPanel { Children = { title, path, buttons } };
        Content = new Border { Background = new SolidColorBrush(Colors.White), Child = card };

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        AppWindow.Resize(new SizeInt32(372, 110));
        CardShell.HideFromTaskbar(WinRT.Interop.WindowNative.GetWindowHandle(this));

        // Done cards dismiss themselves; hovering pauses the countdown.
        var autoClose = DispatcherQueue.CreateTimer();
        autoClose.Interval = TimeSpan.FromSeconds(6);
        autoClose.IsRepeating = false;
        autoClose.Tick += (_, _) => Close();
        Content.PointerEntered += (_, _) => autoClose.Stop();
        Content.PointerExited += (_, _) => autoClose.Start();

        Activated += (_, _) =>
        {
            autoClose.Start();
            WindowFit.Fit(this, 372);
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        };
    }

    private static Border Button(string text, Color fill, Color fore)
    {
        var brush = new SolidColorBrush(fill);
        var label = new TextBlock
        {
            Text = text,
            FontSize = 13,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(fore),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 1),
        };
        var border = new Border
        {
            Height = 34,
            CornerRadius = new CornerRadius(10),
            Background = brush,
            Child = label,
        };
        var hover = new SolidColorBrush(fill == Accent ? Color.FromArgb(255, 8, 76, 214) : Color.FromArgb(255, 232, 234, 238));
        border.PointerEntered += (_, _) => border.Background = hover;
        border.PointerExited += (_, _) => border.Background = brush;
        return border;
    }
}

internal static class CardShell
{
    private const int GwlExStyle2 = -20;
    private const long WsExNoActivate = 0x08000000L;

    /// <summary>Show without stealing activation: an activating card fights the popup for the
    /// foreground, and that focus storm is what made the mouse stutter.</summary>
	/// <summary>Show the card for real: an inactive WinUI window can end up never painted.</summary>
	public static void Show(Window window)
	{
		try
		{
			IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
			HideFromTaskbar(hwnd);
			if (hwnd != IntPtr.Zero)
			{
				// WinUI ignores Move/Resize until the window is activated, so a freshly created
				// window is briefly painted at the default spot (that is the flash in the corner).
				// Place the HWND first and only then show it.
				Place(hwnd, window);
				_ = ShowWindow2(hwnd, 5);
			}

			window.Activate();

			// The XAML tree of a brand-new WinUI window can paint one or two empty frames while
			// the content is still being laid out; force a layout pass right after showing.
			if (window.Content is FrameworkElement root)
			{
				root.UpdateLayout();
				var again = window.DispatcherQueue.CreateTimer();
				again.Interval = TimeSpan.FromMilliseconds(40);
				again.IsRepeating = false;
				again.Tick += (_, _) =>
				{
					again.Stop();
					root.UpdateLayout();
					root.InvalidateMeasure();
				};
				again.Start();
			}
		}
		catch (Exception ex)
		{
			App.Log("card: show " + ex.Message);
		}
	}

	private static void Place(IntPtr hwnd, Window window)
	{
		var size = 372;
		var height = 176;
		_ = GetWindowRect(hwnd, out RECT rect);
		if (rect.Right - rect.Left > 0) size = rect.Right - rect.Left;
		if (rect.Bottom - rect.Top > 0) height = rect.Bottom - rect.Top;
		var area = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
		var x = area.X + area.Width - size - 12;
		var y = area.Y + area.Height - height - 12;
		_ = SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
	}

	private struct RECT
	{
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;
	}

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);



    public static void ShowNoActivate(Window window)
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (hwnd == IntPtr.Zero) return;
            var style = GetWindowLongPtr2(hwnd, GwlExStyle2).ToInt64();
            _ = SetWindowLongPtr2(hwnd, GwlExStyle2, new IntPtr(style | WsExNoActivate));
            _ = ShowWindow2(hwnd, 5);
        }
        catch (Exception ex)
        {
            App.Log("card: show " + ex.Message);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr2(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr2(IntPtr hwnd, int index, IntPtr value);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "ShowWindow")]
    private static extern bool ShowWindow2(IntPtr hwnd, int command);

    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;

    /// <summary>Cards must not add a taskbar button.</summary>
    public static void HideFromTaskbar(IntPtr hwnd)
    {
        try
        {
            if (hwnd == IntPtr.Zero) return;
            var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            _ = SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style | WsExToolWindow));
            _ = SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0027);
        }
        catch (Exception ex)
        {
            App.Log("card: toolwindow " + ex.Message);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}

internal static class WindowChrome
{
    private const int DwmwaBorderColor = 34;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaNcRenderingPolicy = 2;
    private const uint ColorNone = 0xFFFFFFFE;
    private const uint CornerRound = 2;
    private const int WmSetRedraw = 0x000B;
    private const int GwlStyle = -16;
    private const int WsCaption = 0x00C00000;
    private const int WsThickFrame = 0x00040000;

    /// <summary>
    /// Turns the window into a plain rounded surface: no caption frame, no 1px border,
    /// no drop shadow. Extending the DWM frame over the whole window is what removes the
    /// shadow — clearing DWMWA_BORDER_COLOR alone still leaves it.
    /// </summary>
    public static void Flatten(Window window)
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (hwnd == IntPtr.Zero) return;

            SendMessage(hwnd, WmSetRedraw, IntPtr.Zero, IntPtr.Zero);
            var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
            style &= ~(WsCaption | WsThickFrame);
            SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(style));

            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

            var none = ColorNone;
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref none, sizeof(uint));
            var round = CornerRound;
            _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(uint));
            var policy = 2;
            _ = DwmSetWindowAttribute(hwnd, DwmwaNcRenderingPolicy, ref policy, sizeof(int));

            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0027 /* NOMOVE|NOSIZE|NOZORDER|FRAMECHANGED */);
            SendMessage(hwnd, WmSetRedraw, new IntPtr(1), IntPtr.Zero);
        }
        catch (Exception ex)
        {
            App.Log("chrome: " + ex.Message);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, int flags);
}

internal static class CursorProbe
{
    /// <summary>True when the pointer sits on the taskbar/tray strip: clicks there are not click-away.</summary>
    public static bool OverTaskbar()
    {
        if (!GetCursorPos(out var point)) return false;
        var height = GetSystemMetrics(1); // SM_CYSCREEN
        return point.Y >= height - 56;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}

internal static class WindowFit
{
    /// <summary>Shrinks a borderless card to exactly the height its content needs.</summary>
    public static void Fit(Window window, int width)
    {
        Measure(window, width);

        // WinUI reports a slightly short size on the first activation (fonts/metrics settle one
        // frame later), so measure again right after layout and grow if the second pass is bigger.
        var timer = window.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(120);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Measure(window, width);
        };
        timer.Start();
    }

    private static void Measure(Window window, int width)
    {
        // A timer can fire after the card was already dismissed; touching a dead window
        // throws inside the dispatcher and takes the whole app down with it.
        try
        {
            MeasureCore(window, width);
        }
        catch (Exception ex)
        {
            App.Log("card: fit skipped " + ex.GetType().Name);
        }
    }

    private static void MeasureCore(Window window, int width)
    {
        if (window.AppWindow is null) return;
        if (window.Content is not FrameworkElement root) return;
        root.Measure(new Windows.Foundation.Size(width, double.PositiveInfinity));
        var height = (int)Math.Ceiling(root.DesiredSize.Height) + 8;
        if (height <= 0) return;

        window.AppWindow.Resize(new SizeInt32(width, height));
        var area = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        window.AppWindow.Move(new PointInt32(area.X + area.Width - width - 20, area.Y + area.Height - height - 22));
    }
}
