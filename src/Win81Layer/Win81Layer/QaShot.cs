#nullable enable

using System;
using System.Windows.Media;

namespace Win81Layer;

// Where the pictures of the tests go. While a test collects surfaces (Take), a surface is handed over as it stands, so that the
// test can draw it in another size and put many on one sheet; else it is written to its file as before.
internal static class QaShot
{
	internal static Action<Visual, double, double>? Take;

	internal static bool Taken(Visual surface, double width, double height)
	{
		if (Take == null)
		{
			return false;
		}
		Take(surface, width, height);
		return true;
	}
}
