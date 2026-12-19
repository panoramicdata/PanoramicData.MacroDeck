using HidSharp;
using PanoramicData.MacroDeck;
using SkiaSharp;
using System.Globalization;
using Xunit.Sdk;

namespace PanoramicData.MacroDeck.Test;

/// <summary>
/// Opt-in tests against a real controller (docs/hardware/macrodeck-validation.md). They skip unless the
/// MACRODECK_LIVE environment variable is 1, and never run in CI: CI does not set it. They open only an
/// allow-listed controller and nothing else. Close any vendor app first. MACRODECK_LIVE_LOG names a file each
/// line is also appended to, and MACRODECK_LIVE_SECONDS sets how long the timed tests run.
/// </summary>
public class LiveTests(ITestOutputHelper output)
{
	private static readonly SKColor[] Colours = [SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Yellow, SKColors.Magenta, SKColors.Cyan];

	private static bool Enabled => Environment.GetEnvironmentVariable("MACRODECK_LIVE") == "1"
		&& Environment.GetEnvironmentVariable("CI") != "true"
		&& Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true";

	private static int Seconds(int fallback)
	{
		return int.TryParse(Environment.GetEnvironmentVariable("MACRODECK_LIVE_SECONDS"), CultureInfo.InvariantCulture, out var seconds) && seconds > 0
			? seconds
			: fallback;
	}

	private static MacroDeckProfile FirstPresent()
	{
		Assert.SkipUnless(Enabled, "Set MACRODECK_LIVE=1 to run against a real controller.");
		// Waits up to a minute: the controller drops off USB and comes back by itself about 30 seconds after the last
		// program to drive it stops sending keep-alives.
		var until = DateTime.UtcNow.AddMinutes(1);
		var present = MacroDeckHid.Present();
		while (present.Count == 0 && DateTime.UtcNow < until)
		{
			Thread.Sleep(500);
			present = MacroDeckHid.Present();
		}

		return present.Count > 0 ? present[0] : throw new XunitException("No allow-listed controller is plugged in.");
	}

	private static MacroDeckDevice OpenFirst()
	{
		var profile = FirstPresent();
		return MacroDeckHid.Open(profile.VendorId, profile.ProductId);
	}

	private void Log(string line)
	{
		var stamped = $"{DateTime.Now:HH:mm:ss.fff} {line}";
		output.WriteLine(stamped);
		if (Environment.GetEnvironmentVariable("MACRODECK_LIVE_LOG") is { Length: > 0 } path)
		{
			File.AppendAllLines(path, [stamped]);
		}
	}

