using SkiaSharp;

namespace PanoramicData.MacroDeck;

/// <summary>Makes a key image: resized to the model's key size, turned as its panel is mounted, and encoded as JPEG.</summary>
public static class MacroDeckImage
{
	/// <summary>The JPEG quality.</summary>
	public static int JpegQuality => 90;

	/// <summary>The JPEG for a key from any bitmap.</summary>
	public static byte[] Encode(MacroDeckProfile profile, SKBitmap source)
	{
		ArgumentNullException.ThrowIfNull(profile);
		return Encode(source, profile.KeyImageSize, profile.KeyImageSize, profile.KeyImageRotation);
	}

	/// <summary>A black key image: what <see cref="MacroDeckDevice.Blank"/> draws unless told otherwise.</summary>
	public static byte[] Blank(MacroDeckProfile profile)
	{
		ArgumentNullException.ThrowIfNull(profile);
		using var black = new SKBitmap(profile.KeyImageSize, profile.KeyImageSize);
		black.Erase(SKColors.Black);
		return Encode(profile, black);
	}

	/// <summary>The JPEG of a whole-panel bitmap, upright as you read the panel, for <see cref="MacroDeckDevice.SetPanelBackground"/>.</summary>
	public static byte[] EncodePanel(MacroDeckProfile profile, SKBitmap panel)
	{
		ArgumentNullException.ThrowIfNull(profile);
		var size = profile.Panel ?? throw new ArgumentException($"The {profile.Name} has no panel background.", nameof(profile));
		return Encode(panel, size.Width, size.Height, profile.KeyImageRotation);
	}

	/// <summary>How far, by default, a frame is drawn past the window edges, in panel pixels.</summary>
	public static int DefaultBleed => 6;

	/// <summary>
	/// A whole-panel bitmap: the background colour everywhere, and each key's frame colour (the colours repeat when there
	/// are fewer than keys) over the window as seen from every viewpoint, and the bleed beyond. The key image covers the
	/// slot in the middle, so the frame shows as a border around it. The bezel hides whatever is outside a window, so the
	/// bleed fills the visible border wherever the user sits, without exact calibration. The caller disposes the bitmap.
	/// </summary>
	public static SKBitmap Frames(MacroDeckPanel panel, SKColor background, IReadOnlyList<SKColor> colours)
	{
		return Frames(panel, background, colours, DefaultBleed);
	}

	/// <summary>The frames (<see cref="Frames(MacroDeckPanel, SKColor, IReadOnlyList{SKColor})"/>) with the bleed given, in panel pixels.</summary>
	public static SKBitmap Frames(MacroDeckPanel panel, SKColor background, IReadOnlyList<SKColor> colours, int bleed)
	{
		ArgumentNullException.ThrowIfNull(panel);
		ArgumentNullException.ThrowIfNull(colours);
		ArgumentOutOfRangeException.ThrowIfZero(colours.Count);
		ArgumentOutOfRangeException.ThrowIfNegative(bleed);
		var bitmap = new SKBitmap(panel.Width, panel.Height);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(background);
		for (var key = 0; key < panel.Keys.Count; key++)
		{
			using var paint = new SKPaint { Color = colours[key % colours.Count] };
			canvas.DrawRect(FrameArea(panel, key, bleed), paint);
		}

		canvas.Flush();
		return bitmap;
	}

	/// <summary>
	/// Where <see cref="Frames(MacroDeckPanel, SKColor, IReadOnlyList{SKColor})"/> paints a key's frame: its window from every viewpoint and its slot, together, grown by
	/// the bleed on every side.
	/// </summary>
	public static SKRect FrameArea(MacroDeckPanel panel, int key)
	{
		return FrameArea(panel, key, DefaultBleed);
	}

	/// <summary>Where a key's frame is painted with the bleed given, in panel pixels.</summary>
	public static SKRect FrameArea(MacroDeckPanel panel, int key, int bleed)
	{
		ArgumentNullException.ThrowIfNull(panel);
		var slot = panel.Keys[key].Slot;
		var area = SKRect.Create(slot.X, slot.Y, slot.Width, slot.Height);
		foreach (var viewpoint in Enum.GetValues<MacroDeckViewpoint>())
		{
			var window = panel.Windows(viewpoint)[key];
			area.Union(SKRect.Create(window.X, window.Y, window.Width, window.Height));
		}

		area.Inflate(bleed, bleed);
		area.Intersect(SKRect.Create(panel.Width, panel.Height));
		return area;
	}

	/// <summary>
	/// The JPEG of any bitmap resized to an upright width and height, then turned anticlockwise by the rotation (0, 90,
	/// 180 or 270). A quarter turn swaps the JPEG's width and height.
	/// </summary>
	public static byte[] Encode(SKBitmap source, int width, int height, int rotation)
	{
		ArgumentNullException.ThrowIfNull(source);
		var quarter = rotation % 180 != 0;
		var (outWidth, outHeight) = quarter ? (height, width) : (width, height);
		using var turned = new SKBitmap(new SKImageInfo(outWidth, outHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
		using (var canvas = new SKCanvas(turned))
		{
			canvas.Clear(SKColors.Black);
			canvas.Translate(outWidth / 2f, outHeight / 2f);
			canvas.RotateDegrees(-rotation);
			canvas.Translate(-width / 2f, -height / 2f);
			using var image = SKImage.FromBitmap(source);
			canvas.DrawImage(image, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			canvas.Flush();
		}

		using var data = turned.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
		return data.ToArray();
	}
}
