namespace PanoramicData.MacroDeck;

/// <summary>
/// Builds the output reports. Every report is the report id 0x00, then "CRT" 00 00, then a command tag and its
/// arguments, zero-padded to the packet size. Source for the framing and every command: mirajazz and ajazz-sdk
/// (the command tables), and the soomfon page on PyPI for protocol 3.
/// </summary>
public static class MacroDeckCommands
{
	/// <summary>The five bytes after the report id: "CRT" 00 00.</summary>
	public static ReadOnlySpan<byte> Prefix => "CRT\0\0"u8;

	/// <summary>The report that wakes the display: DIS. On the SOOMFON SE it also blanks the whole panel, background included.</summary>
	public static byte[] Wake(MacroDeckProfile profile)
	{
		return Command(profile, "DIS"u8, []);
	}

	/// <summary>The report that sets the brightness: LIG 00 00 then 0 to 100.</summary>
	public static byte[] Brightness(MacroDeckProfile profile, int percent)
	{
		return Command(profile, "LIG"u8, [0, 0, (byte)Math.Clamp(percent, 0, 100)]);
	}

	/// <summary>
	/// The reports that start the device: DIS, then LIG at the brightness given. On the SOOMFON SE the device reports no
	/// input until it has had DIS, and DIS blanks the whole panel, background included: so send this once per open,
	/// before the background and the keys are drawn.
	/// </summary>
	public static IReadOnlyList<byte[]> Init(MacroDeckProfile profile, int percent)
	{
		return [Wake(profile), Brightness(profile, percent)];
	}

	/// <summary>
	/// The reports that draw a key from a JPEG: BAT 00 00 length-high length-low key+1, then the JPEG in packet-size
	/// chunks (each report is the report id and a packet), then STP.
	/// </summary>
	public static IReadOnlyList<byte[]> Image(MacroDeckProfile profile, int key, ReadOnlySpan<byte> jpeg)
	{
		ArgumentNullException.ThrowIfNull(profile);
		ArgumentOutOfRangeException.ThrowIfNegative(key);
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(key, profile.LcdKeys);
		if (jpeg.Length is 0 or > ushort.MaxValue)
		{
			throw new ArgumentException("A key image is 1 to 65535 bytes of JPEG.", nameof(jpeg));
		}

		return WithData(profile, Command(profile, "BAT"u8, [0, 0, (byte)(jpeg.Length >> 8), (byte)(jpeg.Length & 0xFF), (byte)(key + 1)]), jpeg);
	}

