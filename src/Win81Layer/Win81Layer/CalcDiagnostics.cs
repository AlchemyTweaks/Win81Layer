#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Windows;
using System.Windows.Input;

namespace Win81Layer;

// The calculator: a table of expressions, random ones against fractions of its own, the keyboard, and pictures.
internal static class CalcDiagnostics
{
	internal static void Run(AppsDiagnostics.Test t)
	{
		CultureInfo before = Thread.CurrentThread.CurrentCulture;
		foreach ((string name, Action<AppsDiagnostics.Test> part) in new (string, Action<AppsDiagnostics.Test>)[] { ("table", Table), ("random", Rough), ("speed", Speed), ("window", Window_), ("modes", Modes), ("words", Words), ("units", Units), ("found", Found), ("sizes", Sizes), ("moves", Moves), ("full", Fulls), ("pictures", Pictures) })
		{
			long t0 = Stopwatch.GetTimestamp();
			try
			{
				Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
				part(t);
			}
			catch (Exception ex)
			{
				t.Check(name, false, ex.ToString());
			}
			finally
			{
				Thread.CurrentThread.CurrentCulture = before;
			}
			t.Note($"     ({name}: {Stopwatch.GetElapsedTime(t0).TotalSeconds:0.0} s)");
		}
	}

	private static string Say(string text, bool degrees = true, bool unfinished = false)
	{
		try
		{
			return new CalcReader { Degrees = degrees }.Read(text, unfinished)?.Text(CultureInfo.InvariantCulture, minus: "-") ?? "";
		}
		catch (CalcTrouble x)
		{
			return x.Words;
		}
	}

	private const string Zero = "Cannot divide by zero", Less = "Not complete", Real = "Not a real number", Large = "Too large", Small = "Too small to show", Undefined = "Not defined here", Missing = "Something is missing between two numbers", Many = "A bracket too many";

	private static readonly (string Text, string Result)[] All =
	{
		// plain
		("1+1", "2"), ("2-5", "-3"), ("7*8", "56"), ("9/3", "3"), ("1/4", "0.25"), ("2+3*4", "14"), ("(2+3)*4", "20"), ("2*3+4*5", "26"), ("10-4-3", "3"), ("100/10/5", "2"), ("2*(3+(4-1))*2", "24"),
		("0.1+0.2", "0.3"), ("0.1+0.2-0.3", "0"), ("1.1*1.1", "1.21"), ("0.07*100", "7"), ("1-0.9", "0.1"), ("4.35*100", "435"), ("1.005*1000", "1005"), ("3*0.1", "0.3"), ("123456789*987654321", "121932631112635269"),
		("99999999999999999999+1", "100000000000000000000"), ("1234567890123456789012345678+1", "1234567890123456789012345679"), ("0.0000000000000000000000000001+1", "1.0000000000000000000000000001"), ("12345678901234.5678901234+0.0000000001", "12345678901234.5678901235"), ("99999999999999*99999999999999", "9999999999999800000000000001"),
		("1/3", "0.3333333333333333"), ("2/3", "0.6666666666666667"), ("1/3*3", "1"), ("1/3+1/3+1/3", "1"), ("1/7*7", "1"), ("10/3", "3.333333333333333"), ("100000000000000000000/3", "33333333333333333333.333333"), ("22/7", "3.142857142857143"),
		("-5+3", "-2"), ("--5", "5"), ("-(-5)", "5"), ("3--2", "5"), ("3+-2", "1"), ("3*-2", "-6"), ("-3*-2", "6"), ("+7", "7"), ("6/-3", "-2"), ("-0", "0"), ("0*5", "0"),
		// signs as they are written
		("6\u00D77", "42"), ("84\u00F72", "42"), ("50\u22128", "42"), ("6x7", "42"), ("6 x 7", "42"), ("84:2", "42"), ("2**10", "1024"), ("[2+3]*{4}", "20"), (" 1 + 2 ", "3"), ("1+2=", "3"),
		// , and . both
		("1,5+1.5", "3"), ("0,1+0,2", "0.3"), (",5*2", "1"), (".5*2", "1"), ("5.", "5"), ("5,+1", "6"), ("1,234,567+1", "1234568"), ("1.234.567+1", "1234568"), ("1,234.5+1", "1235.5"), ("1.234,5+1", "1235.5"), ("1 234 567+1", "1234568"), ("1.2.3", "Two decimal signs in one number"), ("1,23,4.5", "Two decimal signs in one number"),
		// percent
		("200+10%", "220"), ("200-10%", "180"), ("200*10%", "20"), ("200/10%", "2000"), ("10%", "0.1"), ("50%*80", "40"), ("200+10%+10%", "242"), ("100-20%-20%", "64"), ("200+(10%)", "200.1"), ("200+10%*2", "200.2"), ("19.99+24%", "24.7876"), ("10%+5%", "0.105"), ("-10%", "-0.1"), ("100+-10%", "90"), ("50%%", "0.005"), ("2*100+50%", "300"), ("5%^2", "0.0025"),
		// brackets and what may be left out
		("2(3+4)", "14"), ("(1+2)(3+4)", "21"), ("2(3)(4)", "24"), ("(2)3", "6"), ("6/2(1+2)", "9"), ("2\u03C0", "6.28318530717959"), ("3sqrt(4)", "6"), ("(1+2", "3"), ("((1+2)*3", "9"), ("2*(3+4", "14"), ("()", "Nothing between the brackets"), ("1+2)", Many), (")", Many), ("2 3", Missing), ("(1+2)3 4", Missing),
		// powers, roots, factorials
		("2^10", "1024"), ("2^3^2", "512"), ("-2^2", "-4"), ("(-2)^2", "4"), ("2^-2", "0.25"), ("2^0", "1"), ("0^0", "1"), ("0^5", "0"), ("0^-1", Zero), ("2^100", "1267650600228229401496703205376"), ("10^20", "100000000000000000000"), ("10^31", "10000000000000000000000000000000"), ("10^32", "1E+32"), ("10^-5", "0.00001"), ("10^-30", "1E-30"), ("1.5^2", "2.25"), ("4^0.5", "2"), ("27^(1/3)", "3"), ("(-8)^(1/3)", "-2"), ("8^(2/3)", "4"), ("(-4)^0.5", Real), ("2^0.5", "1.4142135623731"), ("2^200", "1.606938044258990E+60".Replace("0E", "E")), ("1.01^365", "37.78343433288716"), ("5\u00B2", "25"), ("5\u00B3", "125"), ("2^3\u00B2", "512"), ("4\u207B\u00B9", "0.25"), ("0\u207B\u00B9", Zero),
		("sqrt(9)", "3"), ("\u221A9", "3"), ("\u221A2", "1.4142135623731"), ("\u221A2^2", "2"), ("\u221A2*\u221A2-2", "0"), ("\u221A0.25", "0.5"), ("\u221A(9/16)", "0.75"), ("\u221A-4", Real), ("sqrt(-1)", Real), ("\u221B27", "3"), ("cbrt(-27)", "-3"), ("2\u221A9", "6"), ("\u221A\u221A16", "2"), ("\u221A15241578750190521", "123456789"),
		("5!", "120"), ("0!", "1"), ("3!!", "720"), ("20!", "2432902008176640000"), ("25!", "15511210043330985984000000"), ("2^3!", "64"), ("-3!", "-6"), ("2.5!", "Only for whole numbers from 0 up"), ("(-1)!", "Only for whole numbers from 0 up"), ("100!", "9.332621544394415E+157"), ("170!/169!", "170"), ("99999!", Large),
		// functions
		("sin(30)", "0.5"), ("sin 30", "0.5"), ("sin(0)", "0"), ("sin(180)", "0"), ("sin(-90)", "-1"), ("sin(390)", "0.5"), ("cos(60)", "0.5"), ("cos(90)", "0"), ("cos(180)", "-1"), ("tan(45)", "1"), ("tan(135)", "-1"), ("tan(180)", "0"), ("tan(90)", Undefined), ("tan(270)", Undefined), ("sin(45)", "0.707106781186548"), ("cos(45)", "0.707106781186548"), ("tan(60)", "1.73205080756888"), ("sin(10)\u00B2+cos(10)\u00B2", "1"), ("sin 30+1", "1.5"), ("2sin(30)", "1"), ("asin(0.5)", "30"), ("sin\u207B\u00B9(1)", "90"), ("acos(0)", "90"), ("atan(1)", "45"), ("tan\u207B\u00B9(1)", "45"), ("asin(2)", "Only for numbers from \u22121 to 1"),
		("ln(1)", "0"), ("ln(e)", "1"), ("ln e^2", "2"), ("log(1000)", "3"), ("log 0.01", "-2"), ("log2(8)", "3"), ("log\u2082(1024)", "10"), ("log2(0.5)", "-1"), ("log(10^400)", "400"), ("ln(10)", "2.30258509299405"), ("ln(0)", "Only for numbers above 0"), ("log(-5)", "Only for numbers above 0"), ("e^0", "1"), ("exp(1)", "2.71828182845905"), ("e^ln(5)", "5"), ("10^log(7)", "7"), ("sinh(0)", "0"), ("cosh(0)", "1"), ("tanh(0)", "0"), ("asinh(0)", "0"), ("acosh(1)", "0"), ("acosh(0)", "Only for numbers from 1 up"), ("atanh(1)", "Only for numbers between \u22121 and 1"), ("abs(-5)", "5"), ("abs(3-5)*2", "4"), ("floor(2.7)", "2"), ("floor(-2.7)", "-3"), ("ceil(2.1)", "3"), ("round(2.5)", "3"), ("round(-2.5)", "-3"), ("round(2.4)", "2"), ("pi", "3.14159265358979"), ("PI*2", "6.28318530717959"),
		("17mod5", "2"), ("17 mod 5", "2"), ("-7 mod 3", "2"), ("7.5 mod 2", "1.5"), ("5 mod 0", Zero),
		// very large, very small, and what cannot be
		("1/0", Zero), ("0/0", Zero), ("5/(3-3)", Zero), ("1e5", "100000"), ("1E+5", "100000"), ("1E-5", "0.00001"), ("1.5E3*2", "3000"), ("2e", "5.43656365691809"), ("2e+3", "8.43656365691809"), ("1E+400*1E-400", "1"), ("10^400/10^399", "10"), ("9^9^9", Large), ("2^(-9^9)", Small), ("10^9999*10^9999", Large), ("1E+99999", Large), ("1E-99999", Small), ("1.5^100000", Large), ("1E-25", "1E-25"), ("0.00000012", "0.00000012"),
		// what is not finished, and what is not known
		("", ""), ("1+", Less), ("*5", Less), ("5*", Less), ("(", Less), ("sin", Less), ("1+*2", Less), (".", Less), ("2^", Less), ("foo", "\u201Cfoo\u201D is not known"), ("5#", "\u201C#\u201D is not known"), ("5$+1", "\u201C$\u201D is not known")
	};

	private static void Table(AppsDiagnostics.Test t)
	{
		List<string> bad = All.Where(x => Say(x.Text) != x.Result).Select(x => $"{x.Text} gave {Say(x.Text)} for {x.Result}").ToList();
		t.Check($"table: {All.Length} expressions", bad.Count == 0, string.Join(" | ", bad));
		(string, string)[] radians = { ("sin(\u03C0)", "0"), ("cos(\u03C0)", "-1"), ("sin(\u03C0/2)", "1"), ("cos(\u03C0/2)", "0"), ("tan(\u03C0/4)", "1"), ("tan(\u03C0/2)", Undefined), ("sin 2\u03C0", "0"), ("sin(1)", "0.841470984807897"), ("atan(1)*4", "3.14159265358979"), ("sin(0.00000000000001)", "1E-14"), ("sin(100\u03C0)", "0") };
		bad = radians.Where(x => Say(x.Item1, degrees: false) != x.Item2).Select(x => $"{x.Item1} gave {Say(x.Item1, degrees: false)}").ToList();
		t.Check($"table: {radians.Length} in radians", bad.Count == 0, string.Join(" | ", bad));
		(string, string)[] live = { ("12+", "12"), ("12+3*", "15"), ("2*(", "2"), ("2*(3+", "6".Replace("6", "6")), ("sin(", ""), ("5+sin(", "5"), ("200+10", "210"), ("200+10%", "220"), ("(1+2", "3"), ("-", ""), ("3-(-", "3"), ("\u221A", ""), ("7 mod ", "7"), ("5!", "120") };
		bad = live.Where(x => Say(x.Item1, unfinished: true) != x.Item2).Select(x => $"{x.Item1} gave {Say(x.Item1, unfinished: true)}").ToList();
		t.Check($"table: {live.Length} while they are typed", bad.Count == 0, string.Join(" | ", bad));

		CultureInfo greek = CultureInfo.GetCultureInfo("el-GR"), english = CultureInfo.GetCultureInfo("en-US");
		CalcNumber n = CalcNumber.Of(-123456789, 100);
		t.Check("table: shown as the user writes numbers", n.Text(english, groups: true) == "\u22121,234,567.89" && n.Text(greek, groups: true) == "\u22121.234.567,89" && n.Text(greek, minus: "-") == "-1234567,89" && CalcNumber.Of(1234).Text(english, true) == "1,234", n.Text(greek, true));
		t.Check("table: endless brackets and long lines are told", Say(new string('(', 900) + "1") == "Too many brackets" && Say(new string('-', 1900) + "1") == "1" && Say(string.Concat(Enumerable.Repeat("2^", 400)) + "1") == "Too long" && Say(string.Concat(Enumerable.Repeat("sin ", 400)) + "1") == "Too long" && Say(new string('1', 3000)) == "Too long");
	}

