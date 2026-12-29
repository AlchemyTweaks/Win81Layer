#nullable enable

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Win81Layer;

// Where the sound goes now: the name of the output and its kind (SoundIcons). Read away from the UI thread, once and then
// only when a device came, went or was chosen, and kept for whoever draws it.
internal static class SoundNow
{
	internal static string Name { get; private set; } = "";

	internal static string Kind { get; private set; } = "speakers";

	// On the UI thread.
	internal static event Action? Changed;

	private static IDisposable? _listening;

	private static int _asked;

	// Worn on the ears: the sign in the menu bar is then a pair of headphones.
	internal static bool OnEars => Kind is "headphones" or "max" or "headset" or "blackshark" or "buds" or "stems" or "wiredbuds";

	internal static void Begin()
	{
		if (_listening == null)
		{
			_listening = AudioEndpointService.Shared.Subscribe(Read, devicesOnly: true);
			Read();
		}
	}

	internal static void Read()
	{
		if (_listening == null || Interlocked.Exchange(ref _asked, 1) != 0)
		{
			return;
		}
		Task.Run(delegate
		{
			Thread.Sleep(60);   // (a change of device comes as several reports)
			Volatile.Write(ref _asked, 0);
			AudioDevice? now = AudioDevices.Enumerate(capture: false).FirstOrDefault(d => d.IsDefault);
			string name = now == null ? "" : ActionCenter.ShortName(now.Name), kind = now == null ? "speakers" : SoundIcons.Of(now, input: false);
			Application.Current?.Dispatcher.BeginInvoke((Action)delegate { Take(name, kind); });
		});
	}

	internal static void Take(string name, string kind)
	{
		if (name != Name || kind != Kind)
		{
			Name = name;
			Kind = kind;
			Changed?.Invoke();
		}
	}
}
