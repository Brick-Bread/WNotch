using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Notch.Core.Settings;

/// <summary>
/// Describes the files read at startup (settings, shelf) ahead of time, so reading them does not first
/// inspect every type by reflection. The stores keep their own options and only take their type
/// descriptions from here, so the files are read and written exactly as before.
/// </summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(List<string>))]
internal sealed partial class StoreJsonContext : JsonSerializerContext
{
    /// <summary>The descriptions from here, and reflection for any type that is not listed, as before.</summary>
    public static IJsonTypeInfoResolver Resolver { get; } = JsonTypeInfoResolver.Combine(Default, new DefaultJsonTypeInfoResolver());
}
