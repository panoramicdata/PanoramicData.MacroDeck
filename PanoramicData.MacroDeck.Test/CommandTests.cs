using PanoramicData.MacroDeck;

namespace PanoramicData.MacroDeck.Test;

public class CommandTests
{
	private static string[] Hex(params IEnumerable<byte[]> reports)
	{
		return [.. reports.Select(Convert.ToHexString)];
	}

	private static MacroDeckProfile V3 => MacroDeckProfiles.SoomfonSe;

	private static MacroDeckProfile V2 => V3 with { Protocol = 2 };

	private static MacroDeckProfile V1 => V3 with { Protocol = 1 };

	// The expected report: id 0x00, "CRT" 00 00, the bytes given, zero padded to the packet size.
	private static byte[] Golden(int packet, params byte[] body)
	{
		var report = new byte[1 + packet];
		new byte[] { 0x43, 0x52, 0x54, 0x00, 0x00 }.CopyTo(report, 1);
		body.CopyTo(report, 6);
		return report;
	}

	[Fact]
	public void Packet_size_follows_the_protocol_version()
	{
		V1.PacketSize.Should().Be(512);
		V2.PacketSize.Should().Be(1024);
		V3.PacketSize.Should().Be(1024);
	}

	[Fact]
	public void Wake_is_DIS()
	{
		MacroDeckCommands.Wake(V3).Should().Equal(Golden(1024, 0x44, 0x49, 0x53));
	}

	[Theory]
	[InlineData(0, 0)]
	[InlineData(70, 70)]
	[InlineData(100, 100)]
	[InlineData(250, 100)]
	[InlineData(-5, 0)]
	public void Brightness_is_LIG_00_00_percent(int percent, int expected)
	{
		MacroDeckCommands.Brightness(V3, percent).Should().Equal(Golden(1024, 0x4C, 0x49, 0x47, 0x00, 0x00, (byte)expected));
	}

	[Fact]
	public void Init_is_DIS_then_LIG_because_input_needs_the_wake()
	{
		Hex(MacroDeckCommands.Init(V3, 50)).Should().Equal(Hex(Golden(1024, 0x44, 0x49, 0x53), Golden(1024, 0x4C, 0x49, 0x47, 0x00, 0x00, 50)));
	}

	[Fact]
	public void Image_is_BAT_then_the_jpeg_then_STP()
	{
		byte[] jpeg = [0xFF, 0xD8, 1, 2, 3, 0xFF, 0xD9];
		var reports = MacroDeckCommands.Image(V3, 2, jpeg);
		reports.Should().HaveCount(3);
		reports[0].Should().Equal(Golden(1024, 0x42, 0x41, 0x54, 0x00, 0x00, 0x00, 0x07, 0x03));
		var data = new byte[1025];
		jpeg.CopyTo(data, 1);
		reports[1].Should().Equal(data);
		reports[2].Should().Equal(Golden(1024, 0x53, 0x54, 0x50));
	}

	[Fact]
	public void Background_is_BGPIC_length_x_y_width_height_layer_then_the_jpeg_then_STP()
	{
		byte[] jpeg = [0xFF, 0xD8, 1, 2, 0xFF, 0xD9];
		var reports = MacroDeckCommands.Background(V3, new MacroDeckRegion(0x0102, 3, 240, 320), 1, jpeg);
		reports.Should().HaveCount(3);
		reports[0].Should().Equal(Golden(1024,
			0x42, 0x47, 0x50, 0x49, 0x43,
			0x00, 0x00, 0x00, 0x06,
			0x01, 0x02, 0x00, 0x03, 0x00, 0xF0, 0x01, 0x40,
			0x00, 0x01));
		reports[1][1..7].Should().Equal(jpeg);
		reports[2].Should().Equal(Golden(1024, 0x53, 0x54, 0x50));
	}

