using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BlueForge.Models;
using Microsoft.Win32;

namespace BlueForge.Services
{
    public sealed class OperationResult
    {
        public bool Success { get; set; }
        public string MessageKey { get; set; }
        public string Detail { get; set; }
        public bool IsBleSleepNotice { get; set; }

        public OperationResult(bool success, string messageKey, string detail = null, bool isBleSleepNotice = false)
        {
            Success = success;
            MessageKey = messageKey ?? string.Empty;
            Detail = detail ?? string.Empty;
            IsBleSleepNotice = isBleSleepNotice;
        }
    }

    public sealed class ScanResult
    {
        public List<BluetoothDeviceInfo> Devices { get; set; }
        public bool BluetoothServiceRunning { get; set; }
        public bool HasBluetoothRadio { get; set; }
        public int RadioCount { get; set; }

        public ScanResult()
        {
            Devices = new List<BluetoothDeviceInfo>();
        }
    }

    public sealed class BluetoothService
    {
        private const string BthDevicesRegPath = @"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices";
        private static readonly Regex MacInIdRegex = new Regex(
            @"(?:DEV_|BLUETOOTHDEVICE_)([0-9A-Fa-f]{12})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private sealed class PnpNodeInfo
        {
            public string InstanceId;
            public string Enumerator;
            public string Mac;
            public string FriendlyName;
            public string DeviceDesc;
            public string ContainerId;
            public int? BatteryPercent;
            public bool? IsConnected;
            public bool IsPrimaryDevNode;
        }

        public ScanResult ScanDevices(AppConfig config, HashSet<string> pendingRestartMacs)
        {
            config.EnsureInitialized();
            var result = new ScanResult();
            var map = new Dictionary<string, BluetoothDeviceInfo>(StringComparer.OrdinalIgnoreCase);
            var containerToMac = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var pnpNodes = new List<PnpNodeInfo>();

            // 1. Check Bluetooth service status (never throws if absent)
            result.BluetoothServiceRunning = IsBluetoothServiceRunning();

            // 2. Check all available local Bluetooth radios (handles 0, 1, or dual-adapter PCs)
            var radios = GetLocalRadioHandles();
            result.RadioCount = radios.Count;
            result.HasBluetoothRadio = radios.Count > 0;

            try
            {
                // 3. Registry source (64-bit view, works across all vendors & even when radio sleeps)
                ScanRegistry(map, containerToMac);

                // 4. Win32 BluetoothAPIs source across every local radio
                ScanWin32Devices(radios, map);

                // 5. PnP SetupAPI source across Classic + BLE enumerators
                ScanPnpEnumerator("BTHENUM", pnpNodes);
                ScanPnpEnumerator("BTHLE", pnpNodes);
                ScanPnpEnumerator("BTHLEDevice", pnpNodes);

                // First pass: map ContainerIds to MACs (handles Intel/Realtek/Qualcomm/MediaTek differences)
                foreach (var node in pnpNodes)
                {
                    if (!string.IsNullOrEmpty(node.Mac) && !string.IsNullOrEmpty(node.ContainerId))
                    {
                        if (!containerToMac.ContainsKey(node.ContainerId))
                            containerToMac[node.ContainerId] = node.Mac;
                    }
                }

                // Second pass: resolve MAC via ContainerId for child nodes without MAC in InstanceId, then merge
                var connectedByMac = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var node in pnpNodes)
                {
                    string mac = node.Mac;
                    if (string.IsNullOrEmpty(mac) && !string.IsNullOrEmpty(node.ContainerId))
                        containerToMac.TryGetValue(node.ContainerId, out mac);

                    if (string.IsNullOrEmpty(mac))
                        continue;

                    BluetoothDeviceInfo dev = GetOrCreate(map, mac);
                    if (node.Enumerator.StartsWith("BTHLE", StringComparison.OrdinalIgnoreCase))
                        dev.Protocol = "BLE";
                    else if (string.IsNullOrEmpty(dev.Protocol) || dev.Protocol == "Unknown")
                        dev.Protocol = "Classic";

                    if (!string.IsNullOrEmpty(node.ContainerId) && string.IsNullOrEmpty(dev.ContainerId))
                        dev.ContainerId = node.ContainerId;

                    if (node.IsPrimaryDevNode && !dev.PnpInstanceIds.Contains(node.InstanceId))
                        dev.PnpInstanceIds.Add(node.InstanceId);

                    if (node.BatteryPercent.HasValue && node.BatteryPercent.Value >= 0 && node.BatteryPercent.Value <= 100)
                    {
                        if (!dev.BatteryPercent.HasValue)
                            dev.BatteryPercent = node.BatteryPercent.Value;
                    }

                    if (node.IsConnected == true)
                        connectedByMac.Add(mac);

                    // Prefer primary PnP DEVPKEY_Device_FriendlyName (matches Windows 10/11 Settings & Quick Settings,
                    // and preserves custom BLE renames even when BTHPORT\Name is refreshed from firmware)
                    if (node.IsPrimaryDevNode && !string.IsNullOrWhiteSpace(node.FriendlyName))
                    {
                        string pnpName = node.FriendlyName.Trim();
                        if (!IsGenericDriverName(pnpName))
                            dev.CurrentName = pnpName;
                    }
                }

                // Finalize status, category, and saved config overlay
                foreach (var dev in map.Values)
                {
                    if (string.IsNullOrEmpty(dev.RegistrySubKeyName))
                        dev.RegistrySubKeyName = dev.MacAddress.ToLowerInvariant();

                    bool isConn = connectedByMac.Contains(dev.MacAddress)
                                  || dev.Status == DeviceConnectionStatus.Connected;

                    if (isConn)
                        dev.Status = DeviceConnectionStatus.Connected;
                    else if (!dev.HasRegistryName && string.IsNullOrWhiteSpace(dev.CurrentName) && !dev.IsRemembered)
                        dev.Status = DeviceConnectionStatus.Ghost;
                    else
                        dev.Status = DeviceConnectionStatus.Paired;

                    dev.DetectedCategory = DetectCategory(dev.ClassOfDevice, dev.CurrentName, dev.Protocol);

                    SavedDeviceRecord saved;
                    if (config.Devices.TryGetValue(dev.MacAddress, out saved) && saved != null)
                    {
                        dev.OriginalName = saved.OriginalName ?? string.Empty;
                        dev.CustomName = saved.CustomName ?? string.Empty;
                        dev.Note = saved.Note ?? string.Empty;
                        DeviceCategory parsed;
                        if (Enum.TryParse(saved.Category, true, out parsed))
                            dev.UserCategory = parsed;

                        if (!string.IsNullOrWhiteSpace(saved.Brand) &&
                            !string.Equals(saved.Brand, "Auto", StringComparison.OrdinalIgnoreCase))
                        {
                            DeviceBrand parsedBrand;
                            if (Enum.TryParse(saved.Brand, true, out parsedBrand))
                                dev.UserBrand = parsedBrand;
                        }
                        else
                        {
                            dev.UserBrand = null;
                        }
                    }
                    dev.DetectedBrand = DetectBrand(dev.OriginalName, dev.CurrentName);

                    if (pendingRestartMacs != null && pendingRestartMacs.Contains(dev.MacAddress))
                        dev.HasPendingRestart = true;
                }
            }
            finally
            {
                foreach (var h in radios)
                {
                    if (h != IntPtr.Zero)
                        NativeBluetooth.CloseHandle(h);
                }
            }

            result.Devices = map.Values
                .OrderBy(d => d.Status == DeviceConnectionStatus.Connected ? 0 : d.Status == DeviceConnectionStatus.Paired ? 1 : 2)
                .ThenBy(d => string.IsNullOrEmpty(d.CurrentName) ? 1 : 0)
                .ThenBy(d => d.CurrentName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(d => d.MacAddress, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return result;
        }

        public bool SaveDeviceChanges(
            BluetoothDeviceInfo device,
            string newName,
            DeviceCategory userCategory,
            DeviceBrand? userBrand,
            string note,
            AppConfig config,
            HashSet<string> pendingRestartMacs,
            out bool nameChanged)
        {
            nameChanged = false;
            if (device == null) return false;
            config.EnsureInitialized();

            string trimmedName = (newName ?? string.Empty).Trim();
            string trimmedNote = (note ?? string.Empty).Trim();

            SavedDeviceRecord record;
            if (!config.Devices.TryGetValue(device.MacAddress, out record) || record == null)
            {
                record = new SavedDeviceRecord();
                config.Devices[device.MacAddress] = record;
            }

            if (!IsBleDevice(device) &&
                !string.IsNullOrEmpty(trimmedName) &&
                !string.Equals(trimmedName, device.CurrentName, StringComparison.Ordinal))
            {
                // Backup original name on the very first rename
                if (string.IsNullOrEmpty(record.OriginalName) && !string.IsNullOrEmpty(device.CurrentName))
                    record.OriginalName = device.CurrentName;

                WriteRegistryName(device, trimmedName, false);
                TryUpdateWin32DeviceRecord(device.MacAddress, trimmedName);
                TryUpdatePnpFriendlyName(device, trimmedName);

                record.CustomName = trimmedName;
                device.OriginalName = record.OriginalName ?? string.Empty;
                device.CustomName = trimmedName;
                device.CurrentName = trimmedName;
                device.HasRegistryName = true;
                if (device.Status == DeviceConnectionStatus.Ghost)
                    device.Status = DeviceConnectionStatus.Paired;

                device.HasPendingRestart = true;
                if (pendingRestartMacs != null)
                    pendingRestartMacs.Add(device.MacAddress);
                nameChanged = true;
            }

            record.Note = trimmedNote;
            record.Category = userCategory.ToString();
            record.Brand = userBrand.HasValue ? userBrand.Value.ToString() : string.Empty;
            record.UpdatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

            device.Note = trimmedNote;
            device.UserCategory = userCategory;
            device.UserBrand = userBrand;
            device.DetectedCategory = DetectCategory(device.ClassOfDevice, device.CurrentName, device.Protocol);
            device.DetectedBrand = DetectBrand(device.OriginalName, device.CurrentName);
            return true;
        }

        public bool RestoreOriginalName(
            BluetoothDeviceInfo device,
            AppConfig config,
            HashSet<string> pendingRestartMacs)
        {
            if (device == null || IsBleDevice(device) || string.IsNullOrEmpty(device.OriginalName))
                return false;

            string original = device.OriginalName;
            WriteRegistryName(device, original, true);
            TryUpdateWin32DeviceRecord(device.MacAddress, original);
            TryUpdatePnpFriendlyName(device, original);

            SavedDeviceRecord record;
            if (config.Devices.TryGetValue(device.MacAddress, out record) && record != null)
            {
                record.CustomName = string.Empty;
                record.UpdatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            }

            device.CurrentName = original;
            device.CustomName = string.Empty;
            device.HasRegistryName = true;
            device.HasPendingRestart = true;
            if (pendingRestartMacs != null)
                pendingRestartMacs.Add(device.MacAddress);
            return true;
        }

        public int RestoreAllOriginalNames(
            IEnumerable<BluetoothDeviceInfo> devices,
            AppConfig config,
            HashSet<string> pendingRestartMacs)
        {
            int count = 0;
            foreach (var d in devices)
            {
                if (d.IsRenamed && RestoreOriginalName(d, config, pendingRestartMacs))
                    count++;
            }
            return count;
        }

        public int ReapplySavedNames(
            IEnumerable<BluetoothDeviceInfo> devices,
            AppConfig config,
            HashSet<string> pendingRestartMacs)
        {
            int count = 0;
            foreach (var d in devices)
            {
                if (IsBleDevice(d))
                    continue;
                SavedDeviceRecord saved;
                if (!config.Devices.TryGetValue(d.MacAddress, out saved) || saved == null)
                    continue;
                if (string.IsNullOrWhiteSpace(saved.CustomName))
                    continue;
                if (string.Equals(d.CurrentName, saved.CustomName, StringComparison.Ordinal))
                    continue;

                WriteRegistryName(d, saved.CustomName, false);
                TryUpdateWin32DeviceRecord(d.MacAddress, saved.CustomName);
                TryUpdatePnpFriendlyName(d, saved.CustomName);
                d.CurrentName = saved.CustomName;
                d.CustomName = saved.CustomName;
                d.HasRegistryName = true;
                d.HasPendingRestart = true;
                if (pendingRestartMacs != null)
                    pendingRestartMacs.Add(d.MacAddress);
                count++;
            }
            return count;
        }

        public int ApplyImportedBundle(
            ExportBundle bundle,
            IEnumerable<BluetoothDeviceInfo> currentDevices,
            AppConfig config,
            HashSet<string> pendingRestartMacs,
            out int totalImported,
            out int matchedOnThisPc,
            out int savedForLater)
        {
            config.EnsureInitialized();
            totalImported = 0;
            matchedOnThisPc = 0;
            savedForLater = 0;
            int renamedCount = 0;

            var byMac = currentDevices.ToDictionary(d => d.MacAddress, StringComparer.OrdinalIgnoreCase);

            foreach (var kv in bundle.Devices)
            {
                string mac = NormalizeMac(kv.Key);
                if (string.IsNullOrEmpty(mac) || kv.Value == null)
                    continue;

                totalImported++;
                var src = kv.Value;

                SavedDeviceRecord dst;
                if (!config.Devices.TryGetValue(mac, out dst) || dst == null)
                {
                    dst = new SavedDeviceRecord();
                    config.Devices[mac] = dst;
                }

                if (!string.IsNullOrEmpty(src.Note))
                    dst.Note = src.Note;
                if (!string.IsNullOrEmpty(src.Category))
                    dst.Category = src.Category;
                if (!string.IsNullOrEmpty(src.Brand))
                    dst.Brand = src.Brand;
                if (!string.IsNullOrEmpty(src.CustomName))
                    dst.CustomName = src.CustomName;
                if (string.IsNullOrEmpty(dst.OriginalName) && !string.IsNullOrEmpty(src.OriginalName))
                    dst.OriginalName = src.OriginalName;
                dst.UpdatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");

                BluetoothDeviceInfo dev;
                if (byMac.TryGetValue(mac, out dev))
                {
                    matchedOnThisPc++;
                    dev.Note = dst.Note ?? string.Empty;
                    DeviceCategory parsedCat;
                    if (Enum.TryParse(dst.Category, true, out parsedCat))
                        dev.UserCategory = parsedCat;

                    if (!string.IsNullOrWhiteSpace(dst.Brand) &&
                        !string.Equals(dst.Brand, "Auto", StringComparison.OrdinalIgnoreCase))
                    {
                        DeviceBrand parsedBrand;
                        if (Enum.TryParse(dst.Brand, true, out parsedBrand))
                            dev.UserBrand = parsedBrand;
                    }
                    dev.DetectedBrand = DetectBrand(dev.OriginalName, dev.CurrentName);

                    if (!IsBleDevice(dev) &&
                        !string.IsNullOrEmpty(dst.CustomName) &&
                        !string.Equals(dev.CurrentName, dst.CustomName, StringComparison.Ordinal))
                    {
                        if (string.IsNullOrEmpty(dst.OriginalName) && !string.IsNullOrEmpty(dev.CurrentName))
                            dst.OriginalName = dev.CurrentName;

                        WriteRegistryName(dev, dst.CustomName, false);
                        TryUpdateWin32DeviceRecord(mac, dst.CustomName);
                        TryUpdatePnpFriendlyName(dev, dst.CustomName);
                        dev.OriginalName = dst.OriginalName ?? string.Empty;
                        dev.CustomName = dst.CustomName;
                        dev.CurrentName = dst.CustomName;
                        dev.HasRegistryName = true;
                        dev.HasPendingRestart = true;
                        if (pendingRestartMacs != null)
                            pendingRestartMacs.Add(mac);
                        renamedCount++;
                    }
                }
                else
                {
                    savedForLater++;
                }
            }

            return renamedCount;
        }

        public Task<OperationResult> ApplyChangesRestartBluetoothAsync(
            IEnumerable<BluetoothDeviceInfo> allDevices = null,
            HashSet<string> pendingMacs = null,
            AppConfig config = null)
        {
            // Snapshot pending targets on calling thread before background restart
            var pendingTargets = new List<Tuple<BluetoothDeviceInfo, string, bool>>();
            if (allDevices != null && pendingMacs != null && pendingMacs.Count > 0)
            {
                foreach (var d in allDevices)
                {
                    if (!pendingMacs.Contains(d.MacAddress))
                        continue;

                    string targetName = d.CurrentName;
                    bool isRestore = false;

                    if (config != null && config.Devices != null)
                    {
                        SavedDeviceRecord rec;
                        if (config.Devices.TryGetValue(d.MacAddress, out rec) && rec != null)
                        {
                            if (!string.IsNullOrWhiteSpace(rec.CustomName))
                            {
                                targetName = rec.CustomName.Trim();
                                isRestore = false;
                            }
                            else if (!string.IsNullOrWhiteSpace(rec.OriginalName))
                            {
                                targetName = rec.OriginalName.Trim();
                                isRestore = true;
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(targetName))
                        pendingTargets.Add(Tuple.Create(d, targetName, isRestore));
                }
            }

            return Task.Run(() =>
            {
                ServiceController bth = null;
                try
                {
                    bth = ServiceController.GetServices()
                        .FirstOrDefault(s => string.Equals(s.ServiceName, "bthserv", StringComparison.OrdinalIgnoreCase));

                    if (bth == null)
                        return new OperationResult(false, "MsgBthServiceMissing");

                    if (bth.StartType == ServiceStartMode.Disabled)
                        return new OperationResult(false, "MsgBthServiceDisabled");

                    // Dynamically capture whichever dependent services are running on THIS Windows installation
                    var stoppedDependents = new List<string>();
                    foreach (var dep in bth.DependentServices)
                    {
                        try
                        {
                            dep.Refresh();
                            if (dep.Status == ServiceControllerStatus.Running && dep.CanStop)
                            {
                                string depName = dep.ServiceName;
                                dep.Stop();
                                dep.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                                stoppedDependents.Add(depName);
                            }
                        }
                        catch
                        {
                            // Continue gracefully; some vendor services cannot be stopped directly
                        }
                        finally
                        {
                            dep.Dispose();
                        }
                    }

                    bth.Refresh();
                    if (bth.Status == ServiceControllerStatus.Running || bth.Status == ServiceControllerStatus.StartPending)
                    {
                        bth.Stop();
                        bth.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(12));
                    }

                    // Re-write FriendlyName, Name, and LEName WHILE bthserv is stopped so stale kernel flush cannot overwrite them
                    foreach (var t in pendingTargets)
                    {
                        try
                        {
                            WriteRegistryName(t.Item1, t.Item2, t.Item3);
                        }
                        catch
                        {
                        }
                    }

                    Thread.Sleep(400);
                    bth.Start();
                    bth.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(12));

                    // Restart the exact dependent services we stopped
                    foreach (var depName in stoppedDependents)
                    {
                        try
                        {
                            using (var dep = new ServiceController(depName))
                            {
                                dep.Refresh();
                                if (dep.Status == ServiceControllerStatus.Stopped)
                                {
                                    dep.Start();
                                    dep.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8));
                                }
                            }
                        }
                        catch
                        {
                        }
                    }

                    // Sync Win32 kernel cache & PnP DEVPKEY_Device_FriendlyName after bthserv restarts
                    foreach (var t in pendingTargets)
                    {
                        TryUpdateWin32DeviceRecord(t.Item1.MacAddress, t.Item2);
                        TryUpdatePnpFriendlyName(t.Item1, t.Item2);
                    }

                    // Re-enumerate PnP tree so Windows 11 Quick Settings refreshes device names immediately
                    uint root;
                    if (NativeBluetooth.CM_Locate_DevNodeW(out root, null, 0) == 0)
                        NativeBluetooth.CM_Reenumerate_DevNode(root, NativeBluetooth.CM_REENUMERATE_NORMAL);

                    Thread.Sleep(500);
                    return new OperationResult(true, "MsgRestartSuccess");
                }
                catch (Exception ex)
                {
                    return new OperationResult(false, "MsgRestartFailed", ex.Message);
                }
                finally
                {
                    if (bth != null)
                        bth.Dispose();
                }
            });
        }

