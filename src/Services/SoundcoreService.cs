using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BlueForge.Models;
using Microsoft.Win32;

namespace BlueForge.Services
{
    public sealed class SoundcoreStateResult
    {
        public bool Success { get; set; }
        public SoundcoreAmbientMode? CurrentMode { get; set; }
        public bool IsA3959 { get; set; }
        public byte[] RawA3959SoundModes { get; set; }
        public string ErrorDetail { get; set; }
    }

    /// <summary>
    /// Native Winsock Bluetooth Classic RFCOMM implementation of the Anker Soundcore protocol.
    /// Protocol framing, commands, checksum, and A3959 layout verified against Oppzippy/OpenSCQ30.
    /// </summary>
    public sealed class SoundcoreService
    {
        private const int AF_BTH = 32;
        private const int SOCK_STREAM = 1;
        private const int BTHPROTO_RFCOMM = 3;
        private const int SOL_SOCKET = 0xFFFF;
        private const int SO_SNDTIMEO = 0x1005;
        private const int SO_RCVTIMEO = 0x1006;
        private const int SD_BOTH = 2;

        private const string VendorUuidPrefix = "0cf12d31-fac3-4553-bd80-d6832e7";
        private static readonly Guid StandardSppUuid = new Guid("00001101-0000-1000-8000-00805f9b34fb");

        private static readonly byte[] OutboundHeader = { 0x08, 0xEE, 0x00, 0x00, 0x00 };
        private static readonly byte[] InboundHeader = { 0x09, 0xFF, 0x00, 0x00, 0x01 };

        private static readonly object WsaLock = new object();
        private static bool _wsaStarted;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct SOCKADDR_BTH
        {
            public ushort addressFamily;
            public ulong btAddr;
            public Guid serviceClassId;
            public uint port;
        }

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int WSAStartup(ushort wVersionRequested, byte[] lpWSAData);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern IntPtr socket(int af, int type, int protocol);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int connect(IntPtr s, ref SOCKADDR_BTH name, int namelen);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int setsockopt(IntPtr s, int level, int optname, ref int optval, int optlen);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int send(IntPtr s, byte[] buf, int len, int flags);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int recv(IntPtr s, byte[] buf, int len, int flags);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int shutdown(IntPtr s, int how);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int closesocket(IntPtr s);

        [DllImport("ws2_32.dll")]
        private static extern int WSAGetLastError();

        private static readonly IntPtr INVALID_SOCKET = new IntPtr(-1);

        private sealed class InboundPacket
        {
            public byte Cmd0;
            public byte Cmd1;
            public byte[] Body;
        }

        public static byte[] BuildOutboundPacket(byte cmd0, byte cmd1, byte[] body)
        {
            byte[] payload = body ?? new byte[0];
            int totalLen = OutboundHeader.Length + 2 + 2 + payload.Length + 1;
            var pkt = new byte[totalLen];

            Buffer.BlockCopy(OutboundHeader, 0, pkt, 0, OutboundHeader.Length);
            pkt[5] = cmd0;
            pkt[6] = cmd1;
            pkt[7] = (byte)(totalLen & 0xFF);
            pkt[8] = (byte)((totalLen >> 8) & 0xFF);
            if (payload.Length > 0)
                Buffer.BlockCopy(payload, 0, pkt, 9, payload.Length);

            int sum = 0;
            for (int i = 0; i < totalLen - 1; i++)
                sum += pkt[i];
            pkt[totalLen - 1] = (byte)(sum & 0xFF);
            return pkt;
        }

