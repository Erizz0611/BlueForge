using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using BlueForge.Models;

namespace BlueForge.Services.Protocols
{
    /// <summary>
    /// Anker Soundcore RFCOMM protocol (verified against Oppzippy/OpenSCQ30).
    /// Supports standard 4-byte SetSoundModes and A3959 (R50i NC / P30i) 7-byte layout.
    /// </summary>
    public static class SoundcoreProtocol
    {
        private const string VendorUuidPrefix = "0cf12d31-fac3-4553-bd80-d6832e7";

        private static readonly byte[] OutboundHeader = { 0x08, 0xEE, 0x00, 0x00, 0x00 };
        private static readonly byte[] InboundHeader = { 0x09, 0xFF, 0x00, 0x00, 0x01 };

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
            foreach (var g in RfcommClient.DiscoverServiceUuids(macAddress))
            {
                if (g.ToString("D").StartsWith(VendorUuidPrefix, StringComparison.OrdinalIgnoreCase) && !result.Contains(g))
                    result.Add(g);
            }
            if (!result.Contains(RfcommClient.StandardSppUuid))
                result.Add(RfcommClient.StandardSppUuid);
            return result;
        }

        public static AmbientStateResult ReadState(BluetoothDeviceInfo device, CancellationToken ct)
        {
            var res = new AmbientStateResult();
            string err;
            Guid usedUuid;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, DiscoverSoundcoreUuids(device.MacAddress), 2500, out usedUuid, out err))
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
                return ReadStateOnClient(client, device, usedUuid);
            }
        }

        public static OperationResult SetMode(BluetoothDeviceInfo device, AmbientMode mode)
        {
            string err;
            Guid usedUuid;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, DiscoverSoundcoreUuids(device.MacAddress), 2500, out usedUuid, out err))
            {
                if (client == null)
                    return new OperationResult(false, "MsgAmbientFailed", err);

                var state = ReadStateOnClient(client, device, usedUuid);
                bool useA3959 = state.ModelTag == "A3959" || IsLikelyA3959(device, usedUuid);

                if (useA3959)
                {
                    byte[] body = state.RawState != null && state.RawState.Length == 7
                        ? (byte[])state.RawState.Clone()
                        : new byte[] { (byte)mode, 0x55, (byte)mode, 0x00, 0x00, 0xFF, 0x01 };
                    body[0] = (byte)mode;
                    body[2] = (byte)mode;

                    byte[] pkt = BuildOutboundPacket(0x06, 0x81, body);
                    if (!client.SendAll(pkt))
                        return new OperationResult(false, "MsgAmbientFailed", "Winsock error " + RfcommClient.LastError());

                    WaitForCommand(client, 0x06, 0x81, 1000);
                    return new OperationResult(true, "MsgAmbientApplied");
                }

                // Standard 4-byte Soundcore SetSoundModes (Q30, Q35, Q45, Life P3, Liberty, etc.)
                byte[] body4 = { (byte)mode, 0x00, 0x00, 0x00 };
                byte[] pkt4 = BuildOutboundPacket(0x06, 0x81, body4);
                if (!client.SendAll(pkt4))
                    return new OperationResult(false, "MsgAmbientFailed", "Winsock error " + RfcommClient.LastError());

                if (WaitForCommand(client, 0x06, 0x81, 900) == null)
                {
                    byte[] body7 = { (byte)mode, 0x55, (byte)mode, 0x00, 0x00, 0xFF, 0x01 };
                    byte[] pkt7 = BuildOutboundPacket(0x06, 0x81, body7);
                    client.SendAll(pkt7);
                    WaitForCommand(client, 0x06, 0x81, 900);
                }
                return new OperationResult(true, "MsgAmbientApplied");
            }
        }

        private static AmbientStateResult ReadStateOnClient(RfcommClient client, BluetoothDeviceInfo device, Guid uuid)
        {
            var res = new AmbientStateResult();
            byte[] req = BuildOutboundPacket(0x01, 0x01, new byte[0]);
            if (!client.SendAll(req))
            {
                res.ErrorDetail = "Winsock send error " + RfcommClient.LastError();
                return res;
            }

            var pkt = WaitForCommand(client, 0x01, 0x01, 1500);
            if (pkt == null)
            {
                res.ErrorDetail = "No state response";
                return res;
            }

            res.Success = true;
            if (pkt.Body != null && pkt.Body.Length >= 71)
            {
                string serialPrefix = Encoding.ASCII.GetString(pkt.Body, 16, 4);
                if (serialPrefix == "3959" || IsLikelyA3959(device, uuid))
                {
                    res.ModelTag = "A3959";
                    var raw = new byte[7];
                    Buffer.BlockCopy(pkt.Body, 64, raw, 0, 7);
                    res.RawState = raw;
                    if (raw[0] <= 2)
                        res.CurrentMode = (AmbientMode)raw[0];
                }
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

        private static InboundPacket WaitForCommand(RfcommClient client, byte cmd0, byte cmd1, int maxWaitMs)
        {
            var acc = new List<byte>();
            var buf = new byte[512];
            var deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);

            while (DateTime.UtcNow < deadline)
            {
                int remainingMs = (int)Math.Max(150, (deadline - DateTime.UtcNow).TotalMilliseconds);
                int n = client.Receive(buf, Math.Min(remainingMs, 1000));
                if (n <= 0) break;

                for (int i = 0; i < n; i++)
                    acc.Add(buf[i]);

                while (acc.Count >= 10)
                {
                    int idx = IndexOfHeader(acc, InboundHeader);
                    if (idx < 0)
                    {
                        if (acc.Count > 5) acc.RemoveRange(0, acc.Count - 5);
                        break;
                    }
                    if (idx > 0) acc.RemoveRange(0, idx);
                    if (acc.Count < 10) break;

                    int totalLen = acc[7] | (acc[8] << 8);
                    if (totalLen < 10 || totalLen > 1024)
                    {
                        acc.RemoveAt(0);
                        continue;
                    }
                    if (acc.Count < totalLen) break;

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
                        return new InboundPacket { Cmd0 = pCmd0, Cmd1 = pCmd1, Body = body };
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
    }
}
