using System.Runtime.InteropServices;

namespace Win81Layer;

[ComImport]
[Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
	[PreserveSig]
	int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, out nint format);

	[PreserveSig]
	int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool original, out nint format);

	[PreserveSig]
	int ResetDeviceFormat();

	[PreserveSig]
	int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, nint deviceFormat, nint mixFormat);

	[PreserveSig]
	int GetProcessingPeriod();

	[PreserveSig]
	int SetProcessingPeriod();

	[PreserveSig]
	int GetShareMode();

	[PreserveSig]
	int SetShareMode();

	[PreserveSig]
	int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool effects, ref AUDIO_PROPERTYKEY key, out AUDIO_PROPVARIANT value);

	[PreserveSig]
	int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool effects, ref AUDIO_PROPERTYKEY key, ref AUDIO_PROPVARIANT value);

	[PreserveSig]
	int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);

	[PreserveSig]
	int SetEndpointVisibility();
}
