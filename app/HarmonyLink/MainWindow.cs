using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using Windows.System;
using Windows.UI;
using WinRT.Interop;

namespace HarmonyLink;

public sealed class MainWindow : Window
{
	private delegate nint MouseHookProc(int code, nint wParam, nint lParam);

	private struct MousePoint
	{
		public int X;

		public int Y;
	}

	private struct MouseHookData
	{
		public MousePoint Point;

		public uint MouseData;

		public uint Flags;

		public uint Time;

		public nint Extra;
	}

	private struct NativeRect
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private sealed class TextField
	{
		private readonly TextBlock before = new TextBlock
		{
			FontSize = 13.0,
			VerticalAlignment = VerticalAlignment.Center,
			Foreground = new SolidColorBrush(Ink)
		};

		private readonly TextBlock after = new TextBlock
		{
			FontSize = 13.0,
			VerticalAlignment = VerticalAlignment.Center,
			Foreground = new SolidColorBrush(Ink)
		};

		private readonly Border caret = new Border
		{
			Width = 1.5,
			Height = 16.0,
			Background = new SolidColorBrush(Accent),
			VerticalAlignment = VerticalAlignment.Center,
			Visibility = Visibility.Collapsed
		};

		private readonly int maxLength;

		private readonly bool readOnly;

		private bool editing;

		private string textValue;

		private int index;

		public Border Root { get; }

		public string Text
		{
			get
			{
				return textValue;
			}
			set
			{
				textValue = value ?? "";
				index = textValue.Length;
				Render();
			}
		}

		public event EventHandler? Committed;

		public event EventHandler? Submitted;

		public void Blur()
		{
			editing = false;
			Root.BorderBrush = new SolidColorBrush(Line);
			caret.Visibility = Visibility.Collapsed;
			Render();
		}

		public void BeginEdit()
		{
			if (!readOnly)
			{
				editing = true;
				index = textValue.Length;
				Root.BorderBrush = new SolidColorBrush(Accent);
				caret.Visibility = Visibility.Visible;
				Render();
			}
		}

		public TextField(string initial, int maxLength, bool readOnly)
		{
			TextField textField = this;
			this.maxLength = maxLength;
			this.readOnly = readOnly;
			textValue = initial ?? "";
			index = textValue.Length;
			Root = new Border
			{
				Height = 36.0,
				CornerRadius = new CornerRadius(10.0),
				Background = new SolidColorBrush(Inset),
				BorderThickness = new Thickness(1.0),
				BorderBrush = new SolidColorBrush(Line),
				Padding = new Thickness(10.0, 0.0, 10.0, 0.0),
				IsTabStop = !readOnly,
				VerticalAlignment = VerticalAlignment.Center
			};
			StackPanel stackPanel = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center
			};
			stackPanel.Children.Add(before);
			stackPanel.Children.Add(caret);
			stackPanel.Children.Add(after);
			Root.Child = stackPanel;
			Root.Tapped += delegate
			{
				if (!readOnly)
				{
					textField.BeginEdit();
					Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.TryEnqueue(async delegate
					{
						FocusMovementResult ok = await FocusManager.TryFocusAsync(textField.Root, FocusState.Pointer);
						App.Log($"field: focus ok={ok.Succeeded}");
					});
				}
			};
			Root.GotFocus += delegate
			{
				textField.BeginEdit();
			};
			Root.LostFocus += delegate
			{
				textField.Root.BorderBrush = new SolidColorBrush(Line);
				textField.caret.Visibility = Visibility.Collapsed;
				textField.Render();
				if (!readOnly)
				{
					textField.Committed?.Invoke(textField, EventArgs.Empty);
				}
			};
			Root.KeyDown += OnKeyDown;
			Root.CharacterReceived += OnCharacter;
			Render();
		}

		private void OnCharacter(UIElement sender, CharacterReceivedRoutedEventArgs args)
		{
			if (!readOnly && args.Character >= ' ' && textValue.Length < maxLength)
			{
				textValue = textValue.Insert(Math.Min(index, textValue.Length), args.Character.ToString());
				index++;
				Render();
				args.Handled = true;
			}
		}

		private void OnKeyDown(object sender, KeyRoutedEventArgs args)
		{
			if (readOnly)
			{
				return;
			}
			if (!editing)
			{
				BeginEdit();
			}
			switch (args.Key)
			{
			default:
				return;
			case VirtualKey.Back:
				if (index <= 0)
				{
					return;
				}
				textValue = textValue.Remove(index - 1, 1);
				index--;
				break;
			case VirtualKey.Delete:
				if (index >= textValue.Length)
				{
					return;
				}
				textValue = textValue.Remove(index, 1);
				break;
			case VirtualKey.Left:
				if (index <= 0)
				{
					return;
				}
				index--;
				break;
			case VirtualKey.Right:
				if (index >= textValue.Length)
				{
					return;
				}
				index++;
				break;
			case VirtualKey.Home:
				index = 0;
				break;
			case VirtualKey.End:
				index = textValue.Length;
				break;
			case VirtualKey.Enter:
				this.Submitted?.Invoke(this, EventArgs.Empty);
				Blur();
				break;
			case VirtualKey.Escape:
				Blur();
				break;
			}
			Render();
			args.Handled = true;
		}

