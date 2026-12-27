#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Win81Layer;

// Pointer sets of the user's own. A folder with .cur and .ani files, put into the folder mods\pointers, is offered in
// "Pointers" by its name. Its files are copied into the launcher's own data folder like the sets the launcher draws, so
// they get the same checks and the same way back. A role the folder has no file for is drawn in the macOS style.
internal static class PointerSets
{
	internal const string Prefix = "set-";

	private const long MostBytes = 16L << 20;

	internal static string FolderPath => Path.Combine(Mods.TestFolder ?? Mods.Folder, "pointers");

	// What the usual sets call each file, without the ending. The first name that is there wins.
	private static readonly Dictionary<CursorRole, string[]> Known = new Dictionary<CursorRole, string[]>
	{
		[CursorRole.Arrow] = new[] { "arrow", "normal", "normal select", "default", "pointer" },
		[CursorRole.Help] = new[] { "help", "help select" },
		[CursorRole.AppStarting] = new[] { "appstarting", "working", "working in background", "work" },
		[CursorRole.Wait] = new[] { "wait", "busy" },
		[CursorRole.Crosshair] = new[] { "crosshair", "cross", "precision", "precision select" },
		[CursorRole.IBeam] = new[] { "ibeam", "text", "text select", "beam" },
		[CursorRole.NWPen] = new[] { "nwpen", "handwriting", "pen" },
		[CursorRole.No] = new[] { "no", "unavailable", "unavailiable" },
		[CursorRole.SizeNS] = new[] { "sizens", "size-ns", "vert", "vertical", "vertical resize" },
		[CursorRole.SizeWE] = new[] { "sizewe", "size-we", "horz", "horizontal", "horizontal resize" },
		[CursorRole.SizeNWSE] = new[] { "sizenwse", "size-nwse", "dgn1", "dng1", "diagonal1", "diagonal resize 1" },
		[CursorRole.SizeNESW] = new[] { "sizenesw", "size-nesw", "dgn2", "dng2", "diagonal2", "diagonal resize 2" },
		[CursorRole.SizeAll] = new[] { "sizeall", "move" },
		[CursorRole.UpArrow] = new[] { "uparrow", "alternate", "alternate select" },
		[CursorRole.Hand] = new[] { "hand", "link", "link select" },
		[CursorRole.Pin] = new[] { "pin", "location", "location select" },
		[CursorRole.Person] = new[] { "person", "person select" }
	};

	// "set-" and a plain folder name.
	internal static bool IsSet(string? id)
	{
		if (id == null || id.Length <= Prefix.Length || id.Length > 70 || !id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		string name = id.Substring(Prefix.Length);
		return name == name.Trim() && !name.EndsWith('.') && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
	}

	internal static string NameOf(string id) => id.Substring(Prefix.Length);

	internal static void OpenFolder()
	{
		try
		{
			Directory.CreateDirectory(FolderPath);
			System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(FolderPath) { UseShellExecute = true })?.Dispose();
		}
		catch (Exception ex)
		{
			Logger.Log("Pointer sets: " + ex.Message);
		}
	}

	private static string FolderOf(string id) => Path.Combine(FolderPath, NameOf(id));

	// The folders that hold at least an arrow.
	internal static string[] Ids()
	{
		try
		{
			return Directory.Exists(FolderPath)
				? Directory.EnumerateDirectories(FolderPath).Select(d => Prefix + Path.GetFileName(d)).Where(id => IsSet(id) && FileOf(id, CursorRole.Arrow) != null)
					.OrderBy(id => id, StringComparer.CurrentCultureIgnoreCase).Take(24).ToArray()
				: Array.Empty<string>();
		}
		catch (Exception ex)
		{
			Logger.Log("Pointer sets: " + ex.Message);
			return Array.Empty<string>();
		}
	}

	// For the macOS style profile: the user's own Apple set when there is one, otherwise the set the launcher draws.
	internal static string ForMac()
	{
		return Ids().FirstOrDefault(id => NameOf(id).StartsWith("Apple", StringComparison.OrdinalIgnoreCase) || NameOf(id).StartsWith("macOS", StringComparison.OrdinalIgnoreCase)) ?? AlchemyPalettes.Mac;
	}

	private static string? FileOf(string id, CursorRole role)
	{
		string folder = FolderOf(id);
		string[] endings = AlchemyCursorArt.IsAnimated(role) ? new[] { ".ani", ".cur" } : new[] { ".cur", ".ani" };
		return Known[role].SelectMany(n => endings.Select(e => Path.Combine(folder, n + e))).FirstOrDefault(File.Exists);
	}

