namespace PanoramicData.MacroDeck;

/// <summary>The kind of control an input code belongs to.</summary>
public enum MacroDeckControl
{
	/// <summary>A key with an LCD image.</summary>
	LcdKey,

	/// <summary>A plain button with no display.</summary>
	Button,

	/// <summary>A knob, pressed in.</summary>
	KnobPress,

	/// <summary>A knob, turned.</summary>
	KnobTurn,
}

/// <summary>What happened to a control.</summary>
public enum MacroDeckInputKind
{
	/// <summary>Pressed.</summary>
	Down,

	/// <summary>Released.</summary>
	Up,

	/// <summary>A knob turned counter-clockwise by one step.</summary>
	TurnLeft,

	/// <summary>A knob turned clockwise by one step.</summary>
	TurnRight,
}

/// <summary>One input code a model reports, and the control it stands for.</summary>
/// <param name="Code">The code, byte 9 of an input report.</param>
/// <param name="Control">The kind of control.</param>
/// <param name="Index">The control's number within its kind, counted from 0.</param>
/// <param name="Turn">For a knob turn, its direction; otherwise null.</param>
/// <param name="Verified">Whether the code has been seen on real hardware. False is a placeholder or a published value not yet confirmed.</param>
public sealed record MacroDeckInputCode(byte Code, MacroDeckControl Control, int Index, MacroDeckInputKind? Turn = null, bool Verified = true);

/// <summary>An input the device reported.</summary>
/// <param name="Control">The kind of control.</param>
/// <param name="Index">The control's number within its kind, from 0.</param>
/// <param name="Kind">What happened to it.</param>
public sealed record MacroDeckInput(MacroDeckControl Control, int Index, MacroDeckInputKind Kind);

/// <summary>
/// One model of controller: its USB ids, protocol version, packet and key image sizes, layout and input codes. A
/// profile is only ever used when <see cref="Verified"/> is true, so a model listed from research alone is never opened.
/// </summary>
/// <param name="Name">The model, in words.</param>
/// <param name="VendorId">The USB vendor id.</param>
/// <param name="ProductId">The USB product id.</param>
/// <param name="Protocol">The protocol version, 0 to 3.</param>
/// <param name="KeyImageSize">An LCD key image's width and height in pixels.</param>
/// <param name="KeyImageRotation">Degrees anticlockwise an upright image is turned before it is sent; 0, 90, 180 or 270.</param>
/// <param name="LcdKeys">How many LCD keys.</param>
/// <param name="Buttons">How many plain buttons.</param>
/// <param name="Knobs">How many knobs; each turns and presses.</param>
/// <param name="Codes">Every input code the model reports.</param>
/// <param name="Verified">Whether the ids and protocol have been confirmed on hardware, so the model may be opened.</param>
/// <param name="Panel">The single LCD behind the keys, when the model has one whose background can be set; otherwise null.</param>
public sealed record MacroDeckProfile(
	string Name,
	int VendorId,
	int ProductId,
	int Protocol,
	int KeyImageSize,
	int KeyImageRotation,
	int LcdKeys,
	int Buttons,
	int Knobs,
	IReadOnlyList<MacroDeckInputCode> Codes,
	bool Verified,
	MacroDeckPanel? Panel = null)
{
	/// <summary>The bytes in one data packet: 512 for protocols 0 and 1, 1024 for 2 and 3.</summary>
	/// <remarks>Source: mirajazz and ajazz-sdk (packet size by protocol version).</remarks>
	public int PacketSize => Protocol >= 2 ? 1024 : 512;

	/// <summary>Whether input reports carry a press state in byte 10 (protocol 3). Earlier models only report a press.</summary>
	/// <remarks>Source: mirajazz (state byte is read only on version 3).</remarks>
	public bool ReportsState => Protocol >= 3;

	/// <summary>Whether a clear-all is followed by a STP, which version 2 and later need.</summary>
	/// <remarks>Source: mirajazz.</remarks>
	public bool StopAfterClearAll => Protocol >= 2;

	/// <summary>The keys a host sees: the LCD keys, then the buttons, counted from 0.</summary>
	public int Keys => LcdKeys + Buttons;

	/// <summary>The input a code stands for, or null for a code this model does not report.</summary>
	public MacroDeckInputCode? CodeFor(byte code)
	{
		return Codes.FirstOrDefault(c => c.Code == code);
	}

	/// <summary>The key number a press of this input is, counted LCD keys first and then buttons; null for a knob.</summary>
	public int? KeyOf(MacroDeckInput input)
	{
		ArgumentNullException.ThrowIfNull(input);
		return input.Control switch
		{
			MacroDeckControl.LcdKey => input.Index,
			MacroDeckControl.Button => LcdKeys + input.Index,
			_ => null,
		};
	}
}

