using PanoramicData.MacroDeck;
using SkiaSharp;

namespace PanoramicData.MacroDeck.Test;

public class CalibratorTests
{
	private static MacroDeckProfile V3 => MacroDeckProfiles.SoomfonSe;

	private static string Tag(byte[] report)
	{
		return System.Text.Encoding.ASCII.GetString(report, 6, 3);
	}

	private static MacroDeckInput Turn(bool right)
	{
		return new MacroDeckInput(MacroDeckControl.KnobTurn, 0, right ? MacroDeckInputKind.TurnRight : MacroDeckInputKind.TurnLeft);
	}

	private static MacroDeckInput Press => new(MacroDeckControl.KnobPress, 0, MacroDeckInputKind.Down);

	private readonly ManualTimeProvider _clock = new();

	private MacroDeckCalibrator Calibrator(MacroDeckDevice device)
	{
		return new MacroDeckCalibrator(device, _clock);
	}

	// Turns from the start digit to the digit, then confirms it, a second after the last press.
	private void Answer(MacroDeckCalibrator calibrator, int digit)
	{
		_clock.Advance(TimeSpan.FromSeconds(1));
		for (var d = MacroDeckCalibrator.StartDigit; d != digit; d += digit > d ? 1 : -1)
		{
			calibrator.Handle(Turn(digit > d)).Should().BeTrue();
		}

		calibrator.Handle(Press).Should().BeTrue();
	}

	[Fact]
	public void It_asks_left_top_right_bottom_on_a_key_with_no_marker()
	{
		using var device = new MacroDeckDevice(V3, new FakeTransport());
		var calibrator = Calibrator(device);
		calibrator.Questions.Select(q => (q.Name, q.Key)).Should().Equal(("Left", 3), ("Top", 0), ("Right", 2), ("Bottom", 5));
		calibrator.PromptKey.Should().Be(1);
	}