	// Expressions made by chance, worked out a second time beside the writing, in fractions that are never shortened.
	private static void Rough(AppsDiagnostics.Test t)
	{
		Random dice = new Random(81);
		int wrong = 0, zero = 0, shown = 0;
		string first = "";
		const int many = 20000;
		for (int i = 0; i < many; i++)
		{
			(string text, BigInteger up, BigInteger down, _) = Make(dice, dice.Next(1, 5));
			try
			{
				CalcNumber n = new CalcReader().Read(text)!.Value;
				bool good = !down.IsZero && n.Exact && n.Up * down == up * n.Down;
				// and what is shown is as near as 15 digits can be
				if (good && BigInteger.Abs(up) < BigInteger.Pow(10, 27) && BigInteger.Abs(down) < BigInteger.Pow(10, 27))
				{
					decimal real = (decimal)up / (decimal)down, read = decimal.Parse(n.Text(CultureInfo.InvariantCulture, minus: "-"), NumberStyles.Float, CultureInfo.InvariantCulture);
					good = Math.Abs(real - read) <= Math.Abs(real) * 1e-15m + 1e-27m;
					shown++;
				}
				if (!good)
				{
					wrong++;
					first = first.Length > 0 ? first : $"{text} gave {n.Text(CultureInfo.InvariantCulture)}";
				}
			}
			catch (CalcTrouble x)
			{
				zero++;
				if (!down.IsZero || x.Words != Zero)
				{
					wrong++;
					first = first.Length > 0 ? first : $"{text}: {x.Words}";
				}
			}
		}
		t.Check($"random: {many} expressions as in fractions of their own", wrong == 0, $"{wrong} wrong, {zero} divided by zero, {shown} compared as shown; {first}");
		string signs = "0123456789.,+-*/^()%!sincoe\u03C0\u221A E\u00B2mdx";
		int other = 0;
		long t0 = Stopwatch.GetTimestamp();
		for (int i = 0; i < 40000; i++)
		{
			string s = string.Concat(Enumerable.Range(0, dice.Next(1, 14)).Select(_ => signs[dice.Next(signs.Length)]));
			try
			{
				new CalcReader().Read(s, i % 2 == 0)?.Text(CultureInfo.InvariantCulture);
			}
			catch (CalcTrouble)
			{
			}
			catch (Exception ex)
			{
				other++;
				first = s + ": " + ex.GetType().Name;
			}
		}
		t.Check("random: 40000 lines of nonsense are told and never fall over", other == 0, $"{other} {(other > 0 ? first : "")} {Stopwatch.GetElapsedTime(t0).TotalMilliseconds / 40.0:0} µs each");
	}

	// level: 0 a number or brackets, 1 a product, 2 a sum
	private static (string Text, BigInteger Up, BigInteger Down, int Level) Make(Random dice, int deep)
	{
		if (deep == 0 || dice.Next(6) == 0)
		{
			int after = dice.Next(4);
			long n = dice.Next(0, dice.Next(3) == 0 ? 10 : 100000);
			string s = n.ToString(CultureInfo.InvariantCulture).PadLeft(after + 1, '0');
			return (after == 0 ? s : s.Insert(s.Length - after, dice.Next(2) == 0 ? "." : ","), n, BigInteger.Pow(10, after), 0);
		}
		(string a, BigInteger au, BigInteger ad, int al) = Make(dice, deep - 1);
		(string b, BigInteger bu, BigInteger bd, int bl) = Make(dice, deep - 1);
		if (ad.IsZero || bd.IsZero)
		{
			bd = BigInteger.Zero;   // (somewhere in it something was divided by zero)
		}
		string A(int most) => al > most ? "(" + a + ")" : a;
		string B(int most) => bl > most ? "(" + b + ")" : b;
		BigInteger no = ad.IsZero || bd.IsZero ? BigInteger.Zero : BigInteger.One;
		switch (dice.Next(7))
		{
		case 0: return (A(2) + "+" + B(1), au * bd + bu * ad, ad * bd, 2);
		case 1: return (A(2) + "\u2212" + B(1), au * bd - bu * ad, ad * bd, 2);
		case 2: return (A(1) + "\u00D7" + B(0), au * bu, ad * bd, 1);
		case 3: return (A(1) + "\u00F7" + B(0), au * bd, no * ad * bu, 1);
		case 4: return ("(" + a + ")(" + b + ")", au * bu, ad * bd, 1);
		case 5: return (A(2) + "+" + (b.Contains('^') ? "(" + b + ")" : B(0)) + "%", au * (100 * bd + bu), ad * 100 * bd, 2);
		default:
			int n = dice.Next(0, 4);
			return ("(" + a + ")^" + n, BigInteger.Pow(au, n), ad.IsZero ? BigInteger.Zero : BigInteger.Pow(ad, n), 0);
		}
	}

	// Where the first opening goes. A process that has shown no window yet pays for WPF itself first (pictures, the theme of its controls,
	// fonts); the launcher has long done that when somebody opens the calculator. And this test copy compiles each method when it is first
	// used, which the published program has done before. So both are told apart from what is the calculator's own.
	private static void First(AppsDiagnostics.Test t)
	{
		List<string> said = new List<string>();
		double all = 0.0, compiled = 0.0;
		void Step(string name, Action a)
		{
			long t0 = Stopwatch.GetTimestamp();
			TimeSpan jit = System.Runtime.JitInfo.GetCompilationTime(currentThread: true);
			a();
			double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds, of = (System.Runtime.JitInfo.GetCompilationTime(currentThread: true) - jit).TotalMilliseconds;
			said.Add($"{name} {ms:0} ({of:0})");
			(all, compiled) = (all + ms, compiled + of);
		}
		string Told(string what)
		{
			string line = $"     {what}: {all:0} ms, {compiled:0} of them compiling: {string.Join(", ", said)}";
			said.Clear();
			(all, compiled) = (0.0, 0.0);
			return line;
		}
		FilesLook other = null!;
		Step("a picture", () => AppArt.Of("app", 32));
		Step("an empty window", delegate
		{
			Window empty = new Window { WindowStyle = WindowStyle.None };
			System.Windows.Shell.WindowChrome.SetWindowChrome(empty, new System.Windows.Shell.WindowChrome());
			empty.Close();
		});
		Step("the theme of its controls", () => new System.Windows.Controls.Grid().Children.Add(new System.Windows.Controls.TextBox { Text = "1" }));
		Step("colours", () => other = new FilesLook(StyleKind.Windows81, false));
		Step("text", () => _ = new OneLine("27", other.Face, 13.0, other.Ink, 1.0).Width);
		t.Note(Told("what any first window pays"));
		CalcWindow w = null!;
		FrameworkElement root = null!;
		Step("made", () => w = CalcWindow.ForTest(StyleKind.Mac, false));
		Step("measured", delegate
		{
			root = (FrameworkElement)w.Content;
			w.Content = null;
			foreach (object key in w.Resources.Keys)
			{
				root.Resources[key] = w.Resources[key];
			}
			root.Measure(new Size(w.Width, w.Height));
		});
		Step("arranged", () => root.Arrange(new Rect(0.0, 0.0, w.Width, w.Height)));
		w.Content = root;
		w.Close();
		double own = all - compiled;
		t.Note(Told("what the calculator adds"));
		t.Check("speed: the first one in a program that runs already, without compiling", own < 150.0, $"{own:0} ms");
	}

	private static void Speed(AppsDiagnostics.Test t)
	{
		First(t);
		List<double> all = new List<double>();
		for (int i = 0; i < 8; i++)
		{
			long t0 = Stopwatch.GetTimestamp();
			CalcWindow w = CalcWindow.ForTest(StyleKind.Mac, false);
			FrameworkElement root = (FrameworkElement)w.Content;
			w.Content = null;
			foreach (object key in w.Resources.Keys)
			{
				root.Resources[key] = w.Resources[key];
			}
			root.Measure(new Size(w.Width, w.Height));
			root.Arrange(new Rect(0.0, 0.0, w.Width, w.Height));
			all.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
			w.Content = root;
			w.Close();
			t.Rest(5);
		}
		// (what of it takes how long)
		FilesLook look = new FilesLook(StyleKind.Mac, false);
		double Each(Action a)
		{
			a();
			a();
			long b = Stopwatch.GetTimestamp();
			for (int i = 0; i < 10; i++)
			{
				a();
			}
			return Stopwatch.GetElapsedTime(b).TotalMilliseconds / 10.0;
		}
		CalcPaint paint = new CalcPaint(look);
		t.Note($"     look {Each(() => new FilesLook(StyleKind.Mac, false)):0.0}, paint {Each(() => new CalcPaint(look)):0.00}, plan {Each(() => CalcPlan.Make(new CalcPlan.Wish(CalcMode.Basic, StyleKind.Mac, 314.0, 498.0, 1.0, false, false, 64))):0.00}, word {Each(() => new OneLine("27", paint.Number, 40.0, look.Ink, 1.0)):0.000}, small word {Each(() => new OneLine("27", paint.Word, 13.0, look.Ink, 1.0)):0.000}");
		double warm = all.Skip(2).OrderBy(x => x).ElementAt(3);
		t.Check("speed: made and laid out", warm < 60.0, $"the first time {all[0]:0} ms, the second {all[1]:0} ms, then {warm:0.0} ms");
		CalcWindow.Rehearse();
		t.Check("speed: rehearsed and gone", !SmallApp.All<CalcWindow>().Any());
		long t1 = Stopwatch.GetTimestamp();
		for (int i = 0; i < 1000; i++)
		{
			new CalcReader().Read("200+10%*(3.5-1)/7+sin(31)");
		}
		t.Note($"     an expression: {Stopwatch.GetElapsedTime(t1).TotalMilliseconds:0.0} µs");
	}

	// Typed as on a keyboard: each letter goes the way WPF sends it.
	private static void Type(CalcWindow w, string text)
	{
		foreach (char c in text)
		{
			if (c == '\n')
			{
				w.QaKey(Key.Enter);
				continue;
			}
			if (c == '\b')
			{
				w.QaKey(Key.Back);
				continue;
			}
			w.QaBox.RaiseEvent(new TextCompositionEventArgs(InputManager.Current.PrimaryKeyboardDevice, new TextComposition(InputManager.Current, w.QaBox, c.ToString())) { RoutedEvent = UIElement.PreviewTextInputEvent });
		}
	}

