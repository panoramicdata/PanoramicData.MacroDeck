using PanoramicData.MacroDeck;
using SkiaSharp;

namespace PanoramicData.MacroDeck.Test;

public class IconTests
{
	private static MacroDeckProfile V3 => MacroDeckProfiles.SoomfonSe;

	private static MacroDeckPanel Panel => V3.Panel!;

	[Theory]
	[InlineData(MacroDeckViewpoint.RightHanded, 6, 0)]
	[InlineData(MacroDeckViewpoint.Front, 0, 0)]
	[InlineData(MacroDeckViewpoint.LeftHanded, -4, 0)]
	public void The_offset_is_the_window_centre_less_the_slot_centre_for_the_viewpoint(MacroDeckViewpoint viewpoint, int x, int y)
	{
		MacroDeckIcon.Offset(Panel, 0, viewpoint).Should().Be(new SKPointI(x, y));
	}

	[Fact]
	public void A_centred_icon_is_the_slot_less_twice_the_largest_offset()
	{
		MacroDeckIcon.CentredSize(Panel).Should().Be(52);
	}

	[Fact]
	public void A_centred_icon_stays_in_its_slot_and_in_the_part_of_its_window_every_viewpoint_sees()
	{
		var viewpoints = Enum.GetValues<MacroDeckViewpoint>();
		foreach (var (key, viewpoint) in Enumerable.Range(0, Panel.Keys.Count).SelectMany(k => viewpoints.Select(v => (k, v))))
		{
			var slot = Panel.Keys[key].Slot;
			var area = MacroDeckIcon.Area(Panel, key, MacroDeckIconFit.Centred, viewpoint);
			var onPanel = SKRectI.Create(slot.X + area.Left, slot.Y + area.Top, area.Width, area.Height);
			var seen = viewpoints.Select(v => Panel.Windows(v)[key]).Select(w => SKRectI.Create(w.X, w.Y, w.Width, w.Height)).Aggregate(SKRectI.Intersect);
			SKRectI.Create(slot.X, slot.Y, slot.Width, slot.Height).Contains(onPanel).Should().BeTrue($"key {key} from {viewpoint} stays in the slot");
			seen.Contains(onPanel).Should().BeTrue($"key {key} from {viewpoint} stays where every viewpoint sees it");
		}
	}

	[Fact]
	public void A_full_slot_icon_fills_the_key_image()
	{
		MacroDeckIcon.Area(Panel, 4, MacroDeckIconFit.FullSlot, MacroDeckViewpoint.LeftHanded).Should().Be(SKRectI.Create(64, 64));
		using var icon = new SKBitmap(10, 10);
		icon.Erase(SKColors.Red);
		using var placed = MacroDeckIcon.Place(V3, 4, icon, MacroDeckIconFit.FullSlot, MacroDeckViewpoint.LeftHanded);
		(placed.GetPixel(0, 0), placed.GetPixel(63, 63)).Should().Be((SKColors.Red, SKColors.Red));
	}

	[Fact]
	public void A_centred_icon_is_drawn_on_black_in_its_area()
	{
		using var icon = new SKBitmap(200, 100);
		icon.Erase(SKColors.Red);
		using var placed = MacroDeckIcon.Place(V3, 0, icon, MacroDeckIconFit.Centred, MacroDeckViewpoint.RightHanded);
		var area = MacroDeckIcon.Area(Panel, 0, MacroDeckIconFit.Centred, MacroDeckViewpoint.RightHanded);
		area.Should().Be(SKRectI.Create(12, 6, 52, 52));
		(placed.GetPixel(area.MidX, area.MidY), placed.GetPixel(area.Left - 1, area.MidY), placed.GetPixel(area.MidX, area.Bottom)).Should().Be((SKColors.Red, SKColors.Black, SKColors.Black));
	}

	[Fact]
	public void The_device_draws_icons_centred_for_the_right_handed_view_by_default_without_touching_the_flash()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		(device.Viewpoint, device.IconFit).Should().Be((MacroDeckViewpoint.RightHanded, MacroDeckIconFit.Centred));
		using var icon = new SKBitmap(64, 64);
		icon.Erase(SKColors.Blue);
		device.SetKeyIcon(2, icon);
		transport.Written.Should().NotBeEmpty();
		transport.Written.Should().NotContain(r => System.Text.Encoding.ASCII.GetString(r, 6, 3) == "LOG");
	}
}
