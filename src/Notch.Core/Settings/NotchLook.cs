using System.Text.Json;
using System.Text.Json.Serialization;

namespace Notch.Core.Settings;

/// <summary>How the island is drawn, over the dark or light colours <see cref="NotchTheme"/> picks.</summary>
public enum NotchLook
{
    /// <summary>A solid black or light island, as the Dynamic Island.</summary>
    Classic,

    /// <summary>
    /// Glassy &amp; vivid: translucent glass over the desktop, blurred where Windows allows, washed in the colours of what
    /// is playing, with large rounded type. Was "Frosted" before 0.25; settings saved with that name read as this.
    /// </summary>
    Glassy,

    /// <summary>Warm paper with ink, or dark paper with cream ink; serif figures and a burnt-orange edge.</summary>
    Paper,

    /// <summary>Smoky glass with a one-pixel outline; panels have no fill and are set apart by hairlines.</summary>
    Hairline,
}

public static class NotchLooks
{
    /// <summary>Whether the island is see-through in <paramref name="look"/>, so the desktop behind it can be blurred.</summary>
    public static bool IsGlass(NotchLook look) => look is NotchLook.Glassy or NotchLook.Hairline;

    /// <summary>
    /// The name of the look's resource dictionary for the dark or light colours, such as "GlassyLight",
    /// or null for <see cref="NotchLook.Classic"/> and anything unknown, which are the colours alone.
    /// </summary>
    public static string? DictionaryName(NotchLook look, bool light) =>
        look is NotchLook.Glassy or NotchLook.Paper or NotchLook.Hairline
            ? $"{look}{(light ? "Light" : "Dark")}"
            : null;
}

/// <summary>Reads and writes a <see cref="NotchLook"/> by name, also reading the names looks had in earlier versions.</summary>
public sealed class NotchLookConverter : JsonConverter<NotchLook>
{
    public override NotchLook Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int number))
        {
            return Enum.IsDefined((NotchLook)number) ? (NotchLook)number : NotchLook.Classic;
        }

        string? name = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        return name switch
        {
            _ when string.Equals(name, "Frosted", StringComparison.OrdinalIgnoreCase) => NotchLook.Glassy,
            _ when Enum.TryParse(name, ignoreCase: true, out NotchLook look) && Enum.IsDefined(look) => look,
            _ => NotchLook.Classic,
        };
    }

    public override void Write(Utf8JsonWriter writer, NotchLook value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
