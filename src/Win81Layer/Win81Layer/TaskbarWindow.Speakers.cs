using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

#nullable enable

namespace Win81Layer;

// The two profiles of the speakers (SpeakerProfiles) in the volume flyout, under the output devices: a row each with a tick on
// the one the speakers are in, the reminder about their own knobs, and the way back.
public partial class TaskbarWindow
{
	internal SpeakerProfiles.IWorld SpeakerWorld = new SpeakerProfiles.Real();

	internal SpeakerProfiles.State? QaSpeakers;

	// As last read, so that the flyout opens at its right height.
	private static SpeakerProfiles.State? s_speakers;

	private StackPanel? _speakers;

	private (Button Row, TextBlock Name, Path Tick, SpeakerProfiles.Kind Kind)[] _speakerRows = Array.Empty<(Button, TextBlock, Path, SpeakerProfiles.Kind)>();

	private TextBlock? _speakerNote;

	private Button? _speakerBack;

	private TextBlock? _speakerBackWord;

	// What the last click has to say when it did not work, until the flyout closes.
	private string _speakerSaid = "";

	private bool _speakerBusy;

	private static SpeakerProfiles.State? ReadSpeakers(SpeakerProfiles.IWorld w) => SettingsStore.FastSnapshot.SpeakerButtons ? SpeakerProfiles.Look(w) : null;

	// null: they are switched off in PC settings.
	private void ShowSpeakers(SpeakerProfiles.State? s)
	{
		if (s == null)
		{
			if (_speakers != null)
			{
				_speakers.Visibility = Visibility.Collapsed;
			}
			return;
		}
		if (_speakers == null)
		{
			MakeSpeakers();
		}
		_speakers!.Visibility = Visibility.Visible;
		foreach ((Button row, TextBlock name, Path tick, SpeakerProfiles.Kind kind) in _speakerRows)
		{
			bool on = s.On == kind;
			tick.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
			name.Text = SpeakerProfiles.NameOf(kind);
			AutomationProperties.SetName(row, SpeakerProfiles.T("Speaker profile: ", "Προφίλ ηχείων: ") + name.Text);
			row.ToolTip = AutomationProperties.GetName(row);
			name.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
			AutomationProperties.SetItemStatus(row, on ? SpeakerProfiles.T("In use", "Ενεργό") : "");
		}
		AppSettings set = SettingsStore.FastSnapshot;
		string note = s.On == SpeakerProfiles.Kind.None ? "" : SpeakerProfiles.NoteOf(s.On, set);
		string loud = s.On == SpeakerProfiles.Kind.None || (s.Volume == 100 && !s.Muted) ? "" : s.Muted ? SpeakerProfiles.T("The speakers are muted.", "Τα ηχεία είναι σε σίγαση.") : SpeakerProfiles.T("The volume is " + s.Volume + ", the profile has it at 100.", "Η ένταση είναι " + s.Volume + ", το προφίλ τη θέλει 100.");
		_speakerNote!.Text = _speakerSaid.Length > 0 ? _speakerSaid : !s.Found ? s.Why : string.Join("\n", new[] { note.Length > 0 ? SpeakerProfiles.T("On the speakers: ", "Πάνω στα ηχεία: ") + note : "", loud }.Where(x => x.Length > 0));
		_speakerNote.SetResourceReference(TextBlock.ForegroundProperty, _speakerSaid.Length > 0 || !s.Found ? "TB.Ink" : "TB.FlyoutSecondaryInk");
		_speakerBackWord!.Text = SpeakerProfiles.T("Restore", "Επαναφορά");
		AutomationProperties.SetName(_speakerBack!, SpeakerProfiles.T("Restore the sound to how it was before the first profile", "Επαναφορά του ήχου όπως ήταν πριν από το πρώτο προφίλ"));
		_speakerBack!.ToolTip = SpeakerProfiles.T("As it was before the first profile", "Όπως ήταν πριν από το πρώτο προφίλ");
		_speakerBack!.Visibility = s.CanRestore ? Visibility.Visible : Visibility.Collapsed;
		((FrameworkElement)_speakerNote.Parent).Visibility = _speakerNote.Text.Length > 0 || s.CanRestore ? Visibility.Visible : Visibility.Collapsed;
	}

	private double SpeakersDip()
	{
		if (_speakers is not { Visibility: Visibility.Visible })
		{
			return 0.0;
		}
		_speakers.Measure(new Size(Math.Max(100.0, VolumeFlyoutRoot.Width - 2.0), double.PositiveInfinity));
		return _speakers.DesiredSize.Height;
	}

