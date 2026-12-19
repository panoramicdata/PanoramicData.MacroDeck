using SkiaSharp;
using System.Globalization;

namespace PanoramicData.MacroDeck;

/// <summary>One question: the lowest digit on an edge whose tick the user can see whole.</summary>
public sealed record MacroDeckCalibrationQuestion(int Key, MacroDeckEdge Edge)
{
	/// <summary>The edge's name, as the ruler shows it.</summary>
	public string Name => MacroDeckCalibration.Name(Edge);
}

/// <summary>
/// Finds where the key windows fall on the panel, as seen from where the user sits, on the device itself. The
/// calibration ruler (<see cref="MacroDeckCalibration"/>) is the panel background, with a marker on each outer edge of
/// the block of keys (Left, Top, Right, Bottom). For each in turn, a key with no marker shows the edge's name and a
/// digit: turning the big knob changes the digit, pressing it confirms the digit, and the first button goes back.
/// </summary>
/// <remarks>
/// Flash: the ruler is one panel background write (<see cref="MacroDeckDevice.SetPanelBackground"/>), made by
/// <see cref="Begin"/> unless the ruler is already on show, so further rounds (another viewpoint, or a retry) on the same
/// open device cost none. Every question is answered on a key image, which does not touch the flash. The program then
/// writes its own background back: a second write. A reconnect wakes the device, which blanks the panel, so it costs one
/// more.
/// </remarks>
public sealed class MacroDeckCalibrator
{
	private readonly MacroDeckDevice _device;
	private readonly List<string> _answers = [];
	private readonly TimeProvider _clock;
	private DateTimeOffset _lastPress = DateTimeOffset.MinValue;

	/// <summary>A calibration of the device's panel; nothing is sent until <see cref="Begin"/>.</summary>
	public MacroDeckCalibrator(MacroDeckDevice device)
		: this(device, TimeProvider.System)
	{
	}

	/// <summary>A calibration of the device's panel, timing presses on the clock given.</summary>
	public MacroDeckCalibrator(MacroDeckDevice device, TimeProvider clock)
	{
		_device = device ?? throw new ArgumentNullException(nameof(device));
		_clock = clock ?? throw new ArgumentNullException(nameof(clock));
		Panel = device.Profile.Panel ?? throw new ArgumentException($"The {device.Profile.Name} has no panel to calibrate.", nameof(device));
		Questions = [.. new[] { MacroDeckEdge.Left, MacroDeckEdge.Top, MacroDeckEdge.Right, MacroDeckEdge.Bottom }
			.Select(edge => new MacroDeckCalibrationQuestion(MacroDeckCalibration.KeyFor(Panel, edge), edge))];
		var marked = Questions.Select(q => q.Key).ToHashSet();
		PromptKey = Enumerable.Range(0, Panel.Keys.Count).First(key => !marked.Contains(key));
	}

	/// <summary>The digit each question starts at: the middle of the ruler, near the estimated edge.</summary>
	public const int StartDigit = 5;

	/// <summary>A knob press this soon after the last one is ignored, so one press never confirms two answers.</summary>
	public static TimeSpan PressInterval => TimeSpan.FromMilliseconds(600);

	/// <summary>The panel the ruler is drawn for, with its estimated windows.</summary>
	public MacroDeckPanel Panel { get; }

	/// <summary>The questions, in order: Left, Top, Right, Bottom.</summary>
	public IReadOnlyList<MacroDeckCalibrationQuestion> Questions { get; }

	/// <summary>The key the questions are shown on: one with no marker, so it hides none of the ruler being read.</summary>
	public int PromptKey { get; }

	/// <summary>The codes confirmed so far, such as Left6, one per question answered.</summary>
	public IReadOnlyList<string> Answers => _answers;

	/// <summary>The question being asked, or null once every question is answered.</summary>
	public MacroDeckCalibrationQuestion? Current => Done ? null : Questions[_answers.Count];

	/// <summary>The digit shown for the current question.</summary>
	public int Digit { get; private set; } = StartDigit;

	/// <summary>Whether every question is answered.</summary>
	public bool Done => _answers.Count == Questions.Count;

	/// <summary>Shows the ruler (a flash write unless it is already on show) and asks the first question.</summary>
	public void Begin()
	{
		using var ruler = MacroDeckCalibration.Ruler(Panel);
		_device.SetPanelBackground(MacroDeckImage.EncodePanel(_device.Profile, ruler));
		_answers.Clear();
		Digit = StartDigit;
		Show();
	}

