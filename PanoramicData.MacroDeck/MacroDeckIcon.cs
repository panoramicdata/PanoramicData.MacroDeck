using SkiaSharp;

namespace PanoramicData.MacroDeck;

/// <summary>How a key icon is placed in the key's slot.</summary>
public enum MacroDeckIconFit
{
	/// <summary>
	/// The default: smaller than the slot (<see cref="MacroDeckIcon.CentredSize"/>), and moved so that it looks centred in
	/// the key window from the viewpoint, while staying inside the part of the slot every viewpoint can see.
	/// </summary>
	Centred,

	/// <summary>The icon fills the whole slot. Its edges may be hidden from some viewpoints.</summary>
	FullSlot,
}

/// <summary>
/// Places a caller's icon, of any size, in a key image. The key windows stand in front of the panel, so where a window
/// falls on its slot depends on where the user sits (<see cref="MacroDeckViewpoint"/>): a centred icon is drawn smaller
/// than the slot and moved by the key's offset for the viewpoint, so that it looks centred wherever the unit sits.
/// </summary>
public static class MacroDeckIcon
{
	/// <summary>How far the key window's centre is from its slot's centre, seen from the viewpoint, in panel pixels.</summary>
	public static SKPointI Offset(MacroDeckPanel panel, int key, MacroDeckViewpoint viewpoint)
	{
		ArgumentNullException.ThrowIfNull(panel);
		var slot = panel.Keys[key].Slot;
		var window = panel.Windows(viewpoint)[key];
		return new SKPointI(
			window.X + (window.Width / 2) - (slot.X + (slot.Width / 2)),
			window.Y + (window.Height / 2) - (slot.Y + (slot.Height / 2)));
	}

	/// <summary>
	/// The side of a centred icon: the slot's, less twice the largest offset of any key from any viewpoint, so that the
	/// icon stays in the slot at every offset.
	/// </summary>
	public static int CentredSize(MacroDeckPanel panel)
	{
		ArgumentNullException.ThrowIfNull(panel);
		var largest = Enumerable.Range(0, panel.Keys.Count)
			.SelectMany(key => Enum.GetValues<MacroDeckViewpoint>().Select(viewpoint => Offset(panel, key, viewpoint)))
			.Max(offset => Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)));
		return Math.Min(panel.Keys[0].Slot.Width, panel.Keys[0].Slot.Height) - (2 * largest);
	}

	/// <summary>Where the icon goes in the key image, upright, with the slot's top left at 0,0.</summary>
	public static SKRectI Area(MacroDeckPanel panel, int key, MacroDeckIconFit fit, MacroDeckViewpoint viewpoint)
	{
		ArgumentNullException.ThrowIfNull(panel);
		var slot = panel.Keys[key].Slot;
		if (fit == MacroDeckIconFit.FullSlot)
		{
			return SKRectI.Create(slot.Width, slot.Height);
		}

		var size = CentredSize(panel);
		var offset = Offset(panel, key, viewpoint);
		return SKRectI.Create(((slot.Width - size) / 2) + offset.X, ((slot.Height - size) / 2) + offset.Y, size, size);
	}

	/// <summary>
	/// A key image, upright: black, with the icon scaled into its <see cref="Area"/>. A model with no panel geometry takes
	/// the icon over the whole key. The caller disposes the bitmap.
	/// </summary>
	public static SKBitmap Place(MacroDeckProfile profile, int key, SKBitmap icon, MacroDeckIconFit fit, MacroDeckViewpoint viewpoint)
	{
		ArgumentNullException.ThrowIfNull(profile);
		ArgumentNullException.ThrowIfNull(icon);
		var size = profile.KeyImageSize;
		var area = profile.Panel is { } panel ? Area(panel, key, fit, viewpoint) : SKRectI.Create(size, size);
		var bitmap = new SKBitmap(size, size);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Black);
		using var image = SKImage.FromBitmap(icon);
		canvas.DrawImage(image, SKRect.Create(area.Left, area.Top, area.Width, area.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
		canvas.Flush();
		return bitmap;
	}

	/// <summary>The key image (<see cref="Place"/>) encoded for the device.</summary>
	public static byte[] Encode(MacroDeckProfile profile, int key, SKBitmap icon, MacroDeckIconFit fit, MacroDeckViewpoint viewpoint)
	{
		using var placed = Place(profile, key, icon, fit, viewpoint);
		return MacroDeckImage.Encode(profile, placed);
	}
}
