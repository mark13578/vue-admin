using System.Runtime.InteropServices;

namespace MarkKe.Admin.Monitoring;

/// <summary>某一時間點的系統 CPU 累計時間（單位不重要，只用差值算比例）。</summary>
public readonly record struct CpuSample(ulong User, ulong Sys, ulong Idle, ulong Wait);

/// <summary>兩次取樣之間的系統 CPU 使用率（百分比，總和 100）。</summary>
public readonly record struct CpuUsage(double User, double Sys, double Wait, double Free);

/// <summary>整台主機的實體記憶體（位元組）。</summary>
public readonly record struct MemoryInfo(ulong Total, ulong Available)
{
    public ulong Used => Total > Available ? Total - Available : 0;
}

/// <summary>
/// 跨平台的「系統層」指標：Windows 用 Win32 API，Linux 讀 /proc；其他平台（如 macOS）回傳 null，由呼叫端顯示「不支援」。
/// 「應用程式層」指標（本程序的 CPU、記憶體、GC、執行緒）直接用 .NET 內建 API，不在這裡。
/// </summary>
public static class SystemMetrics
{
    // ---------------------------------------------------------------- Windows
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    // ---------------------------------------------------------------- 取樣
    public static CpuSample? ReadCpu()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // Windows 的 kernel 時間包含 idle，要先扣掉
                if (GetSystemTimes(out var idle, out var kernel, out var user))
                    return new CpuSample((ulong)user, (ulong)(kernel - idle), (ulong)idle, 0);
            }
            else if (OperatingSystem.IsLinux())
            {
                return ParseProcStat(File.ReadLines("/proc/stat").First());
            }
        }
        catch { /* 讀不到就當作不支援 */ }
        return null;
    }

    /// <summary>解析 /proc/stat 第一行：cpu user nice system idle iowait irq softirq steal …</summary>
    public static CpuSample? ParseProcStat(string line)
    {
        var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 5 || p[0] != "cpu") return null;
        ulong G(int i) => i < p.Length && ulong.TryParse(p[i], out var v) ? v : 0;
        return new CpuSample(User: G(1) + G(2), Sys: G(3) + G(6) + G(7), Idle: G(4), Wait: G(5));
    }

    public static CpuUsage? Diff(CpuSample? a, CpuSample? b)
    {
        if (a is not { } x || b is not { } y) return null;
        double u = Delta(y.User, x.User), s = Delta(y.Sys, x.Sys), i = Delta(y.Idle, x.Idle), w = Delta(y.Wait, x.Wait);
        var total = u + s + i + w;
        if (total <= 0) return null;
        return new CpuUsage(Pct(u, total), Pct(s, total), Pct(w, total), Pct(i, total));
    }

    private static double Delta(ulong now, ulong before) => now >= before ? now - before : 0;
    private static double Pct(double part, double total) => Math.Round(part * 100.0 / total, 2);

    public static MemoryInfo? ReadMemory()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var m = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (GlobalMemoryStatusEx(ref m)) return new MemoryInfo(m.TotalPhys, m.AvailPhys);
            }
            else if (OperatingSystem.IsLinux())
            {
                return ParseMemInfo(File.ReadAllLines("/proc/meminfo"));
            }
        }
        catch { }
        return null;
    }

    /// <summary>解析 /proc/meminfo（單位 kB）。優先用 MemAvailable，舊核心沒有時退回 MemFree。</summary>
    public static MemoryInfo? ParseMemInfo(IEnumerable<string> lines)
    {
        ulong? total = null, avail = null, free = null;
        foreach (var line in lines)
        {
            var parts = line.Split(new[] { ':', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !ulong.TryParse(parts[1], out var kb)) continue;
            switch (parts[0])
            {
                case "MemTotal": total = kb * 1024; break;
                case "MemAvailable": avail = kb * 1024; break;
                case "MemFree": free = kb * 1024; break;
            }
        }
        var a = avail ?? free;
        return total is { } t && a is { } av ? new MemoryInfo(t, av) : null;
    }
}
