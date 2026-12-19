using PanoramicData.MacroDeck;

namespace PanoramicData.MacroDeck.Test;

/// <summary>A HID pipe in memory: records every output report written and replays queued input reports.</summary>
internal sealed class FakeTransport : IMacroDeckTransport
{
	private readonly Queue<byte[]> _input = new();

	public List<byte[]> Written { get; } = [];

	public bool Disposed { get; private set; }

	public Exception? WriteFault { get; set; }

	public void Enqueue(byte[] report)
	{
		_input.Enqueue(report);
	}

	public void Write(byte[] report)
	{
		if (WriteFault is { } fault)
		{
			throw fault;
		}

		Written.Add(report);
	}

	public int Read(byte[] buffer, int timeoutMs)
	{
		if (!_input.TryDequeue(out var report))
		{
			return 0;
		}

		report.CopyTo(buffer, 0);
		return report.Length;
	}

	public void Dispose()
	{
		Disposed = true;
	}
}
