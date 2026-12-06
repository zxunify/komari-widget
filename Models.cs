using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KomariWidget;

public sealed class WidgetSettings
{
    public string Title { get; set; } = "Komari";
    public string Endpoint { get; set; } = "http://127.0.0.1:25774";
    public string NamePrefixToTrim { get; set; } = "";
    public int RefreshSeconds { get; set; } = 3;
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public bool Topmost { get; set; } = true;
    public bool CompactMode { get; set; } = false;
    public bool PauseWhenHidden { get; set; } = true;

    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "KomariWidget");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static WidgetSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<WidgetSettings>(json, JsonOpts);
                if (loaded is not null)
                {
                    if (string.IsNullOrWhiteSpace(loaded.Title))
                        loaded.Title = "Komari";
                    if (string.IsNullOrWhiteSpace(loaded.Endpoint))
                        loaded.Endpoint = "http://127.0.0.1:25774";
                    if (loaded.RefreshSeconds < 1 || loaded.RefreshSeconds > 60)
                        loaded.RefreshSeconds = 3;
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupted config
        }
        return new WidgetSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            var json = JsonSerializer.Serialize(this, JsonOpts);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore write errors
        }
    }
}

public sealed class KomariNodesResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("data")]
    public List<KomariNodeInfo> Data { get; set; } = new();
}

public sealed class KomariNodeInfo
{
    [JsonPropertyName("uuid")]
    public string Uuid { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("cpu_name")]
    public string CpuName { get; set; } = "";

    [JsonPropertyName("cpu_cores")]
    public int CpuCores { get; set; }

    [JsonPropertyName("os")]
    public string Os { get; set; } = "";

    [JsonPropertyName("mem_total")]
    public long MemTotal { get; set; }

    [JsonPropertyName("disk_total")]
    public long DiskTotal { get; set; }
}

public sealed class KomariRecentResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("data")]
    public List<KomariMetricSample> Data { get; set; } = new();
}

public sealed class KomariMetricSample
{
    [JsonPropertyName("uuid")]
    public string Uuid { get; set; } = "";

    [JsonPropertyName("cpu")]
    public CpuMetric? Cpu { get; set; }

    [JsonPropertyName("ram")]
    public UsageMetric? Ram { get; set; }

    [JsonPropertyName("swap")]
    public UsageMetric? Swap { get; set; }

    [JsonPropertyName("load")]
    public LoadMetric? Load { get; set; }

    [JsonPropertyName("disk")]
    public UsageMetric? Disk { get; set; }

    [JsonPropertyName("network")]
    public NetworkMetric? Network { get; set; }

    [JsonPropertyName("connections")]
    public ConnectionsMetric? Connections { get; set; }

    [JsonPropertyName("uptime")]
    public long Uptime { get; set; }

    [JsonPropertyName("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class CpuMetric
{
    [JsonPropertyName("usage")]
    public double Usage { get; set; }
}

public sealed class UsageMetric
{
    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("used")]
    public long Used { get; set; }
}

public sealed class LoadMetric
{
    [JsonPropertyName("load1")]
    public double Load1 { get; set; }

    [JsonPropertyName("load5")]
    public double Load5 { get; set; }

    [JsonPropertyName("load15")]
    public double Load15 { get; set; }
}

public sealed class NetworkMetric
{
    [JsonPropertyName("up")]
    public long Up { get; set; }

    [JsonPropertyName("down")]
    public long Down { get; set; }

    [JsonPropertyName("totalUp")]
    public long TotalUp { get; set; }

    [JsonPropertyName("totalDown")]
    public long TotalDown { get; set; }
}

public sealed class ConnectionsMetric
{
    [JsonPropertyName("tcp")]
    public int Tcp { get; set; }

    [JsonPropertyName("udp")]
    public int Udp { get; set; }
}
