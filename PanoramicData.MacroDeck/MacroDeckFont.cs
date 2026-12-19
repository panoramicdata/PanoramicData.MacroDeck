using SkiaSharp;

namespace PanoramicData.MacroDeck;

/// <summary>
/// The typeface for all text the library draws: MacroDeck Mono Bold, a printable-ASCII cut of Cascadia Mono Bold (SIL
/// Open Font License 1.1, see THIRD-PARTY-NOTICES.txt), embedded so that text looks the same on every operating system,
/// including one with no fonts installed.
/// </summary>
internal static class MacroDeckFont
{
	private const string Resource = "PanoramicData.MacroDeck.Fonts.MacroDeckMono-Bold.ttf";

	/// <summary>The embedded typeface, loaded once.</summary>
	public static SKTypeface Typeface { get; } = Load();

	private static SKTypeface Load()
	{
		using var stream = typeof(MacroDeckFont).Assembly.GetManifestResourceStream(Resource)
			?? throw new InvalidOperationException($"The embedded font {Resource} is missing.");
		using var copy = new MemoryStream();
		stream.CopyTo(copy);
		using var data = SKData.CreateCopy(copy.ToArray());
		return SKTypeface.FromData(data);
	}
}
