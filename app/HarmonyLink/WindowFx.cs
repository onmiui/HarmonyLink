using System;
using System.Runtime.InteropServices;

namespace HarmonyLink;

internal static class WindowFx
{
	private const int GwlExStyle = -20;

	private const long WsExLayered = 524288L;

	private const uint LwaAlpha = 2u;

	public static void MakeTransparent(nint hwnd)
	{
		SetAlpha(hwnd, 0);
	}

	public static void MakeOpaque(nint hwnd)
	{
		SetAlpha(hwnd, byte.MaxValue);
	}

	private static void SetAlpha(nint hwnd, byte alpha)
	{
		try
		{
			if (hwnd != IntPtr.Zero)
			{
				long num = ((IntPtr)GetWindowLongPtr(hwnd, -20)).ToInt64();
				if ((num & 0x80000) == 0)
				{
					SetWindowLongPtr(hwnd, -20, new IntPtr(num | 0x80000));
				}
				SetLayeredWindowAttributes(hwnd, 0u, alpha, 2u);
			}
		}
		catch (Exception ex)
		{
			App.Log("fx: alpha " + ex.Message);
		}
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern nint GetWindowLongPtr(nint hwnd, int index);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
	private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);

	[DllImport("user32.dll")]
	private static extern bool SetLayeredWindowAttributes(nint hwnd, uint colorKey, byte alpha, uint flags);
}
