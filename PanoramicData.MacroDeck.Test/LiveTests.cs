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
public partial class LiveTests(ITestOutputHelper output)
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

		Assert.True(present.Count > 0, "No allow-listed controller is plugged in.");
		return present[0];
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
		foreach (var hid in DeviceList.Local.GetHidDevices(profile.VendorId, profile.ProductId).Where(d => d.VendorID == profile.VendorId).Where(d => d.ProductID == profile.ProductId))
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
		Log("REPLUG unplug the controller, wait 5 seconds, plug it back in");
		var state = new GuidedState(profile, MacroDeckHid.Open(profile.VendorId, profile.ProductId), true);
		Cue(state.Device);
		try
		{
			Hold(state, () => false, TimeSpan.FromSeconds(Seconds(60)), null);
		}
		finally
		{
			state.Device.Dispose();
		}
	}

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
		string[] knobs = ["big knob (top right)", "bottom-left small knob", "bottom-right small knob"];
		steps.AddRange(knobs.SelectMany(k => new[] { $"Press the {k} in, hold about a second, release.", $"Turn the {k} ONE click anticlockwise.", $"Turn the {k} ONE click clockwise." })
			.Select(say => (say, (Action<MacroDeckDevice>?)null)));
		steps.Add(("Turn the big knob THREE clicks clockwise, quickly.", null));
		steps.Add(("Did anything type into Notepad, or did Caps Lock change, during the presses and turns?", null));
		return steps;
	}

	private sealed class GuidedState(MacroDeckProfile profile, MacroDeckDevice device, bool redraw)
	{
		public MacroDeckProfile Profile { get; } = profile;

		public MacroDeckDevice Device { get; set; } = device;

		// False for the knob calibration: a reconnect sends nothing, so no flash write is ever repeated.
		public bool RedrawOnReconnect { get; } = redraw;
	}

	// Logs every report until done, such as when a trigger file appears; the device sends its own keep-alive. On a
	// disconnect it reopens the controller and, unless told not to, redraws and redoes the step. False if time runs out.
	private bool Hold(GuidedState state, Func<bool> done, TimeSpan limit, Action<MacroDeckDevice>? redo)
	{
		var until = DateTime.UtcNow + limit;
		while (!done() && DateTime.UtcNow < until)
		{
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

		return done();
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
				if (!state.RedrawOnReconnect)
				{
					Log("RECONNECT reopened, nothing sent");
					return;
				}

				state.Device.Start(100);
				DrawAll(state.Device);
				redo?.Invoke(state.Device);
				Log("RECONNECT reopened, step redrawn");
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
	/// </summary>
	[Fact]
	public void Runs_the_guided_session()
	{
		var folder = StepsFolder();
		var profile = FirstPresent();
		var state = new GuidedState(profile, MacroDeckHid.Open(profile.VendorId, profile.ProductId), true);
		try
		{
			// The device reports no input until it is woken.
			state.Device.Start(100);
			var steps = GuidedSteps();
			for (var n = 1; n <= steps.Count; n++)
			{
				var (say, action) = steps[n - 1];
				Log($"STEP {n} begin: {say}");
				action?.Invoke(state.Device);
				if (!Hold(state, () => File.Exists(Path.Combine(folder, $"next-{n}")), TimeSpan.FromMinutes(90), action))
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

	private static string StepsFolder()
	{
		var folder = Environment.GetEnvironmentVariable("MACRODECK_LIVE_STEPS") ?? string.Empty;
		Assert.SkipWhen(folder.Length == 0, "Set MACRODECK_LIVE_STEPS to the folder the trigger files appear in.");
		return folder;
	}
}
