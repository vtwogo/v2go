using System.Text.Json;
using System.Text.Json.Serialization;

namespace V2Go.Core;

public sealed class DataStore(string directory)
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    readonly string _path = Path.Combine(directory, "data.json");

    public AppData Load()
    {
        if (!File.Exists(_path)) return new();
        try
        {
            var data = JsonSerializer.Deserialize<AppData>(File.ReadAllText(_path), Options) ?? new();
            // Servers an earlier version could not run may be supported now.
            data.Servers = data.Servers.Select(s => !s.IsSupported && s.SourceLink is not null && ShareLink.TryParse(s.SourceLink, out var again)
                ? again with { Id = s.Id, SubscriptionId = s.SubscriptionId, Name = s.Name } : s).ToList();
            return data;
        }
        catch (JsonException)
        {
            // Keep the unreadable file so nothing the user had is silently lost.
            File.Move(_path, _path + ".broken", true);
            return new();
        }
    }

    public void Save(AppData data)
    {
        Directory.CreateDirectory(directory);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(data, Options));
        File.Move(temp, _path, true);
    }
}