	/// <summary>
	/// Takes one input: a turn of the big knob changes the digit, a press of it confirms, a press of the first button
	/// goes back. Returns whether the input was used.
	/// </summary>
	public bool Handle(MacroDeckInput input)
	{
		ArgumentNullException.ThrowIfNull(input);
		switch (input)
		{
			case { Control: MacroDeckControl.KnobTurn, Index: 0 } when !Done:
				Digit = Math.Clamp(Digit + (input.Kind == MacroDeckInputKind.TurnRight ? 1 : -1), 0, MacroDeckCalibration.Digits - 1);
				Show();
				return true;
			case { Control: MacroDeckControl.KnobPress, Index: 0, Kind: MacroDeckInputKind.Down } when !Done:
				if (Bounced())
				{
					return false;
				}

				_answers.Add(Current!.Name + Digit.ToString(CultureInfo.InvariantCulture));
				Digit = StartDigit;
				Show();
				return true;
			case { Control: MacroDeckControl.Button, Index: 0, Kind: MacroDeckInputKind.Down } when _answers.Count > 0:
				_answers.RemoveAt(_answers.Count - 1);
				Digit = StartDigit;
				Show();
				return true;
			default:
				return false;
		}
	}

	/// <summary>Reads input and handles it until every question is answered or the token is cancelled.</summary>
	public void Run(CancellationToken cancellationToken)
	{
		while (!Done)
		{
			cancellationToken.ThrowIfCancellationRequested();
			foreach (var input in _device.ReadInput(250))
			{
				Handle(input);
			}
		}
	}

	/// <summary>Each key's window from the answers, in key order, spread evenly over the block they measure.</summary>
	public IReadOnlyList<MacroDeckRegion> Windows()
	{
		if (!Done)
		{
			throw new InvalidOperationException("Not every question is answered yet.");
		}

		var edges = Questions.Zip(_answers, (question, answer) => (question.Edge, Value: (int)Math.Round(MacroDeckCalibration.Edge(Panel, answer)!.Value)))
			.ToDictionary(x => x.Edge, x => x.Value);
		var rows = MacroDeckCalibration.Rows(Panel);
		var block = new MacroDeckRegion(
			edges[MacroDeckEdge.Left],
			edges[MacroDeckEdge.Top],
			edges[MacroDeckEdge.Right] - edges[MacroDeckEdge.Left],
			edges[MacroDeckEdge.Bottom] - edges[MacroDeckEdge.Top]);
		var width = (int)Math.Round(Panel.Keys.Average(k => k.Window.Width));
		var height = (int)Math.Round(Panel.Keys.Average(k => k.Window.Height));
		return MacroDeckCalibration.EvenWindows(Panel.Keys.Count / rows, rows, block, width, height);
	}

	/// <summary>
	/// The panel with the measured windows for the viewpoint (<see cref="MacroDeckPanel.WithWindows"/>). To keep a
	/// calibration, save <see cref="Windows"/> per device, such as by serial number, and apply it with WithWindows.
	/// </summary>
	public MacroDeckPanel Apply(MacroDeckPanel panel, MacroDeckViewpoint viewpoint)
	{
		ArgumentNullException.ThrowIfNull(panel);
		return panel.WithWindows(viewpoint, Windows());
	}

	/// <summary>
	/// A key image of up to three short lines of text, each as large as fits, for instructions and summaries around a
	/// calibration.
	/// </summary>
	public static byte[] TextKey(MacroDeckProfile profile, params string[] lines)
	{
		ArgumentNullException.ThrowIfNull(profile);
		ArgumentNullException.ThrowIfNull(lines);
		var size = profile.KeyImageSize;
		var count = Math.Clamp(lines.Length, 1, 3);
		var height = size / (float)count;
		using var bitmap = new SKBitmap(size, size);
		using (var canvas = new SKCanvas(bitmap))
		{
			canvas.Clear(SKColors.Black);
			using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
			for (var line = 0; line < Math.Min(3, lines.Length); line++)
			{
				using var font = Fitted(lines[line], height * 0.95f, size * 0.95f);
				canvas.DrawText(lines[line], size / 2f, (height * line) + (height / 2f) + (font.Size * 0.35f), SKTextAlign.Center, font, white);
			}
		}

		return MacroDeckImage.Encode(profile, bitmap);
	}

