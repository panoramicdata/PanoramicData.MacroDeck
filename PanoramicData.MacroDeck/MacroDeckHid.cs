using HidSharp;

namespace PanoramicData.MacroDeck;

/// <summary>
/// Opens a controller over USB HID through HidSharp, with no vendor software. Only a device whose exact vendor and
/// product id is on the allow-list (<see cref="MacroDeckProfiles.Allowed"/>) is ever asked for or opened.
/// </summary>
public static class MacroDeckHid
{
	/// <summary>The allow-listed controllers plugged in, as vendor:product pairs. Nothing is opened.</summary>
	public static IReadOnlyList<MacroDeckProfile> Present()
	{
		return [.. MacroDeckProfiles.Allowed.Where(p => DeviceList.Local.GetHidDevices(p.VendorId, p.ProductId).Any())];
	}

	/// <summary>Opens the only controller with this exact vendor and product id (see the overload with a serial).</summary>
	public static MacroDeckDevice Open(int vendorId, int productId)
	{
		return Open(vendorId, productId, null);
	}

	/// <summary>
	/// Opens the controller with this exact vendor and product id, and the serial when several are plugged in. Throws
	/// <see cref="InvalidOperationException"/> for a pair not on the allow-list, before HidSharp is asked for anything.
	/// </summary>
	public static MacroDeckDevice Open(int vendorId, int productId, string? serial)
	{
		var profile = MacroDeckProfiles.Find(vendorId, productId)
			?? throw new InvalidOperationException($"{vendorId:X4}:{productId:X4} is not an allow-listed controller; it is not opened.");
		// The controller is a composite device: a vendor-defined collection that takes the packets, and a keyboard
		// collection Windows keeps for itself. Only the collection whose output report fits a whole packet is used.
		var candidates = DeviceList.Local.GetHidDevices(vendorId, productId)
			.Where(d => d.VendorID == vendorId).Where(d => d.ProductID == productId).Where(d => TakesPackets(d, profile))
			.ToList();
		var hid = (candidates.Count == 1 ? candidates[0] : candidates.FirstOrDefault(d => string.Equals(SerialOf(d), serial, StringComparison.OrdinalIgnoreCase)))
			?? throw new IOException($"The {profile.Name} is not listed as a HID device.");
		var stream = hid.Open();
		stream.ReadTimeout = 250;
		return new MacroDeckDevice(profile, new HidTransport(stream));
	}

	private static bool TakesPackets(HidDevice device, MacroDeckProfile profile)
	{
		try
		{
			return device.GetMaxOutputReportLength() >= profile.PacketSize + 1;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
		{
			return false;
		}
	}

	private static string? SerialOf(HidDevice device)
	{
		try
		{
			return device.GetSerialNumber();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
		{
			return null;
		}
	}

	private sealed class HidTransport(HidStream stream) : IMacroDeckTransport
	{
		public void Write(byte[] report)
		{
			stream.Write(report);
		}

		public int Read(byte[] buffer, int timeoutMs)
		{
			stream.ReadTimeout = timeoutMs;
			try
			{
				return stream.Read(buffer, 0, buffer.Length);
			}
			catch (TimeoutException)
			{
				return 0;
			}
		}

		public void Dispose()
		{
			stream.Dispose();
		}
	}
}
