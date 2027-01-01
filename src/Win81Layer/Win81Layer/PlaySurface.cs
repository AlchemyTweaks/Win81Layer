#nullable enable

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Windows.Media.Playback;
using Windows.System;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Win81Layer;

// Where a film is seen: a window inside the window, which Windows' compositor fills with the pictures as the graphics card decodes
// them. Nothing of it passes through WPF. The pointer falls through it to what lies behind, so clicks are ordinary WPF ones.
internal sealed unsafe class PlaySurface : HwndHost
{
	private const string Name_ = "Win81Layer.Film";

	private static readonly WndProc Answer = Said;   // (kept for good: Windows calls it)

	private static bool _class;

	private static object? _queue;          // the compositor needs one for its thread; one for the life of the thread

	private static Compositor? _maker;

	private DesktopWindowTarget? _target;

	private ContainerVisual? _root;

	private SpriteVisual? _film;

	private CompositionSurfaceBrush? _brush;

	private MediaPlayerSurface? _surface;

	private nint _h;

	internal nint Window => _h;

	internal string? Trouble { get; private set; }

	protected override HandleRef BuildWindowCore(HandleRef parent)
	{
		nint module = GetModuleHandleW(null);
		if (!_class)
		{
			WndClass c = new WndClass { Proc = Marshal.GetFunctionPointerForDelegate(Answer), Module = module, Name = Name_, Brush = GetStockObject(4) };
			_class = RegisterClassW(ref c) != 0;
		}
		_h = CreateWindowExW(0, Name_, "", 0x46000000, 0, 0, 10, 10, parent.Handle, 0, module, 0);   // child, clips its neighbours and children
		if (_h == 0)
		{
			throw new System.ComponentModel.Win32Exception();
		}
		try
		{
			Begin();
		}
		catch (Exception ex)
		{
			Trouble = ex.Message;
			Logger.Log("Player: the surface: " + ex.Message);
		}
		return new HandleRef(this, _h);
	}

	private void Begin()
	{
		if (_queue == null)
		{
			DispatcherQueueOptions o = new DispatcherQueueOptions { Size = sizeof(DispatcherQueueOptions), Thread = 2, Apartment = 0 };   // this thread, whose messages WPF fetches
			Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(o, out nint made));
			_queue = DispatcherQueueController.FromAbi(made);
			Marshal.Release(made);
		}
		_maker ??= new Compositor();
		nint c = WinRT.MarshalInspectable<Compositor>.FromManaged(_maker), desktop = 0, target = 0;
		try
		{
			Guid id = new Guid("29E691FA-4567-4DCA-B319-D0F207EB6807");   // ICompositorDesktopInterop
			Marshal.ThrowExceptionForHR(Marshal.QueryInterface(c, in id, out desktop));
			Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)(*(void***)desktop)[3])(desktop, _h, 0, &target));
			_target = DesktopWindowTarget.FromAbi(target);
		}
		finally
		{
			foreach (nint p in new[] { target, desktop, c })
			{
				if (p != 0)
				{
					Marshal.Release(p);
				}
			}
		}
		_root = _maker.CreateContainerVisual();
		_root.RelativeSizeAdjustment = Vector2.One;
		SpriteVisual black = _maker.CreateSpriteVisual();
		black.RelativeSizeAdjustment = Vector2.One;
		black.Brush = _maker.CreateColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0));
		_film = _maker.CreateSpriteVisual();
		_film.RelativeSizeAdjustment = Vector2.One;   // (the compositor itself keeps the film as large as the window: no step behind)
		_root.Children.InsertAtTop(black);
		_root.Children.InsertAtTop(_film);
		_target.Root = _root;
	}

	internal void Show(MediaPlayer p)
	{
		if (_maker == null || _film == null || _surface != null)
		{
			return;
		}
		p.SetSurfaceSize(new Windows.Foundation.Size(Math.Max(16.0, ActualWidth), Math.Max(16.0, ActualHeight)));
		_surface = p.GetSurface(_maker);
		_brush = _maker.CreateSurfaceBrush(_surface.CompositionSurface);
		_brush.Stretch = CompositionStretch.Uniform;
		_brush.BitmapInterpolationMode = CompositionBitmapInterpolationMode.Linear;
		_film.Brush = _brush;
	}

	// The decoder scales to this size itself, which is sharper and cheaper than a large surface made smaller afterwards.
	internal void Sized(MediaPlayer p, double dpi, int w, int h)
	{
		if (_surface == null || w <= 0 || h <= 0 || ActualWidth < 1.0 || ActualHeight < 1.0)
		{
			return;
		}
		double k = Math.Min(ActualWidth * dpi / w, ActualHeight * dpi / h);
		p.SetSurfaceSize(new Windows.Foundation.Size(Math.Max(16.0, Math.Round(w * k)), Math.Max(16.0, Math.Round(h * k))));
	}

	protected override void DestroyWindowCore(HandleRef window)
	{
		if (_film != null)
		{
			_film.Brush = null;
		}
		_brush?.Dispose();
		_surface?.Dispose();
		if (_target != null)
		{
			_target.Root = null;
			_target.Dispose();
		}
		_root?.Dispose();
		(_brush, _surface, _target, _root, _film) = (null, null, null, null, null);
		DestroyWindow(window.Handle);
		_h = 0;
	}

	private delegate nint WndProc(nint window, uint what, nint w, nint l);

	private static nint Said(nint window, uint what, nint w, nint l) => what switch
	{
		0x84 => -1,     // the pointer: the window behind this one
		0x14 => 1,      // nothing to wipe: that would be the flicker when the size changes
		_ => DefWindowProcW(window, what, w, l)
	};

	[StructLayout(LayoutKind.Sequential)]
	private struct DispatcherQueueOptions { public int Size, Thread, Apartment; }

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WndClass
	{
		public uint Style;
		public nint Proc;
		public int Extra, WindowExtra;
		public nint Module, Icon, Cursor, Brush;
		public string? Menu;
		public string Name;
	}

	[DllImport("CoreMessaging.dll")]
	private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint made);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern nint GetModuleHandleW(string? name);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern ushort RegisterClassW(ref WndClass c);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint CreateWindowExW(uint ex, string name, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint more);

	[DllImport("user32.dll")]
	private static extern bool DestroyWindow(nint window);

	[DllImport("user32.dll")]
	private static extern nint DefWindowProcW(nint window, uint what, nint w, nint l);

	[DllImport("gdi32.dll")]
	private static extern nint GetStockObject(int what);
}
