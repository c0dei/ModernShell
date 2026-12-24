using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace ModernShell.Core;

/// <summary>
/// タスク マネージャーの「パフォーマンス」タブと同等の CPU・メモリ詳細情報を軽量に取得する。
/// </summary>
internal static class PerfDetails
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PERFORMANCE_INFORMATION
    {
        public uint cb;
        public IntPtr CommitTotal;
        public IntPtr CommitLimit;
        public IntPtr CommitPeak;
        public IntPtr PhysicalTotal;
        public IntPtr PhysicalAvailable;
        public IntPtr SystemCache;
        public IntPtr KernelTotal;
        public IntPtr KernelPaged;
        public IntPtr KernelNonpaged;
        public IntPtr PageSize;
        public uint HandleCount;
        public uint ProcessCount;
        public uint ThreadCount;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, uint cb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(uint firmwareTableProviderSignature, uint firmwareTableID, byte[]? pFirmwareTableBuffer, uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint returnLength);

    public sealed record CpuStaticInfo(int Sockets, int PhysicalCores, int LogicalProcessors, double L1Kb, double L2Mb, double L3Mb, string BaseName, double BaseGhz);
    public sealed record CpuLiveInfo(double Ghz, uint Processes, uint Threads, uint Handles, TimeSpan Uptime);
    public sealed record MemoryStaticInfo(double InstalledGb, string TypeName, int SpeedMt, int UsedSlots, int TotalSlots, string FormFactor, double HardwareReservedMb);
    public sealed record MemoryLiveInfo(double InUseGb, double AvailableGb, double CommitUsedGb, double CommitLimitGb, double CachedGb, double PagedPoolMb, double NonPagedPoolMb, double TotalUsableGb);

    private static CpuStaticInfo? _cpuStatic;
    private static MemoryStaticInfo? _memStatic;
    private static PerformanceCounter? _cpuPerfCounter;
    private static bool _cpuCounterFailed;
    private static double _lastGhz;
    private static int _cpuFreqSampling;

    public static CpuStaticInfo GetCpuStatic()
    {
        if (_cpuStatic != null) return _cpuStatic;
        var (name, mhz) = SystemStats.CpuInfo();
        double baseGhz = mhz > 0 ? mhz / 1000.0 : 0;
        int sockets = 0, cores = 0, logical = Environment.ProcessorCount;
        double l1 = 0, l2 = 0, l3 = 0;

        try
        {
            uint len = 0;
            GetLogicalProcessorInformation(IntPtr.Zero, ref len);
            if (len > 0)
            {
                IntPtr buf = Marshal.AllocHGlobal((int)len);
                try
                {
                    if (GetLogicalProcessorInformation(buf, ref len))
                    {
                        // SYSTEM_LOGICAL_PROCESSOR_INFORMATION: 64bit で 32 bytes, 32bit で 24 bytes
                        int structSize = IntPtr.Size == 8 ? 32 : 24;
                        int count = (int)len / structSize;
                        int relOffset = IntPtr.Size; // ProcessorMask の直後が Relationship (int)
                        int unionOffset = IntPtr.Size == 8 ? 16 : 12;
                        for (int i = 0; i < count; i++)
                        {
                            IntPtr item = buf + i * structSize;
                            int rel = Marshal.ReadInt32(item, relOffset);
                            if (rel == 0) cores++; // RelationProcessorCore
                            else if (rel == 3) sockets++; // RelationProcessorPackage
                            else if (rel == 2) // RelationCache
                            {
                                byte level = Marshal.ReadByte(item, unionOffset); // CACHE_DESCRIPTOR.Level
                                uint size = (uint)Marshal.ReadInt32(item, unionOffset + 4); // CACHE_DESCRIPTOR.Size
                                if (level == 1) l1 += size / 1024.0;
                                else if (level == 2) l2 += size / (1024.0 * 1024.0);
                                else if (level == 3) l3 += size / (1024.0 * 1024.0);
                            }
                        }
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        catch { }

        if (sockets <= 0) sockets = 1;
        if (cores <= 0) cores = logical;
        return _cpuStatic = new CpuStaticInfo(sockets, cores, logical, l1, l2, l3, name, baseGhz);
    }

    public static CpuLiveInfo GetCpuLive(double baseGhz)
    {
        uint procs = 0, threads = 0, handles = 0;
        if (GetPerformanceInfo(out var pi, (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>()))
        {
            procs = pi.ProcessCount;
            threads = pi.ThreadCount;
            handles = pi.HandleCount;
        }
        SampleCpuFreqAsync(baseGhz);
        double cached = System.Threading.Volatile.Read(ref _lastGhz);
        double ghz = cached > 0 ? cached : baseGhz;
        return new CpuLiveInfo(ghz, procs, threads, handles, TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    public static void SampleCpuFreqAsync(double baseGhz)
    {
        if (baseGhz <= 0 || _cpuCounterFailed) return;
        if (System.Threading.Interlocked.Exchange(ref _cpuFreqSampling, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                _cpuPerfCounter ??= new PerformanceCounter("Processor Information", "% Processor Performance", "_Total");
                float pct = _cpuPerfCounter.NextValue();
                if (pct > 1) System.Threading.Volatile.Write(ref _lastGhz, baseGhz * (pct / 100.0));
            }
            catch { _cpuCounterFailed = true; }
            finally { System.Threading.Interlocked.Exchange(ref _cpuFreqSampling, 0); }
        });
    }

    public static MemoryStaticInfo GetMemoryStatic()
    {
        if (_memStatic != null) return _memStatic;
        double installedGb = 0, reservedMb = 0;
        if (GetPhysicallyInstalledSystemMemory(out ulong kb))
            installedGb = kb / (1024.0 * 1024.0);

        if (GetPerformanceInfo(out var pi, (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>()))
        {
            double usableKb = (double)pi.PhysicalTotal * (double)pi.PageSize / 1024.0;
            if (kb > usableKb) reservedMb = (kb - usableKb) / 1024.0;
            if (installedGb <= 0) installedGb = usableKb / (1024.0 * 1024.0);
        }

        var (typeName, speedMt, usedSlots, totalSlots, formFactor) = ReadSmbiosMemory();
        return _memStatic = new MemoryStaticInfo(installedGb, typeName, speedMt, usedSlots, totalSlots, formFactor, reservedMb);
    }

    public static MemoryLiveInfo GetMemoryLive()
    {
        if (!GetPerformanceInfo(out var pi, (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>()))
            return new MemoryLiveInfo(0, 0, 0, 0, 0, 0, 0, 0);

        double page = (double)pi.PageSize;
        double gb = 1073741824.0;
        double mb = 1048576.0;
        double total = (double)pi.PhysicalTotal * page / gb;
        double avail = (double)pi.PhysicalAvailable * page / gb;
        double inUse = Math.Max(0, total - avail);
        return new MemoryLiveInfo(
            InUseGb: inUse,
            AvailableGb: avail,
            CommitUsedGb: (double)pi.CommitTotal * page / gb,
            CommitLimitGb: (double)pi.CommitLimit * page / gb,
            CachedGb: (double)pi.SystemCache * page / gb,
            PagedPoolMb: (double)pi.KernelPaged * page / mb,
            NonPagedPoolMb: (double)pi.KernelNonpaged * page / mb,
            TotalUsableGb: total);
    }

    /// <summary>SMBIOS Type 16/17 からメモリの種類・速度・スロット数・フォームファクターを読む。</summary>
    private static (string typeName, int speedMt, int usedSlots, int totalSlots, string formFactor) ReadSmbiosMemory()
    {
        try
        {
            const uint RSMB = 0x52534D42;
            uint size = GetSystemFirmwareTable(RSMB, 0, null, 0);
            if (size <= 8) return ("", 0, 0, 0, "");
            var buf = new byte[size];
            if (GetSystemFirmwareTable(RSMB, 0, buf, size) != size) return ("", 0, 0, 0, "");

            int used = 0, totalSlots = 0, speed = 0;
            byte memType = 0, ff = 0;
            int i = 8; // RawSMBIOSData ヘッダ 8 bytes の後ろから構造体が並ぶ
            while (i + 4 < buf.Length)
            {
                byte type = buf[i];
                byte len = buf[i + 1];
                if (len < 4 || i + len > buf.Length) break;

                if (type == 16 && len >= 15) // Physical Memory Array
                {
                    // Offset 0x0D (13): Number of Memory Devices (WORD)
                    totalSlots += BitConverter.ToUInt16(buf, i + 13);
                }
                else if (type == 17 && len >= 27) // Memory Device
                {
                    ushort sz = BitConverter.ToUInt16(buf, i + 12);
                    if (sz > 0)
                    {
                        used++;
                        if (ff == 0 && len > 14) ff = buf[i + 14];
                        if (memType == 0 && len > 18) memType = buf[i + 18];
                        if (len >= 23)
                        {
                            int sp = BitConverter.ToUInt16(buf, i + 21);
                            if (sp > 0) speed = sp;
                        }
                        if (len >= 34) // SMBIOS 2.7+: Configured Memory Speed (offset 32)
                        {
                            int cfgSp = BitConverter.ToUInt16(buf, i + 32);
                            if (cfgSp > 0) speed = cfgSp;
                        }
                    }
                }

                // 文字列セクションの終端 (\0\0) を探す
                int j = i + len;
                while (j + 1 < buf.Length && !(buf[j] == 0 && buf[j + 1] == 0)) j++;
                i = j + 2;
            }

            string typeStr = memType switch
            {
                0x14 => "DDR", 0x15 => "DDR2", 0x18 => "DDR3", 0x1A => "DDR4",
                0x1E => "LPDDR4", 0x22 => "DDR5", 0x23 => "LPDDR5", _ => "",
            };
            string ffStr = ff switch
            {
                0x09 => "DIMM", 0x0C => "SODIMM", _ => "",
            };
            return (typeStr, speed, used, totalSlots, ffStr);
        }
        catch { return ("", 0, 0, 0, ""); }
    }
}
