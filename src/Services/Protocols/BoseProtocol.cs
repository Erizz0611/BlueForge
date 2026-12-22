using System;
using System.Collections.Generic;
using System.Threading;
using BlueForge.Models;

namespace BlueForge.Services.Protocols
{
    /// <summary>
    /// Bose BMAP Bluetooth Classic RFCOMM protocol.
    /// Verified against Denton-L/based-connect (QC35/QC30) and aaronsb/bosectl (NC700, QC45, QC Ultra).
    /// </summary>
    public static class BoseProtocol
    {
        public static readonly Guid BmapUuid = new Guid("00000000-deca-fade-deca-deafdecacaff");
        public const uint DefaultChannel = 8;

        public const byte OpSet = 0;
        public const byte OpGet = 1;
        public const byte OpSetGet = 2;
        public const byte OpStatus = 3;
        public const byte OpError = 4;
        public const byte OpStart = 5;
        public const byte OpResult = 6;
        public const byte OpProcessing = 7;

        public sealed class BmapPacket
        {
            public byte Fblock;
            public byte Func;
            public byte Op;
            public byte[] Payload;
        }

        public static byte[] EncodePacket(byte fblock, byte func, byte op, byte[] payload)
        {
            byte[] data = payload ?? new byte[0];
            var pkt = new byte[4 + data.Length];
            pkt[0] = fblock;
            pkt[1] = func;
            pkt[2] = (byte)(op & 0x0F);
            pkt[3] = (byte)data.Length;
            if (data.Length > 0)
                Buffer.BlockCopy(data, 0, pkt, 4, data.Length);
            return pkt;
        }

        public static byte[] BuildQc35AnrSet(AmbientMode mode)
        {
            // QC35 / QC35 II / QC30 ANR [1.6]: 0x01=high(ANC), 0x03=low(ambient/trans), 0x00=off
            byte level = 0x00;
            if (mode == AmbientMode.NoiseCanceling) level = 0x01;
            else if (mode == AmbientMode.Transparency) level = 0x03;
            return EncodePacket(1, 6, OpSetGet, new byte[] { level });
        }

        public static byte[] BuildNc700Notifications()
        {
            // Enable notifications for blocks 0,1,2,4,5,9,16,18 (required so NC700 replies to SETGET)
            return EncodePacket(9, 2, OpSetGet, new byte[] { 0x01, 0x00, 0x05, 0x02, 0x37 });
        }

        public static byte[] BuildCncSet(AmbientMode mode)
        {
            // CNC [1.5]: [step, anc_enabled]. Step 0 = max ANC, 10 = max transparency.
            if (mode == AmbientMode.NoiseCanceling)
                return EncodePacket(1, 5, OpSetGet, new byte[] { 0x00, 0x01 });
            if (mode == AmbientMode.Transparency)
                return EncodePacket(1, 5, OpSetGet, new byte[] { 0x0A, 0x01 });
            return EncodePacket(1, 5, OpSetGet, new byte[] { 0x05, 0x00 });
        }

        public static byte[] BuildAudioModeStart(byte modeIdx)
        {
            // AudioModes [31.3] START: [modeIndex, announce(0)] (0=Quiet/ANC, 1=Aware/Transparency)
            return EncodePacket(31, 3, OpStart, new byte[] { modeIdx, 0x00 });
        }

        public static AmbientStateResult ReadState(BluetoothDeviceInfo device, CancellationToken ct)
        {
            var res = new AmbientStateResult();
            string err;
            using (var client = ConnectBose(device.MacAddress, out err))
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

                ushort productId = InitAndGetProductId(client);
                if (IsQc35Family(productId))
                {
                    res.ModelTag = "QC35";
                    var p = SendAndWait(client, EncodePacket(1, 6, OpGet, null), 1, 6, 1000);
                    if (p != null && p.Op == OpStatus && p.Payload.Length >= 1)
                    {
                        res.Success = true;
                        res.CurrentMode = ParseAnr(p.Payload[0]);
                    }
                    return res;
                }

                if (productId == 0x4024)
                {
                    res.ModelTag = "NC700";
                    SendAndWait(client, BuildNc700Notifications(), 9, 2, 700);
                    var p = SendAndWait(client, EncodePacket(1, 5, OpGet, null), 1, 5, 1000);
                    if (p != null && p.Op == OpStatus && p.Payload.Length >= 2)
                    {
                        res.Success = true;
                        res.CurrentMode = ParseCnc(p.Payload);
                    }
                    return res;
                }

                // QC45 / QC Headphones / QC Ultra / Earbuds
                var m = SendAndWait(client, EncodePacket(31, 3, OpGet, null), 31, 3, 900);
                if (m != null && m.Op == OpStatus && m.Payload.Length >= 1)
                {
                    res.Success = true;
                    if (m.Payload[0] == 0) res.CurrentMode = AmbientMode.NoiseCanceling;
                    else if (m.Payload[0] == 1) res.CurrentMode = AmbientMode.Transparency;
                    return res;
                }

                var c = SendAndWait(client, EncodePacket(1, 5, OpGet, null), 1, 5, 900);
                if (c != null && c.Op == OpStatus && c.Payload.Length >= 2)
                {
                    res.Success = true;
                    res.CurrentMode = ParseCnc(c.Payload);
                    return res;
                }

                var a = SendAndWait(client, EncodePacket(1, 6, OpGet, null), 1, 6, 900);
                if (a != null && a.Op == OpStatus && a.Payload.Length >= 1)
                {
                    res.Success = true;
                    res.CurrentMode = ParseAnr(a.Payload[0]);
                    return res;
                }

                res.ErrorDetail = "No BMAP state response";
                return res;
            }
        }

