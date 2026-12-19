namespace PanoramicData.MacroDeck;

/// <summary>
/// The models of controller known, and the exact vendor:product pairs that may be opened. Only a verified profile is
/// on the allow-list; nothing is ever opened by vendor id alone, and no other device is enumerated and opened.
/// </summary>
public static class MacroDeckProfiles
{
	// Input codes: LCD keys 0x01 to 0x06; buttons 0x25, 0x30, 0x31. Knobs in physical order, each press then turns
	// (counter-clockwise, clockwise): top (big) 0x35, 0x50/0x51; bottom-left 0x33, 0x90/0x91; bottom-right 0x34,
	// 0x60/0x61. Source: the vendor's StreamDock Device SDK (MIT), Python-SDK StreamDockN3.py decode_input_event.
	private static IReadOnlyList<MacroDeckInputCode> N3Codes { get; } = BuildN3Codes();

	/// <summary>The SOOMFON Stream Controller SE (CN002): six LCD keys, three buttons and three knobs. USB 1500:3001, protocol 3.</summary>
	/// <remarks>
	/// Source: soomfon on PyPI (ids and protocol 3), mirajazz and ajazz-sdk (framing). The 64x64 key image is from mirajazz
	/// for protocol 3, and the vendor's StreamDock Device SDK (MIT, StreamDockN3.py) gives 64x64 at -90 degrees for this
	/// model and a 320x240 panel. The rotation is 270 anticlockwise (90 clockwise), seen on the device (firmware 0002).
	/// The panel windows were measured on a unit with the knob calibration on 2026-12-19, from three viewpoints,
	/// right-handed the default. They are the defaults for every device of this model, so none needs calibrating; the
	/// slots are from a photo. Borders drawn with a bleed (<see cref="MacroDeckImage.Frames(MacroDeckPanel, SkiaSharp.SKColor, IReadOnlyList{SkiaSharp.SKColor})"/>) do not need them exact
	/// (docs/hardware/macrodeck-validation.md).
	/// </remarks>
	public static MacroDeckProfile SoomfonSe { get; } = new(
		"SOOMFON Stream Controller SE",
		0x1500,
		0x3001,
		Protocol: 3,
		KeyImageSize: 64,
		KeyImageRotation: 270,
		LcdKeys: 6,
		Buttons: 3,
		Knobs: 3,
		N3Codes,
		Verified: true,
		SoomfonSePanel());

	// Windows from a knob calibration of a unit on 2026-12-19 (docs/hardware/macrodeck-validation.md): the outer edges of
	// the 3x2 block read from each viewpoint on the ruler, to 3 pixels (right-handed left 20, right 306; front left 14,
	// right 304; left-handed left 10, right 298; top 22 and bottom 202 from all three), with the windows 78x70 and evenly
	// spaced inside it. Slots: 64x64, from a photo of slot markers over the ruler (x 21, 126, 231; y 25, 134).
	private static MacroDeckPanel SoomfonSePanel()
	{
		const int Width = 78;
		const int Height = 70;
		const int Top = 22;
		const int Bottom = 202;
		var rightHanded = MacroDeckCalibration.EvenWindows(3, 2, new MacroDeckRegion(20, Top, 306 - 20, Bottom - Top), Width, Height);
		var front = MacroDeckCalibration.EvenWindows(3, 2, new MacroDeckRegion(14, Top, 304 - 14, Bottom - Top), Width, Height);
		var leftHanded = MacroDeckCalibration.EvenWindows(3, 2, new MacroDeckRegion(10, Top, 298 - 10, Bottom - Top), Width, Height);
		int[] slotX = [21, 126, 231];
		int[] slotY = [25, 134];
		List<MacroDeckKeyArea> keys = [];
		for (var key = 0; key < 6; key++)
		{
			keys.Add(new MacroDeckKeyArea(rightHanded[key], new MacroDeckRegion(slotX[key % 3], slotY[key / 3], 64, 64)));
		}

		return new MacroDeckPanel(320, 240, keys, Calibrated: true, new Dictionary<MacroDeckViewpoint, IReadOnlyList<MacroDeckRegion>>
		{
			[MacroDeckViewpoint.RightHanded] = rightHanded,
			[MacroDeckViewpoint.Front] = front,
			[MacroDeckViewpoint.LeftHanded] = leftHanded,
		});
	}

