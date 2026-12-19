using PanoramicData.MacroDeck;

namespace PanoramicData.MacroDeck.Test;

public class ProfileTests
{
	[Fact]
	public void Only_the_soomfon_se_is_enabled()
	{
		MacroDeckProfiles.Allowed.Should().ContainSingle().Which.Should().BeSameAs(MacroDeckProfiles.SoomfonSe);
		MacroDeckProfiles.All.Where(p => !p.Verified).Should().HaveCountGreaterThan(2);
	}

	[Theory]
	[InlineData("Ajazz AKP03", 0x0300, 0x1001, 2)]
	[InlineData("Ajazz AKP03E", 0x0300, 0x1002, 2)]
	[InlineData("Ajazz AKP03R", 0x0300, 0x1003, 2)]
	[InlineData("Ajazz AKP03E rev2", 0x0300, 0x3002, 3)]
	[InlineData("Ajazz AKP03R rev2", 0x0300, 0x3003, 3)]
	[InlineData("Mirabox N3", 0x6602, 0x1000, 2)]
	[InlineData("Mirabox N3", 0x6602, 0x1002, 2)]
	[InlineData("Mirabox N3", 0x6603, 0x1002, 3)]
	[InlineData("Mirabox N3", 0x6603, 0x1003, 3)]
	[InlineData("TreasLin N3", 0x5548, 0x1001, 3)]
	[InlineData("Redragon SS-551", 0x0200, 0x2000, 3)]
	[InlineData("Mars Gaming MSD-TWO", 0x0B00, 0x1001, 2)]
	public void Each_disabled_model_is_listed_unverified_with_its_protocol_defaults(string name, int vendor, int product, int protocol)
	{
		var profile = MacroDeckProfiles.All.Where(p => p.VendorId == vendor).Single(p => p.ProductId == product);
		profile.Name.Should().Be(name);
		profile.Verified.Should().BeFalse();
		(profile.Protocol, profile.PacketSize).Should().Be((protocol, 1024));
		(profile.KeyImageSize, profile.KeyImageRotation).Should().Be(protocol == 3 ? (64, 90) : (60, 0));
	}

	[Fact]
	public void Basicolor_is_not_listed_as_no_source_gives_its_id()
	{
		MacroDeckProfiles.All.Should().NotContain(p => p.Name.Contains("Basicolor", StringComparison.OrdinalIgnoreCase));
		MacroDeckProfiles.All.Should().HaveCount(13);
	}

	[Fact]
	public void The_soomfon_se_profile_is_1500_3001_protocol_3()
	{
		var se = MacroDeckProfiles.SoomfonSe;
		(se.VendorId, se.ProductId, se.Protocol, se.PacketSize, se.KeyImageSize).Should().Be((0x1500, 0x3001, 3, 1024, 64));
		(se.LcdKeys, se.Buttons, se.Knobs).Should().Be((6, 3, 3));
	}

	[Fact]
	public void The_soomfon_se_turns_key_images_270_as_seen_on_the_device()
	{
		// On the device, 90 showed every key upside down (white corner block at the bottom-right).
		MacroDeckProfiles.SoomfonSe.KeyImageRotation.Should().Be(270);
	}

	[Fact]
	public void The_soomfon_se_panel_centres_each_key_slot_in_its_window_on_a_320x240_panel()
	{
		// Until the slots are measured, each is only known to lie mostly within its window: its middle is inside it.
		var panel = MacroDeckProfiles.SoomfonSe.Panel!;
		(panel.Width, panel.Height, panel.Calibrated).Should().Be((320, 240, true));
		panel.Keys.Should().HaveCount(6);
		foreach (var (window, slot) in panel.Keys.Select(k => (k.Window, k.Slot)))
		{
			(slot.Width, slot.Height).Should().Be((64, 64));
			(slot.X + 32).Should().BeInRange(window.X, window.X + window.Width);
			(slot.Y + 32).Should().BeInRange(window.Y, window.Y + window.Height);
			window.X.Should().BeGreaterThanOrEqualTo(0);
			(window.X + window.Width).Should().BeLessThanOrEqualTo(panel.Width);
			(window.Y + window.Height).Should().BeLessThanOrEqualTo(panel.Height);
		}

		panel.Keys.Select(k => (k.Slot.X, k.Slot.Y)).Should().Equal((21, 25), (126, 25), (231, 25), (21, 134), (126, 134), (231, 134));
	}

	[Theory]
	[InlineData(MacroDeckViewpoint.Front, 14, 304)]
	[InlineData(MacroDeckViewpoint.RightHanded, 20, 306)]
	[InlineData(MacroDeckViewpoint.LeftHanded, 10, 298)]
	public void The_soomfon_se_windows_match_the_block_corners_read_from_each_viewpoint(MacroDeckViewpoint viewpoint, int left, int right)
	{
		var panel = MacroDeckProfiles.SoomfonSe.Panel!;
		var windows = panel.Windows(viewpoint);
		windows[0].X.Should().Be(left);
		windows[0].Y.Should().Be(22);
		(windows[5].X + windows[5].Width).Should().Be(right);
		(windows[5].Y + windows[5].Height).Should().Be(202);
		panel.For(viewpoint).Keys.Select(k => k.Window).Should().Equal(windows);
	}