        public static List<Guid> DiscoverSoundcoreUuids(string macAddress)
        {
            var result = new List<Guid>();
            string macLower = (macAddress ?? string.Empty).Replace(":", "").Replace("-", "").ToLowerInvariant();
            if (macLower.Length == 12)
            {
                try
                {
                    using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (var devKey = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\" + macLower, false))
                    {
                        if (devKey != null)
                        {
                            foreach (var childName in devKey.GetSubKeyNames())
                            {
                                if (!childName.StartsWith("ServicesFor", StringComparison.OrdinalIgnoreCase))
                                    continue;
                                using (var svcKey = devKey.OpenSubKey(childName, false))
                                {
                                    if (svcKey == null) continue;
                                    foreach (var guidName in svcKey.GetSubKeyNames())
                                    {
                                        Guid g;
                                        if (Guid.TryParse(guidName, out g))
                                        {
                                            string gs = g.ToString("D").ToLowerInvariant();
                                            if (gs.StartsWith(VendorUuidPrefix, StringComparison.OrdinalIgnoreCase) && !result.Contains(g))
                                                result.Add(g);
                                        }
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

            if (!result.Contains(StandardSppUuid))
                result.Add(StandardSppUuid);
            return result;
        }

        public Task<SoundcoreStateResult> ReadStateAsync(BluetoothDeviceInfo device, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var res = new SoundcoreStateResult();
                if (device == null)
                {
                    res.ErrorDetail = "No device";
                    return res;
                }

                string err;
                Guid connectedUuid;
                IntPtr sock = OpenSocket(device.MacAddress, out connectedUuid, out err);
                if (sock == INVALID_SOCKET)
                {
                    res.ErrorDetail = err;
                    return res;
                }

                try
                {
                    if (ct.IsCancellationRequested)
                    {
                        res.ErrorDetail = "Cancelled";
                        return res;
                    }

                    var state = ReadStateOnSocket(sock, device, connectedUuid);
                    return state;
                }
                finally
                {
                    CloseSocket(sock);
                }
            }, ct);
        }

        public Task<OperationResult> SetAmbientModeAsync(BluetoothDeviceInfo device, SoundcoreAmbientMode mode)
        {
            return Task.Run(() =>
            {
                if (device == null)
                    return new OperationResult(false, "MsgSoundcoreFailed", "No device");

                string err;
                Guid connectedUuid;
                IntPtr sock = OpenSocket(device.MacAddress, out connectedUuid, out err);
                if (sock == INVALID_SOCKET)
                    return new OperationResult(false, "MsgSoundcoreFailed", err);

                try
                {
                    // Query state first so we detect A3959 vs standard models & preserve other ANC sub-fields
                    var state = ReadStateOnSocket(sock, device, connectedUuid);
                    bool useA3959 = state.IsA3959 || IsLikelyA3959(device, connectedUuid);

                    if (useA3959)
                    {
                        byte[] body = state.RawA3959SoundModes != null && state.RawA3959SoundModes.Length == 7
                            ? (byte[])state.RawA3959SoundModes.Clone()
                            : new byte[] { (byte)mode, 0x55, (byte)mode, 0x00, 0x00, 0xFF, 0x01 };
                        body[0] = (byte)mode;
                        body[2] = (byte)mode;

                        byte[] pkt = BuildOutboundPacket(0x06, 0x81, body);
                        if (!SendAll(sock, pkt))
                            return new OperationResult(false, "MsgSoundcoreFailed", "Winsock error " + WSAGetLastError());

                        WaitForAck(sock, 0x06, 0x81, 1000);
                        return new OperationResult(true, "MsgSoundcoreApplied");
                    }
                    else
                    {
                        // Standard 4-byte Soundcore SetSoundModes (Q30, Q35, Q45, Life P3, Liberty, etc.)
                        byte[] body4 = { (byte)mode, 0x00, 0x00, 0x00 };
                        byte[] pkt4 = BuildOutboundPacket(0x06, 0x81, body4);
                        if (!SendAll(sock, pkt4))
                            return new OperationResult(false, "MsgSoundcoreFailed", "Winsock error " + WSAGetLastError());

                        if (!WaitForAck(sock, 0x06, 0x81, 900))
                        {
                            // Safe fallback: try 7-byte A3959 packet
                            byte[] body7 = { (byte)mode, 0x55, (byte)mode, 0x00, 0x00, 0xFF, 0x01 };
                            byte[] pkt7 = BuildOutboundPacket(0x06, 0x81, body7);
                            SendAll(sock, pkt7);
                            WaitForAck(sock, 0x06, 0x81, 900);
                        }
                        return new OperationResult(true, "MsgSoundcoreApplied");
                    }
                }
                catch (Exception ex)
                {
                    return new OperationResult(false, "MsgSoundcoreFailed", ex.Message);
                }
                finally
                {
                    CloseSocket(sock);
                }
            });
        }

        private static SoundcoreStateResult ReadStateOnSocket(IntPtr sock, BluetoothDeviceInfo device, Guid uuid)
        {
            var res = new SoundcoreStateResult();
            byte[] req = BuildOutboundPacket(0x01, 0x01, new byte[0]);
            if (!SendAll(sock, req))
            {
                res.ErrorDetail = "Winsock send error " + WSAGetLastError();
                return res;
            }

            var pkt = WaitForCommand(sock, 0x01, 0x01, 1500);
            if (pkt == null)
            {
                res.Success = false;
                res.ErrorDetail = "No state response";
                return res;
            }

            res.Success = true;
            // Verify A3959 (R50i NC / P30i) by serial prefix "3959" at body[16..19]
            if (pkt.Body != null && pkt.Body.Length >= 71)
            {
                string serialPrefix = Encoding.ASCII.GetString(pkt.Body, 16, 4);
                if (serialPrefix == "3959")
                {
                    res.IsA3959 = true;
                    var raw = new byte[7];
                    Buffer.BlockCopy(pkt.Body, 64, raw, 0, 7);
                    res.RawA3959SoundModes = raw;
                    if (raw[0] <= 2)
                        res.CurrentMode = (SoundcoreAmbientMode)raw[0];
                    return res;
                }
            }

            if (IsLikelyA3959(device, uuid) && pkt.Body != null && pkt.Body.Length >= 71)
            {
                res.IsA3959 = true;
                var raw = new byte[7];
                Buffer.BlockCopy(pkt.Body, 64, raw, 0, 7);
                res.RawA3959SoundModes = raw;
                if (raw[0] <= 2)
                    res.CurrentMode = (SoundcoreAmbientMode)raw[0];
            }

            return res;
        }

        private static bool IsLikelyA3959(BluetoothDeviceInfo device, Guid uuid)
        {
            string names = ((device.OriginalName ?? "") + " " + (device.CurrentName ?? "")).ToLowerInvariant();
            if (names.Contains("r50i nc") || names.Contains("p30i") || names.Contains("a3959"))
                return true;
            return uuid.ToString("D").EndsWith("395b", StringComparison.OrdinalIgnoreCase);
        }

        private static IntPtr OpenSocket(string macAddress, out Guid usedUuid, out string error)
        {
            usedUuid = Guid.Empty;
            error = string.Empty;

            EnsureWsaStarted();

            ulong btAddr;
            string hex = (macAddress ?? string.Empty).Replace(":", "").Replace("-", "");
            if (hex.Length != 12 || !ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out btAddr))
            {
                error = "Invalid MAC";
                return INVALID_SOCKET;
            }

            var candidates = DiscoverSoundcoreUuids(macAddress);
            int lastErr = 0;

            foreach (var svcUuid in candidates)
            {
                IntPtr s = socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
                if (s == INVALID_SOCKET)
                {
                    lastErr = WSAGetLastError();
                    continue;
                }

                int timeoutMs = 2500;
                setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, ref timeoutMs, sizeof(int));
                setsockopt(s, SOL_SOCKET, SO_SNDTIMEO, ref timeoutMs, sizeof(int));

                var addr = new SOCKADDR_BTH
                {
                    addressFamily = AF_BTH,
                    btAddr = btAddr,
                    serviceClassId = svcUuid,
                    port = 0
                };

                int rc = connect(s, ref addr, Marshal.SizeOf(typeof(SOCKADDR_BTH)));
                if (rc == 0)
                {
                    usedUuid = svcUuid;
                    return s;
                }

                lastErr = WSAGetLastError();
                closesocket(s);
            }

            error = "RFCOMM error " + lastErr;
            return INVALID_SOCKET;
        }

        private static bool SendAll(IntPtr sock, byte[] data)
        {
            int sentTotal = 0;
            while (sentTotal < data.Length)
            {
                byte[] slice = sentTotal == 0 ? data : data.Skip(sentTotal).ToArray();
                int n = send(sock, slice, slice.Length, 0);
                if (n <= 0) return false;
                sentTotal += n;
            }
            return true;
        }

        private static bool WaitForAck(IntPtr sock, byte cmd0, byte cmd1, int maxWaitMs)
        {
            return WaitForCommand(sock, cmd0, cmd1, maxWaitMs) != null;
        }

        private static InboundPacket WaitForCommand(IntPtr sock, byte cmd0, byte cmd1, int maxWaitMs)
        {
            var acc = new List<byte>();
            var buf = new byte[512];
            var deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);

            while (DateTime.UtcNow < deadline)
            {
                int remainingMs = (int)Math.Max(150, (deadline - DateTime.UtcNow).TotalMilliseconds);
                int rcvTimeout = Math.Min(remainingMs, 1000);
                setsockopt(sock, SOL_SOCKET, SO_RCVTIMEO, ref rcvTimeout, sizeof(int));

                int n = recv(sock, buf, buf.Length, 0);
                if (n <= 0)
                    break;

                for (int i = 0; i < n; i++)
                    acc.Add(buf[i]);

                while (acc.Count >= 10)
                {
                    int idx = IndexOfHeader(acc, InboundHeader);
                    if (idx < 0)
                    {
                        if (acc.Count > 5)
                            acc.RemoveRange(0, acc.Count - 5);
                        break;
                    }
                    if (idx > 0)
                        acc.RemoveRange(0, idx);

                    if (acc.Count < 10)
                        break;

                    int totalLen = acc[7] | (acc[8] << 8);
                    if (totalLen < 10 || totalLen > 1024)
                    {
                        acc.RemoveAt(0);
                        continue;
                    }
                    if (acc.Count < totalLen)
                        break;

                    int sum = 0;
                    for (int i = 0; i < totalLen - 1; i++)
                        sum += acc[i];
                    byte expectedCsum = (byte)(sum & 0xFF);
                    byte actualCsum = acc[totalLen - 1];

                    byte pCmd0 = acc[5];
                    byte pCmd1 = acc[6];
                    int bodyLen = totalLen - 10;
                    var body = new byte[bodyLen];
                    for (int i = 0; i < bodyLen; i++)
                        body[i] = acc[9 + i];

                    acc.RemoveRange(0, totalLen);

                    if (actualCsum == expectedCsum && pCmd0 == cmd0 && pCmd1 == cmd1)
                    {
                        return new InboundPacket { Cmd0 = pCmd0, Cmd1 = pCmd1, Body = body };
                    }
                }
            }
            return null;
        }

        private static int IndexOfHeader(List<byte> data, byte[] header)
        {
            for (int i = 0; i <= data.Count - header.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < header.Length; j++)
                {
                    if (data[i + j] != header[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match) return i;
            }
            return -1;
        }

        private static void CloseSocket(IntPtr sock)
        {
            if (sock == INVALID_SOCKET || sock == IntPtr.Zero) return;
            try { shutdown(sock, SD_BOTH); } catch { }
            try { closesocket(sock); } catch { }
        }

        private static void EnsureWsaStarted()
        {
            lock (WsaLock)
            {
                if (_wsaStarted) return;
                var wsaData = new byte[512];
                int rc = WSAStartup(0x0202, wsaData);
                if (rc == 0)
                    _wsaStarted = true;
            }
        }
    }
}