        public Task<OperationResult> SetDeviceConnectionAsync(BluetoothDeviceInfo device, bool connect)
        {
            return Task.Run(() =>
            {
                if (device == null)
                    return new OperationResult(false, "MsgOperationFailed");

                if (string.Equals(device.Protocol, "BLE", StringComparison.OrdinalIgnoreCase))
                {
                    if (connect)
                    {
                        return new OperationResult(false, "MsgBleConnectNotice", null, true);
                    }
                    // Attempt Win32 service disable if any installed Classic/dual-mode services exist
                    bool anyChanged = TryToggleClassicServices(device, false);
                    if (anyChanged)
                        return new OperationResult(true, "MsgDisconnectSent");
                    return new OperationResult(false, "MsgBleDisconnectNotice", null, true);
                }

                bool ok = TryToggleClassicServices(device, connect);
                if (ok)
                    return new OperationResult(true, connect ? "MsgConnectSent" : "MsgDisconnectSent");

                return new OperationResult(false, connect ? "MsgConnectFailed" : "MsgDisconnectFailed");
            });
        }

        public Task<OperationResult> RemoveDeviceAsync(BluetoothDeviceInfo device)
        {
            return Task.Run(() =>
            {
                if (device == null)
                    return new OperationResult(false, "MsgOperationFailed");

                uint win32Err = 0;
                ulong addr;
                if (TryParseMacUlong(device.MacAddress, out addr))
                {
                    win32Err = NativeBluetooth.BluetoothRemoveDevice(ref addr);
                }

                bool regDeleted = false;
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (var devicesKey = baseKey.OpenSubKey(BthDevicesRegPath, true))
                    {
                        if (devicesKey != null)
                        {
                            string sub = string.IsNullOrEmpty(device.RegistrySubKeyName)
                                ? device.MacAddress.ToLowerInvariant()
                                : device.RegistrySubKeyName;
                            if (devicesKey.GetSubKeyNames().Any(n => string.Equals(n, sub, StringComparison.OrdinalIgnoreCase)))
                            {
                                string exact = devicesKey.GetSubKeyNames().First(n => string.Equals(n, sub, StringComparison.OrdinalIgnoreCase));
                                devicesKey.DeleteSubKeyTree(exact, false);
                                regDeleted = true;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (win32Err != NativeBluetooth.ERROR_SUCCESS)
                        return new OperationResult(false, "MsgRemoveFailed", ex.Message);
                }

                if (win32Err == NativeBluetooth.ERROR_SUCCESS || regDeleted)
                    return new OperationResult(true, "MsgRemoveSuccess");

                return new OperationResult(false, "MsgRemoveFailed", "Win32 error " + win32Err);
            });
        }

        public int CleanGhostEntries(IEnumerable<BluetoothDeviceInfo> ghostDevices, out string error)
        {
            error = null;
            int removed = 0;
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var devicesKey = baseKey.OpenSubKey(BthDevicesRegPath, true))
                {
                    if (devicesKey == null)
                        return 0;

                    var existing = devicesKey.GetSubKeyNames();
                    foreach (var d in ghostDevices)
                    {
                        if (d.Status != DeviceConnectionStatus.Ghost || d.HasRegistryName)
                            continue;

                        string target = string.IsNullOrEmpty(d.RegistrySubKeyName)
                            ? d.MacAddress.ToLowerInvariant()
                            : d.RegistrySubKeyName;

                        string exact = existing.FirstOrDefault(n => string.Equals(n, target, StringComparison.OrdinalIgnoreCase));
                        if (exact != null)
                        {
                            devicesKey.DeleteSubKeyTree(exact, false);
                            removed++;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            return removed;
        }

        // --- Private helpers ---

        private static bool IsBleDevice(BluetoothDeviceInfo device)
        {
            return device != null && string.Equals(device.Protocol, "BLE", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBluetoothServiceRunning()
        {
            try
            {
                var svc = ServiceController.GetServices()
                    .FirstOrDefault(s => string.Equals(s.ServiceName, "bthserv", StringComparison.OrdinalIgnoreCase));
                if (svc == null) return false;
                using (svc)
                {
                    return svc.Status == ServiceControllerStatus.Running;
                }
            }
            catch
            {
                return false;
            }
        }

        private static List<IntPtr> GetLocalRadioHandles()
        {
            var handles = new List<IntPtr>();
            try
            {
                var p = new NativeBluetooth.BLUETOOTH_FIND_RADIO_PARAMS
                {
                    dwSize = (uint)Marshal.SizeOf(typeof(NativeBluetooth.BLUETOOTH_FIND_RADIO_PARAMS))
                };
                IntPtr hRadio;
                IntPtr hFind = NativeBluetooth.BluetoothFindFirstRadio(ref p, out hRadio);
                if (hFind == IntPtr.Zero)
                    return handles;

                try
                {
                    if (hRadio != IntPtr.Zero)
                        handles.Add(hRadio);

                    while (NativeBluetooth.BluetoothFindNextRadio(hFind, out hRadio))
                    {
                        if (hRadio != IntPtr.Zero)
                            handles.Add(hRadio);
                    }
                }
                finally
                {
                    NativeBluetooth.BluetoothFindRadioClose(hFind);
                }
            }
            catch
            {
            }
            return handles;
        }

        private static void ScanRegistry(
            Dictionary<string, BluetoothDeviceInfo> map,
            Dictionary<string, string> containerToMac)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var root = baseKey.OpenSubKey(BthDevicesRegPath, false))
                {
                    if (root == null) return;

                    foreach (var subName in root.GetSubKeyNames())
                    {
                        string mac = NormalizeMac(subName);
                        if (mac.Length != 12)
                            continue;

                        using (var sub = root.OpenSubKey(subName, false))
                        {
                            if (sub == null) continue;

                            var dev = GetOrCreate(map, mac);
                            dev.HasRegistryEntry = true;
                            dev.RegistrySubKeyName = subName;

                            // Read effective name defensively: FriendlyName (user custom) -> Name -> LEName (BLE)
                            string friendlyName = ReadRegistryDeviceName(sub.GetValue("FriendlyName"));
                            string regName = ReadRegistryDeviceName(sub.GetValue("Name"));
                            string leName = ReadRegistryDeviceName(sub.GetValue("LEName"));

                            string effectiveName = !string.IsNullOrWhiteSpace(friendlyName)
                                ? friendlyName
                                : (!string.IsNullOrWhiteSpace(regName) ? regName : leName);

                            if (!string.IsNullOrWhiteSpace(effectiveName))
                            {
                                dev.CurrentName = effectiveName;
                                dev.HasRegistryName = true;
                            }

                            // Read COD defensively (int, uint, long, or byte[])
                            object rawCod = sub.GetValue("COD");
                            if (rawCod is int)
                                dev.ClassOfDevice = unchecked((uint)(int)rawCod);
                            else if (rawCod is long)
                                dev.ClassOfDevice = unchecked((uint)(long)rawCod);
                            else if (rawCod is byte[] && ((byte[])rawCod).Length >= 4)
                                dev.ClassOfDevice = BitConverter.ToUInt32((byte[])rawCod, 0);

                            // Detect BLE devices from LeContainerId / LeContainerIDSource
                            object leContainer = sub.GetValue("LeContainerId");
                            if (leContainer != null)
                            {
                                dev.Protocol = "BLE";
                                string cid = ParseGuidString(leContainer);
                                if (!string.IsNullOrEmpty(cid))
                                {
                                    dev.ContainerId = cid;
                                    if (!containerToMac.ContainsKey(cid))
                                        containerToMac[cid] = mac;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static void ScanWin32Devices(List<IntPtr> radios, Dictionary<string, BluetoothDeviceInfo> map)
        {
            var radioTargets = new List<IntPtr>(radios);
            if (radioTargets.Count == 0)
                radioTargets.Add(IntPtr.Zero);

            foreach (var hRadio in radioTargets)
            {
                try
                {
                    var sp = new NativeBluetooth.BLUETOOTH_DEVICE_SEARCH_PARAMS
                    {
                        dwSize = (uint)Marshal.SizeOf(typeof(NativeBluetooth.BLUETOOTH_DEVICE_SEARCH_PARAMS)),
                        fReturnAuthenticated = true,
                        fReturnRemembered = true,
                        fReturnUnknown = false,
                        fReturnConnected = true,
                        fIssueInquiry = false,
                        cTimeoutMultiplier = 0,
                        hRadio = hRadio
                    };

                    var info = new NativeBluetooth.BLUETOOTH_DEVICE_INFO
                    {
                        dwSize = (uint)Marshal.SizeOf(typeof(NativeBluetooth.BLUETOOTH_DEVICE_INFO))
                    };

                    IntPtr hFind = NativeBluetooth.BluetoothFindFirstDevice(ref sp, ref info);
                    if (hFind == IntPtr.Zero)
                        continue;

                    try
                    {
                        do
                        {
                            string mac = info.Address.ToString("X12", CultureInfo.InvariantCulture);
                            if (mac == "000000000000")
                                continue;

                            var dev = GetOrCreate(map, mac);
                            if (!string.IsNullOrWhiteSpace(info.szName) && string.IsNullOrWhiteSpace(dev.CurrentName))
                                dev.CurrentName = info.szName.Trim();
                            if (info.ulClassofDevice != 0 && dev.ClassOfDevice == 0)
                                dev.ClassOfDevice = info.ulClassofDevice;

                            dev.IsRemembered = dev.IsRemembered || info.fRemembered;
                            dev.IsAuthenticated = dev.IsAuthenticated || info.fAuthenticated;
                            if (info.fConnected)
                                dev.Status = DeviceConnectionStatus.Connected;

                            info = new NativeBluetooth.BLUETOOTH_DEVICE_INFO
                            {
                                dwSize = (uint)Marshal.SizeOf(typeof(NativeBluetooth.BLUETOOTH_DEVICE_INFO))
                            };
                        }
                        while (NativeBluetooth.BluetoothFindNextDevice(hFind, ref info));
                    }
                    finally
                    {
                        NativeBluetooth.BluetoothFindDeviceClose(hFind);
                    }
                }
                catch
                {
                }
            }
        }

        private static void ScanPnpEnumerator(string enumerator, List<PnpNodeInfo> output)
        {
            IntPtr hInfo = NativeBluetooth.SetupDiGetClassDevsW(
                IntPtr.Zero,
                enumerator,
                IntPtr.Zero,
                NativeBluetooth.DIGCF_ALLCLASSES);

            if (hInfo == IntPtr.Zero || hInfo == NativeBluetooth.INVALID_HANDLE_VALUE)
                return;

            try
            {
                var devInfo = new NativeBluetooth.SP_DEVINFO_DATA();
                devInfo.cbSize = (uint)Marshal.SizeOf(typeof(NativeBluetooth.SP_DEVINFO_DATA));

                uint idx = 0;
                while (NativeBluetooth.SetupDiEnumDeviceInfo(hInfo, idx, ref devInfo))
                {
                    idx++;
                    string instanceId = GetDeviceInstanceId(hInfo, ref devInfo);
                    if (string.IsNullOrEmpty(instanceId))
                        continue;

                    var node = new PnpNodeInfo
                    {
                        InstanceId = instanceId,
                        Enumerator = enumerator,
                        IsPrimaryDevNode = instanceId.StartsWith(enumerator + @"\DEV_", StringComparison.OrdinalIgnoreCase)
                    };

                    var m = MacInIdRegex.Match(instanceId);
                    if (m.Success)
                        node.Mac = m.Groups[1].Value.ToUpperInvariant();

                    if (string.IsNullOrEmpty(node.Mac))
                    {
                        string addrA = GetStringProperty(hInfo, ref devInfo, NativeBluetooth.DEVPKEY_Bluetooth_DeviceAddressA);
                        if (!string.IsNullOrEmpty(addrA))
                            node.Mac = NormalizeMac(addrA);
                    }
                    if (string.IsNullOrEmpty(node.Mac))
                    {
                        string addrB = GetStringProperty(hInfo, ref devInfo, NativeBluetooth.DEVPKEY_Bluetooth_DeviceAddressB);
                        if (!string.IsNullOrEmpty(addrB))
                            node.Mac = NormalizeMac(addrB);
                    }

                    node.FriendlyName = GetStringProperty(hInfo, ref devInfo, NativeBluetooth.DEVPKEY_Device_FriendlyName);
                    node.DeviceDesc = GetStringProperty(hInfo, ref devInfo, NativeBluetooth.DEVPKEY_Device_DeviceDesc);
                    node.ContainerId = GetGuidProperty(hInfo, ref devInfo, NativeBluetooth.DEVPKEY_Device_ContainerId);
                    node.BatteryPercent = GetByteProperty(hInfo, ref devInfo, NativeBluetooth.DEVPKEY_Bluetooth_Battery);
                    node.IsConnected = GetBoolProperty(hInfo, ref devInfo, NativeBluetooth.DEVPKEY_Device_IsConnected);

                    output.Add(node);
                }
            }
            catch
            {
            }
            finally
            {
                NativeBluetooth.SetupDiDestroyDeviceInfoList(hInfo);
            }
        }

        private static bool TryToggleClassicServices(BluetoothDeviceInfo device, bool enable)
        {
            ulong addr;
            if (!TryParseMacUlong(device.MacAddress, out addr))
                return false;

            var radios = GetLocalRadioHandles();
            if (radios.Count == 0)
                return false;

            uint flag = enable ? NativeBluetooth.BLUETOOTH_SERVICE_ENABLE : NativeBluetooth.BLUETOOTH_SERVICE_DISABLE;
            bool anySuccess = false;

            try
            {
                foreach (var hRadio in radios)
                {
                    var info = new NativeBluetooth.BLUETOOTH_DEVICE_INFO
                    {
                        dwSize = (uint)Marshal.SizeOf(typeof(NativeBluetooth.BLUETOOTH_DEVICE_INFO)),
                        Address = addr
                    };

                    NativeBluetooth.BluetoothGetDeviceInfo(hRadio, ref info);

                    // Enumerate installed services dynamically per device
                    uint count = 32;
                    var services = new Guid[count];
                    uint res = NativeBluetooth.BluetoothEnumerateInstalledServices(hRadio, ref info, ref count, services);

                    var targets = new List<Guid>();
                    if (res == NativeBluetooth.ERROR_SUCCESS && count > 0)
                    {
                        for (int i = 0; i < count; i++)
                            targets.Add(services[i]);
                    }
                    else
                    {
                        targets.Add(NativeBluetooth.AudioSinkServiceGuid);
                        targets.Add(NativeBluetooth.HandsfreeServiceGuid);
                        targets.Add(NativeBluetooth.HeadsetServiceGuid);
                        targets.Add(NativeBluetooth.HumanInterfaceDeviceServiceGuid);
                    }

                    foreach (var svcGuid in targets)
                    {
                        Guid g = svcGuid;
                        uint sr = NativeBluetooth.BluetoothSetServiceState(hRadio, ref info, ref g, flag);
                        if (sr == NativeBluetooth.ERROR_SUCCESS)
                            anySuccess = true;
                    }

                    if (anySuccess)
                        break;
                }
            }
            finally
            {
                foreach (var h in radios)
                {
                    if (h != IntPtr.Zero)
                        NativeBluetooth.CloseHandle(h);
                }
            }
            return anySuccess;
        }

        private static void WriteRegistryName(BluetoothDeviceInfo device, string newName, bool isRestore = false)
        {
            string subKey = string.IsNullOrEmpty(device.RegistrySubKeyName)
                ? device.MacAddress.ToLowerInvariant()
                : device.RegistrySubKeyName;

            using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var root = baseKey.OpenSubKey(BthDevicesRegPath, true))
            {
                if (root == null)
                    throw new InvalidOperationException("Cannot open Bluetooth Registry key.");

                string exactName = root.GetSubKeyNames()
                    .FirstOrDefault(n => string.Equals(n, subKey, StringComparison.OrdinalIgnoreCase))
                    ?? subKey;

                using (var devKey = root.CreateSubKey(exactName, RegistryKeyPermissionCheck.ReadWriteSubTree))
                {
                    if (devKey == null)
                        throw new UnauthorizedAccessException("Cannot open device Registry subkey for writing.");

                    byte[] utf8NullTerminated = Encoding.UTF8.GetBytes(newName + "\0");
                    devKey.SetValue("Name", utf8NullTerminated, RegistryValueKind.Binary);

                    // Windows 11 stores custom user names in FriendlyName (0x00 when unset)
                    if (isRestore)
                        devKey.SetValue("FriendlyName", new byte[] { 0x00 }, RegistryValueKind.Binary);
                    else
                        devKey.SetValue("FriendlyName", utf8NullTerminated, RegistryValueKind.Binary);

                    // On BLE peripherals, also update LEName if present so reconnect/restart doesn't revert to stale name
                    if (devKey.GetValue("LEName") != null)
                        devKey.SetValue("LEName", utf8NullTerminated, RegistryValueKind.Binary);
                }
            }
        }

        private static void TryUpdateWin32DeviceRecord(string macAddress, string newName)
        {
            try
            {
                ulong addr;
                if (!TryParseMacUlong(macAddress, out addr))
                    return;

                var info = new NativeBluetooth.BLUETOOTH_DEVICE_INFO
                {
                    dwSize = (uint)Marshal.SizeOf(typeof(NativeBluetooth.BLUETOOTH_DEVICE_INFO)),
                    Address = addr,
                    szName = newName ?? string.Empty
                };
                NativeBluetooth.BluetoothUpdateDeviceRecord(ref info);
            }
            catch
            {
            }
        }

        private static void TryUpdatePnpFriendlyName(BluetoothDeviceInfo device, string newName)
        {
            // Best-effort update on SetupAPI (both DEVPKEY_Device_FriendlyName and SPDRP_FRIENDLYNAME) + Enum keys
            byte[] unicodeBytes = Encoding.Unicode.GetBytes(newName + "\0");
            var keyFriendly = NativeBluetooth.DEVPKEY_Device_FriendlyName;
            foreach (var enumName in new[] { "BTHENUM", "BTHLE" })
            {
                try
                {
                    IntPtr hInfo = NativeBluetooth.SetupDiGetClassDevsW(
                        IntPtr.Zero,
                        enumName,
                        IntPtr.Zero,
                        NativeBluetooth.DIGCF_ALLCLASSES);
                    if (hInfo == IntPtr.Zero || hInfo == NativeBluetooth.INVALID_HANDLE_VALUE)
                        continue;

                    try
                    {
                        var devInfo = new NativeBluetooth.SP_DEVINFO_DATA();
                        devInfo.cbSize = (uint)Marshal.SizeOf(typeof(NativeBluetooth.SP_DEVINFO_DATA));
                        uint idx = 0;
                        while (NativeBluetooth.SetupDiEnumDeviceInfo(hInfo, idx, ref devInfo))
                        {
                            idx++;
                            string instanceId = GetDeviceInstanceId(hInfo, ref devInfo);
                            if (string.IsNullOrEmpty(instanceId))
                                continue;

                            if (instanceId.StartsWith(enumName + @"\DEV_" + device.MacAddress, StringComparison.OrdinalIgnoreCase))
                            {
                                NativeBluetooth.SetupDiSetDevicePropertyW(
                                    hInfo,
                                    ref devInfo,
                                    ref keyFriendly,
                                    NativeBluetooth.DEVPROP_TYPE_STRING,
                                    unicodeBytes,
                                    unicodeBytes.Length,
                                    0);

                                NativeBluetooth.SetupDiSetDeviceRegistryPropertyW(
                                    hInfo,
                                    ref devInfo,
                                    NativeBluetooth.SPDRP_FRIENDLYNAME,
                                    unicodeBytes,
                                    unicodeBytes.Length);
                            }
                        }
                    }
                    finally
                    {
                        NativeBluetooth.SetupDiDestroyDeviceInfoList(hInfo);
                    }
                }
                catch
                {
                }

                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (var enumKey = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + enumName + @"\DEV_" + device.MacAddress, false))
                    {
                        if (enumKey == null) continue;
                        foreach (var child in enumKey.GetSubKeyNames())
                        {
                            try
                            {
                                using (var childKey = enumKey.OpenSubKey(child, true))
                                {
                                    if (childKey != null)
                                        childKey.SetValue("FriendlyName", newName, RegistryValueKind.String);
                                }
                            }
                            catch
                            {
                            }
                        }
                    }
                }
                catch
                {
                }
            }
        }

        private static string GetDeviceInstanceId(IntPtr hInfo, ref NativeBluetooth.SP_DEVINFO_DATA devInfo)
        {
            var sb = new StringBuilder(512);
            int required;
            if (NativeBluetooth.SetupDiGetDeviceInstanceIdW(hInfo, ref devInfo, sb, sb.Capacity, out required))
                return sb.ToString();
            return string.Empty;
        }

        private static string GetStringProperty(IntPtr hInfo, ref NativeBluetooth.SP_DEVINFO_DATA devInfo, NativeBluetooth.DEVPROPKEY key)
        {
            uint propType;
            int required;
            var buf = new byte[512];
            if (NativeBluetooth.SetupDiGetDevicePropertyW(hInfo, ref devInfo, ref key, out propType, buf, buf.Length, out required, 0))
            {
                if (propType == NativeBluetooth.DEVPROP_TYPE_STRING && required >= 2)
                    return Encoding.Unicode.GetString(buf, 0, required).TrimEnd('\0');
            }
            else if (Marshal.GetLastWin32Error() == NativeBluetooth.ERROR_INSUFFICIENT_BUFFER && required > 0 && required < 4096)
            {
                buf = new byte[required];
                if (NativeBluetooth.SetupDiGetDevicePropertyW(hInfo, ref devInfo, ref key, out propType, buf, buf.Length, out required, 0))
                {
                    if (propType == NativeBluetooth.DEVPROP_TYPE_STRING && required >= 2)
                        return Encoding.Unicode.GetString(buf, 0, required).TrimEnd('\0');
                }
            }
            return string.Empty;
        }

        private static int? GetByteProperty(IntPtr hInfo, ref NativeBluetooth.SP_DEVINFO_DATA devInfo, NativeBluetooth.DEVPROPKEY key)
        {
            uint propType;
            int required;
            var buf = new byte[4];
            if (NativeBluetooth.SetupDiGetDevicePropertyW(hInfo, ref devInfo, ref key, out propType, buf, buf.Length, out required, 0))
            {
                if (propType == NativeBluetooth.DEVPROP_TYPE_BYTE && required >= 1)
                    return (int)buf[0];
            }
            return null;
        }

        private static bool? GetBoolProperty(IntPtr hInfo, ref NativeBluetooth.SP_DEVINFO_DATA devInfo, NativeBluetooth.DEVPROPKEY key)
        {
            uint propType;
            int required;
            var buf = new byte[4];
            if (NativeBluetooth.SetupDiGetDevicePropertyW(hInfo, ref devInfo, ref key, out propType, buf, buf.Length, out required, 0))
            {
                if (propType == NativeBluetooth.DEVPROP_TYPE_BOOLEAN && required >= 1)
                    return buf[0] != 0;
            }
            return null;
        }

        private static string GetGuidProperty(IntPtr hInfo, ref NativeBluetooth.SP_DEVINFO_DATA devInfo, NativeBluetooth.DEVPROPKEY key)
        {
            uint propType;
            int required;
            var buf = new byte[16];
            if (NativeBluetooth.SetupDiGetDevicePropertyW(hInfo, ref devInfo, ref key, out propType, buf, buf.Length, out required, 0))
            {
                if (propType == NativeBluetooth.DEVPROP_TYPE_GUID && required == 16)
                    return new Guid(buf).ToString("D").ToLowerInvariant();
            }
            return string.Empty;
        }

        private static string ReadRegistryDeviceName(object raw)
        {
            if (raw == null) return string.Empty;
            if (raw is byte[])
            {
                var bytes = (byte[])raw;
                if (bytes.Length == 0) return string.Empty;
                return Encoding.UTF8.GetString(bytes).TrimEnd('\0').Trim();
            }
            if (raw is string)
                return ((string)raw).TrimEnd('\0').Trim();
            return string.Empty;
        }

        private static string ParseGuidString(object raw)
        {
            if (raw is byte[] && ((byte[])raw).Length == 16)
                return new Guid((byte[])raw).ToString("D").ToLowerInvariant();
            if (raw is string)
            {
                Guid g;
                if (Guid.TryParse((string)raw, out g))
                    return g.ToString("D").ToLowerInvariant();
            }
            return string.Empty;
        }

        private static BluetoothDeviceInfo GetOrCreate(Dictionary<string, BluetoothDeviceInfo> map, string mac)
        {
            BluetoothDeviceInfo dev;
            if (!map.TryGetValue(mac, out dev))
            {
                dev = new BluetoothDeviceInfo { MacAddress = mac };
                map[mac] = dev;
            }
            return dev;
        }

        private static bool IsGenericDriverName(string name)
        {
            string n = name.ToLowerInvariant();
            return n == "bluetooth device"
                || n == "bluetooth le device"
                || n == "generic access profile"
                || n == "generic attribute profile"
                || n == "device information service"
                || n == "bluetooth le generic attribute service"
                || n.Contains("avrcp transport");
        }

        private static string NormalizeMac(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            var sb = new StringBuilder(12);
            foreach (char c in input)
            {
                if ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))
                    sb.Append(char.ToUpperInvariant(c));
            }
            return sb.Length == 12 ? sb.ToString() : string.Empty;
        }

        private static bool TryParseMacUlong(string mac, out ulong addr)
        {
            addr = 0;
            string norm = NormalizeMac(mac);
            if (norm.Length != 12) return false;
            return ulong.TryParse(norm, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out addr);
        }

        public static DeviceBrand DetectBrand(string originalName, string currentName)
        {
            // Always prefer original factory name so custom renames do not break brand recognition
            string source = !string.IsNullOrWhiteSpace(originalName) ? originalName : currentName;
            DeviceBrand b = MatchBrandKeyword(source);
            if (b != DeviceBrand.Unknown)
                return b;
            return MatchBrandKeyword(currentName);
        }

        private static DeviceBrand MatchBrandKeyword(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return DeviceBrand.Unknown;
            string n = raw.ToLowerInvariant();

            if (n.Contains("soundcore") || n.Contains("anker") || n.Contains("r50i") ||
                n.Contains("p30i") || n.Contains("p40i") || n.Contains("p20i") || n.Contains("a3959") ||
                n.Contains("life q") || n.Contains("life p") || n.Contains("liberty") ||
                n.Contains("space one") || n.Contains("space q") || n.Contains("space a40"))
                return DeviceBrand.Soundcore;

            if (n.Contains("airpods") || n.Contains("apple") || n.Contains("beats") ||
                n.Contains("powerbeats") || n.Contains("studio buds") ||
                n.Contains("magic mouse") || n.Contains("magic keyboard") || n.Contains("magic trackpad"))
                return DeviceBrand.Apple;

            if (n.Contains("sony") || n.Contains("wh-1000") || n.Contains("wf-1000") ||
                n.Contains("wh-ch") || n.Contains("wf-c") || n.Contains("linkbuds") ||
                n.Contains("ult wear") || n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("srs-"))
                return DeviceBrand.Sony;

            if (n.Contains("samsung") || n.Contains("galaxy buds") || n.Contains("galaxy watch") || n.Contains("galaxy "))
                return DeviceBrand.Samsung;

            if (n.Contains("jbl") || n.Contains("quantum ") || n.Contains("soundbar") && n.Contains("jbl") ||
                n.StartsWith("tune ") || n.StartsWith("flip ") || n.StartsWith("charge ") || n.StartsWith("pulse "))
                return DeviceBrand.JBL;

            if (n.Contains("bose") || n.Contains("quietcomfort") || n.Contains("soundlink") ||
                n.Contains("qc35") || n.Contains("qc45") || n.Contains("qc ultra"))
                return DeviceBrand.Bose;

            if (n.Contains("sennheiser") || n.Contains("momentum") || n.Contains("accentum") ||
                n.Contains("hd 450") || n.Contains("cx true") || n.Contains("cx plus"))
                return DeviceBrand.Sennheiser;

            if (n.Contains("logitech") || n.StartsWith("logi ") || n.Contains(" logi ") ||
                n.Contains("mx master") || n.Contains("mx anywhere") || n.Contains("mx keys") ||
                n.Contains("mx vertical") || n.Contains("pebble") || n.Contains("k380") ||
                n.Contains("k580") || n.Contains("g pro") || n.Contains("g304") ||
                n.Contains("g305") || n.Contains("g502") || n.Contains("g733"))
                return DeviceBrand.Logitech;

            if (n.Contains("ugreen") || n.Contains("hitune"))
                return DeviceBrand.UGREEN;

            if (n.Contains("xiaomi") || n.Contains("redmi") || n.Contains("poco") ||
                n.Contains("mi true") || n.Contains("mi buds"))
                return DeviceBrand.Xiaomi;

            return DeviceBrand.Unknown;
        }

        public static DeviceCategory DetectCategory(uint cod, string name, string protocol)
        {
            // 1. Standard Bluetooth SIG Class of Device bitmask
            uint major = (cod >> 8) & 0x1F;
            uint minor = (cod >> 2) & 0x3F;

            if (major == 0x04) // Audio/Video
            {
                if (minor == 0x05 || minor == 0x06) // Loudspeaker / Headphones
                    return minor == 0x05 ? DeviceCategory.Speaker : DeviceCategory.Headphones;
                if (minor == 0x01 || minor == 0x02 || minor == 0x04) // Headset / Hands-free / Microphone
                    return DeviceCategory.Headphones;
                if (minor == 0x0A) // HiFi Audio
                    return DeviceCategory.Speaker;
            }
            else if (major == 0x05) // Peripheral
            {
                uint sub = minor >> 4; // bits 7..6
                if (sub == 0x01) return DeviceCategory.Keyboard;
                if (sub == 0x02) return DeviceCategory.Mouse;
                uint low = minor & 0x0F;
                if (low == 0x01 || low == 0x02) return DeviceCategory.Gamepad;
            }
            else if (major == 0x02) // Phone
            {
                return DeviceCategory.Phone;
            }

            // 2. Cross-brand name heuristics (especially useful for BLE devices that omit COD)
            string n = (name ?? string.Empty).ToLowerInvariant();
            if (n.Contains("mouse") || n.Contains("mx master") || n.Contains("mx anywhere") ||
                n.Contains("nearlink") || n.Contains("superlight") || n.Contains("viper") ||
                n.Contains("deathadder") || n.Contains("chuột") || n.Contains("chuot"))
                return DeviceCategory.Mouse;

            if (n.Contains("keyboard") || n.Contains("keychron") || n.Contains("mx keys") ||
                n.Contains("rk") || n.Contains("bàn phím") || n.Contains("ban phim"))
                return DeviceCategory.Keyboard;

            if (n.Contains("headphone") || n.Contains("headset") || n.Contains("earbud") ||
                n.Contains("airpod") || n.Contains("buds") || n.Contains("pods") ||
                n.Contains("soundcore") || n.Contains("hitune") || n.Contains("wh-1000") ||
                n.Contains("wf-1000") || n.Contains("tai nghe"))
                return DeviceCategory.Headphones;

            if (n.Contains("speaker") || n.Contains("soundbar") || n.Contains("jbl ") ||
                n.Contains("marshall") || n.Contains("bose ") || n.Contains("loa"))
                return DeviceCategory.Speaker;

            if (n.Contains("controller") || n.Contains("gamepad") || n.Contains("xbox") ||
                n.Contains("dualsense") || n.Contains("dualshock") || n.Contains("pro controller") ||
                n.Contains("8bitdo"))
                return DeviceCategory.Gamepad;

            if (n.Contains("iphone") || n.Contains("galaxy") || n.Contains("pixel") ||
                n.Contains("redmi") || n.Contains("xiaomi") || n.Contains("oppo") ||
                n.Contains("phone") || n.Contains("điện thoại"))
                return DeviceCategory.Phone;

            return major == 0x04 ? DeviceCategory.Headphones : DeviceCategory.Other;
        }
    }
}
