using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Storage.Streams;
using Windows.System;

namespace Win81Layer;

internal static class UserAccount
{
	// The first WinRT call maps Microsoft.Windows.SDK.NET.dll (about 0.5 s on a cold boot), and precompiled code resolves the
	// types of a whole method when it is entered. So this method names no WinRT type, and everything that does runs on the pool.
	public static async Task<(ImageSource? Picture, string Name)> LoadAsync()
	{
		(string? name, byte[]? picture) = await Task.Run(ReadAccountAsync);
		return (Picture: Decode(picture), Name: name ?? Environment.UserName);
	}

	private static async Task<(string? Name, byte[]? Picture)> ReadAccountAsync()
	{
		try
		{
			IReadOnlyList<User> users = await User.FindAllAsync(UserType.LocalUser, UserAuthenticationStatus.LocallyAuthenticated);
			User u = null;
			using (IEnumerator<User> enumerator = users.GetEnumerator())
			{
				if (enumerator.MoveNext())
				{
					User candidate = enumerator.Current;
					u = candidate;
				}
			}
			if ((object)u != null)
			{
				return (await FriendlyName(u), await ReadPicture(u));
			}
		}
		catch
		{
		}
		return (null, null);
	}

	private static async Task<string?> FriendlyName(User u)
	{
		try
		{
			string display = Prop(await u.GetPropertyAsync(KnownUserProperties.DisplayName));
			if (display != null)
			{
				return display;
			}
			string first = Prop(await u.GetPropertyAsync(KnownUserProperties.FirstName));
			string last = Prop(await u.GetPropertyAsync(KnownUserProperties.LastName));
			if (first != null || last != null)
			{
				return string.Join(' ', new string[2] { first, last }.Where((string s) => s != null));
			}
			string account = Prop(await u.GetPropertyAsync(KnownUserProperties.AccountName));
			if (account != null)
			{
				string result;
				if (!account.Contains('\\'))
				{
					result = account;
				}
				else
				{
					string text = account;
					int num = account.IndexOf('\\') + 1;
					result = text.Substring(num, text.Length - num);
				}
				return result;
			}
		}
		catch
		{
		}
		return null;
		static string? Prop(object? o)
		{
			return (o is string { Length: >0 } s) ? s : null;
		}
	}

	private static async Task<byte[]?> ReadPicture(User u)
	{
		try
		{
			IRandomAccessStreamReference streamRef = await u.GetPictureAsync(UserPictureSize.Size208x208);
			if (streamRef == null)
			{
				return null;
			}
			using IRandomAccessStreamWithContentType s = await streamRef.OpenReadAsync();
			if (s.Size == 0)
			{
				return null;
			}
			DataReader reader = new DataReader(s);
			await reader.LoadAsync((uint)s.Size);
			byte[] bytes = new byte[s.Size];
			reader.ReadBytes(bytes);
			return bytes;
		}
		catch
		{
			return null;
		}
	}

	private static ImageSource? Decode(byte[]? bytes)
	{
		if (bytes == null)
		{
			return null;
		}
		try
		{
			BitmapImage bmp = new BitmapImage();
			bmp.BeginInit();
			bmp.CacheOption = BitmapCacheOption.OnLoad;
			bmp.StreamSource = new MemoryStream(bytes);
			bmp.EndInit();
			((Freezable)bmp).Freeze();
			return bmp;
		}
		catch
		{
			return null;
		}
	}
}
