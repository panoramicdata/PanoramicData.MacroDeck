using PanoramicData.MacroDeck;

namespace PanoramicData.MacroDeck.Test;

public class InputTests
{
	private static MacroDeckProfile V3 => MacroDeckProfiles.SoomfonSe;

	private static MacroDeckProfile V2 => V3 with { Protocol = 2 };

	private static byte[] Report(byte code, byte? state, bool ack = true, bool reportId = false)
	{
		var data = new byte[reportId ? 65 : 64];
		var offset = reportId ? 1 : 0;
		(ack ? "ACK"u8 : "NAK"u8).CopyTo(data.AsSpan(offset));
		data[offset + 9] = code;
		data[offset + 10] = state ?? 0;
		return data;
	}

	public static TheoryData<byte, MacroDeckControl, int> Presses => new()
	{
		{ 0x25, MacroDeckControl.Button, 0 },
		{ 0x30, MacroDeckControl.Button, 1 },
		{ 0x31, MacroDeckControl.Button, 2 },
		{ 0x35, MacroDeckControl.KnobPress, 0 },
		{ 0x33, MacroDeckControl.KnobPress, 1 },
		{ 0x34, MacroDeckControl.KnobPress, 2 },
	};

	[Theory]
	[MemberData(nameof(Presses))]
	public void V3_reports_down_then_up_from_the_state_byte(byte code, MacroDeckControl control, int index)
	{
		MacroDeckInputParser.Parse(V3, Report(code, 1)).Should().Equal([new MacroDeckInput(control, index, MacroDeckInputKind.Down)]);
		MacroDeckInputParser.Parse(V3, Report(code, 0)).Should().Equal([new MacroDeckInput(control, index, MacroDeckInputKind.Up)]);
	}

	[Theory]
	[MemberData(nameof(Presses))]
	public void V2_makes_up_a_down_and_an_up(byte code, MacroDeckControl control, int index)
	{
		MacroDeckInputParser.Parse(V2, Report(code, null)).Should().Equal(
			new MacroDeckInput(control, index, MacroDeckInputKind.Down),
			new MacroDeckInput(control, index, MacroDeckInputKind.Up));
	}

	[Theory]
	[InlineData(0x50, 0, MacroDeckInputKind.TurnLeft)]
	[InlineData(0x51, 0, MacroDeckInputKind.TurnRight)]
	[InlineData(0x90, 1, MacroDeckInputKind.TurnLeft)]
	[InlineData(0x91, 1, MacroDeckInputKind.TurnRight)]
	[InlineData(0x60, 2, MacroDeckInputKind.TurnLeft)]
	[InlineData(0x61, 2, MacroDeckInputKind.TurnRight)]
	public void Knob_turns_are_one_event_whatever_the_version(byte code, int knob, MacroDeckInputKind kind)
	{
		var expected = new[] { new MacroDeckInput(MacroDeckControl.KnobTurn, knob, kind) };
		MacroDeckInputParser.Parse(V3, Report(code, 1)).Should().Equal(expected);
		MacroDeckInputParser.Parse(V3, Report(code, 0)).Should().Equal(expected);
		MacroDeckInputParser.Parse(V2, Report(code, null)).Should().Equal(expected);
	}

	[Fact]
	public void A_report_not_starting_with_ACK_is_ignored()
	{
		MacroDeckInputParser.Parse(V3, Report(0x25, 1, ack: false)).Should().BeEmpty();
	}

	[Fact]
	public void An_unknown_code_or_a_short_report_is_ignored()
	{
		MacroDeckInputParser.Parse(V3, Report(0xEE, 1)).Should().BeEmpty();
		MacroDeckInputParser.Parse(V3, "ACK"u8).Should().BeEmpty();
		MacroDeckInputParser.Parse(V3, []).Should().BeEmpty();
	}

	[Fact]
	public void A_leading_zero_report_id_is_dropped()
	{
		MacroDeckInputParser.Parse(V3, Report(0x25, 1, reportId: true)).Should().Equal([new MacroDeckInput(MacroDeckControl.Button, 0, MacroDeckInputKind.Down)]);
	}

	[Fact]
	public void Every_soomfon_se_code_is_verified_on_the_device()
	{
		MacroDeckProfiles.SoomfonSe.Codes.Where(c => c.Control == MacroDeckControl.LcdKey).Should().HaveCount(6);
		MacroDeckProfiles.SoomfonSe.Codes.Should().HaveCount(6 + 3 + 3 + 6).And.OnlyContain(c => c.Verified);
	}

