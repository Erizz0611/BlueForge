using System;
using System.Collections.Generic;
using System.Threading;
using BlueForge.Models;

namespace BlueForge.Services.Protocols
{
    /// <summary>
    /// Sennheiser Qualcomm GAIA v3 RFCOMM protocol (MOMENTUM 4 / Accentum family).
    /// Verified against Ariazonaa/momentum-control.
    /// </summary>
    public static class SennheiserProtocol
    {
        public static readonly Guid GaiaServiceUuid = new Guid("a2129ff3-081b-4c45-8afe-469d9c4842ec");

        public const ushort VendorSennheiser = 0x0495;
        public const byte StartOfFrame = 0xFF;
        public const byte TxVersion = 0x03;

        private const ushort PacketTypeMask = 0x0180;
        private const ushort PacketTypeResponse = 0x0100; // PacketType.Response (2 << 7)
        private const ushort PacketTypeError = 0x0180;    // PacketType.Error (3 << 7)

        public const ushort CmdSetTransparentHearingStatus = 0x1804;
        public const ushort CmdGetTransparentHearingStatus = 0x1805;
        public const ushort CmdSetAncEnabled = 0x1A04;
        public const ushort CmdGetAncEnabled = 0x1A05;

        public sealed class GaiaFrame
        {
            public ushort Vendor;
            public ushort Command;
            public byte[] Payload;
        }

        public static byte[] EncodeFrame(ushort vendor, ushort command, byte[] payload)
        {
            byte[] data = payload ?? new byte[0];
            var frame = new byte[8 + data.Length];
            frame[0] = StartOfFrame;
            frame[1] = TxVersion;
            frame[2] = 0x00; // no checksum, 1-byte length
            frame[3] = (byte)data.Length;
            frame[4] = (byte)(vendor >> 8);
            frame[5] = (byte)(vendor & 0xFF);
            frame[6] = (byte)(command >> 8);
            frame[7] = (byte)(command & 0xFF);
            if (data.Length > 0)
                Buffer.BlockCopy(data, 0, frame, 8, data.Length);
            return frame;
        }

        public static ushort AsCommand(ushort commandWord)
        {
            return (ushort)(commandWord & ~PacketTypeMask);
        }

        public static ushort AsResponse(ushort commandWord)
        {
            return (ushort)((commandWord & ~PacketTypeMask) | PacketTypeResponse);
        }

        public static bool IsError(ushort commandWord)
        {
            return (commandWord & PacketTypeMask) == PacketTypeError;
        }

        public static bool TryDecodeFrame(List<byte> buffer, out GaiaFrame frame)
        {
            frame = null;
            while (buffer.Count > 0)
            {
                int sof = buffer.IndexOf(StartOfFrame);
                if (sof < 0)
                {
                    buffer.Clear();
                    return false;
                }
                if (sof > 0) buffer.RemoveRange(0, sof);
                if (buffer.Count < 4) return false;

                byte ver = buffer[1];
                byte flags = buffer[2];
                if ((ver != 1 && ver != 3 && ver != 4) || (flags & ~0x03) != 0)
                {
                    buffer.RemoveAt(0);
                    continue;
                }

                int headerLen;
                int payloadLen;
                if ((flags & 0x02) != 0)
                {
                    if (buffer.Count < 5) return false;
                    headerLen = 5;
                    payloadLen = (buffer[3] << 8) | buffer[4];
                    if (payloadLen > 4096)
                    {
                        buffer.RemoveAt(0);
                        continue;
                    }
                }
                else
                {
                    headerLen = 4;
                    payloadLen = buffer[3];
                }

                bool hasCsum = (flags & 0x01) != 0;
                int total = headerLen + 4 + payloadLen + (hasCsum ? 1 : 0);
                if (buffer.Count < total) return false;

                if (hasCsum)
                {
                    byte xor = 0;
                    for (int i = 0; i < total - 1; i++)
                        xor ^= buffer[i];
                    if (xor != buffer[total - 1])
                    {
                        buffer.RemoveAt(0);
                        continue;
                    }
                }

                ushort vendor = (ushort)((buffer[headerLen] << 8) | buffer[headerLen + 1]);
                ushort cmd = (ushort)((buffer[headerLen + 2] << 8) | buffer[headerLen + 3]);
                var payload = new byte[payloadLen];
                for (int i = 0; i < payloadLen; i++)
                    payload[i] = buffer[headerLen + 4 + i];

                buffer.RemoveRange(0, total);
                frame = new GaiaFrame { Vendor = vendor, Command = cmd, Payload = payload };
                return true;
            }
            return false;
        }