	[Fact]
	public void Begin_writes_the_ruler_once_and_draws_the_question_on_the_prompt_key()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		var calibrator = Calibrator(device);
		calibrator.Begin();
		transport.Written.Count(r => Tag(r) == "LOG").Should().Be(1);
		transport.Written.Where(r => Tag(r) == "BAT").Select(r => r[13]).Should().Equal([2], "key 2 has no marker");
		calibrator.Begin();
		transport.Written.Count(r => Tag(r) == "LOG").Should().Be(1, "the ruler is already on show, so no second flash write");
	}

	[Fact]
	public void The_knob_sets_the_digit_and_a_press_confirms_without_any_flash_write()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		var calibrator = Calibrator(device);
		calibrator.Begin();
		var flash = transport.Written.Count(r => Tag(r) == "LOG");
		calibrator.Handle(Turn(true));
		calibrator.Digit.Should().Be(6);
		for (var i = 0; i < 12; i++)
		{
			calibrator.Handle(Turn(true));
		}

		calibrator.Digit.Should().Be(9, "the digits stop at 9");
		_clock.Advance(TimeSpan.FromSeconds(1));
		calibrator.Handle(Press);
		calibrator.Answers.Should().Equal("Left9");
		calibrator.Current!.Name.Should().Be("Top");
		calibrator.Digit.Should().Be(MacroDeckCalibrator.StartDigit);
		calibrator.Handle(new MacroDeckInput(MacroDeckControl.Button, 0, MacroDeckInputKind.Down)).Should().BeTrue();
		calibrator.Answers.Should().BeEmpty("the first button goes back a question");
		calibrator.Handle(new MacroDeckInput(MacroDeckControl.KnobTurn, 1, MacroDeckInputKind.TurnRight)).Should().BeFalse("only the big knob answers");
		transport.Written.Count(r => Tag(r) == "LOG").Should().Be(flash);
		transport.Written.Select(Tag).Should().NotContain(["DIS", "CLE"]);
	}

	[Fact]
	public void The_answers_place_every_window_on_an_even_pitch()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		var calibrator = Calibrator(device);
		calibrator.Begin();
		foreach (var digit in new[] { 3, 7, 4, 6 })
		{
			Answer(calibrator, digit);
		}

		calibrator.Done.Should().BeTrue();
		calibrator.Answers.Should().Equal("Left3", "Top7", "Right4", "Bottom6");
		transport.Written.Last(r => Tag(r) == "BAT")[13].Should().Be(2, "the prompt key shows DONE and the answers");
		calibrator.Handle(Press).Should().BeFalse("a finished round ignores the knob");
		calibrator.Handle(Turn(true)).Should().BeFalse();
		var windows = calibrator.Windows();
		var panel = V3.Panel!;

		// Edges: Left3 is 5 pixels outside the estimate, less half a step; Top7 is 7 inside; Right4 2 outside; Bottom6 4 inside.
		windows[0].X.Should().Be((int)Math.Round(panel.Keys[3].Window.X - 5 - 1.5));
		windows[0].Y.Should().Be((int)Math.Round(panel.Keys[0].Window.Y + 7 - 1.5));
		(windows[2].X + windows[2].Width).Should().Be((int)Math.Round(panel.Keys[2].Window.X + panel.Keys[2].Window.Width + 2 + 1.5));
		(windows[5].Y + windows[5].Height).Should().Be((int)Math.Round(panel.Keys[5].Window.Y + panel.Keys[5].Window.Height - 4 + 1.5));
		windows[3].X.Should().Be(windows[0].X);
		(windows[1].X - windows[0].X).Should().BeCloseTo(windows[2].X - windows[1].X, 1);
	}

	[Fact]
	public void Apply_stores_the_windows_for_the_viewpoint()
	{
		using var device = new MacroDeckDevice(V3, new FakeTransport());
		var calibrator = Calibrator(device);
		calibrator.Begin();
		foreach (var digit in new[] { 3, 5, 5, 5 })
		{
			Answer(calibrator, digit);
		}

		var panel = V3.Panel!;
		var windows = calibrator.Windows();
		var front = calibrator.Apply(panel, MacroDeckViewpoint.Front);
		front.Windows(MacroDeckViewpoint.Front).Should().Equal(windows);
		front.Windows(MacroDeckViewpoint.RightHanded).Should().Equal(panel.Windows(MacroDeckViewpoint.RightHanded));
		front.Keys.Should().Equal(panel.Keys);
		calibrator.Apply(panel, MacroDeckViewpoint.RightHanded).Keys.Select(k => k.Window).Should().Equal(windows);
	}

	[Fact]
	public void Windows_need_every_answer()
	{
		using var device = new MacroDeckDevice(V3, new FakeTransport());
		var act = () => Calibrator(device).Windows();
		act.Should().Throw<InvalidOperationException>();
	}

	[Fact]
	public void A_second_press_within_600_ms_is_ignored()
	{
		using var device = new MacroDeckDevice(V3, new FakeTransport());
		var calibrator = Calibrator(device);
		calibrator.Begin();
		_clock.Advance(TimeSpan.FromSeconds(1));
		calibrator.Handle(Press).Should().BeTrue();
		_clock.Advance(TimeSpan.FromMilliseconds(300));
		calibrator.Handle(Press).Should().BeFalse("the same press, bounced, must not confirm the next answer");
		_clock.Advance(TimeSpan.FromMilliseconds(200));
		calibrator.Handle(Press).Should().BeFalse("still within 600 ms of the press taken");
		_clock.Advance(TimeSpan.FromMilliseconds(100));
		calibrator.Handle(Press).Should().BeTrue();
		calibrator.Answers.Should().Equal("Left5", "Top5");
	}

	[Fact]
	public void Beginning_again_restarts_the_questions_without_a_flash_write()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		var calibrator = Calibrator(device);
		calibrator.Begin();
		Answer(calibrator, 2);
		calibrator.Begin();
		calibrator.Answers.Should().BeEmpty();
		calibrator.Current!.Name.Should().Be("Left");
		transport.Written.Count(r => Tag(r) == "LOG").Should().Be(1);
	}

	[Theory]
	[InlineData(MacroDeckViewpoint.RightHanded, "R-HAND")]
	[InlineData(MacroDeckViewpoint.Front, "FRONT")]
	[InlineData(MacroDeckViewpoint.LeftHanded, "L-HAND")]
	public void Each_round_has_a_placement_diagram_with_its_word(MacroDeckViewpoint viewpoint, string word)
	{
		MacroDeckCalibrator.PlacementWord(viewpoint).Should().Be(word);
		MacroDeckCalibrator.PlacementKey(V3, viewpoint).Should().NotBeEmpty();
		using var diagram = MacroDeckCalibrator.PlacementDiagram(64, viewpoint);
		(diagram.Width, diagram.Height).Should().Be((64, 64));
		Count(diagram, 0, 16, IsYellow).Should().BeGreaterThan(40, "the word is drawn at the top");
		Count(diagram, 44, 64, IsWhite).Should().BeGreaterThan(150, "the keyboard bar and the mouse are drawn at the bottom");
	}

	[Fact]
	public void The_device_sits_left_of_the_mouse_for_right_handed_centred_for_front_and_right_of_it_for_left_handed()
	{
		using var right = MacroDeckCalibrator.PlacementDiagram(64, MacroDeckViewpoint.RightHanded);
		using var front = MacroDeckCalibrator.PlacementDiagram(64, MacroDeckViewpoint.Front);
		using var left = MacroDeckCalibrator.PlacementDiagram(64, MacroDeckViewpoint.LeftHanded);
		var deviceRight = CentreX(right, 16, 64, IsCyan);
		deviceRight.Should().BeLessThan(CentreX(right, 52, 64, IsWhite));
		deviceRight.Should().BeGreaterThan(32);
		CentreX(front, 16, 64, IsCyan).Should().BeApproximately(32, 1);
		var deviceLeft = CentreX(left, 16, 64, IsCyan);
		deviceLeft.Should().BeGreaterThan(CentreX(left, 0, 12, IsWhite));
		deviceLeft.Should().BeLessThan(32);
	}

	private static bool IsYellow(SKColor c) => c is { Red: > 200, Green: > 200, Blue: < 80 };

	private static bool IsWhite(SKColor c) => c is { Red: > 200, Green: > 200, Blue: > 200 };

	private static bool IsCyan(SKColor c) => c is { Red: < 80, Green: > 200, Blue: > 200 };

	// The pixels in the rows from y0 up to y1, and in the columns from x0 up to x1.
	private static IEnumerable<(int X, SKColor Colour)> Pixels(SKBitmap bitmap, int x0, int x1, int y0, int y1)
	{
		return Enumerable.Range(x0, x1 - x0).SelectMany(x => Enumerable.Range(y0, y1 - y0).Select(y => (x, bitmap.GetPixel(x, y))));
	}

	// The matching pixels in the rows from y0 up to y1.
	private static int Count(SKBitmap bitmap, int y0, int y1, Func<SKColor, bool> match)
	{
		return Pixels(bitmap, 0, bitmap.Width, y0, y1).Count(p => match(p.Colour));
	}

	// The mean x of the matching pixels below the word, in the columns from x0 up to x1.
	private static double CentreX(SKBitmap bitmap, int x0, int x1, Func<SKColor, bool> match)
	{
		var xs = Pixels(bitmap, x0, x1, 18, bitmap.Height).Where(p => match(p.Colour)).Select(p => p.X).ToList();
		xs.Should().NotBeEmpty();
		return xs.Average();
	}
}
