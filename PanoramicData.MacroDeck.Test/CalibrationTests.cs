using PanoramicData.MacroDeck;
using SkiaSharp;

namespace PanoramicData.MacroDeck.Test;

public class CalibrationTests
{
	private static MacroDeckPanel Panel => MacroDeckProfiles.SoomfonSe.Panel!;

	[Fact]
	public void Only_the_four_outer_edges_of_the_block_are_marked_by_name()
	{
		MacroDeckCalibration.Markers(Panel).Select(m => (m.Name, m.Edge, m.Key)).Should().Equal(
			("Top", MacroDeckEdge.Top, 0),
			("Right", MacroDeckEdge.Right, 2),
			("Bottom", MacroDeckEdge.Bottom, 5),
			("Left", MacroDeckEdge.Left, 3));
		var codes = MacroDeckCalibration.Codes(Panel);
		codes.Should().HaveCount(4 * MacroDeckCalibration.Digits);
		codes.Select(c => c.Code).Should().OnlyHaveUniqueItems().And.Contain(["Top0", "Right9", "Bottom5", "Left3"]);
	}

	[Fact]
	public void No_two_marks_overlap_and_all_are_on_the_panel_inside_their_windows()
	{
		var marks = MacroDeckCalibration.Codes(Panel).Select(c => (Name: c.Code, c.Bounds))
			.Concat(MacroDeckCalibration.Markers(Panel).Select(m => (m.Name, Bounds: m.NameBounds)))
			.ToList();
		var panel = new SKRectI(0, 0, Panel.Width, Panel.Height);
		foreach (var (name, bounds) in marks)
		{
			panel.Contains(bounds).Should().BeTrue($"{name} at {bounds} should be on the panel");
		}

		foreach (var marker in MacroDeckCalibration.Markers(Panel))
		{
			var window = Panel.Keys[marker.Key].Window;
			SKRectI.Create(window.X, window.Y, window.Width, window.Height).Contains(marker.NameBounds).Should().BeTrue($"{marker.Name} should show in its window");
		}

		for (var a = 0; a < marks.Count; a++)
		{
			for (var b = a + 1; b < marks.Count; b++)
			{
				SKRectI.Intersect(marks[a].Bounds, marks[b].Bounds).IsEmpty.Should().BeTrue($"{marks[a].Name} and {marks[b].Name} should not overlap");
			}
		}
	}

	[Fact]
	public void Text_is_drawn_in_the_embedded_font_which_has_every_printable_ascii_character()
	{
		var typeface = MacroDeckFont.Typeface;
		typeface.FamilyName.Should().Be("MacroDeck Mono");
		using var font = new SKFont(typeface, 16);
		font.ContainsGlyphs(new string([.. Enumerable.Range(0x20, 0x5F).Select(c => (char)c)])).Should().BeTrue();
	}

	[Fact]
	public void The_names_and_digits_are_readable()
	{
		MacroDeckCalibration.Markers(Panel).Should().OnlyContain(m => m.NameBounds.Height >= 9);
		MacroDeckCalibration.Codes(Panel).Should().OnlyContain(c => c.Bounds.Height >= 9);
	}

	[Fact]
	public void Each_digit_steps_3_pixels_inward_from_14_outside()
	{
		var codes = MacroDeckCalibration.Codes(Panel);
		var top = Panel.Keys[0].Window;
		var left = Panel.Keys[3].Window;
		var right = Panel.Keys[2].Window.X + Panel.Keys[2].Window.Width;
		var bottom = Panel.Keys[5].Window.Y + Panel.Keys[5].Window.Height;
		codes.Where(c => c.Edge == MacroDeckEdge.Top).Select(c => c.Outer).Should().Equal(Enumerable.Range(0, 10).Select(d => top.Y - 14 + (3 * d)));
		codes.Where(c => c.Edge == MacroDeckEdge.Left).Select(c => c.Outer).Should().Equal(Enumerable.Range(0, 10).Select(d => left.X - 14 + (3 * d)));
		codes.Where(c => c.Edge == MacroDeckEdge.Right).Select(c => c.Outer).Should().Equal(Enumerable.Range(0, 10).Select(d => right + 14 - (3 * d)));
		codes.Where(c => c.Edge == MacroDeckEdge.Bottom).Select(c => c.Outer).Should().Equal(Enumerable.Range(0, 10).Select(d => bottom + 14 - (3 * d)));
	}

