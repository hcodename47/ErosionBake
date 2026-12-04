using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ErosionBake;

public static class SettingsFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static Settings Read(string path, bool validate = true)
    {
        var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options)
            ?? throw new ArgumentException("Empty settings JSON.");
        if (validate) settings.Validate();
        return settings;
    }

    public static void Write(string path, Settings settings)
    {
        settings.Validate();
        File.WriteAllText(path, JsonSerializer.Serialize(settings, Options) + Environment.NewLine);
    }
}