	private static string Hex(byte[] report, int count)
	{
		return string.Join(' ', report.Take(count).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
	}

	// A key image in the key's colour, with a white block at its top-left and its number, to check order and rotation.
	private static byte[] NumberedKey(MacroDeckProfile profile, int key)
	{
		var size = profile.KeyImageSize;
		using var bitmap = new SKBitmap(size, size);
		bitmap.Erase(Colours[key % Colours.Length]);
		using (var canvas = new SKCanvas(bitmap))
		{
			using var white = new SKPaint { Color = SKColors.White };
			canvas.DrawRect(0, 0, size / 4f, size / 4f, white);
			using var black = new SKPaint { Color = SKColors.Black, IsAntialias = true };
			using var font = new SKFont(SKTypeface.Default, size * 0.6f);
			canvas.DrawText((key + 1).ToString(CultureInfo.InvariantCulture), size / 2f, size * 0.75f, SKTextAlign.Center, font, black);
		}

		return MacroDeckImage.Encode(profile, bitmap);
	}

	private static void DrawAll(MacroDeckDevice device)
	{
		for (var key = 0; key < device.Profile.LcdKeys; key++)
		{
			device.SetKeyImage(key, NumberedKey(device.Profile, key));
		}
	}

	private void LogReport(MacroDeckProfile profile, byte[] report)
	{
		var parsed = string.Join(", ", MacroDeckInputParser.Parse(profile, report).Select(i => $"{i.Control}#{i.Index} {i.Kind}"));
		Log($"IN len={report.Length} {Hex(report, 24)} => {(parsed.Length == 0 ? "(not recognised)" : parsed)}");
	}

	// Reads and logs every report that arrives for the time given.
	private void Drain(MacroDeckDevice device, TimeSpan time)
	{
		var until = DateTime.UtcNow + time;
		while (DateTime.UtcNow < until)
		{
			if (device.ReadRaw(100) is { } report)
			{
				LogReport(device.Profile, report);
			}
		}
	}

	// The cue that a timed test has begun: every key blank for three seconds, then the numbered keys.
	private void Cue(MacroDeckDevice device)
	{
		device.Start(100);
		device.BlankAll();
		Drain(device, TimeSpan.FromSeconds(3));
		DrawAll(device);
		Log("CUE numbered keys shown");
	}

	private static string Describe<T>(Func<T> read)
	{
		try
		{
			return Convert.ToString(read(), CultureInfo.InvariantCulture) ?? "(null)";
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
		{
			return $"({ex.GetType().Name})";
		}
	}

	[Fact]
	public void Reports_identity()
	{
		var profile = FirstPresent();
		foreach (var hid in DeviceList.Local.GetHidDevices(profile.VendorId, profile.ProductId).Where(d => d.VendorID == profile.VendorId && d.ProductID == profile.ProductId))
		{
			Log($"ID {profile.VendorId:X4}:{profile.ProductId:X4} path={hid.DevicePath}");
			Log($"ID in={Describe(hid.GetMaxInputReportLength)} out={Describe(hid.GetMaxOutputReportLength)} feature={Describe(hid.GetMaxFeatureReportLength)} release={hid.ReleaseNumberBcd:X4}");
			Log($"ID manufacturer={Describe(hid.GetManufacturer)} product={Describe(hid.GetProductName)} serial={Describe(hid.GetSerialNumber)}");
		}
	}

	[Fact]
	public void Lights_every_key_a_different_colour()
	{
		using var device = OpenFirst();
		device.Start(80);
		DrawAll(device);
		Log("Keys drawn: red, green, blue, yellow, magenta, cyan numbered 1 to 6, each with a white block at its top-left.");
		Drain(device, TimeSpan.FromSeconds(2));
	}

	[Fact]
	public void Logs_raw_input_reports()
	{
		using var device = OpenFirst();
		Cue(device);
		var seconds = Seconds(30);
		Log($"CAPTURE start: press every key, button and knob now ({seconds} seconds).");
		for (var elapsed = 0; elapsed < seconds; elapsed += 10)
		{
			Drain(device, TimeSpan.FromSeconds(Math.Min(10, seconds - elapsed)));
			Log($"CAPTURE {Math.Min(elapsed + 10, seconds)} s");
		}

		Log("CAPTURE end");
	}

	[Fact]
	public void Second_open_while_held()
	{
		using var device = OpenFirst();
		try
		{
			using var second = MacroDeckHid.Open(device.Profile.VendorId, device.Profile.ProductId);
			Log("SHARE a second open succeeded while the first was held");
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Log($"SHARE a second open failed: {ex.GetType().Name}: {ex.Message}");
		}
	}

	[Fact]
	public void Holds_the_display_while_idle()
	{
		// Nothing is sent but the device's own keep-alive; without it the controller drops off USB after about 30 seconds.
		using var device = OpenFirst();
		device.Start(80);
		DrawAll(device);
		var seconds = Seconds(600);
		Log($"IDLE {seconds} seconds, keep-alive every {MacroDeckDevice.DefaultKeepAliveInterval.TotalSeconds} seconds");
		Drain(device, TimeSpan.FromSeconds(seconds));
		Log($"IDLE end, keep-alive fault: {device.KeepAliveFault?.Message ?? "none"}");
	}

	[Fact]
	public void Survives_unplug_and_replug()
	{
		var profile = FirstPresent();
		var until = DateTime.UtcNow.AddSeconds(Seconds(60));
		Log("REPLUG unplug the controller, wait 5 seconds, plug it back in");
		MacroDeckDevice? device = MacroDeckHid.Open(profile.VendorId, profile.ProductId);
		Cue(device);
		try
		{
			while (DateTime.UtcNow < until)
			{
				device = ReadOrReopen(device, profile);
			}
		}
		finally
		{
			device?.Dispose();
		}
	}

	// Reads once; on a failure, closes the device and retries opening it until it is back. Null while it is away.
	private MacroDeckDevice? ReadOrReopen(MacroDeckDevice? device, MacroDeckProfile profile)
	{
		if (device is null)
		{
			Thread.Sleep(500);
			return TryReopen(profile);
		}

		try
		{
			if (device.ReadRaw(250) is { } report)
			{
				LogReport(profile, report);
			}

			return device;
		}
		catch (Exception ex) when (ex is IOException or ObjectDisposedException or UnauthorizedAccessException)
		{
			Log($"REPLUG read failed: {ex.GetType().Name}: {ex.Message}");
			device.Dispose();
			return null;
		}
	}

	private MacroDeckDevice? TryReopen(MacroDeckProfile profile)
	{
		try
		{
			var device = MacroDeckHid.Open(profile.VendorId, profile.ProductId);
			device.Start(80);
			DrawAll(device);
			Log("REPLUG reopened and redrawn");
			return device;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static void DrawMarkers(MacroDeckDevice device)
	{
		using var marker = new SKBitmap(device.Profile.KeyImageSize, device.Profile.KeyImageSize);
		marker.Erase(SKColors.Magenta);
		var jpeg = MacroDeckImage.Encode(device.Profile, marker);
		for (var key = 0; key < device.Profile.LcdKeys; key++)
		{
			device.SetKeyImage(key, jpeg);
		}
	}

	private static void WriteBackground(MacroDeckDevice device, SKBitmap panel)
	{
		device.SetPanelBackground(MacroDeckImage.EncodePanel(device.Profile, panel));
	}

	// The wake first, as a host program starts the device, so this also shows whether a background written after it shows.
	private static void WriteRuler(MacroDeckDevice device)
	{
		device.Start(100);
		using var ruler = MacroDeckCalibration.Ruler(device.Profile.Panel!);
		WriteBackground(device, ruler);
	}

	private static void WriteWhite(MacroDeckDevice device)
	{
		using var white = MacroDeckImage.Frames(device.Profile.Panel!, SKColors.White, [SKColors.White]);
		WriteBackground(device, white);
		DrawAll(device);
	}

	// The calibration plan (MACRODECK_LIVE_PLAN=calibrate): two flash writes, the ruler and the restore. Only
	// with the owner's approval: each write wears the device's flash. The ruler stays on show for the three viewpoints.
	private static List<(string Say, Action<MacroDeckDevice>? Do)> CalibrationSteps()
	{
		const string Read = "one line per key: the lowest white digit you can see whole beside each yellow letter (top, right, bottom, left), such as A4 B3 C5 D4.";
		return
		[
			("Flash write 1 of 2, after a wake: the ruler. Did it show at once? Then, from straight in front, " + Read, WriteRuler),
			("From where a right-handed user sits (the device to the left of the mouse), " + Read, null),
			("From where a left-handed user sits (the device to the right of the mouse), " + Read, null),
			("Magenta squares are drawn in the key slots, over the ruler. From straight in front, one line per key: the highest white digit still whole between the square and each window edge, or none.", DrawMarkers),
			("Flash write 2 of 2, the restore: plain white is written back as the panel background and the coloured keys are drawn. Does it look as it did before?", WriteWhite),
			("Done: the device is released after this step. Anything else to note?", null),
		];
	}

	// The remaining device checks and the input capture, one control per step.
	private static List<(string Say, Action<MacroDeckDevice>? Do)> GuidedSteps()
	{
		List<(string, Action<MacroDeckDevice>?)> steps =
		[
			("Brightness 75 (keys drawn): did the keys dim a little?", d => { DrawAll(d); d.SetBrightness(75); }),
			("Brightness 50: dimmer again?", d => d.SetBrightness(50)),
			("Brightness 25: dimmer again?", d => d.SetBrightness(25)),
			("Brightness 10: dimmer again?", d => d.SetBrightness(10)),
			("Brightness 0: fully dark, or still faintly lit? Does the background dim with the keys?", d => d.SetBrightness(0)),
			("Brightness 100: back to full?", d => d.SetBrightness(100)),
			("Key 1 blanked (a black image, not a clear): only key 1 black, and the background untouched?", d => d.Blank(0)),
			("All keys blanked: all six black, background untouched?", d => d.BlankAll()),
			("Keys redrawn: all six back?", DrawAll),
			("Sleep (HAN): does the display go dark? Does the background survive?", d => d.Sleep()),
			("Brightness 100 and keys redrawn after sleep: do the keys come back, and is the background still there?", d => { d.SetBrightness(100); DrawAll(d); }),
		];
		string[] keys = ["top-left", "top-middle", "top-right", "bottom-left", "bottom-middle", "bottom-right"];
		steps.AddRange(keys.Select(k => ($"Press the {k} LCD key, hold about a second, release.", (Action<MacroDeckDevice>?)null)));
		string[] buttons = ["left", "middle", "right"];
		steps.AddRange(buttons.Select(b => ($"Press the {b} round button, hold about a second, release.", (Action<MacroDeckDevice>?)null)));
		foreach (var knob in new[] { "big knob (top right)", "bottom-left small knob", "bottom-right small knob" })
		{
			steps.Add(($"Press the {knob} in, hold about a second, release.", null));
			steps.Add(($"Turn the {knob} ONE click anticlockwise.", null));
			steps.Add(($"Turn the {knob} ONE click clockwise.", null));
		}

		steps.Add(("Turn the big knob THREE clicks clockwise, quickly.", null));
		steps.Add(("Did anything type into Notepad, or did Caps Lock change, during the presses and turns?", null));
		return steps;
	}

	private sealed class GuidedState(MacroDeckProfile profile, MacroDeckDevice device, bool redraw)
	{
		public MacroDeckProfile Profile { get; } = profile;

		public MacroDeckDevice Device { get; set; } = device;

		// False for the calibration plan: a reconnect sends nothing, so no step (and no flash write) is ever repeated.
		public bool RedrawOnReconnect { get; } = redraw;
	}

	// Waits for the trigger file, logging every report meanwhile; the device sends its own keep-alive. On a disconnect it
	// reopens the controller and, unless told not to, redraws and redoes the step.
	private bool AwaitTrigger(GuidedState state, string path, Action<MacroDeckDevice>? redo)
	{
		var until = DateTime.UtcNow.AddMinutes(90);
		while (!File.Exists(path))
		{
			if (DateTime.UtcNow > until)
			{
				return false;
			}

			try
			{
				Drain(state.Device, TimeSpan.FromMilliseconds(200));
			}
			catch (IOException ex)
			{
				Log($"DISCONNECT {ex.Message} {ex.InnerException?.Message}");
				Reconnect(state, redo);
			}
		}

		return true;
	}

	private void Reconnect(GuidedState state, Action<MacroDeckDevice>? redo)
	{
		state.Device.Dispose();
		while (true)
		{
			Thread.Sleep(500);
			try
			{
				state.Device = MacroDeckHid.Open(state.Profile.VendorId, state.Profile.ProductId);
				if (state.RedrawOnReconnect)
				{
					state.Device.Start(100);
					DrawAll(state.Device);
					redo?.Invoke(state.Device);
				}

				Log(state.RedrawOnReconnect ? "RECONNECT reopened, step redrawn" : "RECONNECT reopened, nothing sent");
				return;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Not back yet.
			}
		}
	}

	/// <summary>
	/// A guided session with no timers: each step is held until the file next-N appears in MACRODECK_LIVE_STEPS.
	/// MACRODECK_LIVE_PLAN=calibrate runs the calibration (two flash writes) instead of the device checks.
	/// </summary>
	[Fact]
	public void Runs_the_guided_session()
	{
		var folder = Environment.GetEnvironmentVariable("MACRODECK_LIVE_STEPS") ?? string.Empty;
		Assert.SkipWhen(folder.Length == 0, "Set MACRODECK_LIVE_STEPS to the folder the trigger files appear in.");
		var profile = FirstPresent();
		var calibrate = Environment.GetEnvironmentVariable("MACRODECK_LIVE_PLAN") == "calibrate";
		var state = new GuidedState(profile, MacroDeckHid.Open(profile.VendorId, profile.ProductId), !calibrate);
		try
		{
			if (!calibrate)
			{
				// The device reports no input until it is woken. The calibration needs no input, and is drawn on the
				// panel as it was at power-on.
				state.Device.Start(100);
			}

			var steps = calibrate ? CalibrationSteps() : GuidedSteps();
			for (var n = 1; n <= steps.Count; n++)
			{
				var (say, action) = steps[n - 1];
				Log($"STEP {n} begin: {say}");
				action?.Invoke(state.Device);
				if (!AwaitTrigger(state, Path.Combine(folder, $"next-{n}"), action))
				{
					Log($"STEP {n} no trigger for 90 minutes; closing");
					return;
				}

				Log($"STEP {n} end");
			}

			Log("GUIDED done; device released");
		}
		finally
		{
			state.Device.Dispose();
		}
	}

	private static readonly (string Name, string Title, MacroDeckViewpoint Viewpoint)[] Rounds =
	[
		("rhand", "R-hand", MacroDeckViewpoint.RightHanded),
		("front", "Front", MacroDeckViewpoint.Front),
		("lhand", "L-hand", MacroDeckViewpoint.LeftHanded),
	];

	// The first trigger file in the folder from the names given, deleted so that it can be used again; null if none.
	private static string? TakeTrigger(string folder, params string[] names)
	{
		foreach (var name in names)
		{
			var path = Path.Combine(folder, name);
			if (File.Exists(path))
			{
				File.Delete(path);
				return name;
			}
		}

		return null;
	}

	// The key with the instructions: the bottom middle, which has no marker.
	private const int InstructionKey = 4;

	// Writes the ruler (a flash write unless it is on show).
	private static void ShowRuler(MacroDeckDevice device)
	{
		using var ruler = MacroDeckCalibration.Ruler(device.Profile.Panel!);
		device.SetPanelBackground(MacroDeckImage.EncodePanel(device.Profile, ruler));
	}

	// Shows where to put the device for a round on the instruction key.
	private static void Place(MacroDeckDevice device, MacroDeckViewpoint viewpoint)
	{
		device.SetKeyImage(InstructionKey, MacroDeckCalibrator.PlacementKey(device.Profile, viewpoint));
	}

	private static void Instruct(MacroDeckDevice device, params string[] lines)
	{
		device.SetKeyImage(InstructionKey, MacroDeckCalibrator.TextKey(device.Profile, lines));
	}

	// Reads input, ignoring it unless a calibrator takes it; on a disconnect, reopens and wakes the device and writes the
	// ruler again (one more flash write), then returns false so the caller can redraw.
	private bool Pump(GuidedState state, MacroDeckCalibrator? calibrator)
	{
		try
		{
			foreach (var input in state.Device.ReadInput(250))
			{
				if (calibrator?.Handle(input) == true)
				{
					Log($"CAL {input.Control}#{input.Index} {input.Kind}: answers {string.Join(' ', calibrator.Answers)}, asking {calibrator.Current?.Name ?? "-"}{calibrator.Digit}");
				}
			}

			return true;
		}
		catch (IOException ex)
		{
			Log($"DISCONNECT {ex.Message}");
			Reconnect(state, null);
			state.Device.Start(100);
			ShowRuler(state.Device);
			Log("RECONNECT woken and the ruler written again (a flash write)");
			return false;
		}
	}

	/// <summary>
	/// The knob calibration on the device (<see cref="MacroDeckCalibrator"/>), driven by trigger files in
	/// MACRODECK_LIVE_STEPS, each deleted when taken: next-1 wakes the device and writes the ruler; next-2, next-3
	/// and next-4 start the right-handed, front and left-handed rounds; redo-rhand, redo-front and redo-lhand ask a round's
	/// questions again with no flash write; restore writes plain white back; next-final releases the device. Between
	/// rounds the knob is ignored.
	/// </summary>
	[Fact]
	public void Runs_the_knob_calibration()
	{
		var folder = Environment.GetEnvironmentVariable("MACRODECK_LIVE_STEPS") ?? string.Empty;
		Assert.SkipWhen(folder.Length == 0, "Set MACRODECK_LIVE_STEPS to the folder the trigger files appear in.");
		var profile = FirstPresent();
		var state = new GuidedState(profile, MacroDeckHid.Open(profile.VendorId, profile.ProductId), false);
		try
		{
			Log("KNOB holding before the ruler (flash write) until next-1");
			if (!AwaitTrigger(state, Path.Combine(folder, "next-1"), null))
			{
				return;
			}

			File.Delete(Path.Combine(folder, "next-1"));
			state.Device.Start(100);
			ShowRuler(state.Device);
			Place(state.Device, Rounds[0].Viewpoint);
			Log("KNOB ruler written; waiting for next-2 (R-hand)");
			var panel = profile.Panel!;
			var started = 0;
			var until = DateTime.UtcNow.AddMinutes(90);
			while (DateTime.UtcNow < until)
			{
				var triggers = Rounds.Take(started).Select(r => "redo-" + r.Name).ToList();
				if (started < Rounds.Length)
				{
					triggers.Add($"next-{started + 2}");
				}

				var trigger = TakeTrigger(folder, [.. triggers, "restore", "next-final"]);
				if (trigger is null)
				{
					Pump(state, null);
					continue;
				}

				until = DateTime.UtcNow.AddMinutes(90);
				if (trigger == "next-final")
				{
					break;
				}

				if (trigger == "restore")
				{
					WriteWhite(state.Device);
					Log("KNOB restore: plain white written (flash write) and keys drawn; next-final releases");
					continue;
				}

				var round = trigger.StartsWith("redo-", StringComparison.Ordinal)
					? Array.FindIndex(Rounds, r => "redo-" + r.Name == trigger)
					: started++;
				panel = RunRound(state, folder, round, panel);
			}

			Log("KNOB done; device released");
		}
		finally
		{
			state.Device.Dispose();
		}
	}

	// One round: asks Left, Top, Right and Bottom until answered (redo-<name> starts it again), then logs and returns the panel with
	// the round's windows, leaving DONE and the answers on the prompt key and where to put the device for the next round beside it.
	private MacroDeckPanel RunRound(GuidedState state, string folder, int round, MacroDeckPanel panel)
	{
		var (name, _, viewpoint) = Rounds[round];
		Log($"ROUND {name} START");
		Instruct(state.Device, "Turn: digit", "Press: OK", "Left: back");
		var calibrator = new MacroDeckCalibrator(state.Device);
		calibrator.Begin();
		while (!calibrator.Done)
		{
			if (TakeTrigger(folder, "redo-" + name) is not null)
			{
				Log($"ROUND {name} REDO");
				calibrator.Begin();
			}

			if (!Pump(state, calibrator))
			{
				Instruct(state.Device, "Turn: digit", "Press: OK", "Left: back");
				calibrator = new MacroDeckCalibrator(state.Device);
				calibrator.Begin();
			}
		}

		var windows = calibrator.Windows();
		Log($"ROUND {name} COMPLETE answers {string.Join(' ', calibrator.Answers)} windows {string.Join(' ', windows.Select(w => $"({w.X},{w.Y},{w.Width},{w.Height})"))}");
		if (round + 1 < Rounds.Length)
		{
			Place(state.Device, Rounds[round + 1].Viewpoint);
		}
		else
		{
			Instruct(state.Device, "Done", "Wait");
		}

		return calibrator.Apply(panel, viewpoint);
	}
}