	[Fact]
	public void Background_needs_a_jpeg()
	{
		var act = () => MacroDeckCommands.Background(V3, new MacroDeckRegion(0, 0, 1, 1), 0, []);
		act.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void Boot_logo_is_LOG_length_and_target_1_then_the_jpeg_then_STP()
	{
		var jpeg = new byte[1500];
		jpeg[0] = 0xFF;
		var reports = MacroDeckCommands.BootLogo(V3, jpeg);
		reports.Should().HaveCount(4);
		reports[0].Should().Equal(Golden(1024, 0x4C, 0x4F, 0x47, 0x00, 0x00, 0x05, 0xDC, 0x01));
		reports[1][1].Should().Be(0xFF);
		reports[3].Should().Equal(Golden(1024, 0x53, 0x54, 0x50));
	}

	[Fact]
	public void Boot_logo_needs_a_jpeg()
	{
		var act = () => MacroDeckCommands.BootLogo(V3, []);
		act.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void Clear_background_is_BGCLE_and_the_position()
	{
		MacroDeckCommands.ClearBackground(V3, 3).Should().Equal(Golden(1024, 0x42, 0x47, 0x43, 0x4C, 0x45, 0x03));
	}

	[Theory]
	[InlineData(1, 1)]
	[InlineData(1023, 1)]
	[InlineData(1024, 1)]
	[InlineData(1025, 2)]
	[InlineData(2048, 2)]
	[InlineData(2049, 3)]
	public void Image_chunks_at_packet_boundaries(int length, int chunks)
	{
		var jpeg = Enumerable.Range(0, length).Select(i => (byte)((i % 250) + 1)).ToArray();
		var reports = MacroDeckCommands.Image(V3, 0, jpeg);
		reports.Should().HaveCount(chunks + 2);
		reports.Should().OnlyContain(r => r.Length == 1025);
		reports[0][11].Should().Be((byte)(length >> 8));
		reports[0][12].Should().Be((byte)(length & 0xFF));
		reports.Skip(1).Take(chunks).SelectMany(r => r.Skip(1)).Take(length).Should().Equal(jpeg);
		reports.Skip(1).Take(chunks).SelectMany(r => r.Skip(1)).Skip(length).Should().OnlyContain(b => b == 0, "the last chunk is zero padded");
	}

	[Fact]
	public void Image_on_protocol_1_uses_512_byte_packets()
	{
		var reports = MacroDeckCommands.Image(V1, 0, new byte[600]);
		reports.Should().HaveCount(4);
		reports.Should().OnlyContain(r => r.Length == 513);
	}

	[Theory]
	[InlineData(-1, 1)]
	[InlineData(6, 1)]
	[InlineData(0, 0)]
	[InlineData(0, 65536)]
	public void Image_refuses_a_bad_key_or_size(int key, int length)
	{
		var act = () => MacroDeckCommands.Image(V3, key, new byte[length]);
		act.Should().Throw<ArgumentException>();
	}

	[Fact]
	public void Clear_one_key_is_CLE_with_key_plus_one()
	{
		Hex(MacroDeckCommands.Clear(V3, 4)).Should().Equal(Hex(Golden(1024, 0x43, 0x4C, 0x45, 0x00, 0x00, 0x00, 5)));
	}

	[Fact]
	public void Clear_all_is_CLE_FF_then_STP_on_protocol_2_and_later()
	{
		Hex(MacroDeckCommands.ClearAll(V3)).Should().Equal(Hex(Golden(1024, 0x43, 0x4C, 0x45, 0x00, 0x00, 0x00, 0xFF), Golden(1024, 0x53, 0x54, 0x50)));
		MacroDeckCommands.ClearAll(V2).Should().HaveCount(2);
	}

	[Fact]
	public void Clear_all_has_no_STP_before_protocol_2()
	{
		Hex(MacroDeckCommands.ClearAll(V1)).Should().Equal(Hex(Golden(512, 0x43, 0x4C, 0x45, 0x00, 0x00, 0x00, 0xFF)));
	}

	[Fact]
	public void Keep_alive_is_CONNECT()
	{
		MacroDeckCommands.KeepAlive(V3).Should().Equal(Golden(1024, 0x43, 0x4F, 0x4E, 0x4E, 0x45, 0x43, 0x54));
	}

	[Fact]
	public void Sleep_is_HAN()
	{
		MacroDeckCommands.Sleep(V3).Should().Equal(Golden(1024, 0x48, 0x41, 0x4E));
	}

	[Fact]
	public void Every_command_starts_with_the_report_id_and_prefix()
	{
		var all = new[] { MacroDeckCommands.Wake(V3), MacroDeckCommands.Stop(V3), MacroDeckCommands.KeepAlive(V3), MacroDeckCommands.Sleep(V3) };
		all.Should().OnlyContain(r => r[0] == 0 && r.Skip(1).Take(5).SequenceEqual(new byte[] { 0x43, 0x52, 0x54, 0, 0 }));
	}
}
