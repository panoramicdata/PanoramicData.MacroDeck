using SkiaSharp;

namespace PanoramicData.MacroDeck;

/// <summary>One edge of a key window.</summary>
public enum MacroDeckEdge
{
	/// <summary>The top edge.</summary>
	Top,

	/// <summary>The right edge.</summary>
	Right,

	/// <summary>The bottom edge.</summary>
	Bottom,

	/// <summary>The left edge.</summary>
	Left,
}

/// <summary>
/// One digit on the calibration ruler: the code a person reads back (the edge's name and the digit, such as Left3), the
/// key whose window edge it measures, the edge, and the digit, 0 (14 pixels outside the estimated edge) to 9 (13 pixels
/// inside), in 3-pixel steps. Each digit has a white tick on the side facing the edge (its left side for the left
/// edge, its top for the top, and so on): <see cref="Outer"/> is the tick's panel coordinate, the position the digit
/// measures. <see cref="Bounds"/> holds the tick and the digit, and <see cref="Tick"/> the tick alone.
/// </summary>
public sealed record MacroDeckRulerCode(string Code, int Key, MacroDeckEdge Edge, int Digit, int Outer, SKRectI Bounds, SKRectI Tick);

/// <summary>
/// One of the ruler's four markers: an outer edge of the block of keys, the key it is measured on, and where the edge's
/// name (Top, Right, Bottom or Left) is drawn.
/// </summary>
public sealed record MacroDeckRulerMarker(MacroDeckEdge Edge, int Key, string Name, SKRectI NameBounds);

/// <summary>
/// The calibration ruler: a whole-panel background, black but for four markers, one on each outer edge of the block
/// of keys: Top on the first key's top edge, Right on the top row's last key's right edge, Left on the bottom row's
/// first key's left edge and Bottom on the last key's bottom edge. Each marker is the edge's name and the digits 0 to
/// 9, each 3 pixels further in than the last, each with a white tick on the side facing the edge. A person reads the
/// lowest digit whose tick they can see whole; that pins the edge to 3 pixels as seen from where they sit. The keys sit
/// on an even pitch, so the four outer edges place every window (<see cref="EvenWindows"/>).
/// </summary>
public static class MacroDeckCalibration
{
	/// <summary>The number of digits per edge, 0 to 9.</summary>
	public const int Digits = 10;

	/// <summary>The step between digits, in panel pixels: 3, so that digits large enough to read fit.</summary>
	public const int Step = 3;

	/// <summary>How far outside the estimated edge digit 0 is, in panel pixels; digit 9 is 13 inside.</summary>
	public const int Reach = 14;

	// A digit's tick and the gap between it and the digit, in panel pixels.
	private const int TickSpace = 2;

	/// <summary>The text size of the digits, in panel pixels.</summary>
	public static float DigitSize => 15;

	/// <summary>The text size of the edge names, in panel pixels.</summary>
	public static float NameSize => 16;

	/// <summary>The name of an edge, as the ruler and the questions show it.</summary>
	public static string Name(MacroDeckEdge edge)
	{
		return edge.ToString();
	}

	/// <summary>
	/// The key each outer edge is measured on: the first key for the top, the top row's last for the right, the bottom
	/// row's first for the left, and the last key for the bottom.
	/// </summary>
	public static int KeyFor(MacroDeckPanel panel, MacroDeckEdge edge)
	{
		ArgumentNullException.ThrowIfNull(panel);
		var columns = panel.Keys.Count / Rows(panel);
		return edge switch
		{
			MacroDeckEdge.Top => 0,
			MacroDeckEdge.Right => columns - 1,
			MacroDeckEdge.Bottom => panel.Keys.Count - 1,
			_ => panel.Keys.Count - columns,
		};
	}

	/// <summary>The number of rows of keys: the distinct slot rows.</summary>
	public static int Rows(MacroDeckPanel panel)
	{
		ArgumentNullException.ThrowIfNull(panel);
		return panel.Keys.Select(k => k.Slot.Y).Distinct().Count();
	}

