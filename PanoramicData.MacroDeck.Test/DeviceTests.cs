using PanoramicData.MacroDeck;
using SkiaSharp;

namespace PanoramicData.MacroDeck.Test;

public class DeviceTests
{
	private static MacroDeckProfile V3 => MacroDeckProfiles.SoomfonSe;

	private static string Tag(byte[] report)
	{
		return System.Text.Encoding.ASCII.GetString(report, 6, 3);
	}

	[Fact]
	public void Start_wakes_the_device_then_sets_the_brightness()
	{
		// Without DIS the device reports no input.
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		device.Start(40);
		transport.Written.Select(Convert.ToHexString).Should().Equal(Convert.ToHexString(MacroDeckCommands.Wake(V3)), Convert.ToHexString(MacroDeckCommands.Brightness(V3, 40)));
	}

	[Fact]
	public void Commands_write_their_reports_in_order()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		device.SetBrightness(20);
		device.SetKeyImage(1, [1, 2, 3]);
		device.ClearDisplay();
		device.Wake();
		device.KeepAlive();
		device.Sleep();
		transport.Written.Should().HaveCount(1 + 3 + 2 + 1 + 1 + 1);
		transport.Written[0].Should().Equal(MacroDeckCommands.Brightness(V3, 20));
		transport.Written[^1].Should().Equal(MacroDeckCommands.Sleep(V3));
	}

	[Fact]
	public void After_the_start_the_runtime_calls_never_send_DIS_or_CLE()
	{
		// DIS and CLE blank the whole panel, background included, until the device is powered again.
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		device.Start();
		transport.Written.Clear();
		device.SetBrightness(50);
		device.SetKeyImage(0, [1, 2, 3]);
		device.Blank(1);
		device.BlankAll();
		device.KeepAlive();
		device.SetPanelBackground([0xFF, 0xD8, 0xFF, 0xD9]);
		transport.Written.Select(Tag).Should().NotContain(["DIS", "CLE"]);
	}

	[Fact]
	public void Blank_draws_the_blank_image_in_the_key_slot()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		device.BlankKeyImage = [9, 8, 7];
		device.Blank(4);
		transport.Written.Select(Convert.ToHexString).Should().Equal(MacroDeckCommands.Image(V3, 4, [9, 8, 7]).Select(Convert.ToHexString));
		device.BlankAll();
		transport.Written.Count(r => Tag(r) == "BAT").Should().Be(1 + V3.LcdKeys);
	}

	[Fact]
	public void The_default_blank_image_is_a_black_key_image()
	{
		using var device = new MacroDeckDevice(V3, new FakeTransport());
		using var decoded = SKBitmap.Decode(device.BlankKeyImage);
		(decoded.Width, decoded.Height).Should().Be((64, 64));
		decoded.GetPixel(32, 32).Red.Should().BeLessThan(20);
	}

	[Fact]
	public void The_panel_background_is_written_only_when_it_changes()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		byte[] first = [0xFF, 0xD8, 1, 0xFF, 0xD9];
		byte[] second = [0xFF, 0xD8, 2, 0xFF, 0xD9];
		device.SetPanelBackground(first).Should().BeTrue();
		device.SetPanelBackground(first).Should().BeFalse("the same background is not written to flash again");
		device.SetPanelBackground(second).Should().BeTrue();
		transport.Written.Count(r => Tag(r) == "LOG").Should().Be(2);
		device.PanelBackgroundHash.Should().MatchRegex("^[0-9A-F]{64}$");
	}

	[Fact]
	public void The_wake_at_the_start_needs_the_background_written_again()
	{
		// DIS blanks the panel: so one flash write per start (open or reopen), and none while the layout stays the same.
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		byte[] background = [0xFF, 0xD8, 3, 0xFF, 0xD9];
		device.Start();
		device.SetPanelBackground(background).Should().BeTrue();
		device.SetPanelBackground(background).Should().BeFalse();
		device.Start();
		device.PanelBackgroundHash.Should().BeNull();
		device.SetPanelBackground(background).Should().BeTrue();
		transport.Written.Select(Tag).Where(t => t is "DIS" or "LOG").Should().Equal("DIS", "LOG", "DIS", "LOG");
	}

	[Fact]
	public void The_low_level_blanking_calls_forget_the_background()
	{
		using var device = new MacroDeckDevice(V3, new FakeTransport());
		byte[] background = [0xFF, 0xD8, 4, 0xFF, 0xD9];
		device.SetPanelBackground(background);
		device.Wake();
		device.SetPanelBackground(background).Should().BeTrue();
		device.ClearDisplay();
		device.SetPanelBackground(background).Should().BeTrue();
	}

	[Fact]
	public void The_keep_alive_is_sent_on_the_timer()
	{
		var clock = new ManualTimeProvider();
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport, TimeSpan.FromSeconds(8), clock);
		clock.Timers.Should().ContainSingle().Which.Period.Should().Be(TimeSpan.FromSeconds(8));
		transport.Written.Should().BeEmpty();
		clock.Timers[0].Fire();
		clock.Timers[0].Fire();
		transport.Written.Select(Convert.ToHexString).Should().Equal(Enumerable.Repeat(Convert.ToHexString(MacroDeckCommands.KeepAlive(V3)), 2));
	}

	[Fact]
	public void The_default_keep_alive_is_well_inside_the_30_second_watchdog()
	{
		MacroDeckDevice.DefaultKeepAliveInterval.Should().BeGreaterThan(TimeSpan.FromSeconds(5)).And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(10));
	}

	[Fact]
	public void No_keep_alive_timer_when_the_interval_is_zero()
	{
		var clock = new ManualTimeProvider();
		using var device = new MacroDeckDevice(V3, new FakeTransport(), TimeSpan.Zero, clock);
		clock.Timers.Should().BeEmpty();
	}

	[Theory]
	[InlineData(typeof(IOException))]
	[InlineData(typeof(TimeoutException))]
	[InlineData(typeof(ObjectDisposedException))]
	public void A_keep_alive_failure_is_recorded_not_thrown(Type fault)
	{
		var clock = new ManualTimeProvider();
		var transport = new FakeTransport { WriteFault = (Exception)Activator.CreateInstance(fault, "unplugged")! };
		using var device = new MacroDeckDevice(V3, transport, TimeSpan.FromSeconds(8), clock);
		clock.Timers[0].Fire();
		device.KeepAliveFault.Should().BeOfType(fault);
	}

	[Fact]
	public void Dispose_stops_the_keep_alive()
	{
		var clock = new ManualTimeProvider();
		var transport = new FakeTransport();
		var device = new MacroDeckDevice(V3, transport, TimeSpan.FromSeconds(8), clock);
		device.Dispose();
		clock.Timers[0].Disposed.Should().BeTrue();
		clock.Timers[0].Fire();
		transport.Written.Should().BeEmpty();
		device.KeepAliveFault.Should().BeNull();
	}

	[Fact]
	public void A_transport_failure_passes_through_and_dispose_closes_the_transport()
	{
		var transport = new FakeTransport { WriteFault = new IOException("unplugged") };
		var device = new MacroDeckDevice(V3, transport);
		var act = () => device.Start();
		act.Should().Throw<IOException>();
		device.Dispose();
		transport.Disposed.Should().BeTrue();
	}

	[Theory]
	[InlineData(60, 60)]
	[InlineData(64, 64)]
	[InlineData(200, 100)]
	public void Image_is_a_jpeg_of_the_key_size(int width, int height)
	{
		using var source = new SKBitmap(width, height);
		source.Erase(SKColors.Red);
		var jpeg = MacroDeckImage.Encode(V3, source);
		jpeg[..2].Should().Equal(0xFF, 0xD8);
		using var decoded = SKBitmap.Decode(jpeg);
		decoded.Width.Should().Be(64);
		decoded.Height.Should().Be(64);
	}

	[Theory]
	[InlineData(0, 2, 2)]
	[InlineData(90, 2, 61)]
	[InlineData(180, 61, 61)]
	[InlineData(270, 61, 2)]
	public void Rotation_is_anticlockwise_and_set_by_the_profile(int rotation, int x, int y)
	{
		// A white block in the top-left corner of an upright image lands in the corner an anticlockwise turn takes it to.
		using var source = new SKBitmap(64, 64);
		source.Erase(SKColors.Black);
		using (var canvas = new SKCanvas(source))
		{
			canvas.DrawRect(0, 0, 12, 12, new SKPaint { Color = SKColors.White });
		}

		var jpeg = MacroDeckImage.Encode(V3 with { KeyImageRotation = rotation }, source);
		using var decoded = SKBitmap.Decode(jpeg);
		decoded.GetPixel(x, y).Red.Should().BeGreaterThan(200);
		decoded.GetPixel(63 - x, 63 - y).Red.Should().BeLessThan(60);
	}

	[Theory]
	[InlineData(0, 320, 240)]
	[InlineData(180, 320, 240)]
	[InlineData(90, 240, 320)]
	[InlineData(270, 240, 320)]
	public void A_quarter_turn_swaps_the_width_and_height(int rotation, int width, int height)
	{
		using var source = new SKBitmap(32, 24);
		source.Erase(SKColors.Gray);
		using var decoded = SKBitmap.Decode(MacroDeckImage.Encode(source, 320, 240, rotation));
		(decoded.Width, decoded.Height).Should().Be((width, height));
	}

	[Fact]
	public void Frames_fill_each_window_from_every_viewpoint_and_the_bleed_and_leave_the_rest_the_background()
	{
		var panel = V3.Panel!;
		using var bitmap = MacroDeckImage.Frames(panel, SKColors.White, [SKColors.Red, SKColors.Blue]);
		(bitmap.Width, bitmap.Height).Should().Be((320, 240));
		for (var key = 0; key < panel.Keys.Count; key++)
		{
			var expected = key % 2 == 0 ? SKColors.Red : SKColors.Blue;
			foreach (var viewpoint in Enum.GetValues<MacroDeckViewpoint>())
			{
				var window = panel.Windows(viewpoint)[key];
				bitmap.GetPixel(window.X, window.Y).Should().Be(expected);
				bitmap.GetPixel(window.X + window.Width - 1, window.Y + window.Height - 1).Should().Be(expected);
			}

			var area = MacroDeckImage.FrameArea(panel, key);
			var left = panel.Windows(MacroDeckViewpoint.LeftHanded)[key];
			area.Left.Should().Be(left.X - MacroDeckImage.DefaultBleed);
			bitmap.GetPixel((int)area.Left - 1, (int)area.Top + 10).Should().Be(SKColors.White);
		}

		bitmap.GetPixel(160, 120).Should().Be(SKColors.White, "between the rows");
	}

	[Fact]
	public void The_bleed_never_reaches_a_neighbouring_window()
	{
		var panel = V3.Panel!;
		for (var key = 0; key < panel.Keys.Count; key++)
		{
			var area = MacroDeckImage.FrameArea(panel, key);
			for (var other = 0; other < panel.Keys.Count; other++)
			{
				if (other != key)
				{
					area.IntersectsWith(MacroDeckImage.FrameArea(panel, other)).Should().BeFalse($"key {key} and key {other} frames stay apart");
				}
			}
		}
	}

	[Fact]
	public void The_panel_is_encoded_turned_like_the_keys()
	{
		using var bitmap = MacroDeckImage.Frames(V3.Panel!, SKColors.White, [SKColors.Black]);
		using var decoded = SKBitmap.Decode(MacroDeckImage.EncodePanel(V3, bitmap));
		(decoded.Width, decoded.Height).Should().Be((240, 320));
	}

	[Fact]
	public void A_model_without_a_panel_cannot_encode_one()
	{
		using var bitmap = new SKBitmap(320, 240);
		var act = () => MacroDeckImage.EncodePanel(V3 with { Panel = null }, bitmap);
		act.Should().Throw<ArgumentException>();
	}
}
