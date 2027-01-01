#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media.Imaging;

namespace Win81Layer;

// An icon file with the sizes Windows asks for, made from pictures the launcher draws itself.
internal static class IcoFile
{
	internal static readonly int[] Sizes = { 16, 20, 24, 32, 48, 64, 256 };

	internal static byte[] Of(Func<int, System.Windows.Media.ImageSource> draw)
	{
		List<byte[]> all = new List<byte[]>();
		foreach (int size in Sizes)
		{
			PngBitmapEncoder png = new PngBitmapEncoder();
			png.Frames.Add(BitmapFrame.Create((BitmapSource)draw(size)));
			using MemoryStream one = new MemoryStream();
			png.Save(one);
			all.Add(one.ToArray());
		}
		using MemoryStream to = new MemoryStream();
		using BinaryWriter w = new BinaryWriter(to);
		w.Write((ushort)0);
		w.Write((ushort)1);
		w.Write((ushort)Sizes.Length);
		int at = 6 + 16 * Sizes.Length;
		for (int i = 0; i < Sizes.Length; i++)
		{
			byte side = (byte)(Sizes[i] == 256 ? 0 : Sizes[i]);
			w.Write(side);
			w.Write(side);
			w.Write((ushort)0);
			w.Write((ushort)1);
			w.Write((ushort)32);
			w.Write(all[i].Length);
			w.Write(at);
			at += all[i].Length;
		}
		all.ForEach(w.Write);
		return to.ToArray();
	}
}