	[Fact]
	public void Key_numbers_run_lcd_keys_then_buttons_and_knobs_have_none()
	{
		V3.KeyOf(new MacroDeckInput(MacroDeckControl.LcdKey, 5, MacroDeckInputKind.Down)).Should().Be(5);
		V3.KeyOf(new MacroDeckInput(MacroDeckControl.Button, 2, MacroDeckInputKind.Down)).Should().Be(8);
		V3.KeyOf(new MacroDeckInput(MacroDeckControl.KnobPress, 0, MacroDeckInputKind.Down)).Should().BeNull();
	}

	[Fact]
	public void The_device_reads_and_parses_through_the_transport()
	{
		var transport = new FakeTransport();
		using var device = new MacroDeckDevice(V3, transport);
		device.ReadInput(10).Should().BeEmpty();
		transport.Enqueue(Report(0x30, 1));
		device.ReadInput(10).Should().Equal([new MacroDeckInput(MacroDeckControl.Button, 1, MacroDeckInputKind.Down)]);
		transport.Enqueue(Report(0x30, 1));
		device.ReadRaw(10)![9].Should().Be(0x30);
	}

	// Reports exactly as the SOOMFON Stream Controller SE (1500:3001, firmware 0002) sent them: 513 bytes, the report id
	// 00, "ACK" 00 00 "OK" 00 00, the code and the state, zero padded. Captured during the validation in
	// docs/hardware/macrodeck-validation.md.
	private static byte[] Captured(string head)
	{
		var report = new byte[513];
		Convert.FromHexString(head.Replace(" ", string.Empty, StringComparison.Ordinal)).CopyTo(report, 0);
		return report;
	}

	public static TheoryData<string, MacroDeckControl, int, MacroDeckInputKind> CapturedReports => new()
	{
		{ "00 41 43 4B 00 00 4F 4B 00 00 01 01", MacroDeckControl.LcdKey, 0, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 01 00", MacroDeckControl.LcdKey, 0, MacroDeckInputKind.Up },
		{ "00 41 43 4B 00 00 4F 4B 00 00 02 01", MacroDeckControl.LcdKey, 1, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 03 01", MacroDeckControl.LcdKey, 2, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 04 01", MacroDeckControl.LcdKey, 3, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 05 01", MacroDeckControl.LcdKey, 4, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 06 01", MacroDeckControl.LcdKey, 5, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 06 00", MacroDeckControl.LcdKey, 5, MacroDeckInputKind.Up },
		{ "00 41 43 4B 00 00 4F 4B 00 00 25 01", MacroDeckControl.Button, 0, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 25 00", MacroDeckControl.Button, 0, MacroDeckInputKind.Up },
		{ "00 41 43 4B 00 00 4F 4B 00 00 30 01", MacroDeckControl.Button, 1, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 31 01", MacroDeckControl.Button, 2, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 33 01", MacroDeckControl.KnobPress, 1, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 33 00", MacroDeckControl.KnobPress, 1, MacroDeckInputKind.Up },
		{ "00 41 43 4B 00 00 4F 4B 00 00 34 01", MacroDeckControl.KnobPress, 2, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 34 00", MacroDeckControl.KnobPress, 2, MacroDeckInputKind.Up },
		{ "00 41 43 4B 00 00 4F 4B 00 00 35 01", MacroDeckControl.KnobPress, 0, MacroDeckInputKind.Down },
		{ "00 41 43 4B 00 00 4F 4B 00 00 35 00", MacroDeckControl.KnobPress, 0, MacroDeckInputKind.Up },
		{ "00 41 43 4B 00 00 4F 4B 00 00 50 00", MacroDeckControl.KnobTurn, 0, MacroDeckInputKind.TurnLeft },
		{ "00 41 43 4B 00 00 4F 4B 00 00 51 00", MacroDeckControl.KnobTurn, 0, MacroDeckInputKind.TurnRight },
		{ "00 41 43 4B 00 00 4F 4B 00 00 90 00", MacroDeckControl.KnobTurn, 1, MacroDeckInputKind.TurnLeft },
		{ "00 41 43 4B 00 00 4F 4B 00 00 91 00", MacroDeckControl.KnobTurn, 1, MacroDeckInputKind.TurnRight },
		{ "00 41 43 4B 00 00 4F 4B 00 00 60 00", MacroDeckControl.KnobTurn, 2, MacroDeckInputKind.TurnLeft },
		{ "00 41 43 4B 00 00 4F 4B 00 00 61 00", MacroDeckControl.KnobTurn, 2, MacroDeckInputKind.TurnRight },
	};

	[Theory]
	[MemberData(nameof(CapturedReports))]
	public void Reports_captured_from_the_soomfon_se_parse(string head, MacroDeckControl control, int index, MacroDeckInputKind kind)
	{
		MacroDeckInputParser.Parse(V3, Captured(head)).Should().Equal([new MacroDeckInput(control, index, kind)]);
	}
}