	/// <summary>Every digit on the ruler for the panel, placed around its estimated windows.</summary>
	public static IReadOnlyList<MacroDeckRulerCode> Codes(MacroDeckPanel panel)
	{
		ArgumentNullException.ThrowIfNull(panel);
		using var font = Font(DigitSize);
		var size = Measure(font, "8");
		List<MacroDeckRulerCode> codes = [];
		foreach (var edge in Enum.GetValues<MacroDeckEdge>())
		{
			var key = KeyFor(panel, edge);
			for (var digit = 0; digit < Digits; digit++)
			{
				var (outer, bounds, tick) = Place(panel.Keys[key].Window, edge, digit, size);
				codes.Add(new MacroDeckRulerCode($"{Name(edge)}{digit}", key, edge, digit, outer, bounds, tick));
			}
		}

		return codes;
	}

	/// <summary>
	/// The four markers: each edge's name, inside its digits for the top and bottom, and above or below the rows of
	/// digits for the sides.
	/// </summary>
	public static IReadOnlyList<MacroDeckRulerMarker> Markers(MacroDeckPanel panel)
	{
		ArgumentNullException.ThrowIfNull(panel);
		using var digitFont = Font(DigitSize);
		using var nameFont = Font(NameSize);
		var digit = Measure(digitFont, "8");

		// The deepest digit's inner side, from the edge, with its tick; the name sits just inside it.
		var deepest = (Step * (Digits - 1)) - Reach + TickSpace + 4;
		var down = deepest + digit.Height;
		var across = deepest + digit.Width;
		List<MacroDeckRulerMarker> markers = [];
		foreach (var edge in Enum.GetValues<MacroDeckEdge>())
		{
			var key = KeyFor(panel, edge);
			var window = panel.Keys[key].Window;
			var name = Measure(nameFont, Name(edge));
			var middleX = window.X + (window.Width / 2) - (name.Width / 2);
			var middleY = window.Y + (window.Height / 2) - (name.Height / 2);
			var (left, top) = edge switch
			{
				MacroDeckEdge.Top => (middleX, window.Y + down),
				MacroDeckEdge.Bottom => (middleX, window.Y + window.Height - down - name.Height),
				MacroDeckEdge.Left => (window.X + across, middleY),
				_ => (window.X + window.Width - across - name.Width, middleY),
			};
			markers.Add(new MacroDeckRulerMarker(edge, key, Name(edge), SKRectI.Create(left, top, name.Width, name.Height)));
		}

		return markers;
	}

	/// <summary>The ruler as a whole-panel bitmap: white digits and ticks, and yellow names, on black. The caller disposes it.</summary>
	public static SKBitmap Ruler(MacroDeckPanel panel)
	{
		ArgumentNullException.ThrowIfNull(panel);
		var bitmap = new SKBitmap(panel.Width, panel.Height);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Black);
		using var digitFont = Font(DigitSize);
		using var nameFont = Font(NameSize);
		using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
		using var yellow = new SKPaint { Color = SKColors.Yellow, IsAntialias = true };
		foreach (var code in Codes(panel))
		{
			canvas.DrawRect(SKRect.Create(code.Tick.Left, code.Tick.Top, code.Tick.Width, code.Tick.Height), white);
			Draw(canvas, digitFont, code.Digit.ToString(System.Globalization.CultureInfo.InvariantCulture), Glyph(code), white);
		}

		foreach (var marker in Markers(panel))
		{
			Draw(canvas, nameFont, marker.Name, marker.NameBounds, yellow);
		}