	// Changes when a file of the folder does. null when the folder is gone; the copies the launcher made then stay in use.
	internal static string? Stamp(string id)
	{
		try
		{
			DirectoryInfo dir = new DirectoryInfo(FolderOf(id));
			if (!dir.Exists)
			{
				return null;
			}
			StringBuilder sb = new StringBuilder("2\n");   // goes up when the files are made differently from the same folder
			sb.Append(PointerSize.Share(id).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
			foreach (FileInfo f in dir.EnumerateFiles().Where(f => f.Extension.ToLowerInvariant() is ".cur" or ".ani").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
			{
				sb.Append(f.Name.ToLowerInvariant()).Append('|').Append(f.Length).Append('|').Append(f.LastWriteTimeUtc.Ticks).Append('\n');
			}
			return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())), 0, 8);
		}
		catch
		{
			return null;
		}
	}

	// The complete file for a role: .ani for the two moving roles, .cur for the others. null when the folder has none or it
	// cannot be read.
	internal static byte[]? Build(string id, CursorRole role)
	{
		byte[]? b = Read(id, role);
		try
		{
			double share = PointerSize.Share(id);
			return b == null ? null : AlchemyCursorArt.IsAnimated(role) ? Sharper(b, share) : share < 1.0 ? Smaller(b, share) : b;
		}
		catch (Exception ex)
		{
			Logger.Log($"Pointer sets: {NameOf(id)}, {role}: {ex.Message}");
			return null;
		}
	}

	private static byte[]? Read(string id, CursorRole role)
	{
		try
		{
			string? path = FileOf(id, role);
			if (path == null || new FileInfo(path).Length > MostBytes)
			{
				return null;
			}
			byte[] b = File.ReadAllBytes(path);
			bool moving = b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F';
			if (AlchemyCursorArt.IsAnimated(role))
			{
				return moving ? b : CursorFileFormat.WriteAni(new[] { b }, 60, "");
			}
			return moving ? CursorFileFormat.ReadAni(b).Icons.FirstOrDefault() : b;
		}
		catch (Exception ex)
		{
			Logger.Log($"Pointer sets: {NameOf(id)}, {role}: {ex.Message}");
			return null;
		}
	}

	// Many sets have their moving pointers in one large size only, which Windows shrinks roughly. The sizes Windows asks for
	// are made here from that one, smoothly. A file with several sizes, or one played out of order, stays as it is.
	private static byte[] Sharper(byte[] file, double share)
	{
		ParsedAni ani = CursorFileFormat.ReadAni(file);
		if (ani.Icons.Count == 0 || ani.HasOrder || ani.Rates.Distinct().Count() > 1)
		{
			return file;
		}
		List<byte[]> frames = new List<byte[]>();
		foreach (byte[] icon in ani.Icons)
		{
			List<CurFrame> only = Pictures(icon);
			if (only.Count != 1 || only[0].Size <= AlchemyCursorArt.Sizes[0])
			{
				return file;
			}
			frames.Add(CursorFileFormat.WriteCur(AlchemyCursorArt.Sizes.Where(s => s <= only[0].Size).Select(s => At(only, s, share)).ToList(), png: true));
		}
		return CursorFileFormat.WriteAni(frames, Math.Max(1, ani.Rates.Count > 0 ? ani.Rates[0] : ani.JifRate), "");
	}

	// A still pointer drawn smaller, in every size Windows asks for.
	private static byte[] Smaller(byte[] cur, double share)
	{
		List<CurFrame> pictures = Pictures(cur);
		return pictures.Count == 0 ? cur : CursorFileFormat.WriteCur(AlchemyCursorArt.Sizes.Select(s => At(pictures, s, share)).ToList(), png: true);
	}

	// A picture of the given size with the pointer drawn at a part of it, in the corner. A drawing that has just that size
	// is taken as it is, otherwise one clearly larger is shrunk.
	internal static CurFrame At(List<CurFrame> pictures, int size, double share)
	{
		int want = Math.Max(8, (int)Math.Round(size * share));
		CurFrame[] bySize = pictures.OrderBy(p => p.Size).ToArray();
		int i = Array.FindIndex(bySize, p => p.Size == want);
		i = i >= 0 ? i : Array.FindIndex(bySize, p => p.Size >= want * 1.4);
		return InCorner(Fit(bySize[i >= 0 ? i : bySize.Length - 1], want), size);
	}

	// The same picture in the corner of a larger empty one.
	internal static CurFrame InCorner(CurFrame f, int size)
	{
		int want = f.Size;
		if (want >= size)
		{
			return f;
		}
		byte[] o = new byte[size * size * 4];
		for (int y = 0; y < want; y++)
		{
			Buffer.BlockCopy(f.Bgra, y * want * 4, o, y * size * 4, want * 4);
		}
		return new CurFrame(size, f.HotX, f.HotY, o);
	}

	// The square full-colour pictures of a .cur.
	internal static List<CurFrame> Pictures(byte[] cur)
	{
		List<CurFrame> list = new List<CurFrame>();
		foreach (ParsedCurFrame f in CursorFileFormat.ReadCur(cur).Frames)
		{
			if (f.IsPng)
			{
				using MemoryStream ms = new MemoryStream(f.Png);
				using Bitmap bmp = new Bitmap(ms);
				if (bmp.Width != bmp.Height)
				{
					continue;
				}
				BitmapData d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
				try
				{
					byte[] bgra = new byte[bmp.Width * bmp.Height * 4];
					for (int y = 0; y < bmp.Height; y++)
					{
						Marshal.Copy(d.Scan0 + y * d.Stride, bgra, y * bmp.Width * 4, bmp.Width * 4);
					}
					list.Add(Trim(new CurFrame(bmp.Width, f.HotX, f.HotY, bgra), f.Width));
				}
				finally
				{
					bmp.UnlockBits(d);
				}
			}
			else if (f.BitCount == 32 && f.Compression == 0 && f.BiWidth > 0 && f.Bgra.Length == f.BiWidth * f.BiWidth * 4)
			{
				list.Add(Trim(new CurFrame(f.BiWidth, f.HotX, f.HotY, f.Bgra), f.Width));
			}
		}
		return list;
	}

	// Some sets put a smaller drawing in the corner of a larger empty picture and list the drawing's own size. Shrunk as a
	// whole the pointer would come out too small, so the empty part goes. Anything drawn out there keeps the picture whole.
	private static CurFrame Trim(CurFrame f, int listed)
	{
		if (listed <= 0 || listed >= f.Size || f.HotX >= listed || f.HotY >= listed)
		{
			return f;
		}
		byte[] o = new byte[listed * listed * 4];
		for (int y = 0; y < f.Size; y++)
		{
			for (int x = y < listed ? listed : 0; x < f.Size; x++)
			{
				if (f.Bgra[(y * f.Size + x) * 4 + 3] > 8)
				{
					return f;
				}
			}
			if (y < listed)
			{
				Buffer.BlockCopy(f.Bgra, y * f.Size * 4, o, y * listed * 4, listed * 4);
			}
		}
		return new CurFrame(listed, f.HotX, f.HotY, o);
	}

	// The same picture in another size: every new pixel is the average of the area it covers.
	internal static CurFrame Fit(CurFrame f, int size)
	{
		if (f.Size == size)
		{
			return f;
		}
		double step = (double)f.Size / size;
		byte[] o = new byte[size * size * 4];
		for (int y = 0; y < size; y++)
		{
			for (int x = 0; x < size; x++)
			{
				double y0 = y * step, y1 = y0 + step, x0 = x * step, x1 = x0 + step;
				double b = 0.0, g = 0.0, r = 0.0, a = 0.0;
				for (int v = (int)y0; v < f.Size && v < y1; v++)
				{
					double h = Math.Min(v + 1, y1) - Math.Max(v, y0);
					for (int u = (int)x0; u < f.Size && u < x1; u++)
					{
						int k = (v * f.Size + u) * 4;
						double w = h * (Math.Min(u + 1, x1) - Math.Max(u, x0)) * f.Bgra[k + 3];
						b += w * f.Bgra[k];
						g += w * f.Bgra[k + 1];
						r += w * f.Bgra[k + 2];
						a += w;
					}
				}
				int n = (y * size + x) * 4;
				byte alpha = (byte)Math.Min(255.0, Math.Round(a / (step * step)));
				if (alpha > 0)
				{
					o[n] = (byte)Math.Min(255.0, Math.Round(b / a));
					o[n + 1] = (byte)Math.Min(255.0, Math.Round(g / a));
					o[n + 2] = (byte)Math.Min(255.0, Math.Round(r / a));
					o[n + 3] = alpha;
				}
			}
		}
		return new CurFrame(size, (int)(f.HotX / step), (int)(f.HotY / step), o);
	}

	// The pictures of a role for the settings page, px in size: one, or as many of a moving pointer's as asked for.
	internal static List<CurFrame> Preview(string id, CursorRole role, int px, int count)
	{
		List<CurFrame> list = new List<CurFrame>();
		try
		{
			string made = Path.Combine(AlchemyCursorSet.FolderFor(id), AlchemyCursorSet.FileName(role));
			byte[]? b = Read(id, role) ?? (Stamp(id) == null && File.Exists(made) ? File.ReadAllBytes(made) : null);
			if (b != null)
			{
				List<byte[]> icons = AlchemyCursorArt.IsAnimated(role) ? CursorFileFormat.ReadAni(b).Icons : new List<byte[]> { b };
				for (int i = 0; i < count; i++)
				{
					list.Add(At(Pictures(icons[i * icons.Count / count]), px, PointerSize.Share(id)));
				}
				return list;
			}
		}
		catch (Exception ex)
		{
			Logger.Log($"Pointer sets: preview of {NameOf(id)}, {role}: {ex.Message}");
			list.Clear();
		}
		AlchemyPalette mac = AlchemyPalettes.Find(AlchemyPalettes.Mac)!;
		for (int i = 0; i < count; i++)
		{
			list.Add(new CurFrame(px, 0, 0, AlchemyCursorArt.RenderBgra(role, mac, px, i)));
		}
		return list;
	}
}
