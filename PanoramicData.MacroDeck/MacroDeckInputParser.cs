namespace PanoramicData.MacroDeck;

/// <summary>
/// Reads input reports. A report is ignored unless it starts with "ACK"; byte 9 is the input code and, on protocol 3,
/// byte 10 is the state. Earlier protocols report only a press, so a down and then an up are made up.
/// Source: mirajazz and ajazz-sdk (input report layout), the soomfon page on PyPI (protocol 3 state byte).
/// </summary>
public static class MacroDeckInputParser
{
	/// <summary>The index of the input code in a report.</summary>
	public static int CodeIndex => 9;

	/// <summary>The index of the state in a protocol 3 report.</summary>
	public static int StateIndex => 10;

	/// <summary>The inputs in a report; none when it is not an ACK report or the code is unknown to the model.</summary>
	public static IReadOnlyList<MacroDeckInput> Parse(MacroDeckProfile profile, ReadOnlySpan<byte> report)
	{
		ArgumentNullException.ThrowIfNull(profile);
		var data = WithoutReportId(report);
		if (data.Length <= CodeIndex || !data.StartsWith("ACK"u8))
		{
			return [];
		}

		if (profile.CodeFor(data[CodeIndex]) is not { } code)
		{
			return [];
		}

		if (code.Control == MacroDeckControl.KnobTurn)
		{
			return [new MacroDeckInput(code.Control, code.Index, code.Turn ?? MacroDeckInputKind.TurnRight)];
		}

		return PressOf(profile, code, data);
	}

	// HidSharp hands back the report id first. When it is 0 (these devices use none) and the ACK follows, it is dropped.
	private static ReadOnlySpan<byte> WithoutReportId(ReadOnlySpan<byte> report)
	{
		return report.Length > 3 && report[0] == 0 && report[1..].StartsWith("ACK"u8) ? report[1..] : report;
	}

	private static List<MacroDeckInput> PressOf(MacroDeckProfile profile, MacroDeckInputCode code, ReadOnlySpan<byte> data)
	{
		if (!profile.ReportsState)
		{
			return
			[
				new MacroDeckInput(code.Control, code.Index, MacroDeckInputKind.Down),
				new MacroDeckInput(code.Control, code.Index, MacroDeckInputKind.Up),
			];
		}

		var down = data.Length > StateIndex && data[StateIndex] != 0;
		return [new MacroDeckInput(code.Control, code.Index, down ? MacroDeckInputKind.Down : MacroDeckInputKind.Up)];
	}
}