        public static OperationResult SetMode(BluetoothDeviceInfo device, AmbientMode mode)
        {
            string err;
            using (var client = ConnectBose(device.MacAddress, out err))
            {
                if (client == null)
                    return new OperationResult(false, "MsgAmbientFailed", err);

                ushort productId = InitAndGetProductId(client);
                if (IsQc35Family(productId))
                {
                    var r = SendAndWait(client, BuildQc35AnrSet(mode), 1, 6, 1200);
                    if (r != null && r.Op != OpError)
                        return new OperationResult(true, "MsgAmbientApplied");
                    return new OperationResult(false, "MsgAmbientFailed", r != null ? ("BMAP err " + ErrorCode(r)) : "Timeout");
                }

                if (productId == 0x4024)
                {
                    SendAndWait(client, BuildNc700Notifications(), 9, 2, 700);
                    var r = SendAndWait(client, BuildCncSet(mode), 1, 5, 1200);
                    if (r != null && r.Op != OpError)
                        return new OperationResult(true, "MsgAmbientApplied");
                    return new OperationResult(false, "MsgAmbientFailed", r != null ? ("BMAP err " + ErrorCode(r)) : "Timeout");
                }

                // Modern Bose (QC45, QC Headphones, QC Ultra, QC Earbuds)
                if (mode == AmbientMode.NoiseCanceling || mode == AmbientMode.Transparency)
                {
                    byte idx = (mode == AmbientMode.NoiseCanceling) ? (byte)0 : (byte)1;
                    var r = SendAndWait(client, BuildAudioModeStart(idx), 31, 3, 1200);
                    if (r != null && (r.Op == OpResult || r.Op == OpProcessing || r.Op == OpStatus))
                        return new OperationResult(true, "MsgAmbientApplied");
                }

                // Fallback to CNC [1.5] (also handles Normal/Off on NC700/compatible models)
                var rc = SendAndWait(client, BuildCncSet(mode), 1, 5, 1000);
                if (rc != null && rc.Op != OpError)
                    return new OperationResult(true, "MsgAmbientApplied");

                // Final fallback to ANR [1.6]
                var ra = SendAndWait(client, BuildQc35AnrSet(mode), 1, 6, 1000);
                if (ra != null && ra.Op != OpError)
                    return new OperationResult(true, "MsgAmbientApplied");

                return new OperationResult(false, "MsgAmbientFailed", "Unsupported Bose mode or timeout");
            }
        }

        private static bool IsQc35Family(ushort productId)
        {
            return productId == 0x400C || productId == 0x4020 || productId == 0x4014;
        }

        private static AmbientMode? ParseAnr(byte level)
        {
            if (level == 0x01) return AmbientMode.NoiseCanceling;
            if (level == 0x03) return AmbientMode.Transparency;
            if (level == 0x00) return AmbientMode.Normal;
            return null;
        }

        private static AmbientMode? ParseCnc(byte[] payload)
        {
            if (payload.Length >= 3 && payload[2] == 0)
                return AmbientMode.Normal;
            byte step = payload[1];
            if (step <= 3) return AmbientMode.NoiseCanceling;
            if (step >= 7) return AmbientMode.Transparency;
            return AmbientMode.Normal;
        }

        private static string ErrorCode(BmapPacket p)
        {
            return (p.Payload != null && p.Payload.Length > 0) ? p.Payload[0].ToString() : "?";
        }

        private static RfcommClient ConnectBose(string macAddress, out string error)
        {
            Guid used;
            var client = RfcommClient.ConnectByUuids(macAddress, new[] { RfcommClient.StandardSppUuid }, 2200, out used, out error);
            if (client != null) return client;

            client = RfcommClient.ConnectByChannel(macAddress, DefaultChannel, 2200, out error);
            if (client != null) return client;

            return RfcommClient.ConnectByUuids(macAddress, new[] { BmapUuid }, 2200, out used, out error);
        }

        private static ushort InitAndGetProductId(RfcommClient client)
        {
            // QC35/QC45 expect GET [0.1] first; NC700 ignores/doesn't require it.
            SendAndWait(client, EncodePacket(0, 1, OpGet, null), 0, 1, 600);
            var idPkt = SendAndWait(client, EncodePacket(0, 3, OpGet, null), 0, 3, 900);
            if (idPkt != null && idPkt.Op == OpStatus && idPkt.Payload != null && idPkt.Payload.Length >= 2)
                return (ushort)((idPkt.Payload[0] << 8) | idPkt.Payload[1]);
            return 0;
        }

        private static BmapPacket SendAndWait(RfcommClient client, byte[] req, byte fblock, byte func, int maxWaitMs)
        {
            if (!client.SendAll(req)) return null;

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

                while (acc.Count >= 4)
                {
                    int len = acc[3];
                    int total = 4 + len;
                    if (acc.Count < total) break;

                    var payload = new byte[len];
                    for (int i = 0; i < len; i++)
                        payload[i] = acc[4 + i];

                    var p = new BmapPacket
                    {
                        Fblock = acc[0],
                        Func = acc[1],
                        Op = (byte)(acc[2] & 0x0F),
                        Payload = payload
                    };
                    acc.RemoveRange(0, total);

                    if (p.Fblock == fblock && p.Func == func &&
                        (p.Op == OpStatus || p.Op == OpError || p.Op == OpResult || p.Op == OpProcessing))
                    {
                        return p;
                    }
                }
            }
            return null;
        }
    }
}
