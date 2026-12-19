namespace PanoramicData.MacroDeck;

/// <summary>The USB HID pipe to one controller. A fake stands in for it in tests.</summary>
public interface IMacroDeckTransport : IDisposable
{
	/// <summary>Writes one output report, the report id first.</summary>
	void Write(byte[] report);

	/// <summary>Reads one input report into the buffer, waiting up to the timeout; returns its length, or 0 when none came.</summary>
	int Read(byte[] buffer, int timeoutMs);
}