/// <summary>A rectangle on a controller's panel, in the panel's own pixels.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public sealed record MacroDeckRegion(int X, int Y, int Width, int Height);

/// <summary>
/// The single LCD behind a controller's keys, in its own pixels as you read the panel. Its background is the device's
/// power-on image; each key image is drawn on top in its slot, inside the key's window.
/// </summary>
/// <param name="Width">The panel width.</param>
/// <param name="Height">The panel height.</param>
/// <param name="Keys">Each LCD key's window and slot, in key order.</param>
/// <param name="Calibrated">Whether the windows were measured on a device, so they serve as defaults with no calibration; false while they are estimates.</param>
/// <param name="Viewpoints">
/// Each key's window as seen from each viewpoint, in key order, where they differ from <see cref="Keys"/> (which hold
/// the right-handed view): the windows stand in front of the panel, so where they fall on it depends on where the
/// user sits.
/// </param>
public sealed record MacroDeckPanel(
	int Width,
	int Height,
	IReadOnlyList<MacroDeckKeyArea> Keys,
	bool Calibrated,
	IReadOnlyDictionary<MacroDeckViewpoint, IReadOnlyList<MacroDeckRegion>>? Viewpoints = null)
{
	/// <summary>Each key's window as seen from the viewpoint, in key order.</summary>
	public IReadOnlyList<MacroDeckRegion> Windows(MacroDeckViewpoint viewpoint)
	{
		return Viewpoints is not null && Viewpoints.TryGetValue(viewpoint, out var windows) ? windows : [.. Keys.Select(k => k.Window)];
	}

	/// <summary>This panel with each key's window as seen from the viewpoint.</summary>
	public MacroDeckPanel For(MacroDeckViewpoint viewpoint)
	{
		var windows = Windows(viewpoint);
		return this with { Keys = [.. Keys.Select((key, index) => key with { Window = windows[index] })] };
	}

	/// <summary>
	/// This panel with the windows given for the viewpoint, in key order, such as a saved calibration of one device
	/// (<see cref="MacroDeckCalibrator.Windows"/>); for the right-handed view, the key windows too. A program with no saved
	/// calibration uses the profile's panel as it is.
	/// </summary>
	public MacroDeckPanel WithWindows(MacroDeckViewpoint viewpoint, IReadOnlyList<MacroDeckRegion> windows)
	{
		ArgumentNullException.ThrowIfNull(windows);
		if (windows.Count != Keys.Count)
		{
			throw new ArgumentException($"Expected {Keys.Count} windows, one per key, but got {windows.Count}.", nameof(windows));
		}

		var views = Enum.GetValues<MacroDeckViewpoint>().ToDictionary(v => v, Windows);
		views[viewpoint] = windows;
		var keys = viewpoint == MacroDeckViewpoint.RightHanded
			? [.. Keys.Select((key, index) => key with { Window = windows[index] })]
			: Keys;
		return this with { Keys = keys, Viewpoints = views };
	}
}

/// <summary>Where the user sits, which decides where each key window falls on the panel.</summary>
public enum MacroDeckViewpoint
{
	/// <summary>A right-handed user: the device to the left of the mouse. The default.</summary>
	RightHanded,

	/// <summary>Straight in front of the device.</summary>
	Front,

	/// <summary>A left-handed user: the device to the right of the mouse.</summary>
	LeftHanded,
}

/// <summary>Where one LCD key sits on the panel.</summary>
/// <param name="Window">The part of the panel visible through the key's window, from the right-handed viewpoint.</param>
/// <param name="Slot">Where the key image is drawn, inside the window: the key image size, square.</param>
public sealed record MacroDeckKeyArea(MacroDeckRegion Window, MacroDeckRegion Slot);