	/// <summary>The word the placement diagram shows for a viewpoint: R-HAND, FRONT or L-HAND.</summary>
	public static string PlacementWord(MacroDeckViewpoint viewpoint)
	{
		return viewpoint switch
		{
			MacroDeckViewpoint.RightHanded => "R-HAND",
			MacroDeckViewpoint.Front => "FRONT",
			_ => "L-HAND",
		};
	}

	/// <summary>
	/// A key image showing where to put the device before a round, seen from above with the user at the bottom: a white
	/// keyboard bar, a white mouse dot and the device as a cyan box (to the left of the mouse for right-handed, centred
	/// in front for front, to the right of the mouse for left-handed), under the viewpoint's word in yellow.
	/// </summary>
	public static byte[] PlacementKey(MacroDeckProfile profile, MacroDeckViewpoint viewpoint)
	{
		ArgumentNullException.ThrowIfNull(profile);
		using var bitmap = PlacementDiagram(profile.KeyImageSize, viewpoint);
		return MacroDeckImage.Encode(profile, bitmap);
	}

	/// <summary>The placement diagram (<see cref="PlacementKey"/>) as a square bitmap of the size given. The caller disposes it.</summary>
	public static SKBitmap PlacementDiagram(int size, MacroDeckViewpoint viewpoint)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(size, 16);
		var bitmap = new SKBitmap(size, size);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Black);
		using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
		using var cyan = new SKPaint { Color = SKColors.Cyan, IsAntialias = true };
		using var yellow = new SKPaint { Color = SKColors.Yellow, IsAntialias = true };
		var word = PlacementWord(viewpoint);
		using (var font = Fitted(word, size * 0.3f, size * 0.95f))
		{
			canvas.DrawText(word, size / 2f, size * 0.27f, SKTextAlign.Center, font, yellow);
		}

		// Drawn on a 64-unit grid, mirrored for the left-handed view.
		canvas.Scale(size / 64f);
		if (viewpoint == MacroDeckViewpoint.LeftHanded)
		{
			canvas.Translate(64, 0);
			canvas.Scale(-1, 1);
		}

		if (viewpoint == MacroDeckViewpoint.Front)
		{
			canvas.DrawRect(SKRect.Create(24, 22, 16, 18), cyan);
			canvas.DrawRect(SKRect.Create(14, 47, 36, 9), white);
			canvas.DrawCircle(57, 52, 5, white);
		}
		else
		{
			canvas.DrawRect(SKRect.Create(1, 47, 30, 9), white);
			canvas.DrawRect(SKRect.Create(34, 38, 15, 20), cyan);
			canvas.DrawCircle(57, 51, 5, white);
		}

		canvas.Flush();
		return bitmap;
	}

	// Whether this press is too soon after the last; the time of every press counts, used or not.
	private bool Bounced()
	{
		var now = _clock.GetUtcNow();
		var bounced = now - _lastPress < PressInterval;
		_lastPress = now;
		return bounced;
	}

	// Draws the question on the prompt key, or DONE and the answers once every question is answered.
	private void Show()
	{
		var image = Current is { } question
			? Prompt(_device.Profile, question.Name, Digit)
			: TextKey(_device.Profile, "DONE", string.Join(' ', _answers.Take(2)), string.Join(' ', _answers.Skip(2)));
		_device.SetKeyImage(PromptKey, image);
	}

	// The edge's name with a question mark, and the digit, large.
	private static byte[] Prompt(MacroDeckProfile profile, string name, int digit)
	{
		var size = profile.KeyImageSize;
		using var bitmap = new SKBitmap(size, size);
		using (var canvas = new SKCanvas(bitmap))
		{
			canvas.Clear(SKColors.Black);
			using var small = Fitted(name + "?", size * 0.35f, size * 0.95f);
			using var large = new SKFont(Typeface(), size * 0.62f);
			using var yellow = new SKPaint { Color = SKColors.Yellow, IsAntialias = true };
			using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
			canvas.DrawText(name + "?", size / 2f, size * 0.32f, SKTextAlign.Center, small, yellow);
			canvas.DrawText(digit.ToString(CultureInfo.InvariantCulture), size / 2f, size * 0.92f, SKTextAlign.Center, large, white);
		}

		return MacroDeckImage.Encode(profile, bitmap);
	}

	private static SKTypeface Typeface()
	{
		return SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold) ?? SKTypeface.Default;
	}

	// A font at the size given, or smaller so that the text fits the width.
	private static SKFont Fitted(string text, float size, float width)
	{
		var font = new SKFont(Typeface(), size);
		var measured = font.MeasureText(text);
		if (measured > width)
		{
			font.Size = size * width / measured;
		}

		return font;
	}
}