	private static void Window_(AppsDiagnostics.Test t)
	{
		CalcWindow w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		Type(w, "200+10%");
		t.Check("window: typed, with the result live", w.QaTyped == "200+10%" && w.QaShown == "220" && w.QaPast == 0, w.QaTyped + " " + w.QaShown);
		Type(w, "\n");
		t.Check("window: Enter keeps it", w.QaPast == 1 && w.QaShown == "220");
		Type(w, "*2");
		t.Check("window: a sign goes on with the result", w.QaTyped == "220\u00D72" && w.QaShown == "440", w.QaTyped);
		Type(w, "\n7");
		t.Check("window: a number begins anew", w.QaTyped == "7" && w.QaShown == "7", w.QaTyped);
		w.QaKey(Key.Escape);
		t.Check("window: Esc clears", w.QaTyped == "" && w.QaShown == "0");
		Type(w, "2-5\n^2\n");
		t.Check("window: a result below zero goes on as a whole", w.QaShown == "9", w.QaTyped + " " + w.QaShown);
		Type(w, "2-7\n");
		w.QaKey(Key.P, ctrl: true);
		Type(w, "10+10\n");
		w.QaKey(Key.R, ctrl: true);
		t.Check("window: what comes from the memory begins anew", w.QaTyped == "\u22125" && w.QaShown == "\u22125", w.QaTyped + " " + w.QaShown);
		Type(w, "\n");
		w.QaPaste("-4");
		t.Check("window: a number that is put in too", w.QaTyped == "\u22124", w.QaTyped);
		w.QaKey(Key.L, ctrl: true);
		w.QaKey(Key.Escape);
		Type(w, "1/3\n*3\n");
		t.Check("window: a third three times is one", w.QaShown == "1", w.QaTyped + " " + w.QaShown);
		Type(w, "1,5+0.5\n");
		t.Check("window: comma and point are both the decimal sign", w.QaShown == "2", w.QaTyped);
		Type(w, "5/0");
		string live = w.QaShown;
		Type(w, "\n");
		t.Check("window: what cannot be is told in words", w.QaWords && w.QaShown == Zero && live == "5", live + ", " + w.QaShown);
		Type(w, "\b2\n");
		t.Check("window: and can be put right", !w.QaWords && w.QaShown == "2.5", w.QaTyped + " " + w.QaShown);
		int had = w.QaPast;
		w.QaKey(Key.Escape);
		w.QaKey(Key.Up);
		t.Check("window: up brings back the last one", w.QaTyped == "5\u00F72", w.QaTyped);
		w.QaKey(Key.Up);
		t.Check("window: and the one before", w.QaTyped == "1.5+0.5" && w.QaPast == had, w.QaTyped);
		w.QaKey(Key.Escape);

		// the keys on the window
		foreach (string k in new[] { "( )", "1", "+", "2", "( )", "\u00D7", "3", "." , "5", "=" })
		{
			w.QaPress(k);
		}
		t.Check("window: its own keys", w.QaTyped == "(1+2)\u00D73.5" && w.QaShown == "10.5", w.QaTyped + " " + w.QaShown);
		w.QaPress("AC");
		w.QaMode(true, false);
		foreach (string k in new[] { "sin", "3", "0", "( )", "x\u00B2", "+", "5", "x!", "=" })
		{
			w.QaPress(k);
		}
		t.Check("window: the scientific ones", w.QaTyped == "sin(30)\u00B2+5!" && w.QaShown == "120.25", w.QaTyped + " " + w.QaShown);
		w.QaPress("2nd");
		w.QaPress("AC");
		w.QaPress("sin");
		t.Check("window: and their second meaning", w.QaTyped == "sin\u207B\u00B9(", w.QaTyped);
		w.QaPress("\uE750");
		t.Check("window: a word goes as a whole", w.QaTyped == "", w.QaTyped);
		w.QaPress("Ans");
		Type(w, "3-5");
		t.Check("window: another second one", w.QaTyped == "abs(3\u22125" && w.QaShown == "2", w.QaTyped + " " + w.QaShown);
		w.QaKey(Key.Escape);
		w.QaPress("2nd");

		// memory and the last answer (the keyboard does all of it in the basic mode too)
		Type(w, "8\n");
		w.QaKey(Key.P, ctrl: true);
		Type(w, "3\n");
		w.QaKey(Key.Q, ctrl: true);
		t.Check("window: memory", w.QaMemory == "5", w.QaMemory);
		w.QaKey(Key.Escape);
		Type(w, "2*");
		w.QaKey(Key.R, ctrl: true);
		t.Check("window: put in", w.QaTyped == "2\u00D75" && w.QaShown == "10", w.QaTyped);
		Type(w, "\n");
		w.QaPress("Ans");
		Type(w, "+1\n");
		t.Check("window: the last answer", w.QaShown == "11", w.QaTyped + " " + w.QaShown);
		w.QaKey(Key.L, ctrl: true);
		t.Check("window: memory cleared", w.QaMemory == "");

		// copying
		string copied = "";
		CalcWindow.CopyForTest = s => copied = s;
		Type(w, "1234567*-2\n");
		w.QaKey(Key.C, ctrl: true);
		t.Check("window: shown with thousands, copied as a plain number", w.QaShown == "\u22122,469,134" && copied == "-2469134", w.QaShown + " " + copied);
		w.QaKey(Key.Escape);
		w.QaPaste("1,234.50");
		t.Check("window: pasted as the user writes it", w.QaTyped == "1234.50" && w.QaShown == "1,234.5", w.QaTyped);
		w.QaKey(Key.Escape);
		w.QaPaste("1,234");
		t.Check("window: thousands", w.QaShown == "1,234", w.QaShown);
		Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("el-GR");
		w.QaKey(Key.Escape);
		w.QaPaste("1.234,5");
		Type(w, "+0.5\n");
		w.QaKey(Key.C, ctrl: true);
		t.Check("window: and in Greek", w.QaTyped == "1234,5+0,5" && w.QaShown == "1.235" && copied == "1235", w.QaTyped + " " + w.QaShown);
		Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
		CalcWindow.CopyForTest = null;

		w.QaKey(Key.Escape);
		Type(w, "\u03C3\u03B9\u03BD(30)");
		t.Check("window: sin on a Greek keyboard", w.QaTyped == "sin(30)" && w.QaShown == "0.5", w.QaTyped);

		// long ones fit
		w.QaKey(Key.Escape);
		Type(w, "1234567890123456789012345678*-1.5\n");
		t.Rest(40);
		t.Check("window: 28 digits are there and fit", w.QaShown == "\u22121,851,851,835,185,185,183,518,518,517" && w.QaFigure >= 11.0, w.QaShown + " in " + w.QaFigure);
		w.QaMenus();
		w.QaMode(false, false);
		(double one, _) = w.QaWants;
		w.QaMode(true, true);
		(double two, _) = w.QaWants;
		t.Check("window: wider with more on it", two > one + 400.0, $"{one} {two}");
		t.Check("window: every key has a name", w.QaKeys.All(k => System.Windows.Automation.AutomationProperties.GetName(k).Length > 0 && k.ActualHeight >= 26.0), string.Join(' ', w.QaKeys.Where(k => k.ActualHeight < 26.0).Select(k => k.Word + k.ActualHeight)));
		had = w.QaPast;
		w.QaMode(false, false);
		w.Close();
		t.Rest(30);
		w = t.Show(CalcWindow.ForTest(StyleKind.Windows11, false));
		t.Check("window: the history is there again", w.QaPast == Math.Min(50, had) && had > 5, had.ToString());
		w.Close();
	}

	// ----- the modes, and what is kept of them

	private static readonly CalcMode[] Each = { CalcMode.Basic, CalcMode.Science, CalcMode.Programmer, CalcMode.Convert };

