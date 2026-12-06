using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace KomariWidget;

public sealed record NodeSnapshot(
    string Uuid,
    string Name,
    string SpecLabel,
    bool IsOnline,
    double CpuPercent,
    double Load1,
    double MemPercent,
    long MemUsed,
    long MemTotal,
    double DiskPercent,
    long DiskUsed,
    long DiskTotal,
    long NetUpBps,
    long NetDownBps,
    int TcpConns,
    long UptimeSeconds,
    DateTimeOffset? UpdatedAt);

public sealed class KomariClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public KomariClient(string baseUrl)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
    }

    public async Task<List<NodeSnapshot>> FetchSnapshotsAsync(CancellationToken ct)
    {
        using var nodesResp = await _http.GetAsync($"{_baseUrl}/api/nodes", ct);
        nodesResp.EnsureSuccessStatusCode();
        await using var nodesStream = await nodesResp.Content.ReadAsStreamAsync(ct);
        var nodesPayload = await JsonSerializer.DeserializeAsync<KomariNodesResponse>(nodesStream, cancellationToken: ct);
        var nodes = nodesPayload?.Data ?? new List<KomariNodeInfo>();

        var tasks = nodes.Select(n => FetchNodeSnapshotAsync(n, ct)).ToArray();
        var results = await Task.WhenAll(tasks);

        return results
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<NodeSnapshot> FetchNodeSnapshotAsync(KomariNodeInfo node, CancellationToken ct)
    {
        KomariMetricSample? latest = null;
        try
        {
            using var resp = await _http.GetAsync($"{_baseUrl}/api/recent/{Uri.EscapeDataString(node.Uuid)}", ct);
            if (resp.IsSuccessStatusCode)
            {
                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                var payload = await JsonSerializer.DeserializeAsync<KomariRecentResponse>(stream, cancellationToken: ct);
                if (payload?.Data is { Count: > 0 } samples)
                {
                    latest = samples[^1];
                }
            }
        }
        catch
        {
            // Mark node as stale/offline below
        }

        var memGb = node.MemTotal > 0 ? Math.Round(node.MemTotal / (1024.0 * 1024 * 1024)) : 0;
        var spec = node.CpuCores > 0 ? $"{node.CpuCores}C {memGb:0}G" : "VPS";

        if (latest is null)
        {
            return new NodeSnapshot(
                node.Uuid, node.Name, spec,
                false, 0, 0, 0, 0, node.MemTotal,
                0, 0, node.DiskTotal, 0, 0, 0, 0, null);
        }

        var age = DateTimeOffset.UtcNow - latest.UpdatedAt.ToUniversalTime();
        var isOnline = age.TotalSeconds <= 45;

        var cpu = Math.Clamp(latest.Cpu?.Usage ?? 0, 0, 100);
        var load1 = latest.Load?.Load1 ?? 0;

        var memTotal = latest.Ram?.Total > 0 ? latest.Ram.Total : node.MemTotal;
        var memUsed = latest.Ram?.Used ?? 0;
        var memPct = memTotal > 0 ? Math.Clamp(memUsed * 100.0 / memTotal, 0, 100) : 0;

        var diskTotal = latest.Disk?.Total > 0 ? latest.Disk.Total : node.DiskTotal;
        var diskUsed = latest.Disk?.Used ?? 0;
        var diskPct = diskTotal > 0 ? Math.Clamp(diskUsed * 100.0 / diskTotal, 0, 100) : 0;

        return new NodeSnapshot(
            node.Uuid,
            node.Name,
            spec,
            isOnline,
            cpu,
            load1,
            memPct,
            memUsed,
            memTotal,
            diskPct,
            diskUsed,
            diskTotal,
            latest.Network?.Up ?? 0,
            latest.Network?.Down ?? 0,
            latest.Connections?.Tcp ?? 0,
            latest.Uptime,
            latest.UpdatedAt);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:0.#} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:0.#} MB";
        double gb = mb / 1024.0;
        return $"{gb:0.#} GB";
    }

    public static string FormatSpeed(long bytesPerSec)
    {
        if (bytesPerSec < 1024) return $"{bytesPerSec} B/s";
        double kb = bytesPerSec / 1024.0;
        if (kb < 1024) return $"{kb:0.#} KB/s";
        double mb = kb / 1024.0;
        return $"{mb:0.##} MB/s";
    }

    public static string FormatUptime(long seconds)
    {
        if (seconds <= 0) return "--";
        var ts = TimeSpan.FromSeconds(seconds);
        if (ts.Days > 0) return $"{ts.Days}d {ts.Hours}h";
        if (ts.Hours > 0) return $"{ts.Hours}h {ts.Minutes}m";
        return $"{ts.Minutes}m";
    }

    public void Dispose() => _http.Dispose();
}
