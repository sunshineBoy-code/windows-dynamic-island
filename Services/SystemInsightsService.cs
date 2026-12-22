using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using DynamicIsland.Models;

namespace DynamicIsland.Services;

public static class SystemInsightsService
{
    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(
        nint pTcpTable,
        ref int pdwSize,
        bool bOrder,
        int ulAf,
        int tableClass,
        uint reserved = 0);

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcp6RowOwnerPid
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] LocalAddr;
        public uint LocalScopeId;
        public uint LocalPort;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] RemoteAddr;
        public uint RemoteScopeId;
        public uint RemotePort;
        public uint State;
        public uint OwningPid;
    }

    public static List<ProcessMemoryItem> GetTopMemoryProcesses(int count = 8, double totalMemoryGb = 16.0)
    {
        var map = new Dictionary<string, (long Bytes, int Count, string? ExePath)>(StringComparer.OrdinalIgnoreCase);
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
                        map[name] = (existing.Bytes + ws, existing.Count + 1, existing.ExePath);
                    }
                    else
                    {
                        string? exePath = null;
                        try { exePath = proc.MainModule?.FileName; } catch { }
                        map[name] = (ws, 1, exePath);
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
        catch (Exception ex)
        {
            AppLogger.Warn("扫描内存进程失败", ex);
        }

        double totalMb = Math.Max(1024.0, totalMemoryGb * 1024.0);
        return map
            .OrderByDescending(kv => kv.Value.Bytes)
            .Take(count)
            .Select(kv =>
            {
                double mb = kv.Value.Bytes / (1024.0 * 1024.0);
                return new ProcessMemoryItem
                {
                    ProcessName = kv.Key,
                    InstanceCount = kv.Value.Count,
                    MemoryMb = mb,
                    MemoryPercent = Math.Clamp((mb / totalMb) * 100.0, 0.1, 100.0),
                    AppIcon = !string.IsNullOrEmpty(kv.Value.ExePath) ? QuickLaunchService.ExtractIcon(kv.Value.ExePath) : null
                };
            })
            .ToList();
    }

    /// <summary>
    /// 通过 Win32 iphlpapi.dll GetExtendedTcpTable 进程内直接读取 TCP 监听端口与所属 PID，零子进程开销。
    /// </summary>
    public static List<TcpPortItem> GetListeningTcpPorts(int limit = 10)
    {
        var results = new List<TcpPortItem>();
        var pidNameCache = new Dictionary<int, string>();
        var seenPorts = new HashSet<int>();

        try
        {
            ReadTcpListenersNative(AfInet, results, pidNameCache, seenPorts);
            ReadTcpListenersNative(AfInet6, results, pidNameCache, seenPorts);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("GetExtendedTcpTable 调用失败，回退至 IPGlobalProperties", ex);
            try
            {
                foreach (var ep in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                {
                    if (seenPorts.Add(ep.Port))
                    {
                        results.Add(new TcpPortItem { Port = ep.Port, ProcessName = "TCP" });
                    }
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

    private static void ReadTcpListenersNative(
        int addressFamily,
        List<TcpPortItem> results,
        Dictionary<int, string> pidNameCache,
        HashSet<int> seenPorts)
    {
        int bufferSize = 0;
        _ = GetExtendedTcpTable(nint.Zero, ref bufferSize, true, addressFamily, TcpTableOwnerPidListener);
        if (bufferSize <= 0) return;

        nint buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            uint ret = GetExtendedTcpTable(buffer, ref bufferSize, true, addressFamily, TcpTableOwnerPidListener);
            if (ret != 0) return;

            int rowCount = Marshal.ReadInt32(buffer);
            nint rowPtr = buffer + sizeof(int);
            int rowSize = addressFamily == AfInet
                ? Marshal.SizeOf<MibTcpRowOwnerPid>()
                : Marshal.SizeOf<MibTcp6RowOwnerPid>();

            for (int i = 0; i < rowCount; i++)
            {
                int port;
                int pid;
                if (addressFamily == AfInet)
                {
                    var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(rowPtr);
                    port = ((int)(row.LocalPort & 0xFF) << 8) | (int)((row.LocalPort >> 8) & 0xFF);
                    pid = (int)row.OwningPid;
                }
                else
                {
                    var row = Marshal.PtrToStructure<MibTcp6RowOwnerPid>(rowPtr);
                    port = ((int)(row.LocalPort & 0xFF) << 8) | (int)((row.LocalPort >> 8) & 0xFF);
                    pid = (int)row.OwningPid;
                }

                rowPtr += rowSize;

                if (port <= 0 || pid <= 4) continue;
                if (!seenPorts.Add(port)) continue;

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
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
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
        catch (Exception ex)
        {
            AppLogger.Warn($"结束进程 {processName} 失败", ex);
        }
    }
}