	private static void Modes(AppsDiagnostics.Test t)
	{
		CalcWindow w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		w.QaMode(CalcMode.Basic, false);
		w.QaKey(Key.Escape);
		Type(w, "12*12");
		w.QaKey(Key.D3, alt: true);
		t.Check("modes: Alt+3, and a whole number goes along", w.QaModeNow == CalcMode.Programmer && w.QaTyped == "144" && w.QaForm(16) == "90", w.QaTyped + " " + w.QaForm(16));
		w.QaKey(Key.D4, alt: true);
		t.Check("modes: Alt+4", w.QaModeNow == CalcMode.Convert && w.QaSwitch.On == 3);
		w.QaKey(Key.D2, alt: true);
		t.Check("modes: Alt+2, what was typed is there again", w.QaModeNow == CalcMode.Science && w.QaTyped == "12\u00D712" && w.QaShown == "144", w.QaTyped);
		w.QaSwitch.QaTake(0);
		t.Check("modes: clicked", w.QaModeNow == CalcMode.Basic && w.QaSwitch.On == 0);
		t.Check("modes: each has a name and its key", w.QaSwitch.QaParts.Select(b => System.Windows.Automation.AutomationProperties.GetName(b)).SequenceEqual(new[] { "Basic", "Scientific", "Programmer", "Convert units" }) && w.QaSwitch.QaParts.All(b => b.ToolTip is string s && s.Contains("Alt+")));
		w.QaKey(Key.D2, alt: true);
		w.Close();
		w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		t.Check("modes: the last one is remembered", w.QaModeNow == CalcMode.Science && w.QaSwitch.On == 1);

		// a size for each
		w.QaMode(CalcMode.Basic, false);
		(double W, double H) usual = w.QaWants;
		(w.Width, w.Height) = (420.0, 700.0);
		t.Rest(40);
		w.QaKey(Key.H, ctrl: true);
		t.Rest(40);
		t.Check("modes: the history makes it wider", w.QaWants == (420.0 + CalcPlan.PastWide, 700.0), w.QaWants.ToString());
		w.QaMode(CalcMode.Science, true);
		(double W, double H) other = w.QaWants;
		w.QaMode(CalcMode.Basic, false);
		t.Check("modes: each keeps its size", w.QaWants == (420.0, 700.0) && other.W > 700.0, $"{w.QaWants} {other}");
		w.Close();
		w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		t.Check("modes: also when it is opened again", w.QaWants == (420.0, 700.0), w.QaWants.ToString());
		(w.Width, w.Height) = usual;
		t.Rest(40);

		// on top
		w.QaKey(Key.T, ctrl: true);
		t.Check("modes: always on top", w.Topmost);
		w.Close();
		w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		t.Check("modes: and that is kept", w.Topmost);
		w.QaKey(Key.T, ctrl: true);
		t.Check("modes: no more", !w.Topmost);

		// the history can be searched when it is long
		w.QaMode(CalcMode.Basic, true);
		w.QaKey(Key.Escape);
		for (int i = 1; i <= 14; i++)
		{
			Type(w, $"{i}*1000\n");
		}
		t.Rest(30);
		int all = w.QaLines;
		w.QaFind("7*1");
		int one = w.QaLines;
		w.QaFind("12000");
		int two = w.QaLines;
		w.QaUse(0);
		t.Check("modes: the history is searched by what was typed and what came out", w.QaCanFind && all >= 14 && one == 1 && two == 1 && w.QaTyped == "12\u00D71000", $"{all} {one} {two} {w.QaTyped}");
		w.QaFind("");
		w.QaMode(CalcMode.Programmer, true);
		t.Check("modes: the programmer has a history of his own", w.QaLines == 0, w.QaLines.ToString());
		w.QaMode(CalcMode.Basic, false);

		// copied with a click
		string copied = "";
		CalcWindow.CopyForTest = s => copied = s;
		w.QaKey(Key.Escape);
		Type(w, "2^40\n");
		w.QaFigureAt!.RaiseEvent(new MouseButtonEventArgs(InputManager.Current.PrimaryMouseDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
		bool says = w.QaCopied;
		t.Check("modes: a click on the number copies it and says so", copied == "1099511627776" && says && t.Until(() => !w.QaCopied), copied);
		CalcWindow.CopyForTest = null;
		w.Close();
	}

	// ----- whole numbers of so many bits

	private static string Word(string text, int of, int bits, bool signed = true)
	{
		CalcWords r = new CalcWords { Base = of, Word = new CalcWord(bits, signed) };
		try
		{
			return r.Read(text) is { } n ? r.Word.Text(n, of).Replace('\u2212', '-') : "";
		}
		catch (CalcTrouble x)
		{
			return x.Words;
		}
	}

	private static void Words(AppsDiagnostics.Test t)
	{
		(string Text, int Base, int Bits, bool Signed, string Result)[] all =
		{
			("FF AND 0F", 16, 64, true, "F"), ("F0|0F", 16, 64, true, "FF"), ("FF^F", 16, 64, true, "F0"), ("NOT 0", 16, 8, true, "FF"), ("~0", 10, 64, true, "-1"), ("~0", 10, 64, false, "18446744073709551615"), ("~5", 10, 8, false, "250"),
			("1<<4", 10, 32, true, "16"), ("1 << 31", 10, 32, true, "-2147483648"), ("1<<31", 10, 32, false, "2147483648"), ("-16>>2", 10, 32, true, "-4"), ("80>>3", 16, 8, true, "F0"), ("80>>3", 16, 8, false, "10"), ("1<<64", 10, 64, true, "0"), ("-1>>200", 10, 64, true, "-1"),
			("81 RoL 1", 16, 8, true, "3"), ("81 ror 1", 16, 8, false, "C0"), ("1 RoR 1", 16, 64, true, "8000000000000000"), ("DEADBEEF RoL 8", 16, 32, true, "ADBEEFDE"), ("DEADBEEF RoL 28", 16, 32, true, "ADBEEFDE"),
			("127+1", 10, 8, true, "-128"), ("255+1", 10, 8, false, "0"), ("-128", 10, 8, true, "-128"), ("200", 10, 8, true, "Does not fit in 8 bits"), ("FF", 16, 8, true, "FF"), ("100", 16, 8, true, "Does not fit in 8 bits"), ("9223372036854775807+1", 10, 64, true, "-9223372036854775808"),
			("FFFFFFFFFFFFFFFF*FFFFFFFFFFFFFFFF", 16, 64, false, "1"), ("17 mod 5", 10, 16, true, "2"), ("-7 mod 3", 10, 16, true, "-1"), ("-7/2", 10, 16, true, "-3"), ("7/0", 10, 16, true, Zero), ("7%0", 10, 16, true, Zero),
			("1|2^3&2", 10, 32, true, "1"), ("1+2<<3", 10, 32, true, "24"), ("2+3*4", 10, 32, true, "14"), ("(2+3)*4", 10, 32, true, "20"), ("F NAND 5", 16, 8, false, "FA"), ("F NOR 30", 16, 8, false, "C0"), ("NOT NOT 7", 10, 8, true, "7"),
			("1010+1", 2, 8, true, "1011"), ("777+1", 8, 16, true, "1000"), ("12", 2, 8, true, "\u201C2\u201D is no digit here"), ("9", 8, 8, true, "\u201C9\u201D is no digit here"), ("0x1F+1", 10, 32, true, "32"), ("0b101", 10, 8, true, "5"), ("0o17", 10, 8, true, "15"), ("0b1", 16, 16, true, "B1"),
			("ADD", 16, 16, true, "ADD"), ("5 AND", 10, 8, true, Less), ("(", 10, 8, true, Less), ("1 1", 10, 8, true, Missing), ("1)", 10, 8, true, Many), ("1<<-1", 10, 8, true, "Cannot shift by less than nothing"), ("", 10, 8, true, "")
		};
		List<string> bad = all.Where(x => Word(x.Text, x.Base, x.Bits, x.Signed) != x.Result).Select(x => $"{x.Text} gave {Word(x.Text, x.Base, x.Bits, x.Signed)} for {x.Result}").ToList();
		t.Check($"words: {all.Length} expressions", bad.Count == 0, string.Join(" | ", bad));

		// against the processor itself
		Random dice = new Random(64);
		int wrong = 0;
		string first = "";
		for (int i = 0; i < 20000; i++)
		{
			long a = dice.NextInt64(long.MinValue, long.MaxValue) >> dice.Next(60), b = dice.NextInt64(long.MinValue, long.MaxValue) >> dice.Next(60);
			int k = dice.Next(0, 64), k32 = k & 31;
			(string s, long r, int bits)[] tries =
			{
				($"{a}+{b}", unchecked(a + b), 64), ($"{a}-({b})", unchecked(a - b), 64), ($"{a}*{b}", unchecked(a * b), 64), ($"{a}&{b}", a & b, 64), ($"{a}|{b}", a | b, 64), ($"{a}^{b}", a ^ b, 64), ($"~({a})", ~a, 64), ($"{a}<<{k}", a << k, 64), ($"{a}>>{k}", a >> k, 64), ($"{a} RoL {k}", (long)BitOperations.RotateLeft((ulong)a, k), 64),
				($"{(int)a}*{(int)b}", unchecked((int)a * (int)b), 32), ($"{(int)a} RoR {k32}", (int)BitOperations.RotateRight((uint)(int)a, k32), 32), ($"{(int)a}<<{k32}", (int)a << k32, 32), ($"{(short)a}+{(short)b}", unchecked((short)((short)a + (short)b)), 16), ($"{(sbyte)a}*{(sbyte)b}", unchecked((sbyte)((sbyte)a * (sbyte)b)), 8), (b == 0 || b == -1 ? "1/1" : $"{a}/{b}", b == 0 || b == -1 ? 1 : a / b, 64), (b == 0 || b == -1 ? "0" : $"{a}%{b}", b == 0 || b == -1 ? 0 : a % b, 64)
			};
			(string s, long r, int bits) x = tries[i % tries.Length];
			string got = Word(x.s, 10, x.bits);
			if (got != x.r.ToString(CultureInfo.InvariantCulture))
			{
				wrong++;
				first = first.Length > 0 ? first : $"{x.s} gave {got} for {x.r}";
			}
		}
		t.Check("words: 20000 by chance, as the processor has them", wrong == 0, $"{wrong} {first}");
		CalcWord word = new CalcWord(16, true);
		t.Check("words: shown in groups", word.Text(-2, 2, CultureInfo.GetCultureInfo("en-US")) == "1111 1111 1111 1110" && word.Text(5, 2, CultureInfo.InvariantCulture) == "0101" && word.Text(-2, 16, CultureInfo.InvariantCulture) == "FFFE" && word.Text(-12345, 10, CultureInfo.GetCultureInfo("en-US")) == "\u221212,345" && word.Text(4095, 8, CultureInfo.InvariantCulture) == "7 777", word.Text(-2, 2, CultureInfo.InvariantCulture) + " " + word.Text(4095, 8, CultureInfo.InvariantCulture));
		(string, int, BigInteger?)[] foreign = { ("0xFF", 10, 255), ("&HFF", 10, 255), ("$1f", 10, 31), ("#10", 10, 16), ("FFh", 10, 255), ("0b1010_1010", 10, 170), ("&b11", 10, 3), ("0o17", 10, 15), ("1111 0000", 2, 240), ("1,234,567", 10, 1234567), ("-0x10", 10, -16), ("0xFFul", 10, 255), ("FF", 16, 255), ("FF", 10, null), ("hello", 16, null), ("0x", 10, null) };
		bad = foreign.Where(f => CalcWords.Foreign(f.Item1, f.Item2)?.Value != f.Item3).Select(f => $"{f.Item1} gave {CalcWords.Foreign(f.Item1, f.Item2)?.Value}").ToList();
		t.Check("words: numbers from elsewhere", bad.Count == 0, string.Join(" | ", bad));

		CalcWindow w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		w.QaMode(CalcMode.Programmer, false);
		w.QaKey(Key.F6);
		w.QaWord(64, true);
		w.QaKey(Key.Escape);
		Type(w, "255");
		t.Check("words: all four at once", (w.QaForm(16), w.QaForm(10), w.QaForm(8), w.QaForm(2)) == ("FF", "255", "377", "1111 1111") && w.QaShown == "255", $"{w.QaForm(16)} {w.QaForm(8)} {w.QaForm(2)}");
		t.Check("words: letters are at rest in decimal", !w.QaKeyOf("A").IsEnabled && !w.QaKeyOf("F").IsEnabled && w.QaKeyOf("9").IsEnabled);
		Type(w, "A");
		bool none = w.QaTyped == "255";
		w.QaBase(16);
		t.Check("words: a click changes the base", none && w.QaTyped == "FF" && w.QaShown == "FF" && w.QaKeyOf("A").IsEnabled, w.QaTyped);
		Type(w, " AND 0F".Replace(" AND ", "&"));
		w.QaPress("=");
		t.Check("words: typed in it", w.QaTyped == "FF AND 0F" && w.QaShown == "F" && w.QaForm(10) == "15", w.QaTyped + " " + w.QaShown);
		w.QaBase(2);
		t.Check("words: what was typed is rewritten", w.QaTyped == "11111111 AND 1111" && !w.QaKeyOf("2").IsEnabled, w.QaTyped);
		w.QaKey(Key.F5);
		w.QaKey(Key.Escape);
		w.QaWord(8, true);
		Type(w, "80");
		w.QaPress("NOT");
		t.Check("words: NOT turns the number that is there", w.QaShown == "7F" && w.QaForm(10) == "127", w.QaTyped + " " + w.QaShown);
		Type(w, "+1\n");
		t.Check("words: over the edge", w.QaShown == "80" && w.QaForm(10) == "\u2212128", w.QaForm(10));
		w.QaWord(8, false);
		t.Check("words: the same bits without a sign", w.QaForm(10) == "128" && w.QaForm(16) == "80", w.QaForm(10));
		w.QaWord(32, true);
		w.QaKey(Key.Escape);
		w.QaBits.Press(31);
		w.QaBits.Press(0);
		t.Check("words: bits that are clicked", w.QaForm(16) == "8000 0001" && w.QaForm(10) == "\u22122,147,483,647", w.QaForm(16) + " " + w.QaForm(10));
		w.QaBits.Press(31);
		w.QaBits.Press(40);
		t.Check("words: and back; those it does not have do nothing", w.QaForm(16) == "1", w.QaForm(16));
		w.QaKey(Key.Escape);
		Type(w, "123456789");
		t.Check("words: a digit too many stays out", w.QaTyped == "12345678", w.QaTyped);
		string copied = "";
		CalcWindow.CopyForTest = s => copied = s;
		w.QaCopyForm(16);
		bool plain = copied == "12345678";
		w.QaFront(true);
		w.QaCopyForm(16);
		t.Check("words: copied, with 0x when wished", plain && copied == "0x12345678", copied);
		w.QaCopyForm(2);
		t.Check("words: binary too", copied == "0b10010001101000101011001111000", copied);
		w.QaFront(false);
		CalcWindow.CopyForTest = null;
		w.QaKey(Key.F6);
		w.QaKey(Key.Escape);
		w.QaPaste("0xFF");
		bool hex = w.QaTyped == "255";
		w.QaKey(Key.Escape);
		w.QaPaste("&HFFFFFFFF");
		t.Check("words: pasted", hex && w.QaTyped == "\u22121", w.QaTyped);
		w.QaKey(Key.Escape);
		w.QaPaste("0x1FFFFFFFF");
		t.Check("words: what is too long is told", w.QaWords && w.QaShown == "Does not fit in 32 bits", w.QaShown);
		w.QaKey(Key.F5);
		w.QaKey(Key.Escape);
		Type(w, "\u03B1\u0392\u03C8\u03B4\u03B5\u03C6");
		t.Check("words: A to F on a Greek keyboard", w.QaTyped == "ABCDEF", w.QaTyped);
		w.QaKey(Key.F6);
		w.QaKey(Key.Escape);
		Type(w, "1<<4&&31");
		t.Check("words: << and && as in a program", w.QaTyped == "1 << 4 AND 31" && w.QaShown == "16", w.QaTyped + " " + w.QaShown);
		w.QaFormMenu();
		w.QaMenus();
		t.Check("words: every key has a name", w.QaKeys.All(k => System.Windows.Automation.AutomationProperties.GetName(k).Length > 0));
		w.QaKey(Key.Escape);
		w.QaWord(64, true);
		w.QaMode(CalcMode.Basic, false);
		w.Close();
	}

	// ----- what a review found: each of them with its numbers, in both ways of writing numbers where it matters

	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US"), Greek = CultureInfo.GetCultureInfo("el-GR");

	// What the keys of a Greek keyboard give for these letters.
	private static string OnGreek(string latin)
	{
		const string from = "abcdefghijklmnopqrstuvwxyz", to = "\u03B1\u03B2\u03C8\u03B4\u03B5\u03C6\u03B3\u03B7\u03B9\u03BE\u03BA\u03BB\u03BC\u03BD\u03BF\u03C0;\u03C1\u03C3\u03C4\u03B8\u03C9\u03C2\u03C7\u03C5\u03B6";
		return string.Concat(latin.Select(c => from.IndexOf(char.ToLowerInvariant(c)) is >= 0 and int at ? char.IsUpper(c) ? char.ToUpperInvariant(to[at]) : to[at] : c));
	}

	private static void Found(AppsDiagnostics.Test t)
	{
		string copied = "";
		CalcWindow.CopyForTest = s => copied = s;
		try
		{
			foreach (CultureInfo c in new[] { English, Greek })
			{
				Thread.CurrentThread.CurrentCulture = c;
				FoundIn(t, c, () => copied);
			}
		}
		finally
		{
			CalcWindow.CopyForTest = null;
			Thread.CurrentThread.CurrentCulture = English;
		}
		FoundWords(t);
		FoundContrast(t);
		FoundLarge(t);
	}

	private static void FoundIn(AppsDiagnostics.Test t, CultureInfo c, Func<string> copied)
	{
		bool greek = c == Greek;
		string name = greek ? "el-GR" : "en-US";
		string Own(string english) => greek ? english.Replace(',', '#').Replace('.', ',').Replace('#', '.') : english;
		CalcWindow w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));

		// digits before the decimal sign are all there
		w.QaMode(CalcMode.Convert, true);
		w.QaKind("data");
		w.QaUnit("gib", false);
		w.QaUnit("b", true);
		w.QaKey(Key.Escape);
		Type(w, "16");
		string sixteen = w.QaCards.To;
		w.QaUnit("tib", false);
		w.QaKey(Key.Escape);
		Type(w, "1");
		t.Rest(40);
		w.QaKey(Key.C, ctrl: true);
		t.Check($"found 1, {name}: whole numbers keep all their digits", sixteen == Own("17,179,869,184") && w.QaCards == ("1", Own("1,099,511,627,776"), Own("1 TiB = 1,099,511,627,776 B")) && copied() == "1099511627776" && w.QaAll.Contains(Own("1,099,511,627,776 B")) && w.QaAll.Contains(Own("8,796,093,022,208 bit")), $"{sixteen} {w.QaCards} copied {copied()} {string.Join(" | ", w.QaAll)}");
		w.QaKey(Key.Tab);
		t.Check($"found 1, {name}: also when the other field is taken", w.QaTyped == "1099511627776", w.QaTyped);
		w.QaKey(Key.Tab);
		w.QaKind("length");
		w.QaUnit("ly", false);
		w.QaUnit("m", true);
		w.QaKey(Key.Escape);
		Type(w, "1");
		string year = w.QaCards.To;
		w.QaUnit("cm", false);
		w.QaUnit("in", true);
		t.Check($"found 1, {name}: a light-year, and parts stay short", year == Own("9,460,730,472,580,800") && w.QaCards.To == Own("0.3937007874"), $"{year} {w.QaCards.To}");
		// (a click in the converter that only changes the field, and one more that puts the number right)
		w.QaKey(Key.Escape);
		Type(w, "25\n");
		Click(w, 1, had: false);
		Type(w, "7");
		string anew = w.QaTyped;
		w.QaKey(Key.Escape);
		Type(w, "25\n");
		Click(w, 1, had: true);
		Type(w, "7");
		t.Check($"found 8, {name}: and in the converter", anew == "7" && w.QaTyped == "275", $"{anew} {w.QaTyped}");

		// what is pasted
		w.QaMode(CalcMode.Science, false);
		(string Pasted, string Shown)[] all = greek
			? new[] { ("0.125", "0,125"), ("0.016", "0,016"), ("-0.125", "\u22120,125"), ("0.125 + 1", "1,125"), ("1.234", "1.234"), ("1.234,5", "1.234,5"), ("1.234 + 500", "1.734"), ("500 + 1.234", "1.734"), ("1.234.567 - 1.000", "1.233.567"), ("(1.234+1)*2", "2.470"), ("1.234,56 \u20AC", "1.234,56"), ("\u20AC 1.234", "1.234"), ("1.234,56 \u20AC + 5 \u20AC", "1.239,56"), ("1.234E+5", "123.400"), ("1,234.5", "1.234,5"), ("12,5 + 1", "13,5"), ("1234.5", "1.234,5") }
			: new[] { ("0,125", "0.125"), ("0,016", "0.016"), ("-0,125", "\u22120.125"), ("0,125 + 1", "1.125"), ("1,234", "1,234"), ("1,234.5", "1,234.5"), ("1,234 + 500", "1,734"), ("500 + 1,234", "1,734"), ("1,234,567 - 1,000", "1,233,567"), ("(1,234+1)*2", "2,470"), ("$1,234.50", "1,234.5"), ("\u00A3 1,234", "1,234"), ("$1,234.56 + $5", "1,239.56"), ("1,234E+5", "123,400"), ("1.234,5", "1,234.5"), ("12.5 + 1", "13.5"), ("1234.5", "1,234.5") };
		List<string> bad = new List<string>();
		foreach ((string pasted, string shown) in all)
		{
			w.QaKey(Key.Escape);
			w.QaPaste(pasted);
			bool told = false;
			if (w.QaShown != shown || (told = !(w.QaKey(Key.Enter) && !w.QaWords && w.QaShown == shown)))
			{
				bad.Add($"{pasted} gave {w.QaShown}{(told ? " after Enter" : "")} for {shown}");
			}
		}
		w.QaKey(Key.Escape);
		Type(w, "5+6\n");
		w.QaPaste("\u20AC");
		t.Check($"found 3 and 5, {name}: {all.Length} ways of pasting", bad.Count == 0 && w.QaTyped == "5+6", string.Join(" | ", bad) + " " + w.QaTyped);

		// names on a Greek keyboard
		(string Keys, string Line, string Shown)[] names = { ("exp(1)", "ex\u03C0(1)", "2.71828182845905"), ("exp(2)", "ex\u03C0(2)", "7.38905609893065"), ("EXP(2)", "EX\u03C0(2)", "7.38905609893065"), ("2E-3", "2E\u22123", "0.002"), ("2e-3", "2e\u22123", "2.43656365691809"), ("1.5E3", Own("1.5E3"), "1,500"), ("pi", "\u03C0", "3.14159265358979"), ("PI*2", "\u03C0\u00D72", "6.28318530717959"), ("sqrt(9)", "sqrt(9)", "3"), ("SQRT(16)", "SQRT(16)", "4"), ("exp", "ex\u03C0", "8.53973422267357"), ("sin(30)", "sin(30)", "0.5"), ("log(1000)", "log(1000)", "3"), ("17 mod 5", "17 mod 5", "2"), ("cbrt(27)", "cbrt(27)", "3"), ("round(2.5)", Own("round(2.5)"), "3") };
		bad = new List<string>();
		foreach ((string keys, string line, string shown) in names)
		{
			w.QaKey(Key.Escape);
			Type(w, OnGreek(keys));
			if (w.QaTyped != line || w.QaShown != Own(shown))
			{
				bad.Add($"{keys} gave {w.QaTyped} = {w.QaShown} for {line} = {Own(shown)}");
			}
		}
		t.Check($"found 6, {name}: {names.Length} lines on a Greek keyboard", bad.Count == 0, string.Join(" | ", bad));

		// a click into the finished line
		w.QaKey(Key.Escape);
		Type(w, "1250*12\n");
		Click(w, 2, had: true);
		Type(w, "3");
		string right = w.QaTyped + " " + w.QaShown;
		Type(w, "\n");
		Click(w, 0, had: false);
		Type(w, "7");
		t.Check($"found 8, {name}: a click puts the finished line right", right == "12350\u00D712 " + Own("148,200") && w.QaTyped == "7", right + ", " + w.QaTyped);

		// whole numbers only
		w.QaMode(CalcMode.Programmer, false);
		w.QaKey(Key.F6);
		w.QaWord(64, true);
		(string Pasted, string? Line)[] whole = { ("1.5", null), ("3.14", null), ("0.125", null), ("0,125", null), ("12.50", null), ("1.234,56", null), ("1,234.56", null), ("1.23.456", null), ("1234,567", null), (greek ? "1,234" : "1.234", null), (greek ? "1.234" : "1,234", "1234"), ("1,234,567", "1234567"), ("1.234.567", "1234567"), ("-1,234,567", "\u22121234567"), ("1 234 567", "1234567"), ("42", "42") };
		bad = new List<string>();
		foreach ((string pasted, string? line) in whole)
		{
			w.QaKey(Key.Escape);
			Type(w, "7");
			w.QaKey(Key.Escape);
			w.QaPaste(pasted);
			if (w.QaTyped != (line ?? "") || (line == null) != (w.QaWords && w.QaShown == "Only whole numbers"))
			{
				bad.Add($"{pasted} gave {w.QaTyped} {w.QaShown} for {line ?? "nothing"}");
			}
		}
		t.Check($"found 4, {name}: {whole.Length} numbers pasted where only whole ones go", bad.Count == 0, string.Join(" | ", bad));

		// a result stays what it is
		w.QaKey(Key.Escape);
		Type(w, "5\n");
		w.QaPress("Ans");
		Type(w, "+1\n");
		List<string> stays = new List<string>();
		void Six(string what)
		{
			if (w.QaShown != "6" || w.QaForm(16) != "6" || w.QaForm(10) != "6" || w.QaForm(2) != "0110")
			{
				stays.Add($"{what}: {w.QaTyped} = {w.QaShown} {w.QaForm(16)} {w.QaForm(10)}");
			}
		}
		Six("made");
		w.QaKey(Key.F5);
		Six("hexadecimal");
		w.QaKey(Key.F6);
		w.QaWord(8, true);
		Six("8 bits");
		w.QaWord(8, false);
		Six("unsigned");
		w.QaWord(64, true);
		w.QaMode(CalcMode.Convert, false);
		w.QaMode(CalcMode.Programmer, false);
		Six("another mode and back");
		SmallApp.Restyle();
		t.Rest(40);
		Six("another style");
		Type(w, "+1\n");
		t.Check($"found 2, {name}: a result with Ans stays, and goes on", stays.Count == 0 && w.QaTyped == "6+1" && w.QaShown == "7", string.Join(" | ", stays) + " " + w.QaTyped);
		w.QaKey(Key.Escape);

		w.QaMode(CalcMode.Science, false);
		w.QaKey(Key.Escape);
		Type(w, "5\n");
		w.QaPress("Ans");
		Type(w, "+1\n");
		string a = w.QaShown;
		w.QaMode(CalcMode.Basic, false);
		a += w.QaShown;
		ShellTheme.ForceForTest(false);
		SmallApp.Restyle();
		t.Rest(40);
		a += w.QaShown;
		ShellTheme.ForceForTest(true);
		SmallApp.Restyle();
		t.Rest(40);
		w.QaMode(CalcMode.Convert, false);
		w.QaKey(Key.Escape);
		Type(w, "9\n8");
		w.QaMode(CalcMode.Science, false);
		a += w.QaShown;
		Type(w, "*2");
		a += " " + w.QaTyped;
		t.Check($"found 2, {name}: in the other modes too", a == "6666 6\u00D72", a);
		w.QaKey(Key.Escape);
		Type(w, "30\n");
		w.QaPress("sin");
		w.QaPress("Ans");
		Type(w, ")\n");
		string half = w.QaShown;
		w.QaPress("angle");
		string radians = w.QaShown;
		w.QaPress("angle");
		string again = w.QaShown;
		w.QaKey(Key.Escape);
		Type(w, "5\n");
		w.QaPress("Ans");
		Type(w, "+1\n");
		w.QaKey(Key.End);
		Type(w, "2");
		string more = w.QaTyped + " " + w.QaShown;
		w.QaKey(Key.Escape);
		w.QaPress("Ans");
		t.Check($"found 2, {name}: degrees and radians, and Ans in a line that is put right", half == Own("0.5") && radians == Own("\u22120.988031624092862") && again == half && more == "ans+12 17" && w.QaShown == "6", $"{half} {radians} {again} {more} {w.QaShown}");
		w.QaKey(Key.Escape);
		w.QaMode(CalcMode.Basic, false);
		w.Close();
	}

