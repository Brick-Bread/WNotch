using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notch.Core.Settings;

/// <summary>
/// The style of the whole notch, over the dark or light colours <see cref="NotchTheme"/> picks. The numbers are those
/// of the looks each took over from, for settings saved with a number.
/// </summary>
public enum NotchLook
{
    /// <summary>Ultra minimal: pure black or white, light type, no panels, and Home as a plain list.</summary>
    Minimal = 0,

    /// <summary>
    /// Glassy &amp; vivid: translucent glass over the desktop, blurred where Windows allows, washed in the colours of what
    /// is playing, with large rounded type.
    /// </summary>
    Glassy = 1,

    /// <summary>Playful &amp; bold: tiles in solid colours, dot-matrix figures and big round corners.</summary>
    Playful = 2,

    /// <summary>Sharp &amp; techy: one-pixel outlines, monospaced figures, tight corners and a dense Home.</summary>
    Techy = 4,
}

public static class NotchLooks
{
    /// <summary>Whether the island is see-through in <paramref name="look"/>, so the desktop behind it can be blurred.</summary>
    public static bool IsGlass(NotchLook look) => look is NotchLook.Glassy;

    /// <summary>
    /// The name of the look's resource dictionary for the dark or light colours, such as "GlassyLight".
    /// Anything unknown is <see cref="NotchLook.Minimal"/>.
    /// </summary>
    public static string DictionaryName(NotchLook look, bool light) =>
        $"{(Enum.IsDefined(look) ? look : NotchLook.Minimal)}{(light ? "Light" : "Dark")}";
}

/// <summary>
/// Reads and writes a <see cref="NotchLook"/> by name, also reading the names of the looks of earlier versions, each as
/// the closest one there is now: Classic and Hairline (and anything unknown) are Minimal, Paper is Playful, and Frosted
/// is Glassy.
/// </summary>
public sealed class NotchLookConverter : JsonConverter<NotchLook>
{
    public override NotchLook Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int number))
        {
            return Enum.IsDefined((NotchLook)number) ? (NotchLook)number : NotchLook.Minimal;
        }

        string? name = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return name?.ToUpperInvariant() switch
        {
            "FROSTED" => NotchLook.Glassy,
            "PAPER" => NotchLook.Playful,
            _ when Enum.TryParse(name, ignoreCase: true, out NotchLook look) && Enum.IsDefined(look) => look,
            _ => NotchLook.Minimal,
        };
    }

    public override void Write(Utf8JsonWriter writer, NotchLook value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
