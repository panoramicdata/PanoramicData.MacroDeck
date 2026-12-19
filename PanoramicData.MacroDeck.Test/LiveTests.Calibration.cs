using PanoramicData.MacroDeck;
using SkiaSharp;

namespace PanoramicData.MacroDeck.Test;

/// <summary>The knob calibration on a real controller, run only with the owner's approval: it writes to flash twice.</summary>
public partial class LiveTests
{
	private static readonly (string Name, MacroDeckViewpoint Viewpoint)[] Rounds =
	[
		("rhand", MacroDeckViewpoint.RightHanded),
		("front", MacroDeckViewpoint.Front),
		("lhand", MacroDeckViewpoint.LeftHanded),
	];

	// The key with the instructions: the bottom middle, which has no marker.
	private const int InstructionKey = 4;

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
		var folder = StepsFolder();
		var profile = FirstPresent();
		var state = new GuidedState(profile, MacroDeckHid.Open(profile.VendorId, profile.ProductId), false);
		try
		{
			Log("KNOB holding before the ruler (flash write) until next-1");
			if (Hold(state, () => File.Exists(Path.Combine(folder, "next-1")), TimeSpan.FromMinutes(90), null))
			{
				File.Delete(Path.Combine(folder, "next-1"));
				state.Device.Start(100);
				ShowRuler(state.Device);
				Place(state.Device, Rounds[0].Viewpoint);
				Log("KNOB ruler written; waiting for next-2 (R-hand)");
				RunTriggers(state, folder);
			}

			Log("KNOB done; device released");
		}
		finally
		{
			state.Device.Dispose();
		}
	}

	// Takes the triggers until next-final, or until none comes for 90 minutes.
	private void RunTriggers(GuidedState state, string folder)
	{
		var started = 0;
		var until = DateTime.UtcNow.AddMinutes(90);
		while (DateTime.UtcNow < until)
		{
			// The triggers taken once the rounds before this one have started: their redos, the next round, restore, release.
			string[] triggers = [.. Rounds.Take(started).Select(r => "redo-" + r.Name), .. Rounds.Skip(started).Take(1).Select(_ => $"next-{started + 2}"), "restore", "next-final"];
			var trigger = TakeTrigger(folder, triggers);
			if (trigger is null)
			{
				Pump(state, null);
				continue;
			}

			until = DateTime.UtcNow.AddMinutes(90);
			if (trigger == "next-final")
			{
				return;
			}

			if (trigger == "restore")
			{
				using var white = MacroDeckImage.Frames(state.Device.Profile.Panel!, SKColors.White, [SKColors.White]);
				state.Device.SetPanelBackground(MacroDeckImage.EncodePanel(state.Device.Profile, white));
				DrawAll(state.Device);
				Log("KNOB restore: plain white written (flash write) and keys drawn; next-final releases");
				continue;
			}

			var redo = Array.FindIndex(Rounds, r => "redo-" + r.Name == trigger);
			RunRound(state, folder, redo >= 0 ? redo : started++);
		}
	}


	// The first trigger file in the folder from the names given, deleted so that it can be used again; null if none.
	private static string? TakeTrigger(string folder, string[] names)
	{
		var name = names.FirstOrDefault(n => File.Exists(Path.Combine(folder, n)));
		if (name is not null)
		{
			File.Delete(Path.Combine(folder, name));
		}

		return name;
	}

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
	// ruler again (one more flash write), which replaces the state's device.
	private void Pump(GuidedState state, MacroDeckCalibrator? calibrator)
	{
		try
		{
			foreach (var input in state.Device.ReadInput(250).Where(i => calibrator?.Handle(i) == true))
			{
				Log($"CAL {input.Control}#{input.Index} {input.Kind}: answers {string.Join(' ', calibrator!.Answers)}, asking {calibrator.Current?.Name ?? "-"}{calibrator.Digit}");
			}
		}
		catch (IOException ex)
		{
			Log($"DISCONNECT {ex.Message}");
			Reconnect(state, null);
			state.Device.Start(100);
			ShowRuler(state.Device);
			Log("RECONNECT woken and the ruler written again (a flash write)");
		}
	}

	// One round: asks Left, Top, Right and Bottom until answered (redo-<name> starts it again), then logs the answers and
	// windows, leaving DONE and the answers on the prompt key and where to put the device for the next round beside it.
	private void RunRound(GuidedState state, string folder, int round)
	{
		var (name, _) = Rounds[round];
		Log($"ROUND {name} START");
		var calibrator = BeginRound(state.Device);
		while (!calibrator.Done)
		{
			if (TakeTrigger(folder, ["redo-" + name]) is not null)
			{
				Log($"ROUND {name} REDO");
				calibrator.Begin();
			}

			var device = state.Device;
			Pump(state, calibrator);
			if (state.Device != device)
			{
				calibrator = BeginRound(state.Device);
			}
		}

		Log($"ROUND {name} COMPLETE answers {string.Join(' ', calibrator.Answers)} windows {string.Join(' ', calibrator.Windows().Select(w => $"({w.X},{w.Y},{w.Width},{w.Height})"))}");
		if (round + 1 < Rounds.Length)
		{
			Place(state.Device, Rounds[round + 1].Viewpoint);
		}
		else
		{
			Instruct(state.Device, "Done", "Wait");
		}
	}

	private static MacroDeckCalibrator BeginRound(MacroDeckDevice device)
	{
		Instruct(device, "Turn: digit", "Press: OK", "Left: back");
		var calibrator = new MacroDeckCalibrator(device);
		calibrator.Begin();
		return calibrator;
	}
}
