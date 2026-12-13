using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace HarmonyLink;

internal static class ClickOutside
{
	private delegate nint LowLevelMouseProc(int code, nint wParam, nint lParam);

	private const int WhMouseLl = 14;

	private const int WmLeftButtonDown = 513;

	private static readonly LowLevelMouseProc Proc = OnMouse;

	private static nint hook;

	private static Action? onOutside;

	public static void Ensure(DispatcherQueue queue, Action handler, Func<bool> inside)
	{
        return;

		Func<bool> inside2 = inside;
		DispatcherQueue queue2 = queue;
		Action handler2 = handler;
		onOutside = delegate
		{
			if (!inside2())
			{
				queue2.TryEnqueue(delegate
				{
					handler2();
				});
			}
		};
		if (hook == IntPtr.Zero)
		{
			hook = SetWindowsHookExW(14, Proc, IntPtr.Zero, 0u);
			App.Log($"hook: installed={hook != IntPtr.Zero}");
		}
	}

	private static nint OnMouse(int code, nint wParam, nint lParam)
	{
		if (code >= 0 && wParam == 513)
		{
			try
			{
				onOutside?.Invoke();
			}
			catch (Exception ex)
			{
				App.Log("hook: " + ex.Message);
			}
		}
		return CallNextHookEx(hook, code, wParam, lParam);
	}

	[DllImport("user32.dll", SetLastError = true)]
	private static extern nint SetWindowsHookExW(int hook, LowLevelMouseProc proc, nint module, uint threadId);

	[DllImport("user32.dll")]
	private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
}