        public static AmbientStateResult ReadState(BluetoothDeviceInfo device, CancellationToken ct)
        {
            var res = new AmbientStateResult();
            string err;
            Guid used;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, new[] { GaiaServiceUuid }, 2500, out used, out err))
            {
                if (client == null)
                {
                    res.ErrorDetail = err;
                    return res;
                }
                if (ct.IsCancellationRequested)
                {
                    res.ErrorDetail = "Cancelled";
                    return res;
                }

                bool? trans = QuerySwitch(client, CmdGetTransparentHearingStatus);
                bool? anc = QuerySwitch(client, CmdGetAncEnabled);
                if (!trans.HasValue && !anc.HasValue)
                {
                    res.ErrorDetail = "No GAIA state response";
                    return res;
                }

                res.Success = true;
                if (trans == true) res.CurrentMode = AmbientMode.Transparency;
                else if (anc == true) res.CurrentMode = AmbientMode.NoiseCanceling;
                else res.CurrentMode = AmbientMode.Normal;
                return res;
            }
        }

        public static OperationResult SetMode(BluetoothDeviceInfo device, AmbientMode mode)
        {
            string err;
            Guid used;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, new[] { GaiaServiceUuid }, 2500, out used, out err))
            {
                if (client == null)
                    return new OperationResult(false, "MsgAmbientFailed", err);

                bool ok;
                if (mode == AmbientMode.NoiseCanceling)
                {
                    bool tOk = SendSwitch(client, CmdSetTransparentHearingStatus, false);
                    bool aOk = SendSwitch(client, CmdSetAncEnabled, true);
                    ok = tOk && aOk;
                }
                else if (mode == AmbientMode.Transparency)
                {
                    bool aOk = SendSwitch(client, CmdSetAncEnabled, false);
                    bool tOk = SendSwitch(client, CmdSetTransparentHearingStatus, true);
                    ok = aOk && tOk;
                }
                else
                {
                    bool tOk = SendSwitch(client, CmdSetTransparentHearingStatus, false);
                    bool aOk = SendSwitch(client, CmdSetAncEnabled, false);
                    ok = tOk && aOk;
                }

                if (ok) return new OperationResult(true, "MsgAmbientApplied");
                return new OperationResult(false, "MsgAmbientFailed", "GAIA command failed or timed out");
            }
        }

        private static bool? QuerySwitch(RfcommClient client, ushort getCmd)
        {
            var resp = SendAndWait(client, EncodeFrame(VendorSennheiser, getCmd, null), getCmd, 1200);
            if (resp == null || IsError(resp.Command) || resp.Payload == null || resp.Payload.Length != 1)
                return null;
            if (resp.Payload[0] > 1) return null;
            return resp.Payload[0] == 1;
        }

        private static bool SendSwitch(RfcommClient client, ushort setCmd, bool enabled)
        {
            byte val = enabled ? (byte)1 : (byte)0;
            var resp = SendAndWait(client, EncodeFrame(VendorSennheiser, setCmd, new byte[] { val }), setCmd, 1200);
            return resp != null && !IsError(resp.Command);
        }

        private static GaiaFrame SendAndWait(RfcommClient client, byte[] req, ushort cmd, int maxWaitMs)
        {
            if (!client.SendAll(req)) return null;

            ushort expectedBase = AsCommand(cmd);
            var acc = new List<byte>();
            var buf = new byte[512];
            var deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);

            while (DateTime.UtcNow < deadline)
            {
                int rem = (int)Math.Max(150, (deadline - DateTime.UtcNow).TotalMilliseconds);
                int n = client.Receive(buf, Math.Min(rem, 700));
                if (n <= 0) break;

                for (int i = 0; i < n; i++)
                    acc.Add(buf[i]);

                GaiaFrame f;
                while (TryDecodeFrame(acc, out f))
                {
                    if (f.Vendor == VendorSennheiser && AsCommand(f.Command) == expectedBase)
                    {
                        ushort type = (ushort)(f.Command & PacketTypeMask);
                        if (type == PacketTypeResponse || type == PacketTypeError)
                            return f;
                    }
                }
            }
            return null;
        }
    }
}