	// As a click of the mouse does it: the line is told before the keyboard goes there, then the caret is where the pointer was.
	private static void Click(CalcWindow w, int at, bool had)
	{
		w.QaHolds = had;
		w.QaBox.RaiseEvent(new MouseButtonEventArgs(InputManager.Current.PrimaryMouseDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
		w.QaHolds = null;
		w.QaBox.CaretIndex = at;
	}

	// The smallest number of a word keeps its sign in a longer one; and every other number of 8 bits too, in every base.
	private static void FoundWords(AppsDiagnostics.Test t)
	{
		List<string> bad = new List<string>();
		int many = 0;
		foreach (int of in new[] { 2, 8, 10, 16 })
		{
			CalcWords before = new CalcWords { Base = of, Word = new CalcWord(8, true) };
			for (int n = 0; n < 256; n++)
			{
				foreach (string sign in new[] { "", "\u2212", "3+\u2212", "(\u2212", "3\u2212", "NOT \u2212", "2\u00D7\u2212" })
				{
					string text = sign.Replace("3", "11").Replace("2\u00D7", "10\u00D7") + new CalcWord(64, false).Text(n, of);
					BigInteger was;
					try
					{
						was = before.Read(text, unfinished: true)!.Value;
					}
					catch (CalcTrouble)
					{
						continue;   // (200 is no number of 8 bits with a sign)
					}
					foreach (int to in new[] { 2, 8, 10, 16 })
					{
						foreach (int bits in new[] { 8, 16, 32, 64 })
						{
							CalcWords now = new CalcWords { Base = to, Word = new CalcWord(bits, true) };
							string line = CalcWords.Again(text, before, now);
							// (in more bits a sum or a product may have room it did not have before: compared in the 8 it had)
							BigInteger read = now.Read(line, unfinished: true)!.Value;
							many++;
							if (before.Word.Wrap(read) != was || (sign.Length <= 1 && read != was))
							{
								bad.Add($"{text} in {of} became {line} in {to} with {bits} bits: {read} for {was}");
							}
						}
					}
				}
			}
		}
		t.Check($"found 7: {many} numbers of 8 bits in longer words and other bases", bad.Count == 0, $"{bad.Count} wrong: " + string.Join(" | ", bad.Take(4)));

		CalcWindow w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		w.QaMode(CalcMode.Programmer, false);
		w.QaKey(Key.F6);
		bad = new List<string>();
		foreach ((int bits, string n) in new[] { (8, "-128"), (16, "-32768"), (32, "-2147483648") })
		{
			foreach ((string end, string shown) in new[] { ("\n", n), ("", n), ("+1", (BigInteger.Parse(n, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture)), ("+1\n", (BigInteger.Parse(n, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture)) })
			{
				w.QaWord(bits, true);
				w.QaKey(Key.Escape);
				Type(w, n + end);
				w.QaWord(64, true);
				string now = w.QaForm(10).Replace(",", "").Replace('\u2212', '-'), line = w.QaTyped.Replace('\u2212', '-');
				if (now != shown || line != n + end.Trim())
				{
					bad.Add($"{n}{end.Trim()} became {line} = {now}");
				}
			}
		}
		w.QaWord(8, false);
		w.QaKey(Key.Escape);
		Type(w, "5-200");
		string plain = w.QaForm(10);
		w.QaWord(8, true);
		t.Check("found 7: typed, with Enter and without", bad.Count == 0 && plain == "61" && w.QaForm(10) == "61" && w.QaTyped == "5\u2212\u221256", string.Join(" | ", bad) + $" {plain} {w.QaTyped} {w.QaForm(10)}");
		w.QaWord(64, true);
		w.QaKey(Key.Escape);
		w.QaMode(CalcMode.Basic, false);
		w.Close();
	}

	// The number is really there in a window as large as a screen: read from the picture, in the place where it stands.
	private static void FoundLarge(AppsDiagnostics.Test t)
	{
		foreach (CalcMode m in new[] { CalcMode.Basic, CalcMode.Science, CalcMode.Programmer })
		{
			CalcWindow w = CalcWindow.ForTest(StyleKind.Mac, false);
			w.QaMode(m, false);
			w.QaKey(Key.Escape);
			t.Show(w, 1920.0, 1032.0);
			Type(w, "1550");
			t.Until(() => w.QaRests && !Frames.Moves, 2000);
			Rect at = Place(w.QaFigureAt!, (System.Windows.Media.Visual)w.Content);
			int Seen(double scale)
			{
				System.Windows.Media.Imaging.BitmapSource b = t.Shot(w, scale);
				Int32Rect part = new Int32Rect((int)(at.X * scale), (int)(at.Y * scale), (int)(at.Width * scale), (int)(at.Height * scale));
				byte[] px = new byte[part.Width * part.Height * 4];
				b.CopyPixels(part, px, part.Width * 4, 0);
				int n = 0;
				for (int i = 0; i < px.Length; i += 4)
				{
					n += px[i + 1] > 150 ? 1 : 0;
				}
				return n;
			}
			int one = Seen(1.0), more = Seen(1.5), most = Seen(2.25);
			t.Check($"large: the number is seen at 100, 150 and 225 %, {m}", one > 300 && more > one && most > more, $"{one}, {more}, {most} bright points");
			w.Close();
		}
	}

	// The sign of the mode on a narrow window in high contrast, read from the picture itself.
	private static void FoundContrast(AppsDiagnostics.Test t)
	{
		_ = SystemParameters.HighContrast;
		System.Reflection.FieldInfo? on = typeof(SystemParameters).GetField("_highContrast", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
		if (on == null)
		{
			t.Note("     high contrast could not be looked at");
			return;
		}
		on.SetValue(null, true);
		try
		{
			foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11 })
			{
				CalcWindow w = CalcWindow.ForTest(kind, false);
				w.QaMode(CalcMode.Basic, false);
				t.Show(w, 236.0, 370.0);
				System.Windows.Media.Imaging.BitmapSource b = t.Shot(w);
				Rect at = Place(w.QaSwitch, (System.Windows.Media.Visual)w.Content);
				// (without its edge, and without the small arrow at the right)
				Int32Rect part = new Int32Rect((int)at.X + 6, (int)at.Y + 7, (int)at.Width - 26, (int)at.Height - 14);
				byte[] px = new byte[part.Width * part.Height * 4];
				b.CopyPixels(part, px, part.Width * 4, 0);
				double light = 0.0, dark = 1.0;
				for (int i = 0; i < px.Length; i += 4)
				{
					double l = Lin(px[i + 2]) * 0.2126 + Lin(px[i + 1]) * 0.7152 + Lin(px[i]) * 0.0722;
					(light, dark) = (Math.Max(light, l), Math.Min(dark, l));
				}
				double contrast = (light + 0.05) / (dark + 0.05);
				t.Check($"found 9: the sign of the mode is seen in high contrast, {kind}", w.QaSwitch.Shape == CalcSwitch.Form.One && contrast >= 7.0, $"{w.QaSwitch.Shape}, contrast {contrast:0.0}");
				Contrast.Add(b, "narrow " + kind);
				w.Close();
			}
		}
		finally
		{
			on.SetValue(null, false);
		}

		static double Lin(byte v) => v <= 10 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
	}

	// ----- units

	private static void Units(AppsDiagnostics.Test t)
	{
		CalcUnit U(string kind, string id) => CalcKindOf.All.First(k => k.Id == kind).Units.First(u => u.Id == id);
		string In(string kind, string n, string from, string to, int digits = 15) => CalcUnit.From(new CalcReader().Read(n)!.Value, U(kind, from), U(kind, to)).Short(digits).Text(CultureInfo.InvariantCulture, minus: "-");
		(string Kind, string N, string From, string To, string Result)[] all =
		{
			("length", "1", "in", "cm", "2.54"), ("length", "1", "mi", "km", "1.609344"), ("length", "1", "mi", "ft", "5280"), ("length", "1", "yd", "m", "0.9144"), ("length", "1", "nmi", "m", "1852"), ("length", "1", "ly", "km", "9460730472580.8"), ("length", "1", "au", "km", "149597870.7"), ("length", "3", "ft", "yd", "1"), ("length", "25.4", "mm", "in", "1"), ("length", "1", "um", "nm", "1000"),
			("area", "1", "ac", "sqft", "43560"), ("area", "1", "ha", "m2", "10000"), ("area", "1", "str", "m2", "1000"), ("area", "1", "sqmi", "ac", "640"), ("area", "1", "sqft", "sqin", "144"), ("area", "1", "ac", "m2", "4046.8564224"), ("area", "1", "km2", "ha", "100"), ("area", "1", "sqyd", "sqft", "9"), ("area", "1", "cm2", "mm2", "100"),
			("volume", "1", "galus", "l", "3.785411784"), ("volume", "1", "galuk", "l", "4.54609"), ("volume", "1", "galus", "flozus", "128"), ("volume", "1", "galuk", "flozuk", "160"), ("volume", "1", "galuk", "ptuk", "8"), ("volume", "1", "cup", "tbsp", "16"), ("volume", "1", "tbsp", "tsp", "3"), ("volume", "1", "galus", "cuin", "231"), ("volume", "1", "cuft", "cuin", "1728"), ("volume", "1", "bbl", "galus", "42"), ("volume", "1", "m3", "l", "1000"), ("volume", "1", "qt", "ptus", "2"), ("volume", "1", "l", "ml", "1000"), ("volume", "1", "l", "cl", "100"),
			("weight", "1", "lb", "kg", "0.45359237"), ("weight", "1", "lb", "oz", "16"), ("weight", "1", "st", "lb", "14"), ("weight", "1", "tonus", "lb", "2000"), ("weight", "1", "tonuk", "lb", "2240"), ("weight", "1", "ct", "mg", "200"), ("weight", "1", "ozt", "g", "31.1034768"), ("weight", "1", "t", "kg", "1000"), ("weight", "1", "mg", "ug", "1000"),
			("temperature", "100", "c", "f", "212"), ("temperature", "0", "c", "k", "273.15"), ("temperature", "-40", "f", "c", "-40"), ("temperature", "98.6", "f", "c", "37"), ("temperature", "0", "k", "f", "-459.67"), ("temperature", "0", "f", "r", "459.67"), ("temperature", "-273.15", "c", "r", "0"), ("temperature", "20", "c", "f", "68"),
			("speed", "1", "mph", "kmh", "1.609344"), ("speed", "1", "kn", "kmh", "1.852"), ("speed", "36", "kmh", "ms", "10"), ("speed", "1", "light", "ms", "299792458"), ("speed", "1", "fts", "ms", "0.3048"),
			("time", "1", "wk", "h", "168"), ("time", "1", "d", "s", "86400"), ("time", "1", "y", "d", "365.2425"), ("time", "1", "y", "mo", "12"), ("time", "90", "min", "h", "1.5"), ("time", "1", "s", "us", "1000000"), ("time", "1", "s", "ms", "1000"),
			("data", "1", "gb", "gib", "0.931322574615479"), ("data", "1", "gib", "mib", "1024"), ("data", "1", "gb", "mb", "1000"), ("data", "1", "tib", "b", "1099511627776"), ("data", "1", "b", "bit", "8"), ("data", "100", "mbit", "mb", "12.5"), ("data", "1", "gbit", "mbit", "1000"), ("data", "1", "pib", "tib", "1024"), ("data", "1", "pb", "tb", "1000"), ("data", "1", "mib", "kib", "1024"), ("data", "1", "kbit", "b", "125"), ("data", "1", "kb", "b", "1000"),
			("energy", "1", "kwh", "j", "3600000"), ("energy", "1", "kcal", "kj", "4.184"), ("energy", "1", "btu", "j", "1055.05585262"), ("energy", "1", "ftlb", "j", "1.3558179483314"), ("energy", "1", "ev", "j", "1.602176634E-19"), ("energy", "1", "wh", "kj", "3.6"), ("energy", "1", "kcal", "cal", "1000"),
			("power", "1", "ps", "w", "735.49875"), ("power", "1", "hp", "w", "745.69987158227"), ("power", "12000", "btuh", "kw", "3.51685284206667"), ("power", "1", "mw", "kw", "1000"),
			("pressure", "1", "atm", "pa", "101325"), ("pressure", "760", "torr", "atm", "1"), ("pressure", "1", "psi", "pa", "6894.75729316836"), ("pressure", "1", "bar", "hpa", "1000"), ("pressure", "1", "mbar", "pa", "100"), ("pressure", "1", "mmhg", "pa", "133.322387415"), ("pressure", "1", "mpa", "kpa", "1000"),
			("angle", "180", "deg", "rad", "3.14159265358979"), ("angle", "1", "turn", "deg", "360"), ("angle", "100", "grad", "deg", "90"), ("angle", "1", "deg", "arcmin", "60"), ("angle", "1", "arcmin", "arcsec", "60"),
			("fuel", "10", "l100", "kml", "10"), ("fuel", "5", "l100", "mpgus", "47.0429166666667"), ("fuel", "30", "mpgus", "l100", "7.84048611111111"), ("fuel", "5", "l100", "mpguk", "56.4961872663644"), ("fuel", "20", "kml", "l100", "5")
		};
		List<string> bad = all.Where(x => In(x.Kind, x.N, x.From, x.To) != x.Result).Select(x => $"{x.N} {x.From} gave {In(x.Kind, x.N, x.From, x.To)} {x.To} for {x.Result}").ToList();
		t.Check($"units: {all.Length} known values", bad.Count == 0, string.Join(" | ", bad));
		CalcNumber n = CalcReader.Number("123.456");
		List<CalcUnit> every = CalcKindOf.Every.ToList();
		bad = every.SelectMany(a => a.Kind.Units.Select(b => (a, b))).Where(p => CalcUnit.From(CalcUnit.From(n, p.a, p.b), p.b, p.a).Short(12).Text(CultureInfo.InvariantCulture) != "123.456").Select(p => p.a.Id + " " + p.b.Id).ToList();
		t.Check($"units: there and back, all of {every.Count} in {CalcKindOf.All.Length} kinds", bad.Count == 0 && CalcKindOf.All.Length == 13, string.Join(" | ", bad.Take(8)));
		t.Check("units: no name and no id twice", CalcKindOf.All.All(k => k.Units.Select(u => u.Id).Distinct().Count() == k.Units.Length && k.Units.Select(u => u.Name).Distinct().Count() == k.Units.Length && k.Units.Select(u => u.Sign).Distinct().Count() == k.Units.Length));

		CalcWindow w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		w.QaMode(CalcMode.Convert, false);
		t.Check("units: begins with one inch's worth", w.QaCards.To.Length > 0 && w.QaCards.Ratio.StartsWith("1 ", StringComparison.Ordinal), w.QaCards.ToString());
		w.QaKind("length");
		w.QaUnit("in", false);
		w.QaUnit("cm", true);
		w.QaKey(Key.Escape);
		Type(w, "12*2.5");
		t.Check("units: a calculation is converted", w.QaCards.To == "76.2" && w.QaCards.Ratio == "12\u00D72.5 = 30 in", w.QaCards.ToString());
		w.QaKey(Key.Tab);
		t.Check("units: the other field is typed in now", w.QaTyped == "76.2", w.QaTyped);
		Type(w, "254");
		t.Check("units: and the first one follows", w.QaCards == ("100", "254", "1 in = 2.54 cm"), w.QaCards.ToString());
		w.QaKey(Key.F8);
		t.Check("units: changed places", w.QaUnits == ("length", "cm", "in") && w.QaCards.From == "645.16", w.QaCards + " " + w.QaUnits);
		w.QaKey(Key.Tab);
		w.QaKind("temperature");
		w.QaKey(Key.Escape);
		w.QaPress("2");
		w.QaPress("5");
		t.Check("units: its own keys", w.QaCards.To == "77", w.QaCards.ToString());
		w.QaKey(Key.Escape);
		Type(w, "-40");
		t.Check("units: below zero", w.QaCards.To == "\u221240", w.QaCards.ToString());
		w.QaKind("fuel");
		w.QaKey(Key.Escape);
		Type(w, "0");
		t.Check("units: what has no answer is left empty", w.QaCards.To == "", w.QaCards.ToString());
		Type(w, "/0\n");
		t.Check("units: and told when asked for", w.QaCards.Ratio == Zero, w.QaCards.Ratio);

		// the list
		w.QaKind("weight");
		w.QaKey(Key.F5);
		CalcPick p = w.QaPicks!;
		bool mine = p.QaNames.Length == 12;
		p.Box.Text = "pound";
		string[] found = p.QaNames;
		p.Box.Text = "liter";
		string[] others = p.QaNames;
		t.Check("units: searched, in all kinds", mine && found[0] == "Pounds" && found.Contains("Foot-pounds") && others.Contains("Milliliters") && others.Contains("Kilometers per liter"), string.Join(", ", found) + " / " + string.Join(", ", others));
		p.Box.Text = "km/h";
		w.QaKey(Key.Enter);
		t.Check("units: one of another kind takes that kind along", w.QaUnits.Kind == "speed" && w.QaUnits.To == "kmh" && w.QaPicks == null, w.QaUnits.ToString());
		w.QaKey(Key.F4);
		w.QaKey(Key.Escape);
		t.Check("units: Esc closes the list and nothing else", w.QaPicks == null && w.QaTyped.Length > 0, w.QaTyped);
		w.QaMode(CalcMode.Convert, true);
		w.QaKind("data");
		w.QaUnit("gb", false);
		w.QaUnit("gib", true);
		t.Rest(40);
		t.Check("units: in all units at the right", w.QaAll.Contains("1,000 MB") && w.QaAll.Contains("0.9313225746 GiB") && w.QaAll.Length == 15, string.Join(" | ", w.QaAll));
		w.Close();
		w = t.Show(CalcWindow.ForTest(StyleKind.Windows11, false));
		t.Check("units: kind and units are kept", w.QaModeNow == CalcMode.Convert && w.QaUnits == ("data", "gb", "gib"), w.QaUnits.ToString());
		w.QaKind("length");
		w.QaMode(CalcMode.Basic, false);
		w.Close();
	}

	// ----- laid out at all sizes

	private static Rect Place(FrameworkElement e, System.Windows.Media.Visual of) => e.TransformToAncestor(of).TransformBounds(new Rect(0.0, 0.0, e.ActualWidth, e.ActualHeight));

	private static string Wrong(CalcWindow w, string what)
	{
		CalcDesk desk = w.QaDesk;
		Rect all = new Rect(0.0, 0.0, desk.ActualWidth, desk.ActualHeight);
		List<(string, Rect)> parts = new List<(string, Rect)>();
		foreach (FrameworkElement e in desk.Children)
		{
			if (!e.IsVisible || e is CalcSaid)
			{
				continue;
			}
			Rect r = Place(e, desk);
			parts.Add((e.GetType().Name + "@" + (int)r.X + "," + (int)r.Y, r));
			if (r.Left < -0.01 || r.Top < -0.01 || r.Right > all.Right + 0.01 || r.Bottom > all.Bottom + 0.01)
			{
				return $"{what}: {parts[^1].Item1} {r} is over the edge of {all.Size}";
			}
		}
		for (int i = 0; i < parts.Count; i++)
		{
			for (int j = i + 1; j < parts.Count; j++)
			{
				Rect over = Rect.Intersect(parts[i].Item2, parts[j].Item2);
				if (!over.IsEmpty && over.Width > 0.1 && over.Height > 0.1)
				{
					return $"{what}: {parts[i].Item1} and {parts[j].Item1} lie over each other by {over.Width:0.#} x {over.Height:0.#}";
				}
			}
		}
		foreach (CalcPad pad in desk.Children.OfType<CalcPad>().Where(x => x.IsVisible))
		{
			Rect[] k = pad.Children.Cast<CalcKey>().Select(x => Place(x, desk)).ToArray();
			int c = pad.Columns;
			double gap = k[1].Left - k[0].Right;
			for (int i = 0; i < k.Length; i++)
			{
				bool good = Math.Abs(k[i].Width - k[0].Width) < 0.01 && Math.Abs(k[i].Height - k[0].Height) < 0.01 && (i % c == 0 || Math.Abs(k[i].Left - k[i - 1].Right - gap) < 0.01) && (i < c || Math.Abs(k[i].Top - k[i - c].Bottom - gap) < 0.01);
				bool sharp = Math.Abs(k[i].X - Math.Round(k[i].X)) < 0.01 && Math.Abs(k[i].Y - Math.Round(k[i].Y)) < 0.01;
				if (!good || !sharp)
				{
					return $"{what}: key {i} {k[i]} after {k[Math.Max(0, i - 1)]} gap {gap:0.##}";
				}
			}
		}
		return "";
	}

	private static string Crowded(CalcWindow w)
	{
		Rect[] all = w.QaBar.Where(e => e.IsVisible && e.ActualWidth > 0.0).Select(e => Place(e, (System.Windows.Media.Visual)w.Content)).ToArray();
		for (int i = 1; i < all.Length; i++)
		{
			if (all[i].Left < all[i - 1].Right - 0.5)
			{
				return $"bar at {w.ActualWidth:0}: {all[i - 1]} {all[i]}";
			}
		}
		return "";
	}

	private static void Sizes(AppsDiagnostics.Test t)
	{
		MotionMode was = Motion.UserMode;
		Motion.Mode = MotionMode.Off;
		try
		{
			SizesStill(t);
		}
		finally
		{
			Motion.Mode = was;
		}
	}

	private static void SizesStill(AppsDiagnostics.Test t)
	{
		foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
		{
			CalcWindow w = t.Show(CalcWindow.ForTest(kind, false));
			List<string> bad = new List<string>();
			string notes = "";
			foreach (CalcMode m in Each)
			{
				foreach (bool past in new[] { false, true })
				{
					w.QaMode(m, past);
					t.Rest(10);
					(double usual, double high) = w.QaWants;
					Size least = CalcPlan.Least(m);
					foreach ((double W, double H) in new[] { (least.Width + (past ? CalcPlan.PastWide : 0.0), least.Height), (usual, high), (usual + 137.0, high + 91.0), (usual * 1.7, high), (1600.0, 860.0), (1920.0, 1032.0) })
					{
						(w.Width, w.Height) = (W, H);
						w.UpdateLayout();
						string wrong = Wrong(w, $"{m} {W:0}x{H:0}{(past ? " with the history" : "")}") + Crowded(w);
						if (wrong.Length > 0)
						{
							bad.Add(wrong);
						}
						if (!past)
						{
							notes += $" {m.ToString()[0]}{w.QaDesk.Plan.KeyW:0.#}x{w.QaDesk.Plan.KeyH:0.#}";
						}
					}
				}
			}
			t.Check($"sizes: {kind}, equal gaps, whole pixels, nothing over another, at 48 sizes", bad.Count == 0, bad.Count > 0 ? string.Join(" | ", bad.Take(5)) : notes);
			w.QaMode(CalcMode.Basic, false);
			foreach (CalcMode m in Each)
			{
				w.QaMode(m, false);
				Size u = CalcPlan.Usual(kind, m);
				(w.Width, w.Height) = (u.Width, u.Height);
				w.UpdateLayout();
			}
			w.QaMode(CalcMode.Basic, false);
			w.Close();
		}
		// other scalings: nothing is between two pixels
		List<string> off = new List<string>();
		foreach (double dpi in new[] { 1.0, 1.25, 1.5, 1.75, 2.0, 2.25 })
		{
			foreach (StyleKind k in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
			{
				foreach (CalcMode m in Each)
				{
					for (double x = 232.0; x < 1900.0; x = Math.Floor(x * 1.13) + 1.0)
					{
						CalcPlan p = CalcPlan.Make(new CalcPlan.Wish(m, k, x, Math.Max(CalcPlan.Least(m).Height - 66.0, x * 0.62), dpi, x > 700.0, x > 1500.0, 64));
						double fx = p.KeyH * dpi, fw = p.KeyW * dpi, fg = p.Gap * dpi, fy = p.Right.Y * dpi;
						if (Math.Abs(fx - Math.Round(fx)) + Math.Abs(fw - Math.Round(fw)) + Math.Abs(fg - Math.Round(fg)) + Math.Abs(fy - Math.Round(fy)) > 0.02)
						{
							off.Add($"{k} {m} {x} at {dpi}: {fw:0.##} x {fx:0.##}, gap {fg:0.##}, y {fy:0.##}");
						}
					}
				}
			}
		}
		t.Check("sizes: on whole pixels at 100 to 225 %", off.Count == 0, string.Join(" | ", off.Take(3)));
		long t0 = Stopwatch.GetTimestamp();
		for (int i = 0; i < 200; i++)
		{
			CalcPlan.Make(new CalcPlan.Wish(CalcMode.Programmer, StyleKind.Mac, 1920.0, 1032.0, 1.0, true, false, 64));
		}
		t.Note($"     a plan: {Stopwatch.GetElapsedTime(t0).TotalMilliseconds / 200.0 * 1000.0:0} \u00B5s");
	}

	// ----- movement, and rest

	private static void Moves(AppsDiagnostics.Test t)
	{
		CalcWindow w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
		w.QaMode(CalcMode.Basic, false);
		t.Rest(400);
		CalcKey seven = w.QaKeyOf("7");
		Type(w, "7");
		double lit = seven.QaPress.Lit, small = 1.0;
		for (int i = 0; i < 12; i++)
		{
			t.Rest(10);
			small = Math.Min(small, seven.QaPress.Size);
		}
		t.Check("moves: a key that is typed lights up at once and gives", lit > 0.95 && small < 0.98, $"{lit:0.00} {small:0.000}");
		t.Check("moves: and comes to rest", t.Until(() => seven.QaPress == (0.0, 1.0), 2500), seven.QaPress.ToString());
		Type(w, "+1\n");
		t.Rest(30);
		bool moved = !w.QaRests;
		t.Check("moves: the result comes into its place", moved && t.Until(() => w.QaRests, 2500));
		Type(w, "/0\n");
		double most = 0.0;
		for (int i = 0; i < 14; i++)
		{
			t.Rest(12);
			most = Math.Max(most, Math.Abs(w.QaFigureAt!.QaShake));
		}
		t.Check("moves: an error shakes the number", most > 2.0 && t.Until(() => w.QaRests, 2500), $"{most:0.0}");
		// (what the movement looks like, step by step)
		w.QaKey(Key.Escape);
		Type(w, "12*34");
		t.Until(() => w.QaRests, 2500);
		Sheet steps = new Sheet();
		foreach ((string what, string keys) in new[] { ("digit", "5"), ("equals", "\n"), ("error", "/0\n") })
		{
			Type(w, keys);
			for (int i = 0; i < 7; i++)
			{
				steps.Add(t.Shot(w), $"{what} {i}");
				t.Rest(1);
			}
			t.Until(() => w.QaRests, 2500);
		}
		steps.Save(t, "steps");
		(double x0, double w0) = w.QaSwitch.QaThumb;
		w.QaKey(Key.D2, alt: true);
		t.Rest(45);
		(double x1, _) = w.QaSwitch.QaThumb;
		t.Until(() => w.QaRests, 2500);
		(double x2, _) = w.QaSwitch.QaThumb;
		t.Check("moves: the thumb of the switch slides", x1 > x0 + 1.0 && x1 < x2 - 0.5 && w0 > 10.0, $"{x0:0} {x1:0.0} {x2:0}");
		w.QaKey(Key.D1, alt: true);
		t.Until(() => w.QaRests && !Frames.Moves, 3000);
		w.QaKey(Key.Escape);
		Type(w, "1");
		t.Until(() => w.QaRests && !Frames.Moves, 3000);
		SpringDiagnostics.Ways((n, good, said) => t.Check("moves: " + n, good, said), new[]
		{
			new SpringDiagnostics.Way("calculator: the kinds", () => w.QaKey(Key.D2, alt: true), () => w.QaKey(Key.D1, alt: true), () => w.QaSwitch.QaThumb.X),
			new SpringDiagnostics.Way("calculator: another kind", () => w.QaKey(Key.D2, alt: true), () => w.QaKey(Key.D1, alt: true), () => w.QaCome, () => w.QaSeen) { Anew = true },
			new SpringDiagnostics.Way("calculator: a digit more", () => w.QaFigureAt!.Show("12", false, false), () => w.QaFigureAt!.Show("1", false, false), () => w.QaFigureAt!.QaFirst),
			new SpringDiagnostics.Way("calculator: a key", () => w.QaKeyOf("7").QaPressed(true), () => w.QaKeyOf("7").QaPressed(false), () => w.QaKeyOf("7").QaPress.Size)
		});
		w.QaKey(Key.Escape);
		foreach (CalcMode m in Each)
		{
			w.QaMode(m, true);
			// (first everything that moves has to end: on a PC with few pictures a second a movement takes longer than it is meant to)
			t.Rest(60);
			t.Until(() => w.QaRests && !Frames.Moves, 8000);
			bool ended = w.QaRests && !Frames.Moves;
			(double per, string what) = QuietCount.During(300, 700);
			t.Check($"moves: {m} rests", ended && per < 12.0 && w.QaRests && !Frames.Moves, $"{per:0} a second: {what}");
		}
		foreach (CalcMode m in Each)
		{
			w.QaMode(m, true);
			w.QaKey(Key.Escape);
			t.Until(() => w.QaRests, 2500);
			List<double> keys = new List<double>();
			TimeSpan worked = Process.GetCurrentProcess().TotalProcessorTime;
			int gone = GC.CollectionCount(2);
			for (int i = 0; i < 60; i++)
			{
				long t0 = Stopwatch.GetTimestamp();
				Type(w, i % 3 == 2 ? "+" : "1");
				w.UpdateLayout();
				keys.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
			}
			double[] order = keys.OrderBy(x => x).ToArray();
			double work = (Process.GetCurrentProcess().TotalProcessorTime - worked).TotalMilliseconds / 60.0;
			t.Check($"moves: {m}, a typed key is quick", Math.Min(order[30], work) < 8.0, $"{order[30]:0.00} ms, {work:0.00} of work, {GC.CollectionCount(2) - gone} collections, the slowest {order[59]:0.0} and {order[58]:0.0}, number {keys.IndexOf(order[59])}");
			w.QaKey(Key.Escape);
		}
		t.Until(() => w.QaRests, 2500);
		t.Rest(200);
		int plans = w.QaDesk.QaPlans;
		t.Rest(300);
		t.Check("moves: no new plan while it rests", w.QaDesk.QaPlans == plans);
		w.QaMode(CalcMode.Basic, false);
		t.Until(() => w.QaRests, 2500);
		MotionMode was = Motion.UserMode;
		Motion.Mode = MotionMode.Off;
		try
		{
			w.QaKey(Key.Escape);
			Type(w, "5*5\n");
			bool still = w.QaRests && w.QaKeyOf("5").QaPress == (0.0, 1.0);
			w.QaKey(Key.D4, alt: true);
			string[] faint = w.QaDesk.Children.Cast<UIElement>().Where(e => e.Opacity != 1.0 && e is not CalcSaid).Select(e => e.GetType().Name + e.Opacity).ToArray();
			t.Check("moves: with movement switched off all is in its place at once", still && w.QaRests && faint.Length == 0, $"{still} {w.QaRests} {w.QaKeyOf("5").QaPress} {string.Join(' ', faint)}");
		}
		finally
		{
			Motion.Mode = was;
		}
		w.QaMode(CalcMode.Basic, false);
		w.Close();
	}

	// ----- full screen

	private static void Fulls(AppsDiagnostics.Test t)
	{
		PhotosFull.QaScreen = new System.Drawing.Rectangle(-9000, -7000, 1920, 1080);
		try
		{
			CalcWindow w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
			w.QaMode(CalcMode.Science, true);
			w.QaKey(Key.Escape);
			t.Rest(60);
			(double, double, double, double) was = (w.Left, w.Top, w.ActualWidth, w.ActualHeight);
			w.QaKey(Key.F11);
			t.Rest(600);
			nint h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
			t.Check("full: F11 fills the screen", w.QaFull && PhotosFull.Has(h) && Math.Abs(w.QaDesk.ActualWidth - 1920.0) < 1.0 && Math.Abs(w.QaDesk.ActualHeight - 1080.0) < 1.0, $"{w.QaDesk.ActualWidth} x {w.QaDesk.ActualHeight}");
			t.Check("full: nothing of it moves the window", System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(w.QaDesk));
			string wrong = Wrong(w, "full");
			t.Check("full: all in its place", wrong.Length == 0, wrong);
			Type(w, "12");
			w.QaKey(Key.Escape);
			bool stays = w.QaFull && w.QaTyped.Length == 0;
			SmallApp.Restyle();
			t.Rest(120);
			t.Check("full: another look while it is on", w.QaFull && Math.Abs(w.QaDesk.ActualWidth - 1920.0) < 1.0);
			w.QaMode(CalcMode.Programmer, true);
			t.Rest(60);
			wrong = Wrong(w, "full, programmer");
			t.Check("full: another mode", w.QaFull && wrong.Length == 0 && Math.Abs(w.QaDesk.ActualWidth - 1920.0) < 1.0, wrong);
			w.QaMode(CalcMode.Science, true);
			w.QaKey(Key.Escape);
			w.QaKey(Key.Escape);
			t.Rest(200);
			(double, double, double, double) now = (w.Left, w.Top, w.ActualWidth, w.ActualHeight);
			t.Check("full: Esc clears first, and leaves when there is nothing to clear", stays && !w.QaFull && !PhotosFull.Has(h));
			t.Check("full: size and place are as before", Near(now, was) && !w.Topmost && !System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(w.QaDesk), $"{was} {now}");
			t.Rest(500);
			wrong = Wrong(w, "after");
			t.Check("full: and so is what is in it", wrong.Length == 0, wrong);
			w.QaKey(Key.T, ctrl: true);
			w.QaKey(Key.F11);
			t.Rest(60);
			w.QaMode(CalcMode.Basic, true);
			w.QaKey(Key.F11);
			t.Rest(150);
			(double mw, double mh) = w.QaWants;
			t.Check("full: it stays on top when it was, and has the size of the mode it is in", w.Topmost && Math.Abs(w.ActualWidth - mw) < 1.0 && Math.Abs(w.ActualHeight - mh) < 1.0 && w.ActualWidth < 700.0, $"{w.ActualWidth} x {w.ActualHeight}");
			w.QaKey(Key.T, ctrl: true);
			w.QaKey(Key.F11);
			t.Rest(30);
			w.Close();
			t.Check("full: closed while it fills the screen", !PhotosFull.Has(h));
			w = t.Show(CalcWindow.ForTest(StyleKind.Mac, false));
			t.Check("full: that size was not kept", w.ActualWidth < 700.0, w.ActualWidth.ToString(CultureInfo.InvariantCulture));
			w.QaMode(CalcMode.Basic, false);
			w.Close();
		}
		finally
		{
			PhotosFull.QaScreen = null;
		}

		static bool Near((double, double, double, double) a, (double, double, double, double) b) => Math.Abs(a.Item1 - b.Item1) < 1.0 && Math.Abs(a.Item2 - b.Item2) < 1.0 && Math.Abs(a.Item3 - b.Item3) < 1.0 && Math.Abs(a.Item4 - b.Item4) < 1.0;
	}

	// ----- pictures: many on one sheet. Not one file for each: a program that writes a hundred pictures within a minute looks like one
	// that does harm, and a guard may take it away.

	private sealed class Sheet
	{
		private readonly List<(System.Windows.Media.Imaging.BitmapSource B, string Name)> _all = new List<(System.Windows.Media.Imaging.BitmapSource, string)>();

		internal void Add(System.Windows.Media.Imaging.BitmapSource b, string name) => _all.Add((b, name));

		// Side by side, and where each of them lies is told.
		internal void Save(AppsDiagnostics.Test t, string name)
		{
			const int most = 3000, gap = 12;
			int x = gap, y = gap, row = 0, wide = 0;
			List<(System.Windows.Media.Imaging.BitmapSource B, Rect At)> put = new List<(System.Windows.Media.Imaging.BitmapSource, Rect)>();
			List<string> said = new List<string>();
			foreach ((System.Windows.Media.Imaging.BitmapSource b, string n) in _all)
			{
				if (x > gap && x + b.PixelWidth + gap > most)
				{
					(x, y, row) = (gap, y + row + gap, 0);
				}
				put.Add((b, new Rect(x, y, b.PixelWidth, b.PixelHeight)));
				said.Add($"{n} {x},{y},{b.PixelWidth},{b.PixelHeight}");
				x += b.PixelWidth + gap;
				(row, wide) = (Math.Max(row, b.PixelHeight), Math.Max(wide, x));
			}
			if (put.Count == 0)
			{
				return;
			}
			System.Windows.Media.DrawingVisual v = new System.Windows.Media.DrawingVisual();
			using (System.Windows.Media.DrawingContext dc = v.RenderOpen())
			{
				dc.DrawRectangle(System.Windows.Media.Brushes.DimGray, null, new Rect(0.0, 0.0, wide, y + row + gap));
				foreach ((System.Windows.Media.Imaging.BitmapSource b, Rect at) in put)
				{
					dc.DrawImage(b, at);
				}
			}
			System.Windows.Media.Imaging.RenderTargetBitmap all = new System.Windows.Media.Imaging.RenderTargetBitmap(wide, y + row + gap, 96.0, 96.0, System.Windows.Media.PixelFormats.Pbgra32);
			all.Render(v);
			t.Save(all, name);
			t.Note($"     sheet {name}: {string.Join("; ", said)}");
			_all.Clear();
		}
	}

	// ----- pictures: every mode in every style, small, as it is, as large as the screen, and over all of it

	private static void Pictures(AppsDiagnostics.Test t)
	{
		PhotosFull.QaScreen = new System.Drawing.Rectangle(-9000, -7000, 1920, 1080);
		try
		{
			foreach (bool dark in new[] { true, false })
			{
				ShellTheme.ForceForTest(dark);
				foreach (StyleKind kind in new[] { StyleKind.Mac, StyleKind.Windows11, StyleKind.Windows81, StyleKind.Windows7 })
				{
					(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (kind == StyleKind.Mac, kind, kind);
					try
					{
						Sheet sheet = new Sheet();
						foreach (CalcMode m in Each)
						{
							Shoot(t, kind, dark, m, sheet);
						}
						sheet.Save(t, kind.ToString().ToLowerInvariant() + (dark ? "-dark" : "-light"));
					}
					finally
					{
						(WindowGlass.Qa, ShellStyle.ForTest, FilesLook.ForTest) = (false, null, null);
					}
				}
			}
		}
		finally
		{
			PhotosFull.QaScreen = null;
			ShellTheme.ForceForTest(true);
		}
		Plain(t);
		Contrast.Save(t, "contrast");
		t.Check("pictures", true);
	}

	private static readonly Sheet Contrast = new Sheet();

	// In high contrast: only this program is told that it is on.
	private static void Plain(AppsDiagnostics.Test t)
	{
		_ = SystemParameters.HighContrast;
		System.Reflection.FieldInfo? on = typeof(SystemParameters).GetField("_highContrast", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
		if (on == null)
		{
			t.Note("     no picture in high contrast");
			return;
		}
		on.SetValue(null, true);
		try
		{
			foreach (CalcMode m in Each)
			{
				CalcWindow w = CalcWindow.ForTest(StyleKind.Mac, false);
				w.QaMode(m, m == CalcMode.Convert);
				Size s = CalcPlan.Usual(StyleKind.Mac, m);
				t.Show(w, s.Width + (m == CalcMode.Convert ? CalcPlan.PastWide : 0.0), s.Height);
				Type(w, "12+34");
				t.Rest(400);
				Contrast.Add(t.Shot(w), m.ToString());
				w.QaMode(m, false);
				w.Close();
			}
		}
		finally
		{
			on.SetValue(null, false);
		}
	}

	private static void Shoot(AppsDiagnostics.Test t, StyleKind kind, bool dark, CalcMode m, Sheet sheet)
	{
		string name = m.ToString();
		bool all = dark || kind == StyleKind.Mac;
		CalcWindow w = CalcWindow.ForTest(kind, kind != StyleKind.Windows81);
		w.QaMode(m, false);
		Size begin = CalcPlan.Usual(kind, m);
		t.Show(w, begin.Width, begin.Height);
		w.QaKey(Key.Escape);
		switch (m)
		{
		case CalcMode.Basic:
			Type(w, "1250+24%");
			break;
		case CalcMode.Science:
			Type(w, "1/3*12345678\n2(3+4)^2\nsin(30)+1,5\n");
			break;
		case CalcMode.Programmer:
			w.QaKey(Key.F5);
			Type(w, "DEAD<<10|BEEF\n");
			break;
		default:
			w.QaKind("length");
			w.QaKey(Key.Escape);
			Type(w, "12*2.5");
			break;
		}
		void Save(string size)
		{
			t.Rest(20);
			t.Until(() => w.QaRests, 1500);
			// (Those as large as a screen are there for how they are composed: half as large. Taken whole and made smaller after that: drawn at
			// half the resolution the large number is not there at all.)
			System.Windows.Media.Imaging.BitmapSource b = t.Shot(w);
			sheet.Add(w.ActualWidth > 1500.0 ? new System.Windows.Media.Imaging.TransformedBitmap(b, new System.Windows.Media.ScaleTransform(0.5, 0.5)) : b, name + " " + size);
		}
		t.Rest(350);
		if (m == CalcMode.Basic && all)
		{
			w.QaKeyOf("8").Flash();
			w.QaKeyOf("+").Flash();
			t.Rest(60);
			sheet.Add(t.Shot(w), name + " pressed");
			t.Rest(500);
		}
		Save("usual");
		if (m == CalcMode.Basic && all)
		{
			CalcWindow.CopyForTest = _ => { };
			w.QaKey(Key.C, ctrl: true);
			t.Rest(250);
			sheet.Add(t.Shot(w), name + " copied");
			CalcWindow.CopyForTest = null;
			t.Until(() => !w.QaCopied);
		}
		if (m == CalcMode.Convert && all)
		{
			w.QaKey(Key.F5);
			t.Rest(300);
			Save("list");
			w.QaKey(Key.Escape);
		}
		if (!all)
		{
			w.Close();
			return;
		}
		(double W, double H) usual = (begin.Width, begin.Height);
		Size least = CalcPlan.Least(m);
		(w.Width, w.Height) = (least.Width, least.Height);
		Save("small");
		(w.Width, w.Height) = usual;
		w.QaMode(m, true);
		t.Rest(40);
		if (kind == StyleKind.Mac)
		{
			Save("history");
		}
		(w.Width, w.Height) = (1920.0, 1032.0);
		Save("enlarged");
		(w.Width, w.Height) = (usual.W + CalcPlan.PastWide, usual.H);
		t.Rest(20);
		w.QaKey(Key.F11);
		t.Rest(60);
		Save("full screen");
		w.QaKey(Key.F11);
		if (m == CalcMode.Programmer)
		{
			w.QaKey(Key.F6);
		}
		w.QaMode(m, false);
		w.Close();
		t.Rest(15);
	}
}
