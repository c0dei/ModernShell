using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BT = global::Windows.Devices.Bluetooth;
using DE = global::Windows.Devices.Enumeration;
using MA = global::Windows.Media.Audio;
using WR = global::Windows.Devices.Radios;

namespace ModernShell.Core;

internal sealed record BtDeviceInfo(string Id, string Name, bool Connected);

/// <summary>機内モード・Bluetooth の接続など、無線まわりの状態（クイック設定のウィジェット用）。</summary>
internal static class RadioControl
{
    private static DateTime _btAt = DateTime.MinValue;
    private static bool _btValue, _btBusy;

    public static async Task<(bool hasRadio, bool isOn)> GetBluetoothStateAsync()
    {
        try
        {
            var radios = await WR.Radio.GetRadiosAsync();
            var bt = radios.FirstOrDefault(r => r.Kind == WR.RadioKind.Bluetooth);
            return bt != null ? (true, bt.State == WR.RadioState.On) : (false, false);
        }
        catch { return (false, false); }
    }

    public static async Task<bool> SetBluetoothAsync(bool on)
    {
        try
        {
            var radios = await WR.Radio.GetRadiosAsync();
            bool ok = false;
            foreach (var r in radios.Where(r => r.Kind == WR.RadioKind.Bluetooth))
            {
                var res = await r.SetStateAsync(on ? WR.RadioState.On : WR.RadioState.Off);
                if (res == WR.RadioAccessStatus.Allowed) ok = true;
            }
            _btAt = DateTime.MinValue;
            return ok;
        }
        catch (Exception ex) { Log.Error("set bluetooth", ex); return false; }
    }

    public static async Task<bool> SetAllRadiosAsync(bool on)
    {
        try
        {
            var radios = await WR.Radio.GetRadiosAsync();
            bool ok = false;
            foreach (var r in radios)
            {
                var res = await r.SetStateAsync(on ? WR.RadioState.On : WR.RadioState.Off);
                if (res == WR.RadioAccessStatus.Allowed) ok = true;
            }
            _btAt = DateTime.MinValue;
            return ok;
        }
        catch (Exception ex) { Log.Error("set all radios", ex); return false; }
    }

    public static async Task<List<BtDeviceInfo>> GetBluetoothDevicesAsync()
    {
        var list = new List<BtDeviceInfo>();
        try
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var selector in new[]
            {
                BT.BluetoothDevice.GetDeviceSelectorFromPairingState(true),
                BT.BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            })
            {
                var devs = await DE.DeviceInformation.FindAllAsync(selector);
                foreach (var d in devs)
                {
                    if (string.IsNullOrWhiteSpace(d.Name) || !seen.Add(d.Name)) continue;
                    bool conn = false;
                    try
                    {
                        if (d.Id.Contains("BluetoothLE", StringComparison.OrdinalIgnoreCase))
                        {
                            using var le = await BT.BluetoothLEDevice.FromIdAsync(d.Id);
                            conn = le?.ConnectionStatus == BT.BluetoothConnectionStatus.Connected;
                        }
                        else
                        {
                            using var cl = await BT.BluetoothDevice.FromIdAsync(d.Id);
                            conn = cl?.ConnectionStatus == BT.BluetoothConnectionStatus.Connected;
                        }
                    }
                    catch { }
                    list.Add(new BtDeviceInfo(d.Id, d.Name, conn));
                }
            }
        }
        catch (Exception ex) { Log.Error("bluetooth devices", ex); }
        return list.OrderByDescending(x => x.Connected).ThenBy(x => x.Name).ToList();
    }

    private static readonly Dictionary<string, MA.AudioPlaybackConnection> _btAudioConns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Bluetooth オーディオ機器をその場で接続/切断する（Windows 標準の AudioPlaybackConnection API 使用、追加ライブラリ不要）。
    /// 非オーディオ機器等で扱えない場合は false を返す。
    /// </summary>
    public static async Task<bool> ToggleBluetoothAudioAsync(string deviceId, bool connect)
    {
        try
        {
            if (!connect)
            {
                if (_btAudioConns.Remove(deviceId, out var existing))
                {
                    existing.Dispose();
                    _btAt = DateTime.MinValue;
                    return true;
                }
                return false;
            }
            if (_btAudioConns.TryGetValue(deviceId, out var held))
            {
                if (held.State == MA.AudioPlaybackConnectionState.Opened) return true;
                _btAudioConns.Remove(deviceId);
                held.Dispose();
            }
            var conn = MA.AudioPlaybackConnection.TryCreateFromId(deviceId);
            if (conn == null) return false;
            await conn.StartAsync();
            var res = await conn.OpenAsync();
            if (res.Status == MA.AudioPlaybackConnectionOpenResultStatus.Success)
            {
                _btAudioConns[deviceId] = conn;
                _btAt = DateTime.MinValue;
                return true;
            }
            conn.Dispose();
            return false;
        }
        catch (Exception ex)
        {
            Log.Error("bluetooth audio toggle", ex);
            return false;
        }
    }

    /// <summary>機内モード（無線がひとつ以上あり、すべてオフ）。Windows は機内モードを無線のオフとして扱うので、そこから判断する。</summary>
    public static async Task<bool> AirplaneAsync()
    {
        try
        {
            var radios = await WR.Radio.GetRadiosAsync();
            return radios.Count > 0 && radios.All(r => r.State != WR.RadioState.On);
        }
        catch { return false; }
    }

    /// <summary>Bluetooth がオンで、つながっている機器がある。機器の列挙は重いので、5 秒に 1 回だけ調べ直す（それまでは前の結果を返す）。</summary>
    public static async Task<bool> BluetoothConnectedAsync()
    {
        if (DateTime.UtcNow - _btAt < TimeSpan.FromSeconds(5) || _btBusy) return _btValue;
        _btBusy = true;
        try
        {
            var radios = await WR.Radio.GetRadiosAsync();
            bool on = radios.Any(r => r.Kind == WR.RadioKind.Bluetooth && r.State == WR.RadioState.On);
            bool any = false;
            if (on)
            {
                var classic = await DE.DeviceInformation.FindAllAsync(BT.BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BT.BluetoothConnectionStatus.Connected));
                any = classic.Count > 0;
                if (!any)
                {
                    var le = await DE.DeviceInformation.FindAllAsync(BT.BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BT.BluetoothConnectionStatus.Connected));
                    any = le.Count > 0;
                }
            }
            _btValue = any;
        }
        catch (Exception ex) { Log.Error("bluetooth status", ex); _btValue = false; }
        finally { _btAt = DateTime.UtcNow; _btBusy = false; }
        return _btValue;
    }
}
