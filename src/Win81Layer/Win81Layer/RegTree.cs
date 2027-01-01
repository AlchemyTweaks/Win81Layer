#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

namespace Win81Layer;

// The tree of keys. Names are read when a key is opened, whether a key has others below it only for the rows that are seen; both
// away from the thread of the window. Everything else happens on that thread.
internal sealed class RegTree : SheetSource
{
	internal sealed class Node
	{
		internal string Name = "", Path = "";

		internal int Depth, At;

		internal Node? Up;

		internal bool Open, Asked;

		internal bool? Subs;

		internal DateTime Written;   // when somebody last changed something in it, as far as it was asked for

		internal List<Node>? Kids;
	}

	private readonly Dispatcher _here;

	private readonly List<Node> _rows = new List<Node>();

	private readonly List<Node> _ask = new List<Node>();

	internal readonly List<Node> Roots;

	internal Action? Changed;

	internal ImageSource? Folder;

	internal RegTree(Dispatcher here)
	{
		_here = here;
		Roots = RegKeys.Roots.Select(r => new Node { Name = r, Path = r, Subs = true }).ToList();
		_rows.AddRange(Roots);
		Number(0);
	}

	internal override int Count => _rows.Count;

	internal override string Text(int row, int column) => _rows[row].Name;

	internal override object Key(int row) => _rows[row];

	internal override int IndexOf(object key) => key is Node n && n.At < _rows.Count && ReferenceEquals(_rows[n.At], n) ? n.At : -1;

	internal override bool Icons => Folder != null;

	internal override ImageSource? Icon(int row) => Folder;

	internal override int Depth(int row) => _rows[row].Depth;

	internal override int Branch(int row) => _rows[row].Subs == true ? _rows[row].Open ? 2 : 1 : 0;

	internal Node At(int row) => _rows[row];

	private void Number(int from)
	{
		for (int i = from; i < _rows.Count; i++)
		{
			_rows[i].At = i;
		}
	}

	private void Read(Node n, Action then)
	{
		Task.Run(() => RegKeys.Names(n.Path, out _)).ContinueWith(t => _here.BeginInvoke((Action)delegate
		{
			Merge(n, t.Result);
			then();
		}), TaskScheduler.Default);
	}

	// The names as they are now; keys that are still there stay as they were, open or closed.
	private static void Merge(Node n, List<string> names)
	{
		Dictionary<string, Node> had = new Dictionary<string, Node>(StringComparer.Ordinal);
		foreach (Node k in n.Kids ?? new List<Node>())
		{
			had[k.Name] = k;
		}
		n.Kids = names.Distinct(StringComparer.Ordinal).ToList().ConvertAll(name => had.TryGetValue(name, out Node? k) ? k : new Node { Name = name, Path = n.Path + "\\" + name, Depth = n.Depth + 1, Up = n });
		n.Subs = n.Kids.Count > 0;
	}

	private static void Flat(Node n, List<Node> into)
	{
		if (n.Open && n.Kids != null)
		{
			foreach (Node k in n.Kids)
			{
				into.Add(k);
				Flat(k, into);
			}
		}
	}

	// Puts what is open below a row in its place again.
	private void Lay(Node n)
	{
		int at = IndexOf(n);
		if (at < 0)
		{
			return;
		}
		int end = at + 1;
		while (end < _rows.Count && _rows[end].Depth > n.Depth)
		{
			end++;
		}
		List<Node> now = new List<Node>();
		Flat(n, now);
		_rows.RemoveRange(at + 1, end - at - 1);
		_rows.InsertRange(at + 1, now);
		Number(at);
		Changed?.Invoke();
	}

	internal void Open(Node n, Action? then = null)
	{
		if (n.Open)
		{
			then?.Invoke();
			return;
		}
		void Now()
		{
			n.Open = n.Subs == true;
			Lay(n);
			then?.Invoke();
		}
		if (n.Kids != null)
		{
			Now();
		}
		else
		{
			Read(n, Now);
		}
	}

	internal void Close(Node n)
	{
		n.Open = false;
		Lay(n);
	}

	internal void Toggle(Node n)
	{
		if (n.Open)
		{
			Close(n);
		}
		else
		{
			Open(n);
		}
	}

	private int _way;

	// Opens the way to a key and says where it is; null: it cannot be seen from above. A later call ends an earlier one.
	internal void Reach(string path, Action<Node?> then)
	{
		int way = ++_way;
		string[] parts = path.Split('\\');
		Node? node = Roots.Find(r => r.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase));
		void Next(int i)
		{
			if (way != _way)
			{
				return;
			}
			if (node == null || i == parts.Length)
			{
				then(node);
				return;
			}
			Node at = node;
			Open(at, delegate
			{
				node = at.Kids?.Find(k => k.Name.Equals(parts[i], StringComparison.OrdinalIgnoreCase));
				if (node == null && at.Kids != null)
				{
					// (it may have been made since the names were read)
					Read(at, delegate
					{
						at.Open = at.Subs == true;
						Lay(at);
						node = at.Kids.Find(k => k.Name.Equals(parts[i], StringComparison.OrdinalIgnoreCase));
						Next(i + 1);
					});
					return;
				}
				Next(i + 1);
			});
		}
		Next(1);
	}

	internal Node? Find(string path)
	{
		string[] parts = path.Split('\\');
		Node? n = Roots.Find(r => r.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase));
		for (int i = 1; i < parts.Length && n != null; i++)
		{
			n = n.Kids?.Find(k => k.Name.Equals(parts[i], StringComparison.OrdinalIgnoreCase));
		}
		return n;
	}

	// Something below this key has changed: if its names are known here they are read again.
	internal void Again(string path, Action? then = null)
	{
		if (Find(path) is not Node n)
		{
			then?.Invoke();
			return;
		}
		if (n.Kids == null)
		{
			(n.Subs, n.Asked) = (null, false);
			Changed?.Invoke();
			then?.Invoke();
			return;
		}
		List<Node> had = n.Kids;
		n.Asked = false;
		n.Written = default;
		Read(n, delegate
		{
			n.Open &= n.Subs == true;
			if (!had.SequenceEqual(n.Kids))
			{
				Lay(n);
			}
			then?.Invoke();
		});
	}

	// A row is drawn: whether there is something below it is asked once, for all rows of one picture together.
	internal void Seen(int row)
	{
		Node n = _rows[row];
		if (n.Subs != null && n.Written != default || n.Asked)
		{
			return;
		}
		n.Asked = true;
		_ask.Add(n);
		if (_ask.Count > 1)
		{
			return;
		}
		_here.BeginInvoke(DispatcherPriority.Background, (Action)delegate
		{
			Node[] all = _ask.ToArray();
			_ask.Clear();
			Task.Run(() => Array.ConvertAll(all, a => (Subs: RegKeys.HasSubs(a.Path), RegKeys.Info(a.Path).Written))).ContinueWith(t => _here.BeginInvoke((Action)delegate
			{
				for (int i = 0; i < all.Length; i++)
				{
					all[i].Subs ??= t.Result[i].Subs;
					all[i].Written = t.Result[i].Written;
				}
				Changed?.Invoke();
			}), TaskScheduler.Default);
		});
	}
}
