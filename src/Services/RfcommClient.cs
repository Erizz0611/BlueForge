using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BlueForge.Services
{
    public sealed class AmbientStateResult
    {
        public bool Success { get; set; }
        public BlueForge.Models.AmbientMode? CurrentMode { get; set; }
        public string ModelTag { get; set; }
        public byte[] RawState { get; set; }
        public string ErrorDetail { get; set; }
    }

    /// <summary>
    /// Shared native Winsock Bluetooth Classic RFCOMM transport (ws2_32.dll).
    /// Zero external dependencies and zero drivers required on Windows 10/11.
    /// </summary>
    public sealed class RfcommClient : IDisposable
    {
        public const int AF_BTH = 32;
        public const int SOCK_STREAM = 1;
        public const int BTHPROTO_RFCOMM = 3;
        public const int SOL_SOCKET = 0xFFFF;
        public const int SO_SNDTIMEO = 0x1005;
        public const int SO_RCVTIMEO = 0x1006;
        public const int SD_BOTH = 2;

        public static readonly Guid StandardSppUuid = new Guid("00001101-0000-1000-8000-00805f9b34fb");
        private static readonly IntPtr INVALID_SOCKET = new IntPtr(-1);

        private static readonly object WsaLock = new object();
        private static bool _wsaStarted;

        private IntPtr _sock;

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

        private RfcommClient(IntPtr sock)
        {
            _sock = sock;
        }

        public static bool ParseMac(string macAddress, out ulong btAddr)
        {
            btAddr = 0;
            string hex = (macAddress ?? string.Empty).Replace(":", "").Replace("-", "");
            if (hex.Length != 12) return false;
            return ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out btAddr);
        }

        public static List<Guid> DiscoverServiceUuids(string macAddress)
        {
            var result = new List<Guid>();
            string macLower = (macAddress ?? string.Empty).Replace(":", "").Replace("-", "").ToLowerInvariant();
            if (macLower.Length != 12) return result;

            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var devKey = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\" + macLower, false))
                {
                    if (devKey == null) return result;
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
                                if (Guid.TryParse(guidName, out g) && !result.Contains(g))
                                    result.Add(g);
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            return result;
        }

        public static RfcommClient ConnectByUuids(string macAddress, IEnumerable<Guid> uuids, int timeoutMs, out Guid connectedUuid, out string error)
        {
            connectedUuid = Guid.Empty;
            error = string.Empty;

            EnsureWsaStarted();

            ulong btAddr;
            if (!ParseMac(macAddress, out btAddr))
            {
                error = "Invalid MAC";
                return null;
            }

            int lastErr = 0;
            foreach (var svcUuid in uuids)
            {
                IntPtr s = socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
                if (s == INVALID_SOCKET)
                {
                    lastErr = WSAGetLastError();
                    continue;
                }

                int t = timeoutMs;
                setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, ref t, sizeof(int));
                setsockopt(s, SOL_SOCKET, SO_SNDTIMEO, ref t, sizeof(int));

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
                    connectedUuid = svcUuid;
                    return new RfcommClient(s);
                }

                lastErr = WSAGetLastError();
                SafeClose(s);
            }

            error = "RFCOMM error " + lastErr;
            return null;
        }

        public static RfcommClient ConnectByChannel(string macAddress, uint channel, int timeoutMs, out string error)
        {
            error = string.Empty;
            EnsureWsaStarted();

            ulong btAddr;
            if (!ParseMac(macAddress, out btAddr))
            {
                error = "Invalid MAC";
                return null;
            }

            IntPtr s = socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
            if (s == INVALID_SOCKET)
            {
                error = "RFCOMM error " + WSAGetLastError();
                return null;
            }

            int t = timeoutMs;
            setsockopt(s, SOL_SOCKET, SO_RCVTIMEO, ref t, sizeof(int));
            setsockopt(s, SOL_SOCKET, SO_SNDTIMEO, ref t, sizeof(int));

            var addr = new SOCKADDR_BTH
            {
                addressFamily = AF_BTH,
                btAddr = btAddr,
                serviceClassId = Guid.Empty,
                port = channel
            };

            int rc = connect(s, ref addr, Marshal.SizeOf(typeof(SOCKADDR_BTH)));
            if (rc == 0)
                return new RfcommClient(s);

            int err = WSAGetLastError();
            SafeClose(s);
            error = "RFCOMM ch" + channel + " error " + err;
            return null;
        }

        public void SetReceiveTimeout(int timeoutMs)
        {
            if (_sock == INVALID_SOCKET || _sock == IntPtr.Zero) return;
            int t = timeoutMs;
            setsockopt(_sock, SOL_SOCKET, SO_RCVTIMEO, ref t, sizeof(int));
        }

        public bool SendAll(byte[] data)
        {
            if (data == null || data.Length == 0) return true;
            if (_sock == INVALID_SOCKET || _sock == IntPtr.Zero) return false;

            int sentTotal = 0;
            while (sentTotal < data.Length)
            {
                int remaining = data.Length - sentTotal;
                byte[] slice;
                if (sentTotal == 0)
                {
                    slice = data;
                }
                else
                {
                    slice = new byte[remaining];
                    Buffer.BlockCopy(data, sentTotal, slice, 0, remaining);
                }

                int n = send(_sock, slice, slice.Length, 0);
                if (n <= 0) return false;
                sentTotal += n;
            }
            return true;
        }

        public int Receive(byte[] buffer, int timeoutMs)
        {
            if (_sock == INVALID_SOCKET || _sock == IntPtr.Zero) return -1;
            SetReceiveTimeout(timeoutMs);
            return recv(_sock, buffer, buffer.Length, 0);
        }

        public static int LastError()
        {
            return WSAGetLastError();
        }

        public void Dispose()
        {
            if (_sock != INVALID_SOCKET && _sock != IntPtr.Zero)
            {
                SafeClose(_sock);
                _sock = INVALID_SOCKET;
            }
        }

        private static void SafeClose(IntPtr sock)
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