		canvas.Flush();
		return bitmap;
	}

	/// <summary>
	/// The panel coordinate of an edge from the lowest digit whose tick is seen whole, such as "Left3": the edge lies
	/// between that digit's tick and the next digit's, so this is the midpoint. Null for a code not on the ruler.
	/// </summary>
	public static double? Edge(MacroDeckPanel panel, string code)
	{
		var found = Codes(panel).FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));
		if (found is null)
		{
			return null;
		}

		// Outward is up for the top and left edges, and down (greater) for the right and bottom.
		var outward = found.Edge is MacroDeckEdge.Top or MacroDeckEdge.Left ? -1 : 1;
		return found.Outer + (outward * Step / 2.0);
	}

	/// <summary>
	/// Windows of one size spread evenly over a block, columns left to right then rows: the first and last in each
	/// direction touch the block's edges.
	/// </summary>
	public static IReadOnlyList<MacroDeckRegion> EvenWindows(int columns, int rows, MacroDeckRegion block, int width, int height)
	{
		ArgumentNullException.ThrowIfNull(block);
		ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
		var pitchX = columns == 1 ? 0.0 : (block.Width - width) / (double)(columns - 1);
		var pitchY = rows == 1 ? 0.0 : (block.Height - height) / (double)(rows - 1);
		List<MacroDeckRegion> windows = [];
		for (var row = 0; row < rows; row++)
		{
			for (var column = 0; column < columns; column++)
			{
				windows.Add(new MacroDeckRegion(block.X + (int)Math.Round(column * pitchX), block.Y + (int)Math.Round(row * pitchY), width, height));
			}
		}

		return windows;
	}

	private static void Draw(SKCanvas canvas, SKFont font, string text, SKRectI bounds, SKPaint paint)
	{
		font.MeasureText(text, out var glyphs);
		canvas.DrawText(text, bounds.Left - glyphs.Left, bounds.Top - glyphs.Top, SKTextAlign.Left, font, paint);
	}

	private static SKFont Font(float size)
	{
		var typeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold) ?? SKTypeface.Default;
		return new SKFont(typeface, size) { Edging = SKFontEdging.Antialias };
	}

	private static SKSizeI Measure(SKFont font, string text)
	{
		font.MeasureText(text, out var bounds);
		return new SKSizeI((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height));
	}

	// Where the digit itself is drawn: its bounds less the tick and the gap beside it.
	private static SKRectI Glyph(MacroDeckRulerCode code)
	{
		var box = code.Bounds;
		return code.Edge switch
		{
			MacroDeckEdge.Top => SKRectI.Create(box.Left, box.Top + TickSpace, box.Width, box.Height - TickSpace),
			MacroDeckEdge.Bottom => SKRectI.Create(box.Left, box.Top, box.Width, box.Height - TickSpace),
			MacroDeckEdge.Left => SKRectI.Create(box.Left + TickSpace, box.Top, box.Width - TickSpace, box.Height),
			_ => SKRectI.Create(box.Left, box.Top, box.Width - TickSpace, box.Height),
		};
	}

	// Digits for the top and bottom edges stack in five columns at the window's middle, every fifth digit in each, so
	// the 3-pixel steps fit without overlapping; digits for the side edges sit in four rows at the window's middle. Each
	// digit's tick, one pixel thick, is at its measured position, with a pixel's gap before the digit.
	private static (int Outer, SKRectI Bounds, SKRectI Tick) Place(MacroDeckRegion window, MacroDeckEdge edge, int digit, SKSizeI size)
	{
		var inward = (digit * Step) - Reach;
		var column = window.X + (window.Width / 2) - ((5 * (size.Width + 1)) / 2) + ((digit % 5) * (size.Width + 1));
		var row = window.Y + (window.Height / 2) - (2 * (size.Height + 1)) + ((digit % 4) * (size.Height + 1));
		var tall = size.Height + TickSpace;
		var wide = size.Width + TickSpace;
		switch (edge)
		{
			case MacroDeckEdge.Top:
				var top = window.Y + inward;
				return (top, SKRectI.Create(column, top, size.Width, tall), SKRectI.Create(column, top, size.Width, 1));
			case MacroDeckEdge.Bottom:
				var bottom = window.Y + window.Height - inward;
				return (bottom, SKRectI.Create(column, bottom - tall, size.Width, tall), SKRectI.Create(column, bottom - 1, size.Width, 1));
			case MacroDeckEdge.Left:
				var left = window.X + inward;
				return (left, SKRectI.Create(left, row, wide, size.Height), SKRectI.Create(left, row, 1, size.Height));
			default:
				var right = window.X + window.Width - inward;
				return (right, SKRectI.Create(right - wide, row, wide, size.Height), SKRectI.Create(right - 1, row, 1, size.Height));
		}
	}
}