	/// <summary>Every model listed. Those not <see cref="MacroDeckProfile.Verified"/> are research only and are never opened.</summary>
	/// <remarks>
	/// The ids and protocol versions of the disabled models are listed from the opendeck-akp03 device table
	/// (src/mappings.rs); only the facts are used, no code. They are unconfirmed on hardware: check each before setting
	/// Verified. No source gives a Basicolor product id, so it is not listed.
	/// </remarks>
	public static IReadOnlyList<MacroDeckProfile> All { get; } =
	[
		SoomfonSe,
		Disabled("Ajazz AKP03", 0x0300, 0x1001, protocol: 2),
		Disabled("Ajazz AKP03E", 0x0300, 0x1002, protocol: 2),
		Disabled("Ajazz AKP03R", 0x0300, 0x1003, protocol: 2),
		Disabled("Ajazz AKP03E rev2", 0x0300, 0x3002, protocol: 3),
		Disabled("Ajazz AKP03R rev2", 0x0300, 0x3003, protocol: 3),
		Disabled("Mirabox N3", 0x6602, 0x1000, protocol: 2),
		Disabled("Mirabox N3", 0x6602, 0x1002, protocol: 2),
		Disabled("Mirabox N3", 0x6603, 0x1002, protocol: 3),
		Disabled("Mirabox N3", 0x6603, 0x1003, protocol: 3),
		Disabled("TreasLin N3", 0x5548, 0x1001, protocol: 3),
		Disabled("Redragon SS-551", 0x0200, 0x2000, protocol: 3),
		Disabled("Mars Gaming MSD-TWO", 0x0B00, 0x1001, protocol: 2),
	];

	/// <summary>The profiles that may be opened: the verified ones.</summary>
	public static IReadOnlyList<MacroDeckProfile> Allowed { get; } = [.. All.Where(p => p.Verified)];

	/// <summary>The verified profile with exactly this vendor and product id, or null. A vendor id alone never matches.</summary>
	public static MacroDeckProfile? Find(int vendorId, int productId)
	{
		return Allowed.Where(p => p.VendorId == vendorId).FirstOrDefault(p => p.ProductId == productId);
	}

	/// <summary>Whether this exact vendor:product pair is on the allow-list.</summary>
	public static bool IsAllowed(int vendorId, int productId)
	{
		return Find(vendorId, productId) is not null;
	}

	private static MacroDeckProfile Disabled(string name, int vendor, int product, int protocol)
	{
		// Protocol 2 models take 60x60 images unrotated; protocol 3 models take 64x64 rotated by 90, as mirajazz has it.
		// The SOOMFON SE, protocol 3, turned out to need 270 on the device (90 was upside down), so these may need 270 too.
		// That is unconfirmed until one is tried, and they are never opened until then.
		var v3 = protocol >= 3;
		return new MacroDeckProfile(name, vendor, product, protocol, v3 ? 64 : 60, KeyImageRotation: v3 ? 90 : 0, LcdKeys: 6, Buttons: 3, Knobs: 3, N3Codes, Verified: false);
	}

	private static List<MacroDeckInputCode> BuildN3Codes()
	{
		// The LCD keys are 0x01 to 0x06 left to right, then top to bottom (vendor SDK StreamDockN3.py, _HW_TO_LOGICAL_KEY).
		// Every code here was pressed or turned on a SOOMFON SE (docs/hardware/macrodeck-validation.md), with a down and
		// an up for each key and button, and one report per knob detent.
		List<MacroDeckInputCode> codes = [];
		for (var i = 0; i < 6; i++)
		{
			codes.Add(new MacroDeckInputCode((byte)(i + 1), MacroDeckControl.LcdKey, i));
		}

		byte[] buttons = [0x25, 0x30, 0x31];
		byte[] presses = [0x35, 0x33, 0x34];
		byte[][] turns = [[0x50, 0x51], [0x90, 0x91], [0x60, 0x61]];
		for (var i = 0; i < 3; i++)
		{
			codes.Add(new MacroDeckInputCode(buttons[i], MacroDeckControl.Button, i));
			codes.Add(new MacroDeckInputCode(presses[i], MacroDeckControl.KnobPress, i));
			codes.Add(new MacroDeckInputCode(turns[i][0], MacroDeckControl.KnobTurn, i, MacroDeckInputKind.TurnLeft));
			codes.Add(new MacroDeckInputCode(turns[i][1], MacroDeckControl.KnobTurn, i, MacroDeckInputKind.TurnRight));
		}

		return codes;
	}
}
