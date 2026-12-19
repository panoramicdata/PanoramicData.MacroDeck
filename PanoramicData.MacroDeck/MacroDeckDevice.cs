using SkiaSharp;
using System.Security.Cryptography;

namespace PanoramicData.MacroDeck;

/// <summary>
/// One open controller: draws keys, sets the panel background, reads input and keeps the device alive. Writes are
/// serialised, so a thread may read while another draws. Every transport failure passes through as the exception the
/// transport threw, except in the keep-alive timer, which records it in <see cref="KeepAliveFault"/>.
/// </summary>
/// <remarks>
/// <para>
/// The panel is one LCD behind all the key windows. Its background is the device's power-on image, kept in flash and
/// written by <see cref="SetPanelBackground"/>; key images are drawn on top of it, each in its own slot. The wake
/// (DIS) and clear (CLE) commands blank the whole panel, background included, until the device is powered again. The
/// device reports no input until it has been woken, so <see cref="Start(int)"/> wakes it, once per open; then set the
/// background and draw the keys. Nothing else sends DIS, and only the low-level <see cref="ClearDisplay"/> sends CLE.
/// </para>
/// <para>
/// So the flash is written once each time the device is opened or reopened (the background after the wake), and once
/// for each layout change.
/// </para>
/// <para>
/// The controller drops off USB about 30 seconds after the last command it was sent, so a keep-alive (CONNECT) is
/// sent on a timer for as long as the device is open.
/// </para>
/// </remarks>
public sealed class MacroDeckDevice : IDisposable
{
	private readonly IMacroDeckTransport _transport;
	private readonly Lock _write = new();
	private readonly ITimer? _keepAlive;
	private volatile Exception? _keepAliveFault;
	private volatile bool _disposed;

	/// <summary>Takes the transport; the device owns it and closes it. Sends the keep-alive every <see cref="DefaultKeepAliveInterval"/>.</summary>
	public MacroDeckDevice(MacroDeckProfile profile, IMacroDeckTransport transport)
		: this(profile, transport, DefaultKeepAliveInterval, TimeProvider.System)
	{
	}

	/// <summary>Takes the transport, and sends the keep-alive at the interval on the time provider's clock; a zero or infinite interval sends none.</summary>
	public MacroDeckDevice(MacroDeckProfile profile, IMacroDeckTransport transport, TimeSpan keepAliveInterval, TimeProvider timeProvider)
	{
		ArgumentNullException.ThrowIfNull(profile);
		Profile = profile;
		ArgumentNullException.ThrowIfNull(transport);
		_transport = transport;
		ArgumentNullException.ThrowIfNull(timeProvider);
		if (keepAliveInterval > TimeSpan.Zero && keepAliveInterval != Timeout.InfiniteTimeSpan)
		{
			_keepAlive = timeProvider.CreateTimer(_ => SendKeepAlive(), null, keepAliveInterval, keepAliveInterval);
		}
	}

	/// <summary>How often the keep-alive is sent: well inside the 30 seconds after which the controller drops off USB.</summary>
	public static TimeSpan DefaultKeepAliveInterval => TimeSpan.FromSeconds(8);

	/// <summary>The model.</summary>
	public MacroDeckProfile Profile { get; }

	/// <summary>Where the unit sits for the user, which decides where a centred icon goes; right-handed by default.</summary>
	public MacroDeckViewpoint Viewpoint { get; set; }

	/// <summary>How <see cref="SetKeyIcon"/> places icons: centred by default.</summary>
	public MacroDeckIconFit IconFit { get; set; }

	/// <summary>The last failure of the keep-alive timer, or null. A failure usually means the controller was unplugged.</summary>
	public Exception? KeepAliveFault => _keepAliveFault;

	/// <summary>
	/// The SHA-256 (hex) of the panel background on show, or null when none has been written since the device was
	/// started: the wake in <see cref="Start(int)"/> blanks the panel.
	/// </summary>
	public string? PanelBackgroundHash { get; private set; }

	/// <summary>The JPEG drawn by <see cref="Blank"/>; black at the key image size unless set.</summary>
	public byte[] BlankKeyImage
	{
		get => field ??= MacroDeckImage.Blank(Profile);
		set => field = value ?? throw new ArgumentNullException(nameof(value));
	}

	/// <summary>Starts the device at full brightness (see <see cref="Start(int)"/>).</summary>
	public void Start()
	{
		Start(100);
	}

	/// <summary>
	/// Starts the device: wakes it (DIS), without which it reports no input, and sets the brightness. The wake blanks
	/// the whole panel, so call this once after opening, then <see cref="SetPanelBackground"/>, then draw the keys.
	/// </summary>
	public void Start(int brightnessPercent)
	{
		Send(MacroDeckCommands.Init(Profile, brightnessPercent));
		PanelBackgroundHash = null;
	}

