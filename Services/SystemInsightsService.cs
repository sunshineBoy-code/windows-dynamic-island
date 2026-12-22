using System.Diagnostics;
using System.Net.NetworkInformation;
using DynamicIsland.Models;

namespace DynamicIsland.Services;

public static class SystemInsightsService
{
    public static List<ProcessMemoryItem> GetTopMemoryProcesses(int count = 6)
    {
        var map = new Dictionary<string, (long Bytes, int Count)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (proc.Id <= 4) continue;
                    var name = proc.ProcessName;
                    var ws = proc.WorkingSet64;
                    if (map.TryGetValue(name, out var existing))
                    {
                        map[name] = (existing.Bytes + ws, existing.Count + 1);
                    }
                    else
                    {
                        map[name] = (ws, 1);
                    }
                }
                catch
                {
                    // skip protected process
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // ignore
        }

        return map
            .OrderByDescending(kv => kv.Value.Bytes)
            .Take(count)
            .Select(kv => new ProcessMemoryItem
            {
                ProcessName = kv.Key,
                InstanceCount = kv.Value.Count,
                MemoryMb = kv.Value.Bytes / (1024.0 * 1024.0)
            })
            .ToList();
    }

    public static List<TcpPortItem> GetListeningTcpPorts(int limit = 10)
    {
        var results = new List<TcpPortItem>();
        try
        {
            var psi = new ProcessStartInfo("netstat", "-ano -p tcp")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return results;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(1500);

            var pidNameCache = new Dictionary<int, string>();
            var seenPorts = new HashSet<int>();

            foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (!line.StartsWith("TCP", StringComparison.OrdinalIgnoreCase)) continue;
                if (!line.Contains("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;

                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5) continue;

                var localAddr = parts[1];
                var colonIdx = localAddr.LastIndexOf(':');
                if (colonIdx < 0 || !int.TryParse(localAddr[(colonIdx + 1)..], out var port)) continue;
                if (!seenPorts.Add(port)) continue;

                if (!int.TryParse(parts[^1], out var pid) || pid <= 4) continue;

                if (!pidNameCache.TryGetValue(pid, out var procName))
                {
                    try
                    {
                        using var target = Process.GetProcessById(pid);
                        procName = target.ProcessName;
                    }
                    catch
                    {
                        procName = $"PID {pid}";
                    }
                    pidNameCache[pid] = procName;
                }

                results.Add(new TcpPortItem
                {
                    Port = port,
                    Pid = pid,
                    ProcessName = procName
                });
            }
        }
        catch
        {
            // Fallback: 仅读取端口列表
            try
            {
                foreach (var ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                {
                    results.Add(new TcpPortItem { Port = ep.Port, ProcessName = "TCP" });
                }
            }
            catch
            {
                // ignore
            }
        }

        // 优先展示常见开发端口，再按端口号升序
        return results
            .OrderByDescending(x => x.Port is >= 3000 and <= 9999 or 80 or 443 or 1420 or 5173 or 8080)
            .ThenBy(x => x.Port)
            .Take(limit)
            .ToList();
    }

    public static void KillProcessesByName(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return;
        try
        {
            foreach (var p in Process.GetProcessesByName(processName))
            {
                try
                {
                    p.Kill(entireProcessTree: false);
                }
                catch
                {
                    // ignore
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch
        {
            // ignore
        }
    }
}
