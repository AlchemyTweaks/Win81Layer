#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Win81Layer;

// A small text file that follows what was asked for last. Set can leave the writing to a worker: at sign-in the disk is busy
// with everything else that starts, and one replaced file kept the first bar waiting for a quarter of a second. When several
// changes are asked for in a row only the last one is made. Text answers from what was asked, so nobody has to wait to read it.
internal sealed class AskedFile
{
	private readonly string _path;

	private readonly Action<string> _failed;

	private readonly object _writing = new object();

	private readonly object _asking = new object();

	private long _asked;

	private bool _known;

	private string? _text;

	internal AskedFile(string path, Action<string> failed)
	{
		_path = path;
		_failed = failed;
	}

	// null: there is no file.
	internal string? Text()
	{
		lock (_asking)
		{
			if (_known)
			{
				return _text;
			}
		}
		return File.Exists(_path) ? File.ReadAllText(_path) : null;
	}

	// null takes the file away. wait: it is done when this returns, and nothing asked for earlier can undo it.
	internal void Set(string? text, bool wait)
	{
		long mine;
		lock (_asking)
		{
			_text = text;
			_known = true;
			mine = ++_asked;
		}
		if (wait)
		{
			Make(text, mine);
		}
		else
		{
			Task.Run(() => Make(text, mine));
		}
	}

	private const int Tries = 8, BetweenMs = 40;

	private void Make(string? text, long mine)
	{
		lock (_writing)
		{
			for (int i = 1; mine == Interlocked.Read(ref _asked); i++)
			{
				try
				{
					Once(text);
					return;
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && i < Tries)
				{
					Thread.Sleep(BetweenMs);   // somebody is reading it just now, the antivirus for one
				}
				catch (Exception ex)
				{
					_failed(ex.Message);
					return;
				}
			}
		}
	}

	private void Once(string? text)
	{
		string temp = _path + ".tmp";
		if (text == null)
		{
			File.Delete(_path);   // no error when it is not there
			File.Delete(temp);
			return;
		}
		Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
		File.WriteAllText(temp, text);
		File.Move(temp, _path, overwrite: true);
	}
}