	[Fact]
	public void Each_digit_has_a_tick_on_the_side_facing_its_edge_at_its_measured_position()
	{
		foreach (var code in MacroDeckCalibration.Codes(Panel))
		{
			var (tick, box) = (code.Tick, code.Bounds);
			var (actual, from, to) = code.Edge switch
			{
				MacroDeckEdge.Top => ((tick.Top, tick.Height, tick.Left, tick.Right, box.Top), box.Left, box.Right),
				MacroDeckEdge.Bottom => ((tick.Bottom, tick.Height, tick.Left, tick.Right, box.Bottom), box.Left, box.Right),
				MacroDeckEdge.Left => ((tick.Left, tick.Width, tick.Top, tick.Bottom, box.Left), box.Top, box.Bottom),
				_ => ((tick.Right, tick.Width, tick.Top, tick.Bottom, box.Right), box.Top, box.Bottom),
			};
			actual.Should().Be((code.Outer, 1, from, to, code.Outer), $"{code.Code}'s tick is one pixel at its measured position, along the digit, on the side facing the edge");
		}
	}

	[Fact]
	public void The_edge_is_half_a_step_outside_the_lowest_tick_seen()
	{
		var top = Panel.Keys[0].Window;
		var right = Panel.Keys[2].Window.X + Panel.Keys[2].Window.Width;
		MacroDeckCalibration.Edge(Panel, "Top5").Should().Be(top.Y + 1 - 1.5);
		MacroDeckCalibration.Edge(Panel, "right4").Should().Be(right + 2 + 1.5);
		MacroDeckCalibration.Edge(Panel, "Left0").Should().Be(Panel.Keys[3].Window.X - 14 - 1.5);
		MacroDeckCalibration.Edge(Panel, "Middle5").Should().BeNull();
	}

	[Fact]
	public void Even_windows_touch_the_block_edges()
	{
		var windows = MacroDeckCalibration.EvenWindows(3, 2, new MacroDeckRegion(10, 20, 290, 180), 78, 70);
		windows.Select(w => (w.X, w.Y)).Should().Equal((10, 20), (116, 20), (222, 20), (10, 130), (116, 130), (222, 130));
	}

	[Fact]
	public void The_ruler_draws_white_digits_and_ticks_and_yellow_names_on_black()
	{
		using var ruler = MacroDeckCalibration.Ruler(Panel);
		(ruler.Width, ruler.Height).Should().Be((320, 240));
		ruler.GetPixel(160, 120).Should().Be(SKColors.Black);
		var code = MacroDeckCalibration.Codes(Panel).Single(c => c.Code == "Top4");
		Lit(ruler, code.Bounds, p => p.Blue > 128).Should().BeGreaterThan(10);
		Lit(ruler, code.Tick, p => p.Blue > 200).Should().Be(code.Tick.Width * code.Tick.Height);
		var marker = MacroDeckCalibration.Markers(Panel).Single(m => m.Name == "Top");
		Lit(ruler, marker.NameBounds, p => p is { Red: > 128, Blue: < 100 }).Should().BeGreaterThan(20);
	}

	private static int Lit(SKBitmap bitmap, SKRectI bounds, Func<SKColor, bool> match)
	{
		return Enumerable.Range(bounds.Left, bounds.Width)
			.SelectMany(x => Enumerable.Range(bounds.Top, bounds.Height).Select(y => bitmap.GetPixel(x, y)))
			.Count(match);
	}
}