	private void MakeSpeakers()
	{
		StackPanel all = _speakers = new StackPanel();
		Border line = new Border { Height = 1.0, Margin = new Thickness(11.0, 4.0, 11.0, 3.0), SnapsToDevicePixels = true };
		line.SetResourceReference(Border.BackgroundProperty, "TB.FlyoutDivider");
		all.Children.Add(line);
		_speakerRows = new[]
		{
			SpeakerRow(SpeakerProfiles.Kind.Music, "24 bit, 44.1 kHz", "M 9,17.5 L 9,5.5 L 19.5,3.5 L 19.5,15.5 M 9,17.5 A 2.6,2.6 0 1 1 3.8,17.5 A 2.6,2.6 0 1 1 9,17.5 M 19.5,15.5 A 2.6,2.6 0 1 1 14.3,15.5 A 2.6,2.6 0 1 1 19.5,15.5"),
			SpeakerRow(SpeakerProfiles.Kind.Movies, "24 bit, 48 kHz", "M 3.5,5 L 20.5,5 L 20.5,19 L 3.5,19 Z M 8,5 L 8,19 M 16,5 L 16,19 M 3.5,9.7 L 8,9.7 M 3.5,14.3 L 8,14.3 M 16,9.7 L 20.5,9.7 M 16,14.3 L 20.5,14.3")
		};
		foreach ((Button row, _, _, _) in _speakerRows)
		{
			all.Children.Add(row);
		}
		Grid under = new Grid { Margin = new Thickness(51.0, 2.0, 11.0, 4.0) };
		under.ColumnDefinitions.Add(new ColumnDefinition());
		under.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		_speakerNote = new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0.0, 0.0, 6.0, 1.0) };
		under.Children.Add(_speakerNote);
		TextBlock back = _speakerBackWord = new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = 12.0, VerticalAlignment = VerticalAlignment.Center };
		back.SetResourceReference(TextBlock.ForegroundProperty, "TB.SoundLink");
		_speakerBack = new Button { Content = back, Style = (Style)base.Resources["FlyoutRow"], Height = 26.0, Padding = new Thickness(8.0, 0.0, 8.0, 1.0), VerticalAlignment = VerticalAlignment.Top };
		_speakerBack.Click += delegate { _ = SetSpeakers(SpeakerProfiles.Kind.None); };
		Grid.SetColumn(_speakerBack, 1);
		under.Children.Add(_speakerBack);
		all.Children.Add(under);
		VolumeBodyPanel.Children.Insert(VolumeBodyPanel.Children.IndexOf(OutputList) + 1, all);
	}

	private (Button, TextBlock, Path, SpeakerProfiles.Kind) SpeakerRow(SpeakerProfiles.Kind kind, string how, string glyph)
	{
		Grid g = new Grid();
		foreach (GridLength w in new[] { new GridLength(32.0), new GridLength(8.0), new GridLength(1.0, GridUnitType.Star), GridLength.Auto, new GridLength(24.0) })
		{
			g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
		}
		void Put(UIElement e, int column)
		{
			Grid.SetColumn(e, column);
			g.Children.Add(e);
		}
		TextBlock Words(string text, string ink)
		{
			TextBlock t = new TextBlock { Text = text, FontFamily = new FontFamily("Segoe UI"), FontSize = 12.0, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0.0, 0.0, 0.0, 1.0), IsHitTestVisible = false };
			t.SetResourceReference(TextBlock.ForegroundProperty, ink);
			return t;
		}
		Canvas c = new Canvas { Width = 24.0, Height = 24.0 };
		c.Children.Add(new Path { Style = (Style)base.Resources["FlyoutStroke"], Data = Geometry.Parse(glyph) });
		Put(new Viewbox { Style = (Style)base.Resources["FlyoutGlyph16"], Child = c }, 0);
		TextBlock name = Words(SpeakerProfiles.NameOf(kind), "TB.Ink");
		Put(name, 2);
		TextBlock small = Words(how, "TB.FlyoutSecondaryInk");
		small.Margin = new Thickness(8.0, 0.0, 4.0, 1.0);
		Put(small, 3);
		Path tick = new Path { Data = MenuGlyphs.Tick, Width = 12.0, Height = 10.0, Stretch = Stretch.None, StrokeThickness = MenuGlyphs.Stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
		tick.SetResourceReference(Shape.StrokeProperty, "TB.Ink");
		Put(tick, 4);
		Button row = new Button { Content = g, Style = (Style)base.Resources["FlyoutRow"], Height = 32.0, Padding = new Thickness(11.0, 0.0, 11.0, 0.0) };
		row.Click += delegate { _ = SetSpeakers(kind); };
		return (row, name, tick, kind);
	}

	// 0 back, 1 music, 2 films
	internal Task QaSpeakersClick(int which) => SetSpeakers((SpeakerProfiles.Kind)which);

	internal string QaSpeakersSays => (_speakerRows.Where(r => r.Tick.Visibility == Visibility.Visible).Select(r => r.Kind).FirstOrDefault()) + "|" + _speakerNote?.Text;

	// None: back to how it was. Everything that talks to Windows is off the UI thread; the tick comes from what is read after.
	private async Task SetSpeakers(SpeakerProfiles.Kind kind)
	{
		if (_speakerBusy || _volumeSwitching || _speakers == null)
		{
			return;
		}
		_speakerBusy = _volumeSwitching = true;
		_speakers.Opacity = 0.6;
		SpeakerProfiles.IWorld w = SpeakerWorld;
		try
		{
			(SpeakerProfiles.Result r, SpeakerProfiles.State now) = await Task.Run(delegate
			{
				SpeakerProfiles.Result x = kind == SpeakerProfiles.Kind.None ? SpeakerProfiles.Restore(w) : SpeakerProfiles.Apply(w, kind);
				return (x, SpeakerProfiles.Look(w));
			});
			_speakerSaid = r.Done ? (kind == SpeakerProfiles.Kind.None ? SpeakerProfiles.T("The sound is as it was before the first profile.", "Ο ήχος είναι όπως ήταν πριν από το πρώτο προφίλ.") : "") : r.Text;
			s_speakers = now;
			_volumeRefreshToken++;   // (a reading that began before the change says the old things)
			ShowSpeakers(now);
			ApplyVolumeFlyoutLayout(animate: false);
			if (QaAudioSink == null)
			{
				_audio.Reset();
				SyncMasterVolume();
				_volumeLastInventoryMs = 0L;
				await RefreshVolumeInventoryAsync(force: true);
			}
		}
		catch (Exception ex)
		{
			Logger.Log("Speakers: " + ex.Message);
		}
		finally
		{
			_speakerBusy = _volumeSwitching = false;
			_speakers.Opacity = 1.0;
		}
	}
}
