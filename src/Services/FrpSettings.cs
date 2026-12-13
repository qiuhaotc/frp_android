using System.Text.Json;

namespace FrpAndroid.Services;

public class FrpProfile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public class FrpSettings
{
    public bool AutoStartFrpc { get; set; }
    public bool AutoStartFrps { get; set; }
    public string? SelectedFrpcId { get; set; }
    public string? SelectedFrpsId { get; set; }

    // "system" | "zh" | "en"; 缺省按跟随系统处理
    public string? Language { get; set; }

    // 最近一次已提示过的更新版本 (Release 标签), 用于"只提示一次"
    public string? NotifiedUpdateTag { get; set; }

    public List<FrpProfile> FrpcProfiles { get; set; } = new();
    public List<FrpProfile> FrpsProfiles { get; set; } = new();
}

public static class FrpSettingsStore
{
    public const string FileName = "frp_settings.json";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string GetPath()
        => Path.Combine(FileSystem.AppDataDirectory, FileName);

    public static FrpSettings Load()
    {
        try
        {
            var path = GetPath();
            if (!File.Exists(path)) return new FrpSettings();

            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<FrpSettings>(json, JsonOptions) ?? new FrpSettings();
        }
        catch
        {
            return new FrpSettings();
        }
    }

    public static void Save(FrpSettings settings)
    {
        var path = GetPath();
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