	/// <summary>
	/// The reports that draw a JPEG on the panel's background layer at a position: BGPIC, then length (4 bytes), x, y,
	/// width and height (2 bytes each, big-endian), 00 and the layer; then the JPEG in packet-size chunks, then STP.
	/// Unlike LOG (the boot logo), this is not stored on the device. Source: the BGPIC layout in the keydeck
	/// PROTOCOL.md notes, from the vendor SDK's transport library. The SOOMFON SE firmware ignores it; the vendor SDK does
	/// not enable it for that model either.
	/// </summary>
	public static IReadOnlyList<byte[]> Background(MacroDeckProfile profile, MacroDeckRegion region, int layer, ReadOnlySpan<byte> jpeg)
	{
		ArgumentNullException.ThrowIfNull(profile);
		ArgumentNullException.ThrowIfNull(region);
		if (jpeg.IsEmpty)
		{
			throw new ArgumentException("A background is at least one byte of JPEG.", nameof(jpeg));
		}

		var length = jpeg.Length;
		byte[] arguments =
		[
			(byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length,
			.. BigEndian(region.X), .. BigEndian(region.Y), .. BigEndian(region.Width), .. BigEndian(region.Height),
			0, (byte)layer,
		];
		return WithData(profile, Command(profile, "BGPIC"u8, arguments), jpeg);
	}

	/// <summary>
	/// The reports that replace the power-on image, which fills the whole panel: LOG, then the length (4 bytes,
	/// big-endian) and the target 01; then the JPEG in packet-size chunks, then STP. The device keeps it in flash, so
	/// it survives power cycles and each write wears the flash: never send it as part of normal drawing. Source: the
	/// LOG layout in the keydeck driver notes; the vendor SDK sends the N3 boot logo as a 320x240 JPEG turned like the keys.
	/// </summary>
	public static IReadOnlyList<byte[]> BootLogo(MacroDeckProfile profile, ReadOnlySpan<byte> jpeg)
	{
		ArgumentNullException.ThrowIfNull(profile);
		if (jpeg.IsEmpty)
		{
			throw new ArgumentException("A boot logo is at least one byte of JPEG.", nameof(jpeg));
		}

		var length = jpeg.Length;
		return WithData(profile, Command(profile, "LOG"u8, [(byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length, 1]), jpeg);
	}

	/// <summary>The report that clears the background layer: BGCLE, then 1 for the keys, 2 for a touch strip or 3 for both.</summary>
	public static byte[] ClearBackground(MacroDeckProfile profile, int position)
	{
		return Command(profile, "BGCLE"u8, [(byte)position]);
	}

	private static byte[] BigEndian(int value)
	{
		return [(byte)(value >> 8), (byte)value];
	}

	// The header, the data in packet-size chunks (each report is the report id and a packet), then STP.
	private static List<byte[]> WithData(MacroDeckProfile profile, byte[] header, ReadOnlySpan<byte> data)
	{
		var reports = new List<byte[]> { header };
		for (var offset = 0; offset < data.Length; offset += profile.PacketSize)
		{
			var report = new byte[1 + profile.PacketSize];
			data.Slice(offset, Math.Min(profile.PacketSize, data.Length - offset)).CopyTo(report.AsSpan(1));
			reports.Add(report);
		}

		reports.Add(Stop(profile));
		return reports;
	}

	/// <summary>The report that ends an image or a clear: STP.</summary>
	public static byte[] Stop(MacroDeckProfile profile)
	{
		return Command(profile, "STP"u8, []);
	}

	/// <summary>The reports that clear one key: CLE 00 00 00 key+1. On the SOOMFON SE this blanks the whole panel, background included.</summary>
	public static IReadOnlyList<byte[]> Clear(MacroDeckProfile profile, int key)
	{
		ArgumentNullException.ThrowIfNull(profile);
		ArgumentOutOfRangeException.ThrowIfNegative(key);
		ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(key, profile.LcdKeys);
		return [Command(profile, "CLE"u8, [0, 0, 0, (byte)(key + 1)])];
	}

	/// <summary>The reports that clear every key: CLE 00 00 00 FF, then STP on protocol 2 and later. On the SOOMFON SE this blanks the background too.</summary>
	public static IReadOnlyList<byte[]> ClearAll(MacroDeckProfile profile)
	{
		ArgumentNullException.ThrowIfNull(profile);
		var clear = Command(profile, "CLE"u8, [0, 0, 0, 0xFF]);
		return profile.StopAfterClearAll ? [clear, Stop(profile)] : [clear];
	}

	/// <summary>The keep-alive report: CONNECT.</summary>
	public static byte[] KeepAlive(MacroDeckProfile profile)
	{
		return Command(profile, "CONNECT"u8, []);
	}

	/// <summary>The report that puts the display to sleep: HAN.</summary>
	public static byte[] Sleep(MacroDeckProfile profile)
	{
		return Command(profile, "HAN"u8, []);
	}

	private static byte[] Command(MacroDeckProfile profile, ReadOnlySpan<byte> tag, ReadOnlySpan<byte> arguments)
	{
		ArgumentNullException.ThrowIfNull(profile);
		var report = new byte[1 + profile.PacketSize];
		Prefix.CopyTo(report.AsSpan(1));
		tag.CopyTo(report.AsSpan(1 + Prefix.Length));
		arguments.CopyTo(report.AsSpan(1 + Prefix.Length + tag.Length));
		return report;
	}
}