	/// <summary>Sets the brightness, 0 to 100.</summary>
	public void SetBrightness(int percent)
	{
		Send([MacroDeckCommands.Brightness(Profile, percent)]);
	}

	/// <summary>
	/// Draws an LCD key from a JPEG already the right size and rotation (see <see cref="MacroDeckImage"/>). Only the
	/// key's slot changes, so this is the call for animation.
	/// </summary>
	public void SetKeyImage(int key, byte[] jpeg)
	{
		ArgumentNullException.ThrowIfNull(jpeg);
		Send(MacroDeckCommands.Image(Profile, key, jpeg));
	}

	/// <summary>
	/// Draws an LCD key from an icon of any size, placed as <see cref="IconFit"/> and <see cref="Viewpoint"/> say
	/// (<see cref="MacroDeckIcon"/>), on black.
	/// </summary>
	public void SetKeyIcon(int key, SKBitmap icon)
	{
		SetKeyImage(key, MacroDeckIcon.Encode(Profile, key, icon, IconFit, Viewpoint));
	}

	/// <summary>Empties one LCD key by drawing <see cref="BlankKeyImage"/> in its slot; the background is untouched.</summary>
	public void Blank(int key)
	{
		SetKeyImage(key, BlankKeyImage);
	}

	/// <summary>Empties every LCD key (see <see cref="Blank"/>).</summary>
	public void BlankAll()
	{
		for (var key = 0; key < Profile.LcdKeys; key++)
		{
			Blank(key);
		}
	}

	/// <summary>
	/// Sets the panel background, the power-on image behind every key, from a JPEG of the whole panel (see
	/// <see cref="MacroDeckImage.EncodePanel"/>). It shows at once, and key images draw on top of it. It is written to
	/// the device's flash, which wears with each write: so it is only written when it differs from the background on
	/// show (<see cref="PanelBackgroundHash"/>), and it is meant for the start and for occasional changes, such as a new
	/// layout, never for animation. Returns whether it was written.
	/// </summary>
	public bool SetPanelBackground(byte[] jpeg)
	{
		ArgumentNullException.ThrowIfNull(jpeg);
		var hash = Convert.ToHexString(SHA256.HashData(jpeg));
		if (string.Equals(hash, PanelBackgroundHash, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		Send(MacroDeckCommands.BootLogo(Profile, jpeg));
		PanelBackgroundHash = hash;
		return true;
	}

	/// <summary>Sends the keep-alive now; the timer also sends it.</summary>
	public void KeepAlive()
	{
		Send([MacroDeckCommands.KeepAlive(Profile)]);
	}

	/// <summary>Low level: puts the display to sleep (HAN).</summary>
	public void Sleep()
	{
		Send([MacroDeckCommands.Sleep(Profile)]);
	}

	/// <summary>Low level: wakes the display (DIS), as <see cref="Start(int)"/> does. This blanks the whole panel, background included, until the device is powered again.</summary>
	public void Wake()
	{
		Send([MacroDeckCommands.Wake(Profile)]);
		PanelBackgroundHash = null;
	}

	/// <summary>Low level: clears every key (CLE). This blanks the whole panel, background included, until the device is powered again.</summary>
	public void ClearDisplay()
	{
		Send(MacroDeckCommands.ClearAll(Profile));
		PanelBackgroundHash = null;
	}

	/// <summary>Reads one raw input report, or null when none came within the timeout.</summary>
	public byte[]? ReadRaw(int timeoutMs)
	{
		var buffer = new byte[Math.Max(64, Profile.PacketSize + 1)];
		var length = _transport.Read(buffer, timeoutMs);
		return length > 0 ? buffer[..length] : null;
	}

	/// <summary>Waits up to the timeout for a report and returns the inputs in it; none when it times out or is not an input.</summary>
	public IReadOnlyList<MacroDeckInput> ReadInput(int timeoutMs)
	{
		return ReadRaw(timeoutMs) is { } report ? MacroDeckInputParser.Parse(Profile, report) : [];
	}

	/// <inheritdoc />
	public void Dispose()
	{
		_disposed = true;
		_keepAlive?.Dispose();
		lock (_write)
		{
			_transport.Dispose();
		}
	}

	private void SendKeepAlive()
	{
		if (_disposed)
		{
			return;
		}

		try
		{
			KeepAlive();
		}
		catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or UnauthorizedAccessException or InvalidOperationException)
		{
			// A write timeout included: the timer runs on the thread pool, where a throw would end the process.
			_keepAliveFault = ex;
		}
	}

	private void Send(IReadOnlyList<byte[]> reports)
	{
		lock (_write)
		{
			ObjectDisposedException.ThrowIf(_disposed, this);
			foreach (var report in reports)
			{
				_transport.Write(report);
			}
		}
	}
}
