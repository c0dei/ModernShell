using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace ModernShell.Core;

/// <summary>
/// ディスク・GPU・ネットワークのタスク マネージャー「パフォーマンス」相当の静的・動的情報リーダー。
/// </summary>
internal static class PerfDevices
{
    public const int HistoryCapacity = 60;

    // ------------------------------------------------------------------
    // Disk
    // ------------------------------------------------------------------
    public sealed record DiskStaticInfo(
        int Index,
        string Label,
        string DriveLetters,
        string Model,
        string Kind,
        double FormattedGb,
        bool IsSystemDisk,
        bool HasPageFile,
        string CounterInstance);

    public sealed record DiskLiveInfo(double ActivePct, double ReadBytesSec, double WriteBytesSec, double AvgResponseMs);

    public sealed class DiskHistory
    {
        public readonly List<double> Active = new();
        public readonly List<double> ReadMb = new();
        public readonly List<double> WriteMb = new();
        public DiskLiveInfo Last = new(0, 0, 0, 0);
    }

    private static volatile List<DiskStaticInfo>? _disks;
    private static readonly object _disksLock = new();
    private static readonly Dictionary<int, DiskHistory> _diskHist = new();
    private static readonly Dictionary<string, (PerformanceCounter active, PerformanceCounter read, PerformanceCounter write, PerformanceCounter resp)> _diskCounters = new();
    private static bool _diskCountersFailed;

    public static IReadOnlyList<DiskStaticInfo> GetDisksCached() => _disks ?? (IReadOnlyList<DiskStaticInfo>)Array.Empty<DiskStaticInfo>();

