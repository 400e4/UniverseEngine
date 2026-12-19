using System.Text.Json;
using System.Text.Json.Serialization;

namespace Universe.Desktop;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record DesktopSettings
{
    public required int SchemaVersion { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int SmokeResizeWidth { get; init; }
    public required int SmokeResizeHeight { get; init; }

    public static DesktopSettings Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "assets", "config", "desktop.v1.json");
        using FileStream file = File.OpenRead(path);
        var settings = JsonSerializer.Deserialize<DesktopSettings>(file, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        }) ?? throw new InvalidDataException($"Missing desktop configuration in {path}.");

        if (settings.SchemaVersion != 1)
            throw new InvalidDataException($"Unsupported desktop schema version {settings.SchemaVersion}.");
        if (!ValidSize(settings.Width, settings.Height) || !ValidSize(settings.SmokeResizeWidth, settings.SmokeResizeHeight))
            throw new InvalidDataException("Desktop dimensions must be between 64 and 8192 pixels.");
        if ((settings.Width, settings.Height) == (settings.SmokeResizeWidth, settings.SmokeResizeHeight))
            throw new InvalidDataException("Smoke resize dimensions must differ from initial dimensions.");

        return settings;
    }

    private static bool ValidSize(int width, int height) => width is >= 64 and <= 8192 && height is >= 64 and <= 8192;
}