		private void Render()
		{
			int num = Math.Clamp(index, 0, textValue.Length);
			before.Text = textValue.Substring(0, num);
			TextBlock textBlock = after;
			string text = textValue;
			int num2 = num;
			textBlock.Text = text.Substring(num2, text.Length - num2);
		}
	}

	private sealed class Switch
	{
		private readonly Border thumb = new Border
		{
			Width = 18.0,
			Height = 18.0,
			CornerRadius = new CornerRadius(9.0),
			Background = new SolidColorBrush(Colors.White),
			VerticalAlignment = VerticalAlignment.Center
		};

		private bool on;

		public Border Root { get; }

		public bool IsOn
		{
			get
			{
				return on;
			}
			set
			{
				on = value;
				Apply();
			}
		}

		public event EventHandler? Toggled;

		public Switch(bool initial)
		{
			Root = new Border
			{
				Width = 40.0,
				Height = 22.0,
				CornerRadius = new CornerRadius(11.0),
				VerticalAlignment = VerticalAlignment.Center,
				Child = thumb
			};
			on = initial;
			Root.Tapped += delegate
			{
				Toggle();
			};
			Apply();
		}

		public void Toggle()
		{
			IsOn = !IsOn;
			this.Toggled?.Invoke(this, EventArgs.Empty);
		}

		private void Apply()
		{
			Root.Background = new SolidColorBrush(on ? Accent : Color.FromArgb(byte.MaxValue, 210, 214, 220));
			thumb.HorizontalAlignment = (on ? HorizontalAlignment.Right : HorizontalAlignment.Left);
			thumb.Margin = (on ? new Thickness(0.0, 0.0, 2.0, 0.0) : new Thickness(2.0, 0.0, 0.0, 0.0));
		}
	}

	private struct CursorPoint
	{
		public int X;

		public int Y;
	}

	private struct WindowRectangle
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private const int PopupWidth = 380;

	private const int PopupHeight = 620;

	private const int WS_EX_TOOLWINDOW = 128;

	private const int GWL_EXSTYLE = -20;

	private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

	private const int DWMWCP_ROUND = 2;

	private static readonly Color Ink = Color.FromArgb(byte.MaxValue, 31, 35, 40);

	private static readonly Color Sub = Color.FromArgb(byte.MaxValue, 138, 144, 153);

	private static readonly Color Accent = Color.FromArgb(byte.MaxValue, 10, 89, 247);

	private static readonly Color Green = Color.FromArgb(byte.MaxValue, 46, 160, 88);

	private static readonly Color Inset = Color.FromArgb(byte.MaxValue, 247, 248, 250);

	private static readonly Color Line = Color.FromArgb(byte.MaxValue, 233, 235, 238);

	private static readonly Color Tint = Color.FromArgb(byte.MaxValue, 232, 240, byte.MaxValue);

	private readonly AppSettings settings;

	private bool firstShow = true;

	private readonly Grid root = new Grid();

	private readonly Grid mainView = new Grid();

	private readonly Grid settingsView = new Grid();

	private readonly Ellipse statusDot = new Ellipse
	{
		Width = 8.0,
		Height = 8.0
	};

	private readonly TextBlock statusText = new TextBlock
	{
		FontSize = 13.0,
		FontWeight = FontWeights.SemiBold,
		Foreground = new SolidColorBrush(Ink)
	};

	private readonly Border banner = new Border
	{
		Visibility = Visibility.Collapsed
	};

	private readonly TextBlock bannerText = new TextBlock
	{
		FontSize = 12.0,
		TextWrapping = TextWrapping.Wrap
	};

	private bool trayHintShown;

	private TextField? nameField;

	private TextField? folderField;

	private Switch? autoSwitch;

	private Microsoft.UI.Dispatching.DispatcherQueueTimer? bannerTimer;

	private bool bannerSticky;

	private readonly Border bannerAction = new Border
	{
		Visibility = Visibility.Collapsed,
		HorizontalAlignment = HorizontalAlignment.Left,
		Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 10, 89, 247)),
		CornerRadius = new CornerRadius(8.0),
		Padding = new Thickness(10.0, 5.0, 10.0, 6.0),
		Child = new TextBlock
		{
			Text = "以管理员身份重启",
			FontSize = 12.0,
			Foreground = new SolidColorBrush(Colors.White)
		}
	};

	private readonly Grid peersGrid = new Grid
	{
		ColumnSpacing = 6.0,
		RowSpacing = 12.0
	};

	private readonly TextBlock peersHint = new TextBlock
	{
		FontSize = 11.0,
		Foreground = new SolidColorBrush(Sub),
		TextWrapping = TextWrapping.Wrap,
		Margin = new Thickness(2.0, 2.0, 0.0, 0.0),
		Text = "正在寻找附近的设备…"
	};

	private readonly StackPanel transfersPanel = new StackPanel
	{
		Spacing = 0.0
	};

	private readonly TextBlock transfersEmpty = new TextBlock
	{
		FontSize = 12.0,
		Foreground = new SolidColorBrush(Sub),
		Text = "还没有传输记录",
		Margin = new Thickness(2.0, 6.0, 0.0, 6.0)
	};

	private readonly TextBlock savePathText = new TextBlock
	{
		FontSize = 12.0,
		Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 74, 80, 88)),
		TextTrimming = TextTrimming.CharacterEllipsis,
		VerticalAlignment = VerticalAlignment.Center
	};

	private readonly TextBlock footerStatus = new TextBlock
	{
		FontSize = 11.0,
		Foreground = new SolidColorBrush(Sub),
		Margin = new Thickness(2.0, 4.0, 0.0, 0.0),
		TextWrapping = TextWrapping.Wrap
	};

	private readonly Dictionary<string, Peer> peers = new Dictionary<string, Peer>();

	private readonly List<TransferCard> transfers = new List<TransferCard>();

	private readonly Dictionary<string, TransferCard> transferById = new Dictionary<string, TransferCard>();

	private readonly HashSet<string> dismissed = new HashSet<string>();

	private readonly HashSet<string> declined = new HashSet<string>();

	private bool dragging;

	private bool trayMenuOpen;

	private readonly List<string> pending = new List<string>();

	private readonly Canvas chipsLayer = new Canvas();

	private readonly TextBlock filesHint = new TextBlock();

	private ScrollViewer filesScroller = null;

	private TextBlock chipsCount = null;

	private nint clickAwayHook;

	private MouseHookProc? mouseProc;

	private Microsoft.UI.Dispatching.DispatcherQueueTimer? foregroundWatch;

	private bool hidden;

	private DateTime hiddenAt;

	private Microsoft.UI.Dispatching.DispatcherQueueTimer? hideWatch;

	private Stopwatch? hideWatchClock;

	private WorkerClient? worker;

	private AppWindow? appWindow;

	private nint hwnd;

	private string? selectedPeer;

	private bool dialogOpen;

	private bool keepOpen = Environment.GetEnvironmentVariable("HARMONYLINK_SHOW_ON_START") == "1";

	private bool started;

	private const int SwHide = 0;

	private const int SwShow = 5;

	private const uint SwpNoSize = 1u;

	private const uint SwpNoMove = 2u;

	private const uint SwpNoZOrder = 4u;

	private const uint SwpHideWindow = 128u;

	private const uint SwpNoActivate = 16u;

	private const int WhMouseLl = 14;

	private const int WmLeftButtonUp = 514;

	private const int WmRightButtonUp = 517;

	private TrayMenuWindow? trayMenu;

	private Microsoft.UI.Dispatching.DispatcherQueueTimer? awayTimer;

	private DateTime popupShownAt;
	private DateTime pendingGraceUntil;

	private int awayMisses;

	private bool leftWasDown;

	private int awayTicks;

	private bool clickStartedInside;

	private const int VkLeftButton = 1;

	private double Scale
	{
		get
		{
			double valueOrDefault = ((base.Content as FrameworkElement)?.XamlRoot?.RasterizationScale).GetValueOrDefault();
			if (valueOrDefault > 0.0)
			{
				return valueOrDefault;
			}
			uint dpiForWindow = GetDpiForWindow(hwnd);
			return (dpiForWindow == 0) ? 1.0 : ((double)dpiForWindow / 96.0);
		}
	}

	public MainWindow()
	{
		base.Title = "鸿蒙星河互联";
		settings = SettingsStore.Load();
		if (settings.AutoStart)
		{
			SettingsStore.SetAutoStart(enabled: true);
		}
		BuildRoot();
		base.Content = root;

		// A second instance (right-click verb) drops file paths in pending.txt; consume them even
		// when the tray signal is missed.
		var pendingTimer = DispatcherQueue.CreateTimer();
		pendingTimer.Interval = TimeSpan.FromMilliseconds(1000);
		pendingTimer.IsRepeating = true;
		pendingTimer.Tick += (_, _) =>
		{
			try
			{
				var qf = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarmonyLink", "queue.txt");
				var staged = System.IO.File.Exists(qf) ? System.IO.File.ReadAllLines(qf) : Array.Empty<string>();
				if (System.IO.File.Exists(qf)) System.IO.File.Delete(qf);
				if (staged.Length == 0) return;
				App.Log("pending: polled " + staged.Length);
				QueueShellFiles(staged);
				pendingGraceUntil = DateTime.UtcNow.AddMilliseconds(1200);
				App.Log("popup: pending grace");
				ShowPopup();
			}
			catch (Exception ex) { App.Log("pending: poll " + ex.Message); }
		};
		pendingTimer.Start();
		SetUpWindow();
		base.Activated += OnActivated;
		base.Closed += delegate
		{
			worker?.Dispose();
		};
		StartWorker();
		if (Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_DONE") == "1")
		{
			Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer = base.DispatcherQueue.CreateTimer();
			dispatcherQueueTimer.Interval = TimeSpan.FromMilliseconds(900.0);
			dispatcherQueueTimer.IsRepeating = false;
			dispatcherQueueTimer.Tick += delegate
			{
				var probeDone = new DoneWindow(2, "D:\\Downloads\\HarmonyLink");
				CardShell.Show(probeDone);
			};
			dispatcherQueueTimer.Start();
		}
		if (Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_ASK") == "1")
		{
			Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer2 = base.DispatcherQueue.CreateTimer();
			dispatcherQueueTimer2.Interval = TimeSpan.FromMilliseconds(900.0);
			dispatcherQueueTimer2.IsRepeating = false;
			dispatcherQueueTimer2.Tick += delegate
			{
				AddIncomingCard("probe", "GM的Mate 90 RS | ULTIMATE DESIGN", 96720128L);
				ShowPopup();
				_ = ShowReceiveOverlay("GM的Mate 90 RS | ULTIMATE DESIGN", 2, 96720128);
			};
			dispatcherQueueTimer2.Start();
		}
	}

	private void SetUpWindow()
	{
		hwnd = WindowNative.GetWindowHandle(this);
		WindowId windowIdFromWindow = Win32Interop.GetWindowIdFromWindow(hwnd);
		appWindow = AppWindow.GetFromWindowId(windowIdFromWindow);
		if ((object)appWindow != null)
		{
			if (appWindow.Presenter is OverlappedPresenter overlappedPresenter)
			{
				overlappedPresenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
				overlappedPresenter.IsResizable = false;
				overlappedPresenter.IsMaximizable = false;
				overlappedPresenter.IsMinimizable = false;
				overlappedPresenter.IsAlwaysOnTop = true;
			}
			WindowFx.MakeTransparent(hwnd);
			long num = ((IntPtr)GetWindowLongPtr(hwnd, -20)).ToInt64();
			SetWindowLongPtr(hwnd, -20, new IntPtr(num | 0x80));
			int value = 2;
			DwmSetWindowAttribute(hwnd, 33, ref value, 4);
			double scale = Scale;
			appWindow.MoveAndResize(new RectInt32(0, 0, (int)(380.0 * scale), (int)(620.0 * scale)));
			appWindow.Hide();
		}
	}

	private void OnActivated(object sender, WindowActivatedEventArgs args)
	{
		if (hidden)
		{
			if (args.WindowActivationState != WindowActivationState.Deactivated)
			{
				appWindow?.Hide();
			}
		}
		else if (args.WindowActivationState == WindowActivationState.Deactivated && !dialogOpen && !keepOpen && !trayMenuOpen && !((DateTime.UtcNow - popupShownAt).TotalMilliseconds < 600.0) && !CursorProbe.OverTaskbar())
		{
			HidePopup();
		}
	}

	private void StartHideWatch()
	{
		if ((object)hideWatch == null)
		{
			hideWatch = base.DispatcherQueue.CreateTimer();
		}
		hideWatch.Interval = TimeSpan.FromMilliseconds(150.0);
		hideWatch.IsRepeating = true;
		hideWatchClock = Stopwatch.StartNew();
		hideWatch.Tick += delegate
		{
			if (!(hideWatchClock.Elapsed < TimeSpan.FromMilliseconds(350.0)))
			{
				bool flag = hideWatchClock.Elapsed < TimeSpan.FromSeconds(30.0);
				if (!(dragging && flag) && !(IsLeftButtonDown() && flag))
				{
					nint capture = GetCapture();
					if (!(capture != IntPtr.Zero && !IsOwnedBy(capture) && flag))
					{
						hideWatch.Stop();
						hideWatchClock = null;
						if (!CursorInsideWindow())
						{
							HidePopup();
						}
					}
				}
			}
		};
		hideWatch.Start();
	}

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hwnd);

	[DllImport("user32.dll")]
	private static extern nint GetCapture();

	[DllImport("user32.dll")]
	private static extern bool GetWindowRectNative(nint hwnd, out NativeRect rect);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
	private static extern nint GetModuleHandle(string? moduleName);

	[DllImport("user32.dll")]
	private static extern nint SetWindowsHookEx(int type, MouseHookProc proc, nint module, uint threadId);

	[DllImport("user32.dll")]
	private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out int processId);

	private void StartForegroundWatch()
	{
		if ((object)foregroundWatch == null)
		{
			foregroundWatch = base.DispatcherQueue.CreateTimer();
		}
		foregroundWatch.Interval = TimeSpan.FromMilliseconds(300.0);
		foregroundWatch.IsRepeating = true;
		int misses = 0;
		foregroundWatch.Tick += delegate
		{
			if (hidden || dialogOpen || keepOpen || dragging)
			{
				misses = 0;
			}
			else if (hwnd != IntPtr.Zero && appWindow.IsVisible)
			{
				nint foregroundWindow = GetForegroundWindow();
				if (foregroundWindow == hwnd || IsOwnedBy(foregroundWindow))
				{
					misses = 0;
				}
				else if (IsLeftButtonDown())
				{
					misses = 0;
				}
				else if (++misses >= 2)
				{
					HidePopup();
				}
			}
		};
		foregroundWatch.Start();
	}

	private bool IsOwnedBy(nint window)
	{
		if (window == IntPtr.Zero)
		{
			return false;
		}
		GetWindowThreadProcessId(window, out var processId);
		return processId == Environment.ProcessId;
	}

	[DllImport("user32.dll")]
	private static extern bool ShowWindow(nint hwnd, int command);

	public void TogglePopup()
	{
		if ((object)appWindow != null)
		{
			if (appWindow.IsVisible && IsForeground())
			{
				HidePopup();
			}
			else
			{
				ShowPopup();
			}
		}
	}

	public void ShowPopup()
	{
		App.Log("popup: ShowPopup " + new StackTrace(1, fNeedFileInfo: false).GetFrame(0)?.GetMethod()?.Name);
		if ((object)appWindow == null)
		{
			return;
		}
		ShowSettingsPage(show: false);
		App.Log($"popup: show keepOpen={keepOpen} visible={appWindow.IsVisible}");
		hidden = false;
		if (hwnd != IntPtr.Zero)
		{
			ShowWindow(hwnd, 5);
		}
		appWindow.Show();
		PositionNearTray();
		if (hwnd != IntPtr.Zero)
		{
			// focus grabbing removed: it fought the cards for foreground and made input lag
		}
		else
		{
			Activate();
		}
		BringToFront();
		if (hwnd != IntPtr.Zero)
		{
			WindowFx.MakeOpaque(hwnd);
		}
		popupShownAt = DateTime.UtcNow;
		awayMisses = 0;
		StartAwayWatch();

		ClickOutside.Ensure(base.DispatcherQueue, delegate
		{
			if ((object)appWindow != null && appWindow.IsVisible && !dialogOpen && (object)trayMenu == null && !trayMenuOpen && !CursorInWindow())
			{
				App.Log("popup: click-away hide (hook)");
				HidePopup();
			}
		}, () => hwnd != IntPtr.Zero && CursorInWindow());
		if (firstShow)
		{
			firstShow = false;
			PositionNearTray();
			root.Opacity = 1.0;
		}
		App.Log($"popup: after activate visible={appWindow.IsVisible} rect={appWindow.Position.X},{appWindow.Position.Y}");
	}

	public void SetTrayMenuOpen(bool open)
	{
		trayMenuOpen = open;
	}

	public void ShowTrayMenu()
	{
		App.Log("menu: ShowTrayMenu enter");
		try
		{
			trayMenu?.Close();
		}
		catch (Exception)
		{
		}
		TrayMenuWindow menu = new TrayMenuWindow();
		trayMenu = menu;
		menu.OpenRequested += delegate
		{
			App.Log("menu: open requested");
			ShowPopup();
		};
		menu.SettingsRequested += delegate
		{
			App.Log("menu: settings requested");
			ShowSettings();
		};
		menu.ExitRequested += delegate
		{
			App.Log("exit: requested from tray menu");
			Program.Tray?.Dispose();
			Application.Current.Exit();
		};
		menu.Closed += delegate
		{
			if ((object)trayMenu == menu)
			{
				trayMenu = null;
			}
		};
		try
		{
			menu.Activate();
			App.Log($"menu: window activated visible={menu.AppWindow.IsVisible}");
		}
		catch (Exception ex2)
		{
			App.Log("menu: activate failed " + ex2.GetType().Name + " " + ex2.Message);
		}
	}

	public void ConsumeQueue()
	{
		try
		{
			var qf = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarmonyLink", "queue.txt");
			if (!System.IO.File.Exists(qf)) return;
			var files = System.IO.File.ReadAllLines(qf);
			System.IO.File.Delete(qf);
			if (files.Length == 0) return;
			App.Log("queue: consumed " + files.Length);
			QueueShellFiles(files);
		}
		catch (Exception ex) { App.Log("queue: consume " + ex.Message); }
	}

	public void ShowSettings()
	{
		ShowPopup();
		ShowSettingsPage(show: true);
	}

	public void HidePopup()
	{
		App.Log($"popup: HidePopup hwnd=0x{((IntPtr)hwnd).ToInt64():X}");
		hiddenAt = DateTime.UtcNow;
		hidden = true;
		keepOpen = false;
		hideWatch?.Stop();
		hideWatchClock = null;
		// Clicking away must also dismiss a pending card, otherwise it would sit there
		// with a decision that can never be answered.
		if (cards is not null && cards.Visibility == Visibility.Visible) HideCards(false);
		awayTimer?.Stop();
		if (hwnd != IntPtr.Zero)
		{
			WindowFx.MakeTransparent(hwnd);
			ShowWindow(hwnd, 0);
			SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 135u);
			SetWindowPos(hwnd, new IntPtr(-1), -20000, -20000, 0, 0, 21u);
		}
		App.Log($"popup: hidden hwnd=0x{((IntPtr)hwnd).ToInt64():X} visible={hwnd != IntPtr.Zero && IsWindowVisible(hwnd)}");
	}

	private void StartAwayWatch()
	{
		if ((object)awayTimer == null)
		{
			awayTimer = base.DispatcherQueue.CreateTimer();
		}
		awayTimer.Interval = TimeSpan.FromMilliseconds(60.0);
		awayTimer.Tick -= OnAwayTick;
		awayTimer.Tick += OnAwayTick;
		awayTimer.Start();
		App.Log($"away: watch started interval={awayTimer.Interval.TotalMilliseconds}");
	}

	private void OnAwayTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
	{
		if ((object)appWindow == null || !appWindow.IsVisible || dialogOpen || (object)trayMenu != null || trayMenuOpen || (DateTime.UtcNow - popupShownAt).TotalMilliseconds < 400.0)
		{
			return;
		}
		if (++awayTicks % 20 == 1)
		{
			App.Log($"away: tick {awayTicks} visible={appWindow.IsVisible}");
		}
		if ((GetAsyncKeyState(1) & 0x8000) == 0)
		{
			leftWasDown = false;
		}
		else if (!leftWasDown)
		{
			leftWasDown = true;
			if (!CursorInWindow())
			{
				if (DateTime.UtcNow < pendingGraceUntil) return;
				App.Log("popup: click-away hide");
				HidePopup();
			}
		}
	}

	private void FocusRetry(int attempts)
	{
		Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer = base.DispatcherQueue.CreateTimer();
		dispatcherQueueTimer.Interval = TimeSpan.FromMilliseconds(90.0);
		int left = attempts;
		dispatcherQueueTimer.Tick += delegate(Microsoft.UI.Dispatching.DispatcherQueueTimer t, object _)
		{
			if (hwnd == IntPtr.Zero || --left <= 0 || GetForegroundWindow() == hwnd)
			{
				t.Stop();
				if (GetForegroundWindow() == hwnd)
				{
					App.Log("popup: foreground ok");
				}
			}
			else
			{

			}
		};
		dispatcherQueueTimer.Start();
	}

	private bool CursorInWindow()
	{
		if (hwnd == IntPtr.Zero)
		{
			return false;
		}
		if (!GetCursorPos(out var point))
		{
			return false;
		}
		if (!GetWindowRect(hwnd, out var rect))
		{
			return false;
		}
		return point.X >= rect.Left && point.X <= rect.Right && point.Y >= rect.Top && point.Y <= rect.Bottom;
	}

	private void PositionNearTray()
	{
		if ((object)appWindow != null)
		{
			RectInt32 workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
			double scale = Scale;
			int num = (int)(380.0 * scale);
			int num2 = (int)(620.0 * scale);
			int x = workArea.X + workArea.Width - num - (int)(12.0 * scale);
			int y = workArea.Y + workArea.Height - num2 - (int)(12.0 * scale);
			appWindow.MoveAndResize(new RectInt32(x, y, num, num2));
		}
	}

	private bool IsForeground()
	{
		return GetForegroundWindow() == hwnd;
	}

	private void BringToFront()
	{
		// focus grabbing removed: it fought the cards for foreground and made input lag
	}

	public void TakeForegroundForMenu()
	{
		App.Log("menu: taking foreground via main window");
		if (hidden || !IsWindowVisible(hwnd))
		{
			ShowPopup();
		}
		BringToFront();
		Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer = base.DispatcherQueue.CreateTimer();
		dispatcherQueueTimer.Interval = TimeSpan.FromMilliseconds(60.0);
		dispatcherQueueTimer.IsRepeating = false;
		dispatcherQueueTimer.Tick += delegate
		{
			BringToFront();
		};
		dispatcherQueueTimer.Start();
	}

	private void BuildRoot()
	{
		root.Padding = new Thickness(14.0, 12.0, 14.0, 12.0);
		root.Background = new SolidColorBrush(Colors.White);
		root.Opacity = ((!firstShow) ? 1 : 0);
		mainView.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		mainView.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		mainView.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		mainView.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(1.0, GridUnitType.Star)
		});
		mainView.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		BuildHeader();
		BuildBanner();
		BuildDevices();
		BuildTransfers();
		BuildFooter();
		settingsView.Visibility = Visibility.Collapsed;
		settingsView.Background = new SolidColorBrush(Colors.Transparent);
		BuildSettings();
		RebuildPeers();
		root.Children.Add(mainView);
		root.Children.Add(settingsView);
		if (hwnd != IntPtr.Zero)
		{
			SetWindowPos(hwnd, IntPtr.Zero, -20000, -20000, 0, 0, 21u);
			WindowFx.MakeTransparent(hwnd);
		}
		if ((object)appWindow != null)
		{
			RectInt32 workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
			double scale = Scale;
			appWindow.MoveAndResize(new RectInt32(workArea.X + workArea.Width - (int)(380.0 * scale) - (int)(12.0 * scale), workArea.Y + workArea.Height - (int)(620.0 * scale) - (int)(12.0 * scale), (int)(380.0 * scale), (int)(620.0 * scale)));
		}
		root.AddHandler(UIElement.KeyDownEvent, (KeyEventHandler)delegate(object _, KeyRoutedEventArgs e)
		{
			if (e.Key == VirtualKey.Escape)
			{
				HidePopup();
			}
		}, handledEventsToo: true);
		base.Activated += delegate
		{
			WindowChrome.Flatten(this);
			Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer = base.DispatcherQueue.CreateTimer();
			dispatcherQueueTimer.Interval = TimeSpan.FromMilliseconds(150.0);
			dispatcherQueueTimer.IsRepeating = false;
			dispatcherQueueTimer.Tick += delegate
			{
				WindowChrome.Flatten(this);
			};
			dispatcherQueueTimer.Start();
		};
	}

	private void BuildHeader()
	{
		Grid grid = new Grid
		{
			ColumnSpacing = 6.0,
			Height = 36.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		statusDot.VerticalAlignment = VerticalAlignment.Center;
		statusDot.Fill = new SolidColorBrush(Sub);
		statusText.VerticalAlignment = VerticalAlignment.Center;
		statusText.Margin = new Thickness(4.0, 0.0, 0.0, 0.0);
		Button button = IconButton("\ue713", 32.0);
		button.Click += delegate
		{
			ShowSettingsPage(show: true);
		};
		ToolTipService.SetToolTip(button, "设置");
		Grid.SetColumn(statusDot, 0);
		Grid.SetColumn(statusText, 1);
		Grid.SetColumn(button, 3);
		grid.Children.Add(statusDot);
		grid.Children.Add(statusText);
		grid.Children.Add(button);
		Grid.SetRow(grid, 0);
		mainView.Children.Add(grid);
		UpdateStatus(ready: false, "正在启动…");
	}

	private void BuildBanner()
	{
		banner.CornerRadius = new CornerRadius(10.0);
		banner.Padding = new Thickness(10.0, 8.0, 10.0, 8.0);
		banner.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		banner.Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 253, 240, 240));
		bannerText.Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 160, 52, 52));
		bannerAction.Tapped += delegate
		{
			Elevate();
		};
		banner.Child = new StackPanel
		{
			Spacing = 6.0,
			Children = 
			{
				(UIElement)bannerText,
				(UIElement)bannerAction
			}
		};
		Grid.SetRow(banner, 1);
		mainView.Children.Add(banner);
	}

	private void BuildDevices()
	{
		Grid grid = new Grid
		{
			Margin = new Thickness(0.0, 8.0, 0.0, 0.0),
			RowSpacing = 8.0
		};
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.Children.Add(SectionLabel("附近设备"));
		for (int i = 0; i < 4; i++)
		{
			peersGrid.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = new GridLength(1.0, GridUnitType.Star)
			});
		}
		peersGrid.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		Grid.SetRow(peersGrid, 1);
		grid.Children.Add(peersGrid);
		Grid.SetRow(peersHint, 2);
		grid.Children.Add(peersHint);
		Grid.SetRow(grid, 2);
		mainView.Children.Add(grid);
	}

	private void BuildTransfers()
	{
		Grid grid = new Grid
		{
			Margin = new Thickness(0.0, 10.0, 0.0, 0.0),
			RowSpacing = 6.0
		};
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(1.0, GridUnitType.Star)
		});
		Grid grid2 = new Grid();
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid2.Children.Add(SectionLabel("最近传输"));
		Button button = new Button
		{
			Content = new TextBlock
			{
				Text = "清空",
				FontSize = 10.0
			},
			Padding = new Thickness(6.0, 0.0, 6.0, 0.0),
			Background = new SolidColorBrush(Colors.Transparent),
			BorderThickness = new Thickness(0.0),
			Foreground = new SolidColorBrush(Sub),
			VerticalAlignment = VerticalAlignment.Center
		};
		button.Click += delegate
		{
			ClearTransfers();
		};
		Grid.SetColumn(button, 1);
		grid2.Children.Add(button);
		grid.Children.Add(grid2);
		Border border = new Border
		{
			CornerRadius = new CornerRadius(12.0),
			Background = new SolidColorBrush(Inset),
			Padding = new Thickness(10.0, 6.0, 10.0, 6.0),
			MinHeight = 96.0,
			VerticalAlignment = VerticalAlignment.Stretch,
			Child = new ScrollViewer
			{
				VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
				VerticalAlignment = VerticalAlignment.Stretch,
				Content = new StackPanel
				{
					Children = 
					{
						(UIElement)transfersEmpty,
						(UIElement)transfersPanel
					}
				}
			}
		};
		Grid.SetRow(border, 1);
		grid.Children.Add(border);
		Grid.SetRow(grid, 3);
		mainView.Children.Add(grid);
	}

	private void BuildFooter()
	{
		Border border = new Border
		{
			CornerRadius = new CornerRadius(12.0),
			Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 250, 250, 251)),
			BorderThickness = new Thickness(1.0),
			BorderBrush = new SolidColorBrush(Line),
			Padding = new Thickness(12.0, 10.0, 12.0, 10.0),
			Margin = new Thickness(0.0, 10.0, 0.0, 0.0)
		};
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 8.0
		};
		Grid grid = new Grid
		{
			ColumnSpacing = 6.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		filesHint.Text = "添加或粘贴文件，再点上方设备发送";
		filesHint.FontSize = 11.0;
		filesHint.TextWrapping = TextWrapping.Wrap;
		filesHint.Foreground = new SolidColorBrush(Sub);
		filesHint.VerticalAlignment = VerticalAlignment.Center;
		Grid.SetColumn(filesHint, 0);
		grid.Children.Add(filesHint);
		Border border2 = Pill("+ 添加文件", primary: false);
		border2.Tapped += async delegate
		{
			await AddFiles();
		};
		Grid.SetColumn(border2, 1);
		grid.Children.Add(border2);
		Border border3 = Pill("粘贴", primary: false);
		border3.Tapped += async delegate
		{
			await PasteFiles();
		};
		Grid.SetColumn(border3, 2);
		grid.Children.Add(border3);
		Border border4 = Pill("清空", primary: false);
		border4.Tapped += delegate
		{
			pending.Clear();
			RefreshChips();
			ShowBanner(null);
		};
		Grid.SetColumn(border4, 3);
		grid.Children.Add(border4);
		ScrollViewer item = (filesScroller = new ScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			MaxHeight = 120.0,
			Content = chipsLayer,
			Visibility = Visibility.Collapsed
		});
		chipsLayer.Width = 332.0;
		TextBlock textBlock = (chipsCount = new TextBlock
		{
			Text = "共 0 项",
			FontSize = 10.0,
			Foreground = new SolidColorBrush(Sub),
			HorizontalAlignment = HorizontalAlignment.Right
		});
		textBlock.Visibility = Visibility.Collapsed;
		stackPanel.Children.Add(grid);
		stackPanel.Children.Add(item);
		stackPanel.Children.Add(textBlock);
		border.Child = stackPanel;
		Grid.SetRow(border, 4);
		mainView.Children.Add(border);
		chipsLayer.SizeChanged += delegate
		{
			LayoutChips();
		};
		string environmentVariable = Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_FILES");
		if (environmentVariable != null && environmentVariable.Length > 0)
		{
			string[] array = environmentVariable.Split('|', StringSplitOptions.RemoveEmptyEntries);
			foreach (string item2 in array)
			{
				pending.Add(item2);
			}
			RefreshChips();
		}
	}

	private Border Pill(string text, bool primary)
	{
		TextBlock child = new TextBlock
		{
			Text = text,
			FontSize = 11.0,
			Foreground = new SolidColorBrush(primary ? Colors.White : Ink),
			VerticalAlignment = VerticalAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Center
		};
		Border pill = new Border
		{
			CornerRadius = new CornerRadius(8.0),
			Padding = new Thickness(8.0, 4.0, 8.0, 4.0),
			Background = new SolidColorBrush(primary ? Accent : Color.FromArgb(byte.MaxValue, 240, 242, 246)),
			Child = child,
			VerticalAlignment = VerticalAlignment.Center
		};
		SolidColorBrush hover = new SolidColorBrush(primary ? Color.FromArgb(byte.MaxValue, 8, 76, 214) : Color.FromArgb(byte.MaxValue, 231, 234, 240));
		pill.PointerEntered += delegate
		{
			pill.Background = hover;
		};
		pill.PointerExited += delegate
		{
			pill.Background = new SolidColorBrush(primary ? Accent : Color.FromArgb(byte.MaxValue, 240, 242, 246));
		};
		return pill;
	}

	private Border Chip(string path)
	{
		string path2 = path;
		string fileName = System.IO.Path.GetFileName(path2);
		TextBlock item = new TextBlock
		{
			Text = fileName,
			FontSize = 11.0,
			MaxWidth = 150.0,
			TextTrimming = TextTrimming.CharacterEllipsis,
			TextWrapping = TextWrapping.NoWrap,
			VerticalAlignment = VerticalAlignment.Center,
			Foreground = new SolidColorBrush(Ink)
		};
		Border border = new Border
		{
			Width = 16.0,
			Height = 16.0,
			CornerRadius = new CornerRadius(8.0),
			Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(4.0, 0.0, 0.0, 0.0),
			Child = new TextBlock
			{
				Text = "×",
				FontSize = 12.0,
				Foreground = new SolidColorBrush(Sub),
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			}
		};
		border.Tapped += delegate(object _, TappedRoutedEventArgs e)
		{
			e.Handled = true;
			pending.Remove(path2);
			RefreshChips();
		};
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};
		stackPanel.Children.Add(item);
		stackPanel.Children.Add(border);
		Border border2 = new Border
		{
			CornerRadius = new CornerRadius(8.0),
			Padding = new Thickness(8.0, 4.0, 6.0, 4.0),
			Background = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 240, 242, 246)),
			Child = stackPanel
		};
		ToolTipService.SetToolTip(border2, path2);
		return border2;
	}

	private void RefreshChips()
	{
		chipsLayer.Children.Clear();
		foreach (string item in pending)
		{
			chipsLayer.Children.Add(Chip(item));
		}
		filesScroller.Visibility = ((pending.Count == 0) ? Visibility.Collapsed : Visibility.Visible);
		chipsCount.Visibility = ((pending.Count == 0) ? Visibility.Collapsed : Visibility.Visible);
		chipsCount.Text = $"共 {pending.Count} 项";
		filesHint.Text = ((pending.Count > 0) ? $"已选择 {pending.Count} 个文件，点上方设备开始发送" : "添加或粘贴文件，再点上方设备发送");
		filesHint.Foreground = new SolidColorBrush((pending.Count > 0) ? Color.FromArgb(byte.MaxValue, 26, 96, 200) : Sub);
		LayoutChips();
	}

	private void LayoutChips()
	{
		double num = ((chipsLayer.ActualWidth > 0.0) ? chipsLayer.ActualWidth : 332.0);
		double num2 = 0.0;
		double num3 = 0.0;
		double num4 = 0.0;
		foreach (FrameworkElement item in chipsLayer.Children.OfType<FrameworkElement>())
		{
			item.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			double width = item.DesiredSize.Width;
			double height = item.DesiredSize.Height;
			if (num2 > 0.0 && num2 + width > num)
			{
				num2 = 0.0;
				num3 += num4 + 6.0;
				num4 = 0.0;
			}
			Canvas.SetLeft(item, num2);
			Canvas.SetTop(item, num3);
			num2 += width + 6.0;
			num4 = Math.Max(num4, height);
		}
		chipsLayer.Height = ((pending.Count == 0) ? 0.0 : (num3 + num4));
	}

	private async Task AddFiles()
	{
		dialogOpen = true;
		string[] picked;
		try
		{
			picked = NativeDialogs.PickFiles(hwnd);
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			App.Log("picker: " + ex);
			ShowBanner("打开文件选择器失败：" + ex.GetType().Name + " " + ex.Message);
			return;
		}
		finally
		{
			dialogOpen = false;
		}
		if (picked == null || picked.Length == 0)
		{
			return;
		}
		string[] array = picked;
		foreach (string path in array)
		{
			if (!pending.Contains(path))
			{
				pending.Add(path);
			}
		}
		RefreshChips();
	}

	private async Task PasteFiles()
	{
		try
		{
			DataPackageView package = Clipboard.GetContent();
			if (!package.Contains(StandardDataFormats.StorageItems))
			{
				ShowBanner("剪贴板里没有文件");
				return;
			}
			IReadOnlyList<IStorageItem> items = await package.GetStorageItemsAsync();
			int added = 0;
			foreach (IStorageItem item in items)
			{
				StorageFile file = item as StorageFile;
				if ((object)file != null && !pending.Contains(file.Path))
				{
					pending.Add(file.Path);
					added++;
				}
			}
			RefreshChips();
			if (added == 0)
			{
				ShowBanner("剪贴板里没有新的文件");
			}
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			App.Log("paste: " + ex);
			ShowBanner("粘贴失败：" + ex.GetType().Name);
		}
	}

	private void BuildSettings()
	{
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 6.0
		};
		Grid grid = new Grid
		{
			ColumnSpacing = 4.0,
			Height = 36.0
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		Button button = IconButton("\ue72b", 32.0);
		button.Click += delegate
		{
			ShowSettingsPage(show: false);
		};
		TextBlock textBlock = new TextBlock
		{
			Text = "设置",
			FontSize = 15.0,
			FontWeight = FontWeights.SemiBold,
			Foreground = new SolidColorBrush(Ink),
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(2.0, 0.0, 0.0, 0.0)
		};
		Grid.SetColumn(button, 0);
		Grid.SetColumn(textBlock, 1);
		grid.Children.Add(button);
		grid.Children.Add(textBlock);
		stackPanel.Children.Add(grid);
		stackPanel.Children.Add(SettingLabel("本机显示名称"));
		TextField name = BuildTextField(settings.DisplayName, 60);
		stackPanel.Children.Add(name.Root);
		stackPanel.Children.Add(SettingLabel("接收文件保存位置", 14.0));
		Grid grid2 = new Grid
		{
			ColumnSpacing = 6.0
		};
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		TextField folderBox = BuildTextField(settings.SaveFolder, 260, readOnly: true);
		Button browse = new Button
		{
			Content = new TextBlock
			{
				Text = "更改",
				FontSize = 12.0
			},
			Padding = new Thickness(12.0, 6.0, 12.0, 6.0),
			CornerRadius = new CornerRadius(10.0),
			Background = new SolidColorBrush(Tint),
			BorderThickness = new Thickness(0.0),
			Foreground = new SolidColorBrush(Accent)
		};
		browse.Click += async delegate
		{
			await ChangeSaveFolder();
		};
		Grid.SetColumn(folderBox.Root, 0);
		Grid.SetColumn(browse, 1);
		grid2.Children.Add(folderBox.Root);
		grid2.Children.Add(browse);
		stackPanel.Children.Add(grid2);
		Grid grid3 = new Grid
		{
			Margin = new Thickness(0.0, 14.0, 0.0, 0.0)
		};
		grid3.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid3.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		StackPanel stackPanel2 = new StackPanel
		{
			Spacing = 2.0
		};
		stackPanel2.Children.Add(SettingLabel("开机自启", 0.0));
		Switch @switch = new Switch(settings.AutoStart);
		grid3.Children.Add(stackPanel2);
		Grid.SetColumn(@switch.Root, 1);
		@switch.Root.VerticalAlignment = VerticalAlignment.Center;
		grid3.Children.Add(@switch.Root);
		stackPanel.Children.Add(grid3);
		settingsView.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(1.0, GridUnitType.Star)
		});
		ScrollViewer scrollViewer = new ScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Content = stackPanel
		};
		Grid.SetRow(scrollViewer, 0);
		settingsView.Children.Add(scrollViewer);
		Button focusSink = new Button
		{
			Width = 1.0,
			Height = 1.0,
			Opacity = 0.0,
			IsTabStop = false
		};
		Grid.SetRow(focusSink, 0);
		settingsView.Children.Add(focusSink);
		settingsView.PointerPressed += delegate(object _, PointerRoutedEventArgs e)
		{
			try
			{
				BlurFields(e);
			}
			catch (Exception ex)
			{
				App.Log("settings: blur " + ex.GetType().Name);
			}
		};
		if (Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_FOLDER") == "1")
		{
			Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer = base.DispatcherQueue.CreateTimer();
			dispatcherQueueTimer.Interval = TimeSpan.FromMilliseconds(1200.0);
			dispatcherQueueTimer.IsRepeating = false;
			dispatcherQueueTimer.Tick += delegate
			{
				ApplySaveFolder(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "HarmonyLinkProbe"));
			};
			dispatcherQueueTimer.Start();
		}
		if (Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_HIDE") == "1")
		{
			Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer2 = base.DispatcherQueue.CreateTimer();
			dispatcherQueueTimer2.Interval = TimeSpan.FromMilliseconds(3000.0);
			dispatcherQueueTimer2.IsRepeating = false;
			dispatcherQueueTimer2.Tick += delegate
			{
				App.Log("probe: hiding via HidePopup");
				HidePopup();
			};
			dispatcherQueueTimer2.Start();
		}
		if (Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_EDIT") == "1")
		{
			Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer3 = base.DispatcherQueue.CreateTimer();
			dispatcherQueueTimer3.Interval = TimeSpan.FromMilliseconds(1500.0);
			dispatcherQueueTimer3.IsRepeating = false;
			dispatcherQueueTimer3.Tick += delegate
			{
				name.BeginEdit();
				App.Log("probe: BeginEdit called");
			};
			dispatcherQueueTimer3.Start();
		}
		if (!(Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_COMMIT") == "1"))
		{
			return;
		}
		Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer4 = base.DispatcherQueue.CreateTimer();
		dispatcherQueueTimer4.Interval = TimeSpan.FromMilliseconds(1200.0);
		dispatcherQueueTimer4.IsRepeating = false;
		dispatcherQueueTimer4.Tick += delegate
		{
			name.Root.Focus(FocusState.Programmatic);
			name.Text = "MS-STUDIO-2";
			CommitDisplayName(name);
			Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer5 = base.DispatcherQueue.CreateTimer();
			dispatcherQueueTimer5.Interval = TimeSpan.FromMilliseconds(300.0);
			dispatcherQueueTimer5.IsRepeating = false;
			dispatcherQueueTimer5.Tick += delegate
			{
				FocusManager.TryFocusAsync(focusSink, FocusState.Programmatic);
			};
			dispatcherQueueTimer5.Start();
		};
		dispatcherQueueTimer4.Start();
		void BlurFields(PointerRoutedEventArgs e)
		{
			if (!Within(e.OriginalSource as DependencyObject, name.Root) && !Within(e.OriginalSource as DependencyObject, folderBox.Root) && !Within(e.OriginalSource as DependencyObject, browse))
			{
				CommitDisplayName(name);
				MoveFocusAway(focusSink);
			}
		}
	}

	private async Task MoveFocusAway(UIElement target)
	{
		try
		{
			FocusMovementResult result = await FocusManager.TryFocusAsync(target, FocusState.Programmatic);
			App.Log($"settings: focus moved={result.Succeeded}");
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			App.Log("settings: focus move failed: " + ex.Message);
		}
	}

	private void CommitDisplayName(TextField field)
	{
		string text2 = (field.Text = (string.IsNullOrWhiteSpace(field.Text) ? AppSettings.DefaultName() : field.Text.Trim()));
		field.Blur();
		if (!(text2 == settings.DisplayName))
		{
			settings.DisplayName = text2;
			SettingsStore.Save(settings);
			RestartWorker();
			App.Log("settings: name committed " + text2);
		}
	}

	private static void ResetFolderAcl(string folder)
	{
		if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
		{
			return;
		}
		try
		{
			ProcessStartInfo startInfo = new ProcessStartInfo("icacls.exe", "\"" + folder + "\" /reset /T /C /Q")
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};
			Process process = Process.Start(startInfo);
			if (process != null)
			{
				process.BeginOutputReadLine();
				process.BeginErrorReadLine();
				if (!process.WaitForExit(5000))
				{
					process.Kill();
				}
				App.Log($"acl: reset {folder} exit={process.ExitCode}");
			}
		}
		catch (Exception ex)
		{
			App.Log("acl: " + ex.Message);
		}
	}

	private static bool Within(DependencyObject? node, DependencyObject target)
	{
		while ((object)node != null)
		{
			if ((object)node == target)
			{
				return true;
			}
			node = VisualTreeHelper.GetParent(node);
		}
		return false;
	}

	private void ShowSettingsPage(bool show)
	{
		if (show)
		{
			if (nameField != null)
			{
				nameField.Text = settings.DisplayName;
			}
			if (folderField != null)
			{
				folderField.Text = settings.SaveFolder;
			}
			if (autoSwitch != null)
			{
				autoSwitch.IsOn = settings.AutoStart;
			}
		}
		mainView.Visibility = (show ? Visibility.Collapsed : Visibility.Visible);
		settingsView.Visibility = ((!show) ? Visibility.Collapsed : Visibility.Visible);
	}

	private static TextField BuildTextField(string initial, int maxLength, bool readOnly = false)
	{
		return new TextField(initial, maxLength, readOnly);
	}

	private static Switch BuildSwitch(bool initial)
	{
		return new Switch(initial);
	}

	private static TextBlock SectionLabel(string text)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = 11.0,
			FontWeight = FontWeights.SemiBold,
			Foreground = new SolidColorBrush(Sub),
			Margin = new Thickness(2.0, 0.0, 0.0, 0.0)
		};
	}

	private static TextBlock SettingLabel(string text, double top = 10.0)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = 11.0,
			FontWeight = FontWeights.SemiBold,
			Foreground = new SolidColorBrush(Sub),
			Margin = new Thickness(2.0, top, 0.0, 0.0)
		};
	}

	private static TextBlock SettingHint(string text)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = 10.0,
			Foreground = new SolidColorBrush(Sub),
			Margin = new Thickness(2.0, 2.0, 0.0, 0.0),
			TextWrapping = TextWrapping.Wrap
		};
	}

	private static Button IconButton(string glyph, double size)
	{
		return new Button
		{
			Width = size,
			Height = size,
			Padding = new Thickness(0.0),
			CornerRadius = new CornerRadius(size / 2.0),
			Background = new SolidColorBrush(Inset),
			BorderThickness = new Thickness(0.0),
			Content = new FontIcon
			{
				Glyph = glyph,
				FontSize = 14.0,
				Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 120, 126, 134))
			}
		};
	}

	private void StartWorker()
	{
		string script = System.IO.Path.Combine(AppContext.BaseDirectory, "worker", "worker.py");
		worker = WorkerClient.Start(script, settings.DisplayName, settings.SaveFolder, out string error);
		if (worker == null)
		{
			UpdateStatus(ready: false, "后台服务未启动");
			ShowBanner("后台服务启动失败：" + error);
			return;
		}
		worker.EventReceived += delegate(object? _, JsonElement e)
		{
			Dispatch(delegate
			{
				OnEvent(e);
			});
		};
		worker.ErrorReceived += delegate(object? _, string text)
		{
			App.Log("worker: " + text);
		};
		worker.Exited += delegate
		{
			Dispatch(delegate
			{
				UpdateStatus(ready: false, "后台服务已断开");
				UpdateStatus(ready: false, "正在重新连接…");
			});
			if (started)
			{
				SafeRestartWorker();
			}
		};
		started = true;
		worker.Send("{\"do\":\"look\",\"on\":true}");
		UpdateStatus(ready: true, "已就绪");
	}

	private void SafeRestartWorker()
	{
		Task.Delay(1500).ContinueWith(delegate
		{
			Dispatch(RestartWorker);
		});
	}

	private void RestartWorker()
	{
		try
		{
			worker?.Dispose();
		}
		catch (Exception)
		{
		}
		worker = null;
		StartWorker();
	}

	private void Dispatch(Action action)
	{
		Action action2 = action;
		try
		{
			base.DispatcherQueue.TryEnqueue(delegate
			{
				try
				{
					action2();
				}
				catch (Exception ex2)
				{
					App.Log("ui: " + ex2);
				}
			});
		}
		catch (Exception ex)
		{
			App.Log("ui dispatch: " + ex.Message);
		}
	}

	// Progress events arrive dozens of times per second; repainting the banner and the card for
	// every one of them is what made the whole desktop feel sluggish while the panel was open.
	private DateTime lastPaintAt = DateTime.MinValue;

	private void OnEvent(JsonElement e)
	{
		var kind = Str(e, "event") ?? "";
		if ((kind == "incoming" || kind == "send") && Long(e, "done") < Long(e, "total")
			&& (DateTime.UtcNow - lastPaintAt).TotalMilliseconds < 150)
		{
			return;
		}

		if (kind == "incoming" || kind == "send") lastPaintAt = DateTime.UtcNow;

		JsonElement value;
		string text = (e.TryGetProperty("event", out value) ? value.GetString() : null);
		bool flag = ((text == "incoming" || text == "send") ? true : false);
		if (!flag || Long(e, "done") >= Long(e, "total"))
		{
			App.Log("event: " + (text ?? "?") + " " + e.GetRawText());
		}
		switch (text)
		{
		case "ready":
			UpdateStatus(ready: true, "已就绪");
			UpdateStatus(ready: true, "已就绪");
			ShowBanner(null);
			break;
		case "busy":
			UpdateStatus(ready: false, "等待端口释放");
			UpdateStatus(ready: false, "端口被占用，重试中…");
			break;
		case "peer":
			UpsertPeer(e);
			break;
		case "peer_gone":
			RemovePeer(Str(e, "id"));
			break;
		case "asked":
			OnAsked(e);
			break;
		case "send":
			OnSendState(e);
			break;
		case "incoming":
			if (!declined.Contains(Str(e, "id") ?? ""))
			{
				long num = Long(e, "done");
				long num2 = Long(e, "total");
				if (num2 > 0)
				{
					ShowBanner($"正在接收… {Math.Min(100L, num * 100 / num2)}%");
				}
				if (transferById.TryGetValue(Str(e, "id") ?? "", out TransferCard value5))
				{
					value5.Apply("receiving", num, num2, null);
				}
			}
			break;
		case "stored":
		{
			string text2 = Str(e, "folder") ?? settings.SaveFolder;
			JsonElement value2;
			int count = ((!e.TryGetProperty("names", out value2) || value2.ValueKind != JsonValueKind.Array) ? 1 : value2.GetArrayLength());
			ResetFolderAcl(text2);
			if (transferById.TryGetValue(Str(e, "id") ?? "", out TransferCard value3))
			{
				value3.Apply("received", 0L, 0L, null);
			}
			try
			{
				App.Log($"stored: creating done window count={count} folder={text2}");
				var doneWindow = new DoneWindow(count, text2);
				App.Log("stored: done window created");
				CardShell.Show(doneWindow);
				App.Log("stored: done window shown");
			}
			catch (Exception ex4)
			{
				App.Log("stored: done failed " + ex4);
			}
			ShowBanner("已保存到 " + text2);
			break;
		}
		case "lost":
		{
			string text3 = Str(e, "id") ?? "";
			if (transferById.TryGetValue(text3, out TransferCard value4))
			{
				value4.Apply(declined.Contains(text3) ? "rejected" : "failed", 0L, 0L, Str(e, "reason"));
			}
			break;
		}
		case "receive_done":
			ShowBanner("已保存到 " + settings.SaveFolder);
			break;
		case "receive_error":
			ShowBanner("接收失败：" + (Str(e, "detail") ?? "未知原因"));
			break;
		case "hint":
			ShowBanner(Str(e, "text") ?? bannerText.Text);
			break;
		case "backend_error":
			ShowBanner("华为分享服务异常：" + (Str(e, "detail") ?? "请重启应用"));
			UpdateStatus(ready: false, "服务异常");
			break;
		case "diagnostic":
			App.Log("worker diagnostic: " + Str(e, "detail"));
			break;
		}
	}

	public void ShowTrayHint(bool lowIntegrity)
	{
		if (!lowIntegrity)
		{
			ShowBanner("托盘图标没有加上：Windows 拒绝了系统托盘注册，重启应用后再试。");
			return;
		}
		ShowBanner("当前是低权限运行，Windows 不允许在系统托盘放图标（读取拖入的文件也会失败）。");
		trayHintShown = true;
		bannerAction.Visibility = Visibility.Visible;
		App.Log($"banner hint shown visible={banner.Visibility} row={Grid.GetRow(banner)}");
		App.Log($"banner parent={(banner.Parent as FrameworkElement)?.GetType().Name} rows={mainView.RowDefinitions.Count} child={banner.Child?.GetType().Name}");
		Microsoft.UI.Dispatching.DispatcherQueueTimer probe = base.DispatcherQueue.CreateTimer();
		probe.Interval = TimeSpan.FromMilliseconds(700.0);
		probe.Tick += delegate
		{
			probe.Stop();
			mainView.UpdateLayout();
			string text = string.Join(",", from i in Enumerable.Range(0, mainView.RowDefinitions.Count)
				select $"{i}:{mainView.RowDefinitions[i].Height}={mainView.RowDefinitions[i].ActualHeight:0}");
			App.Log($"banner after layout {banner.ActualWidth}x{banner.ActualHeight} vis={banner.Visibility}");
		};
		probe.Start();
	}

	private void Elevate()
	{
		string processPath = Environment.ProcessPath;
		if (string.IsNullOrEmpty(processPath))
		{
			return;
		}
		try
		{
			App.Log("elevate: asking for a new instance");
			Process.Start(new ProcessStartInfo(processPath)
			{
				UseShellExecute = true,
				Verb = "runas",
				Arguments = "--restart",
				WorkingDirectory = AppContext.BaseDirectory
			});
			App.Log("elevate: started, exiting this copy");
			Application.Current.Exit();
		}
		catch (Exception ex)
		{
			App.Log("elevate failed: " + ex.Message);
			ShowBanner("提权启动被取消，托盘图标和拖拽都不可用。");
		}
	}

	private void UpdateStatus(bool ready, string text)
	{
		statusText.Text = text;
		statusDot.Fill = new SolidColorBrush(ready ? Green : Sub);
	}

	private void ShowBanner(string? message, bool sticky = false)
	{
		if (message == null && trayHintShown)
		{
			return;
		}
		if (message != null)
		{
			trayHintShown = false;
		}
		bannerText.Text = message ?? "";
		banner.Visibility = (string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible);
		mainView.InvalidateMeasure();
		mainView.InvalidateArrange();
		bannerTimer?.Stop();
		bannerSticky = sticky && !string.IsNullOrEmpty(message);
		if (!bannerSticky && !string.IsNullOrEmpty(message) && !trayHintShown)
		{
			if ((object)bannerTimer == null)
			{
				bannerTimer = base.DispatcherQueue.CreateTimer();
			}
			bannerTimer.Interval = TimeSpan.FromSeconds(4.0);
			bannerTimer.IsRepeating = false;
			bannerTimer.Tick += delegate
			{
				ShowBanner(null);
			};
			bannerTimer.Start();
		}
	}

	private void UpsertPeer(JsonElement e)
	{
		string text = Str(e, "id") ?? "";
		if (text.Length != 0 && !dismissed.Contains(text))
		{
			peers[text] = new Peer(text, Str(e, "name") ?? "华为设备", Str(e, "model") ?? "");
			RebuildPeers();
		}
	}

	private void RemovePeer(string? id)
	{
		if (id != null && peers.Remove(id))
		{
			if (selectedPeer == id)
			{
				selectedPeer = null;
			}
			RebuildPeers();
		}
	}

	private void RebuildPeers()
	{
		if (peers.Count == 0 && Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_PEER") == "1")
		{
			peers["fake"] = new Peer("fake", "Pura 70 Pro", "鸿蒙 4.2");
		}
		int result;
		int num = (int.TryParse(Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_PEERS"), out result) ? result : 0);
		string[] array = new string[6] { "Pura 70 Pro", "MatePad 11.5", "MateBook X Pro", "WATCH 5", "Mate 60", "FreeBuds Pro" };
		for (int i = 0; i < num && i < array.Length; i++)
		{
			peers["demo" + i] = new Peer("demo" + i, array[i], "鸿蒙 4.2");
		}
		peersGrid.Children.Clear();
		peersGrid.RowDefinitions.Clear();
		List<Peer> list = peers.Values.Take(8).ToList();
		for (int j = 0; j < list.Count; j++)
		{
			int num2 = j / 4;
			while (peersGrid.RowDefinitions.Count <= num2)
			{
				peersGrid.RowDefinitions.Add(new RowDefinition
				{
					Height = GridLength.Auto
				});
			}
			FrameworkElement frameworkElement = BuildPeerTile(list[j]);
			Grid.SetRow(frameworkElement, num2);
			Grid.SetColumn(frameworkElement, j % 4);
			peersGrid.Children.Add(frameworkElement);
		}
		if (list.Count > 0 && bannerText.Text.Contains("还没有发现可发送的设备"))
		{
			ShowBanner(null);
		}
		int num3 = peers.Count - list.Count;
		peersHint.Visibility = ((list.Count != 0) ? Visibility.Collapsed : Visibility.Visible);
		peersHint.Text = ((list.Count == 0) ? "打开手机「华为分享」，电脑会自动出现在手机上" : "");
	}

	private FrameworkElement BuildPeerTile(Peer peer)
	{
		Peer peer2 = peer;
		Grid grid = new Grid
		{
			Width = 58.0,
			Height = 58.0,
			HorizontalAlignment = HorizontalAlignment.Center
		};
		grid.Children.Add(new Ellipse
		{
			Width = 58.0,
			Height = 58.0,
			Fill = new RadialGradientBrush
			{
				Center = new Point(0.5, 0.42),
				GradientOrigin = new Point(0.5, 0.4),
				GradientStops = 
				{
					new GradientStop
					{
						Color = Colors.White,
						Offset = 0.0
					},
					new GradientStop
					{
						Color = Color.FromArgb(byte.MaxValue, 250, 251, 253),
						Offset = 0.58
					},
					new GradientStop
					{
						Color = Color.FromArgb(byte.MaxValue, 232, 236, 243),
						Offset = 1.0
					}
				}
			}
		});
		grid.Children.Add(new FontIcon
		{
			Glyph = GlyphFor(peer2),
			FontSize = 22.0,
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 62, 68, 76)),
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		});
		TextBlock item = new TextBlock
		{
			Text = peer2.Name,
			FontSize = 11.0,
			Foreground = new SolidColorBrush(Color.FromArgb(byte.MaxValue, 52, 58, 66)),
			TextAlignment = TextAlignment.Center,
			MaxLines = 1,
			TextTrimming = TextTrimming.CharacterEllipsis,
			Width = 82.0,
			HorizontalAlignment = HorizontalAlignment.Center
		};
		StackPanel stackPanel = new StackPanel
		{
			Spacing = 6.0,
			Width = 82.0,
			HorizontalAlignment = HorizontalAlignment.Center,
			Background = new SolidColorBrush(Colors.Transparent),
			Tag = peer2
		};
		stackPanel.Children.Add(grid);
		stackPanel.Children.Add(item);
		stackPanel.Tapped += async delegate
		{
			if (pending.Count > 0)
			{
				string[] queued = pending.ToArray();
				ShowBanner($"已发送到 {peer2.Name}；已选 {pending.Count} 个文件仍保留，可继续点其他设备");
				SendTo(peer2, queued);
			}
			else
			{
				await PickAndSend(peer2);
			}
		};
		ToolTipService.SetToolTip(stackPanel, "点击选择文件发给 " + peer2.Name);
		return stackPanel;
	}

	private static string GlyphFor(Peer peer)
	{
		string text = (peer.Name + " " + peer.Model).ToLowerInvariant();
		if (text.Contains("pad") || text.Contains("平板"))
		{
			return "\ue70a";
		}
		if (text.Contains("book") || text.Contains("笔记本"))
		{
			return "\ue7f4";
		}
		if (text.Contains("watch") || text.Contains("手表"))
		{
			return "\ue916";
		}
		return "\ue8ea";
	}

	private Peer? SelectedOrFirstPeer()
	{
		if (selectedPeer != null && peers.TryGetValue(selectedPeer, out Peer value))
		{
			return value;
		}
		return peers.Values.FirstOrDefault();
	}

	private void RemoveTransfer(string id)
	{
		if (transferById.TryGetValue(id, out TransferCard value))
		{
			dismissed.Add(id);
			transferById.Remove(id);
			transfers.Remove(value);
			transfersPanel.Children.Remove(value.Root);
			transfersEmpty.Visibility = ((transfers.Count != 0) ? Visibility.Collapsed : Visibility.Visible);
		}
	}

	private void ClearTransfers()
	{
		dismissed.UnionWith(transferById.Keys);
		transferById.Clear();
		transfers.Clear();
		transfersPanel.Children.Clear();
		transfersEmpty.Visibility = Visibility.Visible;
	}

	private void OnSendState(JsonElement e)
	{
		string text = Str(e, "id") ?? "";
		if (text.Length == 0)
		{
			return;
		}
		string text2 = Str(e, "state") ?? "sending";
		if (!transferById.TryGetValue(text, out TransferCard value))
		{
			Peer value2;
			Peer peer = ((selectedPeer != null && peers.TryGetValue(selectedPeer, out value2)) ? value2 : null);
			value = new TransferCard(text, peer, text2);
			transferById[text] = value;
			transfers.Insert(0, value);
			value.Removed += RemoveTransfer;
			transfersPanel.Children.Insert(0, value.Root);
			transfersEmpty.Visibility = Visibility.Collapsed;
			while (transfers.Count > 6)
			{
				List<TransferCard> list = transfers;
				TransferCard transferCard = list[list.Count - 1];
				transfers.RemoveAt(transfers.Count - 1);
				transferById.Remove(transferCard.Id);
				transfersPanel.Children.Remove(transferCard.Root);
			}
		}
		value.Apply(text2, Long(e, "done"), Long(e, "total"), Str(e, "reason"));
		bool flag;
		switch (text2)
		{
		case "sent":
		case "failed":
		case "declined":
		case "cancelled":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag && !transfers.Any((TransferCard t) => t.Status == "sending"))
		{
			ShowBanner(null);
		}
	}

	private void OnAsked(JsonElement e)
	{
		string id = Str(e, "id") ?? "";
		string sender = Str(e, "sender") ?? "华为设备";
		long num = Long(e, "count");
		if (num <= 0 && e.TryGetProperty("files", out var value) && value.ValueKind == JsonValueKind.Array)
		{
			num = value.GetArrayLength();
		}
		AddIncomingCard(id, sender, Long(e, "total"));
		ShowReceive(id, sender, num, Long(e, "total"));
	}

	private void AddIncomingCard(string id, string sender, long total)
	{
		if (id.Length != 0 && !transferById.ContainsKey(id))
		{
			TransferCard transferCard = new TransferCard(id, null, "receiving", "来自 " + sender);
			transferById[id] = transferCard;
			transferCard.Removed += RemoveTransfer;
			transfersPanel.Children.Insert(0, transferCard.Root);
			transfersEmpty.Visibility = Visibility.Collapsed;
			transferCard.Apply("receiving", 0L, total, null);
		}
	}
    // ---------------------------------------------------------------- cards (overlay)
    // The receive / complete cards are drawn inside the popup. Separate top-level windows had to
    // fight the popup for activation (which made the desktop stutter) and could fail to paint at
    // all when shown without activation. An overlay inside the popup has neither problem.

    private Grid? cards;
    private Border? cardsCard;
    private TaskCompletionSource<bool>? cardsDecision;

    private Grid EnsureCards()
    {
        if (cards is not null) return cards;
        cards = new Grid
        {
            Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Color.FromArgb(255, 251, 251, 252)),
        };
        cardsCard = new Border
        {
            Width = 330,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Colors.White),
            BorderBrush = new SolidColorBrush(Line),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        cards.Children.Add(cardsCard);
        Grid.SetRowSpan(cards, Math.Max(1, mainView.RowDefinitions.Count));
        root.Children.Add(cards);
        return cards;
    }

    private static Border CardButton(string text, Color fill, Color fore)
    {
        var label = new TextBlock
        {
            Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(fore),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var baseFill = new SolidColorBrush(fill);
        var hover = new SolidColorBrush(fill == Accent ? Color.FromArgb(255, 8, 76, 214) : Color.FromArgb(255, 232, 234, 238));
        var border = new Border { Height = 34, CornerRadius = new CornerRadius(9), Background = baseFill, Child = label };
        border.PointerEntered += (_, _) => border.Background = hover;
        border.PointerExited += (_, _) => border.Background = baseFill;
        return border;
    }

    private Grid CardLayout(string title, string who, string detail, Border left, Border right)
    {
        var body = new Grid { RowSpacing = 4 };
        for (var i = 0; i < 4; i++) body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Ink) };
        var name = new TextBlock
        {
            Text = who, FontSize = 12, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Ink), TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 6, 0, 0),
        };
        var sub = new TextBlock { Text = detail, FontSize = 11, Foreground = new SolidColorBrush(Sub) };
        var buttons = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 14, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        buttons.Children.Add(left);
        buttons.Children.Add(right);
        Grid.SetRow(head, 0);
        Grid.SetRow(name, 1);
        Grid.SetRow(sub, 2);
        Grid.SetRow(buttons, 3);
        body.Children.Add(head);
        body.Children.Add(name);
        body.Children.Add(sub);
        body.Children.Add(buttons);
        return body;
    }

    private void HideCards(bool? decision = null)
    {
        var pending = cardsDecision;
        cardsDecision = null;
        if (cards is not null) cards.Visibility = Visibility.Collapsed;
        dialogOpen = false;
        if (decision.HasValue) pending?.TrySetResult(decision.Value);
        if (cardMode) ExitCardMode();
    }

    /// <summary>The card owns the window while it is up: no panel behind it.</summary>
    private bool cardMode;

    private void EnterCardMode()
    {
        if (cardMode) return;
        cardMode = true;
        mainView.Visibility = Visibility.Collapsed;
        root.Padding = new Thickness(6);
        _ = Task.Delay(30).ContinueWith(_ => DispatcherQueue.TryEnqueue(() =>
        {
            if (!cardMode || appWindow is null) return;
            var area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            var scale = Scale;
            var w = (int)(372 * scale);
            var h = (int)(176 * scale);
            appWindow.MoveAndResize(new Windows.Graphics.RectInt32(
                area.X + area.Width - w - (int)(12 * scale),
                area.Y + area.Height - h - (int)(12 * scale), w, h));
        }));
    }

    private void ExitCardMode()
    {
        if (!cardMode) return;
        cardMode = false;
        mainView.Visibility = Visibility.Visible;
        root.Padding = new Thickness(14, 12, 14, 12);
        if (appWindow is not null) PositionNearTray();
    }

    private async Task<bool> ShowReceiveOverlay(string sender, long count, long total)
    {
        EnterCardMode();
        var host = EnsureCards();
        var accept = CardButton("接收", Accent, Colors.White);
        var decline = CardButton("拒绝", Color.FromArgb(255, 242, 243, 246), Ink);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        cardsDecision = tcs;
        dialogOpen = true;
        cardsCard!.Child = CardLayout("接收文件", sender, $"想发送 {count} 个文件（{Size(total)}）", accept, decline);
        accept.Tapped += (_, _) => HideCards(true);
        decline.Tapped += (_, _) => HideCards(false);
        host.Visibility = Visibility.Visible;
        return await tcs.Task;
    }

    private void ShowDoneOverlay(int count, string folder)
    {
        EnterCardMode();
        var host = EnsureCards();
        var open = CardButton("打开文件夹", Accent, Colors.White);
        var close = CardButton("关闭", Color.FromArgb(255, 242, 243, 246), Ink);
        open.Tapped += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                App.Log("done: open folder " + ex.Message);
            }
        };
        close.Tapped += (_, _) => HideCards();
        cardsCard!.Child = CardLayout($"已接收 {count} 个文件", folder, "已保存到上面的文件夹", open, close);
        host.Visibility = Visibility.Visible;
        dialogOpen = true;

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(6);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (host.Visibility == Visibility.Visible) HideCards();
        };
        timer.Start();
    }

    private async Task HandleAskAsync(string id, string sender, long count, long total)
    {
        var accept = await ShowReceiveOverlay(sender, count, total);
        worker?.Answer(id, accept);
    }


	private void ShowReceive(string id, string sender, long count, long total)
	{
		App.Log($"receive: show card id={id} sender={sender} count={count} total={total}");
		string id2 = id;
		string sender2 = sender;
		if ((object)appWindow != null && appWindow.IsVisible)
		{
			HidePopup();
		}
		dialogOpen = true;
		ReceiveWindow window;
		try
		{
			window = new ReceiveWindow(sender2, count, total);
			Microsoft.UI.Dispatching.DispatcherQueueTimer dispatcherQueueTimer = base.DispatcherQueue.CreateTimer();
			dispatcherQueueTimer.Interval = TimeSpan.FromMilliseconds(80.0);
			dispatcherQueueTimer.IsRepeating = false;
			dispatcherQueueTimer.Tick += delegate
			{
				CardShell.Show(window);
			};
			dispatcherQueueTimer.Start();
		}
		catch (Exception ex)
		{
			dialogOpen = false;
			App.Log("receive window: " + ex);
			ShowBanner("接收窗口打开失败：" + ex.Message);
			return;
		}
		if (Environment.GetEnvironmentVariable("HARMONYLINK_FAKE_ACCEPT") == "1")
		{
			Task.Delay(700).ContinueWith((Task _) => base.DispatcherQueue.TryEnqueue(delegate
			{
				App.Log("probe: auto accept");
				try
				{
					window.Close();
				}
				catch (Exception ex2)
				{
					App.Log("probe: close " + ex2.GetType().Name);
				}
				worker?.Answer(id2, accept: true);
			}));
		}
		Task.Run(async delegate
		{
			bool? accept = await window.Decision;
			Dispatch(delegate
			{
				dialogOpen = false;
				if (accept.HasValue)
				{
					bool valueOrDefault = accept.GetValueOrDefault();
					if (true)
					{
						worker?.Answer(id2, valueOrDefault);
					}
				}
				if (accept == false)
				{
					declined.Add(id2);
					if (transferById.TryGetValue(id2, out TransferCard value))
					{
						value.Apply("rejected", 0L, 0L, null);
					}
					ShowBanner("已拒绝来自 " + sender2 + " 的文件");
				}
			});
		});
	}

	private async Task PickAndSend(Peer? peer, bool queueOnly = false)
	{
		dialogOpen = true;
		string[] files = null;
		try
		{
			nint hwndOwner = hwnd;
			files = NativeDialogs.PickFiles(hwndOwner);
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			App.Log("picker: " + ex);
			ShowBanner("打开文件选择器失败：" + ex.GetType().Name + " " + ex.Message);
		}
		finally
		{
			dialogOpen = false;
		}
		if (files == null || files.Length <= 0)
		{
			return;
		}
		if (queueOnly || (object)peer == null)
		{
			string[] array = files;
			foreach (string path in array)
			{
				if (!pending.Contains(path))
				{
					pending.Add(path);
				}
			}
			RefreshChips();
			App.Log($"send: queued {pending.Count} file(s), waiting for a device tap");
		}
		else
		{
			SendTo(peer, files);
		}
	}

	private void SendTo(Peer peer, string[] files)
	{
		if (worker == null)
		{
			ShowBanner("后台服务未启动");
			return;
		}
		string job = "job-" + DateTime.Now.Ticks;
		selectedPeer = peer.Id;
		worker.SendFiles(peer.Id, job, files);
		ShowBanner($"正在发送 {files.Length} 个文件到 {peer.Name}…");
	}

	private async Task ChangeSaveFolder()
	{
		string picked = await PickFolder();
		if (picked != null)
		{
			ApplySaveFolder(picked);
		}
	}

	private void ApplySaveFolder(string picked)
	{
		if (!string.IsNullOrWhiteSpace(picked))
		{
			if (folderField != null)
			{
				folderField.Text = picked;
			}
			if (!(picked == settings.SaveFolder))
			{
				settings.SaveFolder = picked;
				SettingsStore.Save(settings);
				savePathText.Text = picked;
				RestartWorker();
				App.Log("settings: save folder -> " + picked);
			}
		}
	}

	private async Task<string?> PickFolder()
	{
		dialogOpen = true;
		try
		{
			nint hwndOwner = hwnd;
			return NativeDialogs.PickFolder(hwndOwner);
		}
		catch (Exception ex2)
		{
			Exception ex = ex2;
			App.Log("folder picker: " + ex);
			ShowBanner("打开文件夹选择器失败：" + ex.GetType().Name + " " + ex.Message);
			return null;
		}
		finally
		{
			dialogOpen = false;
		}
	}

	private static string? Str(JsonElement e, string name)
	{
		JsonElement value;
		return (e.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.String) ? value.GetString() : null;
	}

	private static long Long(JsonElement e, string name)
	{
		JsonElement value;
		long value2;
		return (e.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out value2)) ? value2 : 0;
	}

	internal static string Size(long bytes)
	{
		if (1 == 0)
		{
		}
		string result = ((bytes >= 1048576) ? ((bytes < 1073741824) ? $"{(double)bytes / 1048576.0:0.##} MB" : $"{(double)bytes / 1073741824.0:0.##} GB") : ((bytes < 1024) ? $"{bytes} B" : $"{(double)bytes / 1024.0:0.#} KB"));
		if (1 == 0)
		{
		}
		return result;
	}

	internal static string Percent(long done, long total)
	{
		return (total <= 0) ? "" : $"{Math.Min(100L, done * 100 / total)}%";
	}

	private static bool IsLeftButtonDown()
	{
		return (GetKeyState(1) & 0x8000) != 0;
	}

	private bool CursorInsideWindow()
	{
		if (hwnd == IntPtr.Zero)
		{
			return false;
		}
		if (!GetCursorPos(out var point))
		{
			return false;
		}
		if (!GetWindowRect(hwnd, out var rect))
		{
			return false;
		}
		return point.X >= rect.Left && point.X <= rect.Right && point.Y >= rect.Top && point.Y <= rect.Bottom;
	}

	[DllImport("user32.dll")]
	private static extern short GetKeyState(int key);

	[DllImport("user32.dll")]
	private static extern short GetAsyncKeyState(int key);

	[DllImport("user32.dll")]
	private static extern bool GetCursorPos(out CursorPoint point);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out WindowRectangle rect);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern nint GetWindowLongPtr(nint hwnd, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
	private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);

	[DllImport("user32.dll")]
	private static extern bool SetForegroundWindow(nint hwnd);

	[DllImport("user32.dll")]
	private static extern uint GetDpiForWindow(nint hwnd);

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    /// <summary>Files handed over by the Explorer verb ("发送到鸿蒙星河互联").</summary>
    public void QueueShellFiles(System.Collections.Generic.IEnumerable<string> files)
    {
        var added = 0;
        foreach (var f in files)
        {
            try
            {
                var full = System.IO.Path.GetFullPath(f);
                if (!System.IO.File.Exists(full) || pending.Contains(full)) continue;
                pending.Add(full);
                added++;
            }
            catch (Exception ex)
            {
                App.Log("shell: " + ex.Message);
            }
        }

        if (added > 0) RefreshChips();
    }
}