    public static IReadOnlyList<DiskStaticInfo> GetDisks()
    {
        if (_disks is { } cached) return cached;
        lock (_disksLock)
        {
            if (_disks is { } c2) return c2;

        var sysDrive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\').ToUpperInvariant();
        var pageDrives = ReadPageFileDrives();
        var extMap = new Dictionary<int, (List<string> letters, double gb, bool isSys, bool hasPage, bool removable)>();

        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable)) continue;
                string letter = d.Name.TrimEnd('\\').ToUpperInvariant();
                int idx = GetPhysicalDriveIndex(letter);
                if (idx < 0) continue;
                if (!extMap.TryGetValue(idx, out var entry))
                    entry = (new List<string>(), 0, false, false, d.DriveType == DriveType.Removable);
                entry.letters.Add(letter);
                entry.gb += d.TotalSize / 1073741824.0;
                if (letter == sysDrive) entry.isSys = true;
                if (pageDrives.Contains(letter)) entry.hasPage = true;
                if (d.DriveType == DriveType.Removable) entry.removable = true;
                extMap[idx] = entry;
            }
            catch { }
        }

        string[] instances = Array.Empty<string>();
        try { instances = new PerformanceCounterCategory("PhysicalDisk").GetInstanceNames(); } catch { }

        var result = new List<DiskStaticInfo>();
        foreach (var kv in extMap.OrderBy(k => k.Key))
        {
            int idx = kv.Key;
            var (letters, gb, isSys, hasPage, removable) = kv.Value;
            var (model, kind) = QueryPhysicalDiskInfo(idx, removable);
            string lettersStr = string.Join(" ", letters);
            string label = letters.Count > 0 ? L.F("ディスク {0} ({1})", idx, lettersStr) : L.F("ディスク {0}", idx);
            string inst = instances.FirstOrDefault(n => n.StartsWith(idx + " ", StringComparison.Ordinal)) ?? "";
            result.Add(new DiskStaticInfo(idx, label, lettersStr, model, kind, gb, isSys, hasPage, inst));
        }
        return _disks = result;
        }
    }

    public static DiskHistory GetDiskHistory(int index)
    {
        if (!_diskHist.TryGetValue(index, out var h))
        {
            h = new DiskHistory();
            _diskHist[index] = h;
        }
        return h;
    }

    private static readonly object _diskSampleLock = new();

    /// <summary>
    /// ディスクのカウンター（1 台あたり 4 本）を破棄する。詳細ビューを閉じたときに呼ぶ（開いている間だけ持つ）。
    /// 失敗の記録も消すので、次に開いたときにやり直せる（USB ディスクの抜き差しなどのあとでも復帰する）。
    /// </summary>
    public static void ReleaseDiskCounters()
    {
        lock (_diskSampleLock)
        {
            foreach (var c in _diskCounters.Values)
            {
                try { c.active.Dispose(); c.read.Dispose(); c.write.Dispose(); c.resp.Dispose(); } catch { }
            }
            _diskCounters.Clear();
            _diskCountersFailed = false;
        }
    }

    public static void SampleDisks()
    {
        lock (_diskSampleLock) SampleDisksCore();
    }

    private static void SampleDisksCore()
    {
        var disks = GetDisks();
        if (disks.Count == 0 || _diskCountersFailed) return;

        foreach (var d in disks)
        {
            if (string.IsNullOrEmpty(d.CounterInstance)) continue;
            try
            {
                if (!_diskCounters.TryGetValue(d.CounterInstance, out var c))
                {
                    c = (
                        new PerformanceCounter("PhysicalDisk", "% Disk Time", d.CounterInstance),
                        new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", d.CounterInstance),
                        new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", d.CounterInstance),
                        new PerformanceCounter("PhysicalDisk", "Avg. Disk sec/Transfer", d.CounterInstance)
                    );
                    c.active.NextValue();
                    c.read.NextValue();
                    c.write.NextValue();
                    c.resp.NextValue();
                    _diskCounters[d.CounterInstance] = c;
                    continue;
                }
                double active = Math.Clamp(c.active.NextValue(), 0, 100);
                double readB = Math.Max(0, c.read.NextValue());
                double writeB = Math.Max(0, c.write.NextValue());
                double respMs = Math.Max(0, c.resp.NextValue() * 1000.0);

                var h = GetDiskHistory(d.Index);
                h.Last = new DiskLiveInfo(active, readB, writeB, respMs);
                Push(h.Active, active);
                Push(h.ReadMb, readB / 1048576.0);
                Push(h.WriteMb, writeB / 1048576.0);
            }
            catch { _diskCountersFailed = true; break; }
        }
    }

    private static HashSet<string> ReadPageFileDrives()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");
            if (k?.GetValue("PagingFiles") is string[] arr)
            {
                foreach (var s in arr)
                {
                    if (s.Length >= 2 && s[1] == ':') set.Add(s[..2].ToUpperInvariant());
                }
            }
        }
        catch { }
        return set;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, IntPtr lpInBuffer, uint nInBufferSize, byte[] lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static int GetPhysicalDriveIndex(string driveLetter)
    {
        const uint IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS = 0x00560000;
        IntPtr h = CreateFileW(@"\\.\" + driveLetter, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == new IntPtr(-1)) return -1;
        try
        {
            var buf = new byte[64];
            if (DeviceIoControl(h, IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, IntPtr.Zero, 0, buf, (uint)buf.Length, out uint ret, IntPtr.Zero) && ret >= 16)
            {
                uint count = BitConverter.ToUInt32(buf, 0);
                if (count >= 1) return (int)BitConverter.ToUInt32(buf, 8);
            }
        }
        catch { }
        finally { CloseHandle(h); }
        return -1;
    }

    private static (string model, string kind) QueryPhysicalDiskInfo(int index, bool removableHint)
    {
        const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
        string model = $"PhysicalDrive{index}";
        string kind = removableHint ? L.T("リムーバブル (USB)") : "SSD";

        IntPtr h = CreateFileW($@"\\.\PhysicalDrive{index}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (h == new IntPtr(-1)) return (model, kind);
        try
        {
            // StorageDeviceProperty (PropertyId = 0, QueryType = 0)
            IntPtr inBuf = Marshal.AllocHGlobal(12);
            try
            {
                Marshal.WriteInt32(inBuf, 0, 0); // PropertyId = StorageDeviceProperty
                Marshal.WriteInt32(inBuf, 4, 0); // QueryType = PropertyStandardQuery
                Marshal.WriteInt32(inBuf, 8, 0);
                var outBuf = new byte[512];
                byte busType = 0;
                if (DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, inBuf, 12, outBuf, (uint)outBuf.Length, out uint ret, IntPtr.Zero) && ret >= 36)
                {
                    uint vendorOff = BitConverter.ToUInt32(outBuf, 12);
                    uint prodOff = BitConverter.ToUInt32(outBuf, 16);
                    busType = outBuf[28];
                    string vendor = ReadAsciiZ(outBuf, (int)vendorOff);
                    string prod = ReadAsciiZ(outBuf, (int)prodOff);
                    string full = string.IsNullOrWhiteSpace(vendor) ? prod : (prod.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) ? prod : $"{vendor} {prod}");
                    if (!string.IsNullOrWhiteSpace(full)) model = full.Trim();
                }

                // StorageDeviceSeekPenaltyProperty (PropertyId = 7)
                bool? seekPenalty = null;
                Marshal.WriteInt32(inBuf, 0, 7);
                var spBuf = new byte[16];
                if (DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, inBuf, 12, spBuf, (uint)spBuf.Length, out uint spRet, IntPtr.Zero) && spRet >= 12)
                    seekPenalty = spBuf[8] != 0;

                if (busType == 7) kind = L.T("リムーバブル (USB)");
                else if (busType == 17) kind = "SSD (NVMe)";
                else if (seekPenalty == true) kind = "HDD";
                else if (busType == 11) kind = "SSD (SATA)";
                else if (seekPenalty == false) kind = "SSD";
            }
            finally { Marshal.FreeHGlobal(inBuf); }
        }
        catch { }
        finally { CloseHandle(h); }
        return (model, kind);
    }

    private static string ReadAsciiZ(byte[] buf, int offset)
    {
        if (offset <= 0 || offset >= buf.Length) return "";
        int end = offset;
        while (end < buf.Length && buf[end] != 0) end++;
        return Encoding.ASCII.GetString(buf, offset, end - offset).Trim();
    }

    // ------------------------------------------------------------------
    // GPU (DXGI + Registry + PDH + optional NVML temperature)
    // ------------------------------------------------------------------
    public sealed record GpuStaticInfo(
        int Index,
        string Name,
        string LuidKey,
        double DedicatedGb,
        double SharedGb,
        string DriverVersion,
        string DriverDate,
        string DirectXVersion,
        string PhysicalLocation);

    public sealed record GpuLiveInfo(
        double OverallPct,
        double Pct3D,
        double PctCopy,
        double PctEncode,
        double PctDecode,
        double DedicatedUsedGb,
        double SharedUsedGb,
        int? TempC);

    public sealed class GpuHistory
    {
        public readonly List<double> E3d = new();
        public readonly List<double> Copy = new();
        public readonly List<double> Encode = new();
        public readonly List<double> Decode = new();
        public readonly List<double> DedGb = new();
        public readonly List<double> ShrGb = new();
        public GpuLiveInfo Last = new(0, 0, 0, 0, 0, 0, 0, null);
    }

    private static volatile List<GpuStaticInfo>? _gpus;
    private static readonly object _gpusLock = new();
    private static readonly Dictionary<int, GpuHistory> _gpuHist = new();

    public static IReadOnlyList<GpuStaticInfo> GetGpusCached() => _gpus ?? (IReadOnlyList<GpuStaticInfo>)Array.Empty<GpuStaticInfo>();

    public static IReadOnlyList<GpuStaticInfo> GetGpus()
    {
        if (_gpus is { } cached) return cached;
        lock (_gpusLock)
        {
            if (_gpus is { } c2) return c2;
        var list = new List<GpuStaticInfo>();
        try
        {
            var regMap = ReadGpuRegistryInfo();
            Guid iidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
            if (CreateDXGIFactory1(ref iidFactory1, out IntPtr factory) == 0 && factory != IntPtr.Zero)
            {
                try
                {
                    // IDXGIFactory1::EnumAdapters1 is vtable slot 12
                    var enumAdapters1 = Marshal.GetDelegateForFunctionPointer<EnumAdapters1Delegate>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), 12 * IntPtr.Size));
                    for (uint i = 0; enumAdapters1(factory, i, out IntPtr adapter) == 0; i++)
                    {
                        try
                        {
                            // IDXGIAdapter1::GetDesc1 is vtable slot 10
                            var getDesc1 = Marshal.GetDelegateForFunctionPointer<GetDesc1Delegate>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(adapter), 10 * IntPtr.Size));
                            if (getDesc1(adapter, out var desc) == 0)
                            {
                                // Skip software adapter (DXGI_ADAPTER_FLAG_SOFTWARE = 2)
                                if ((desc.Flags & 2) != 0) continue;
                                string name = desc.Description?.Trim() ?? $"GPU {list.Count}";
                                string luidKey = $"luid_0x{desc.AdapterLuidHigh:X8}_0x{desc.AdapterLuidLow:X8}".ToLowerInvariant();
                                double dedGb = desc.DedicatedVideoMemory.ToUInt64() / 1073741824.0;
                                double shrGb = desc.SharedSystemMemory.ToUInt64() / 1073741824.0;
                                regMap.TryGetValue(name, out var reg);
                                list.Add(new GpuStaticInfo(
                                    list.Count, name, luidKey, dedGb, shrGb,
                                    reg.version ?? "", reg.date ?? "", "12 (FL 12.2)", reg.location ?? ""));
                            }
                        }
                        finally { Marshal.Release(adapter); }
                    }
                }
                finally { Marshal.Release(factory); }
            }
        }
        catch { }
        return _gpus = list;
        }
    }

    public static GpuHistory GetGpuHistory(int index)
    {
        if (!_gpuHist.TryGetValue(index, out var h))
        {
            h = new GpuHistory();
            _gpuHist[index] = h;
        }
        return h;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr ppFactory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr factory, uint adapter, out IntPtr ppAdapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1Delegate(IntPtr adapter, out DXGI_ADAPTER_DESC1 pDesc);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public uint AdapterLuidLow;
        public int AdapterLuidHigh;
        public uint Flags;
    }

    private static Dictionary<string, (string? version, string? date, string? location)> ReadGpuRegistryInfo()
    {
        var map = new Dictionary<string, (string?, string?, string?)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls == null) return map;
            foreach (var sub in cls.GetSubKeyNames())
            {
                if (sub.Length != 4 || !char.IsDigit(sub[0])) continue;
                try
                {
                    using var k = cls.OpenSubKey(sub);
                    string? desc = k?.GetValue("DriverDesc") as string;
                    if (string.IsNullOrWhiteSpace(desc)) continue;
                    string? ver = k?.GetValue("DriverVersion") as string;
                    string? date = k?.GetValue("DriverDate") as string;
                    string? pci = null;
                    if (k?.GetValue("MatchingDeviceId") is string devId)
                    {
                        // Format MM-dd-yyyy -> yyyy/MM/dd if possible
                        if (DateTime.TryParseExact(date, "M-d-yyyy", null, System.Globalization.DateTimeStyles.None, out var dt))
                            date = dt.ToString("yyyy/MM/dd");
                    }
                    map[desc.Trim()] = (ver, date, pci);
                }
                catch { }
            }
        }
        catch { }
        return map;
    }

    // PDH GPU counters
    private static IntPtr _pdhQuery;
    private static IntPtr _pdhGpuEng, _pdhGpuDed, _pdhGpuShr;
    private static bool _pdhInitTried, _pdhAvailable;

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr hQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArrayW(IntPtr hCounter, uint dwFormat, ref uint lpdwBufferSize, out uint lpdwItemCount, IntPtr itemBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public IntPtr szName;
        public uint CStatus;
        public double doubleValue;
    }

    private static void EnsurePdh()
    {
        if (_pdhInitTried) return;
        _pdhInitTried = true;
        try
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out _pdhQuery) != 0) return;
            PdhAddEnglishCounterW(_pdhQuery, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _pdhGpuEng);
            PdhAddEnglishCounterW(_pdhQuery, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _pdhGpuDed);
            PdhAddEnglishCounterW(_pdhQuery, @"\GPU Adapter Memory(*)\Shared Usage", IntPtr.Zero, out _pdhGpuShr);
            PdhCollectQueryData(_pdhQuery);
            _pdhAvailable = _pdhGpuEng != IntPtr.Zero;
        }
        catch { _pdhAvailable = false; }
    }

    private static List<(string name, double val)> ReadPdhArray(IntPtr counter)
    {
        var list = new List<(string, double)>();
        if (counter == IntPtr.Zero) return list;
        const uint PDH_FMT_DOUBLE = 0x00000200;
        uint size = 0;
        int rc = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out uint count, IntPtr.Zero);
        if (size == 0) return list;
        IntPtr buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out count, buf) == 0)
            {
                int itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                for (uint i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(buf + (int)(i * itemSize));
                    if (item.CStatus == 0 && item.szName != IntPtr.Zero)
                    {
                        string name = Marshal.PtrToStringUni(item.szName) ?? "";
                        list.Add((name, item.doubleValue));
                    }
                }
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    public static void SampleGpus()
    {
        var gpus = GetGpus();
        if (gpus.Count == 0) return;
        EnsurePdh();
        if (!_pdhAvailable) return;

        try
        {
            if (PdhCollectQueryData(_pdhQuery) != 0) return;
            var eng = ReadPdhArray(_pdhGpuEng);
            var ded = ReadPdhArray(_pdhGpuDed);
            var shr = ReadPdhArray(_pdhGpuShr);

            var nvTemps = ReadNvidiaTemps();

            foreach (var g in gpus)
            {
                double e3d = 0, eCopy = 0, eEnc = 0, eDec = 0, maxAny = 0;
                foreach (var (name, val) in eng)
                {
                    if (!name.Contains(g.LuidKey, StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)) e3d += val;
                    else if (name.EndsWith("engtype_Copy", StringComparison.OrdinalIgnoreCase)) eCopy += val;
                    else if (name.EndsWith("engtype_VideoEncode", StringComparison.OrdinalIgnoreCase)) eEnc += val;
                    else if (name.EndsWith("engtype_VideoDecode", StringComparison.OrdinalIgnoreCase)) eDec += val;
                }
                e3d = Math.Clamp(e3d, 0, 100);
                eCopy = Math.Clamp(eCopy, 0, 100);
                eEnc = Math.Clamp(eEnc, 0, 100);
                eDec = Math.Clamp(eDec, 0, 100);
                maxAny = Math.Max(Math.Max(e3d, eCopy), Math.Max(eEnc, eDec));

                double dedGb = 0, shrGb = 0;
                foreach (var (name, val) in ded)
                    if (name.Contains(g.LuidKey, StringComparison.OrdinalIgnoreCase)) dedGb += val / 1073741824.0;
                foreach (var (name, val) in shr)
                    if (name.Contains(g.LuidKey, StringComparison.OrdinalIgnoreCase)) shrGb += val / 1073741824.0;

                int? temp = null;
                foreach (var kv in nvTemps)
                {
                    if (g.Name.Contains(kv.Key, StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("RTX", StringComparison.OrdinalIgnoreCase) && g.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                    { temp = kv.Value; break; }
                }

                var h = GetGpuHistory(g.Index);
                h.Last = new GpuLiveInfo(maxAny, e3d, eCopy, eEnc, eDec, dedGb, shrGb, temp);
                Push(h.E3d, e3d);
                Push(h.Copy, eCopy);
                Push(h.Encode, eEnc);
                Push(h.Decode, eDec);
                Push(h.DedGb, dedGb);
                Push(h.ShrGb, shrGb);
            }
        }
        catch { }
    }

    // Optional NVML temperature for NVIDIA GPUs
    private static bool _nvmlTried, _nvmlOk;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlInitDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlCountDelegate(out uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlHandleDelegate(uint index, out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlNameDelegate(IntPtr device, byte[] name, uint length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlTempDelegate(IntPtr device, int sensorType, out uint temp);
    private static NvmlCountDelegate? _nvmlCount;
    private static NvmlHandleDelegate? _nvmlHandle;
    private static NvmlNameDelegate? _nvmlName;
    private static NvmlTempDelegate? _nvmlTemp;

    private static Dictionary<string, int> ReadNvidiaTemps()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!_nvmlTried)
            {
                _nvmlTried = true;
                if (NativeLibrary.TryLoad("nvml.dll", out IntPtr lib)
                    && NativeLibrary.TryGetExport(lib, "nvmlInit_v2", out IntPtr pInit)
                    && NativeLibrary.TryGetExport(lib, "nvmlDeviceGetCount_v2", out IntPtr pCount)
                    && NativeLibrary.TryGetExport(lib, "nvmlDeviceGetHandleByIndex_v2", out IntPtr pHandle)
                    && NativeLibrary.TryGetExport(lib, "nvmlDeviceGetName", out IntPtr pName)
                    && NativeLibrary.TryGetExport(lib, "nvmlDeviceGetTemperature", out IntPtr pTemp))
                {
                    if (Marshal.GetDelegateForFunctionPointer<NvmlInitDelegate>(pInit)() == 0)
                    {
                        _nvmlCount = Marshal.GetDelegateForFunctionPointer<NvmlCountDelegate>(pCount);
                        _nvmlHandle = Marshal.GetDelegateForFunctionPointer<NvmlHandleDelegate>(pHandle);
                        _nvmlName = Marshal.GetDelegateForFunctionPointer<NvmlNameDelegate>(pName);
                        _nvmlTemp = Marshal.GetDelegateForFunctionPointer<NvmlTempDelegate>(pTemp);
                        _nvmlOk = true;
                    }
                }
            }
            if (!_nvmlOk || _nvmlCount == null || _nvmlHandle == null || _nvmlName == null || _nvmlTemp == null) return map;
            if (_nvmlCount(out uint n) != 0) return map;
            var nameBuf = new byte[96];
            for (uint i = 0; i < n; i++)
            {
                if (_nvmlHandle(i, out IntPtr dev) != 0) continue;
                if (_nvmlTemp(dev, 0, out uint temp) != 0) continue;
                string gpuName = _nvmlName(dev, nameBuf, (uint)nameBuf.Length) == 0
                    ? Encoding.ASCII.GetString(nameBuf).TrimEnd('\0')
                    : $"NVIDIA GPU {i}";
                map[gpuName] = (int)temp;
            }
        }
        catch { }
        return map;
    }

    // ------------------------------------------------------------------
    // Network Adapter info
    // ------------------------------------------------------------------
    public sealed record NetworkAdapterInfo(string AdapterName, string Description, string ConnectionType, string IPv4, string IPv6);

    public static NetworkAdapterInfo GetActiveNetworkAdapter()
    {
        try
        {
            var nics = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                    && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .ThenByDescending(n => n.Speed)
                .ToList();

            var primary = nics.FirstOrDefault();
            if (primary != null)
            {
                var props = primary.GetIPProperties();
                string v4 = props.UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "—";
                string v6 = props.UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal)
                    .Select(a => a.Address.ToString())
                    .FirstOrDefault() ?? "—";
                string connType = primary.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                    ? "Wi-Fi"
                    : L.T("イーサネット");
                return new NetworkAdapterInfo(primary.Name, primary.Description, connType, v4, v6);
            }
        }
        catch { }
        return new NetworkAdapterInfo(L.T("未接続"), "", "—", "—", "—");
    }

    private static void Push(List<double> l, double v)
    {
        l.Add(v);
        if (l.Count > HistoryCapacity) l.RemoveAt(0);
    }
}