	[Fact]
	public void The_soomfon_se_windows_are_the_measured_defaults_from_every_viewpoint()
	{
		var panel = MacroDeckProfiles.SoomfonSe.Panel!;
		panel.Calibrated.Should().BeTrue();
		int[] Xs(MacroDeckViewpoint viewpoint) => [.. panel.Windows(viewpoint).Take(3).Select(w => w.X)];
		Xs(MacroDeckViewpoint.RightHanded).Should().Equal(20, 124, 228);
		Xs(MacroDeckViewpoint.Front).Should().Equal(14, 120, 226);
		Xs(MacroDeckViewpoint.LeftHanded).Should().Equal(10, 115, 220);
		foreach (var viewpoint in Enum.GetValues<MacroDeckViewpoint>())
		{
			panel.Windows(viewpoint).Select(w => (w.Y, w.Width, w.Height)).Distinct().Should().Equal((22, 78, 70), (132, 78, 70));
		}
	}

	[Fact]
	public void A_saved_calibration_replaces_the_defaults_for_its_viewpoint_only()
	{
		var panel = MacroDeckProfiles.SoomfonSe.Panel!;
		var saved = MacroDeckCalibration.EvenWindows(3, 2, new MacroDeckRegion(12, 20, 290, 182), 78, 70);
		var front = panel.WithWindows(MacroDeckViewpoint.Front, saved);
		front.Windows(MacroDeckViewpoint.Front).Should().Equal(saved);
		front.Windows(MacroDeckViewpoint.RightHanded).Should().Equal(panel.Windows(MacroDeckViewpoint.RightHanded));
		front.Keys.Should().Equal(panel.Keys);
		var right = panel.WithWindows(MacroDeckViewpoint.RightHanded, saved);
		right.Keys.Select(k => k.Window).Should().Equal(saved);
		right.Windows(MacroDeckViewpoint.LeftHanded).Should().Equal(panel.Windows(MacroDeckViewpoint.LeftHanded));
		var wrongCount = () => panel.WithWindows(MacroDeckViewpoint.Front, [.. saved.Take(5)]);
		wrongCount.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void The_right_handed_view_is_the_default()
	{
		var panel = MacroDeckProfiles.SoomfonSe.Panel!;
		panel.Keys.Select(k => k.Window).Should().Equal(panel.Windows(MacroDeckViewpoint.RightHanded));
	}

	[Fact]
	public void Disabled_models_have_no_panel_until_measured()
	{
		MacroDeckProfiles.All.Where(p => !p.Verified).Should().OnlyContain(p => p.Panel == null);
	}
	[Fact]
	public void The_allow_list_is_exact_vendor_and_product()
	{
		MacroDeckProfiles.IsAllowed(0x1500, 0x3001).Should().BeTrue();
		MacroDeckProfiles.IsAllowed(0x1500, 0x3002).Should().BeFalse("a vendor id alone is not enough");
		MacroDeckProfiles.IsAllowed(0x0300, 0x3001).Should().BeFalse("a product id alone is not enough");
	}

	[Fact]
	public void A_listed_but_unverified_model_is_not_allowed()
	{
		foreach (var profile in MacroDeckProfiles.All.Where(p => !p.Verified))
		{
			MacroDeckProfiles.IsAllowed(profile.VendorId, profile.ProductId).Should().BeFalse(profile.Name);
			MacroDeckProfiles.Find(profile.VendorId, profile.ProductId).Should().BeNull(profile.Name);
		}
	}

	[Fact]
	public void No_product_id_under_the_soundswitch_vendor_is_ever_matched()
	{
		// 15E4 is the SoundSwitch DMX interface: never a controller, whatever its product id.
		MacroDeckProfiles.All.Should().NotContain(p => p.VendorId == 0x15E4);
		for (var product = 0; product <= 0xFFFF; product++)
		{
			MacroDeckProfiles.IsAllowed(0x15E4, product).Should().BeFalse();
		}
	}

	[Fact]
	public void Opening_a_pair_off_the_allow_list_is_refused_before_any_device_is_touched()
	{
		var act = () => MacroDeckHid.Open(0x15E4, 0x3001);
		act.Should().Throw<InvalidOperationException>();
		var other = () => MacroDeckHid.Open(0x1500, 0x9999);
		other.Should().Throw<InvalidOperationException>();
	}

	[Fact]
	public void Every_profile_has_distinct_ids_and_unique_input_codes()
	{
		MacroDeckProfiles.All.Select(p => (p.VendorId, p.ProductId)).Should().OnlyHaveUniqueItems();
		MacroDeckProfiles.All.Should().OnlyContain(p => p.Codes.Select(c => c.Code).Distinct().Count() == p.Codes.Count);
		MacroDeckProfiles.All.Should().OnlyContain(p => p.KeyImageRotation % 90 == 0);
	}
}
