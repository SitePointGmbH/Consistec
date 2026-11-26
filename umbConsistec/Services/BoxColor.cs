using System.Globalization;
using System.Text.RegularExpressions;
using Umbraco.Cms.Core.PropertyEditors.ValueConverters;

namespace umbConsistec.Services;

/// <summary>
/// Background colour of a content box, with the text colour (light/dark) chosen by WCAG contrast.
/// </summary>
public sealed partial record BoxColor(string Hex, bool IsDark)
{
    // Default text colour of the site (--dark-gray); light text is white.
    private const double DarkTextLuminance = 0.01680; // #232323
    private const double LightTextLuminance = 1.0;    // #ffffff

    /// <summary>
    /// Reads a colour picker value (with or without labels). Returns <c>null</c> for no colour or white,
    /// so the box keeps its default look.
    /// </summary>
    public static BoxColor? From(object? value)
    {
        var raw = value switch
        {
            ColorPickerValueConverter.PickedColor picked => picked.Color,
            string text => text,
            _ => null
        };
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var match = HexColor().Match(raw.Trim());
        if (!match.Success) return null;

        var hex = match.Groups[1].Value.ToLowerInvariant();
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => $"{c}{c}"));
        if (hex == "ffffff") return null;

        var luminance = RelativeLuminance(hex);
        var contrastWithLightText = Contrast(LightTextLuminance, luminance);
        var contrastWithDarkText = Contrast(luminance, DarkTextLuminance);
        return new BoxColor($"#{hex}", contrastWithLightText >= contrastWithDarkText);
    }

    private static double RelativeLuminance(string hex)
    {
        double Channel(int offset)
        {
            var c = int.Parse(hex.AsSpan(offset, 2), NumberStyles.HexNumber) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(0) + 0.7152 * Channel(2) + 0.0722 * Channel(4);
    }

    private static double Contrast(double lighter, double darker) => (lighter + 0.05) / (darker + 0.05);

    [GeneratedRegex("^#?([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$")]
    private static partial Regex HexColor();
}
