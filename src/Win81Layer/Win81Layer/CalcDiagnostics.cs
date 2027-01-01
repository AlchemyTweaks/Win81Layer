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
		foreach ((string name, Action<AppsDiagnostics.Test> part) in new (string, Action<AppsDiagnostics.Test>)[] { ("table", Table), ("random", Rough), ("speed", Speed), ("window", Window_), ("pictures", Pictures) })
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

	private static void Speed(AppsDiagnostics.Test t)
	{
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

		// memory and the last answer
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

		// long ones fit
		w.QaKey(Key.Escape);
		Type(w, "1234567890123456789012345678*-1.5\n");
		t.Rest(40);
		t.Check("window: 28 digits are there and fit", w.QaShown == "\u22121,851,851,835,185,185,183,518,518,517" && w.QaFigure >= 11.0, w.QaShown + " in " + w.QaFigure);
		w.QaMenus();
		(double one, _) = w.QaWants;
		w.QaMode(true, true);
		(double two, _) = w.QaWants;
		t.Check("window: wider with more on it", two > one + 400.0, $"{one} {two}");
		t.Check("window: every key has a name", w.QaKeys.All(k => System.Windows.Automation.AutomationProperties.GetName(k).Length > 0 && k.Height >= 28.0));
		had = w.QaPast;
		w.QaMode(false, false);
		w.Close();
		t.Rest(30);
		w = t.Show(CalcWindow.ForTest(StyleKind.Windows11, false));
		t.Check("window: the history is there again", w.QaPast == Math.Min(50, had) && had > 5, had.ToString());
		w.Close();
	}

	private static void Pictures(AppsDiagnostics.Test t)
	{
		CalcWindow Made(StyleKind k, bool g, bool all)
		{
			CalcWindow w = CalcWindow.ForTest(k, g);
			w.QaMode(all, all);
			return w;
		}
		t.Pictures((k, g) => Made(k, g, false), w => Type((CalcWindow)w, "1250+24%"));
		t.Pictures((k, g) => Made(k, g, true), delegate(Window w)
		{
			Type((CalcWindow)w, "1/3*12345678\n2(3+4)^2\nsin(30)+1,5");
		}, tag: "all");
		t.Check("pictures", true);
	}
}
