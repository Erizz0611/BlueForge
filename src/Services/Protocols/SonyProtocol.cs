using System;
using System.Collections.Generic;
using System.Threading;
using BlueForge.Models;

namespace BlueForge.Services.Protocols
{
    /// <summary>
    /// Sony MDR V1/V2 Bluetooth Classic RFCOMM protocol.
    /// Verified against Plutoberth/SonyHeadphonesClient (V1) and mos9527/SonyHeadphonesClient (V2T1).
    /// </summary>
    public static class SonyProtocol
    {
        public static readonly Guid ServiceUuidV2 = new Guid("956c7b26-d49a-4ba8-b03f-b17d393cb6e2");
        public static readonly Guid ServiceUuidV1 = new Guid("96cc203e-5068-46ad-b32d-e316f5e069ba");

        private const byte StartMarker = 0x3E; // '>'
        private const byte EndMarker = 0x3C;   // '<'
        private const byte EscapeSentry = 0x3D; // '='
        private const byte Escaped60 = 0x2C;   // ','
        private const byte Escaped61 = 0x2D;   // '-'
        private const byte Escaped62 = 0x2E;   // '.'

        private const byte DataTypeAck = 0x01;
        private const byte DataTypeMdr = 0x0C;

        private const byte CmdNcAsmGet = 0x66;
        private const byte CmdNcAsmRet = 0x67;
        private const byte CmdNcAsmSet = 0x68;

        private const byte TypeV2Standard = 0x17; // MODE_NC_ASM_DUAL_NC_MODE_SWITCH_AND_ASM_SEAMLESS
        private const byte TypeV2Na = 0x19;       // MODE_NC_ASM_DUAL_NC_MODE_SWITCH_AND_ASM_SEAMLESS_NA

        public sealed class SonyFrame
        {
            public byte DataType;
            public byte Seq;
            public byte[] Payload;
        }

        public static byte[] Escape(byte[] src)
        {
            var list = new List<byte>(src.Length + 8);
            for (int i = 0; i < src.Length; i++)
            {
                byte b = src[i];
                if (b == 60) { list.Add(EscapeSentry); list.Add(Escaped60); }
                else if (b == 61) { list.Add(EscapeSentry); list.Add(Escaped61); }
                else if (b == 62) { list.Add(EscapeSentry); list.Add(Escaped62); }
                else list.Add(b);
            }
            return list.ToArray();
        }

        public static byte[] Unescape(byte[] src)
        {
            var list = new List<byte>(src.Length);
            for (int i = 0; i < src.Length; i++)
            {
                if (src[i] == EscapeSentry)
                {
                    if (i + 1 >= src.Length) return null;
                    i++;
                    if (src[i] == Escaped60) list.Add(60);
                    else if (src[i] == Escaped61) list.Add(61);
                    else if (src[i] == Escaped62) list.Add(62);
                    else return null;
                }
                else
                {
                    list.Add(src[i]);
                }
            }
            return list.ToArray();
        }

        public static byte[] PackFrame(byte dataType, byte seq, byte[] payload)
        {
            byte[] data = payload ?? new byte[0];
            var inner = new byte[2 + 4 + data.Length + 1];
            inner[0] = dataType;
            inner[1] = seq;
            inner[2] = (byte)((data.Length >> 24) & 0xFF);
            inner[3] = (byte)((data.Length >> 16) & 0xFF);
            inner[4] = (byte)((data.Length >> 8) & 0xFF);
            inner[5] = (byte)(data.Length & 0xFF);
            if (data.Length > 0)
                Buffer.BlockCopy(data, 0, inner, 6, data.Length);

            int sum = 0;
            for (int i = 0; i < inner.Length - 1; i++)
                sum += inner[i];
            inner[inner.Length - 1] = (byte)(sum & 0xFF);

            byte[] escaped = Escape(inner);
            var frame = new byte[escaped.Length + 2];
            frame[0] = StartMarker;
            Buffer.BlockCopy(escaped, 0, frame, 1, escaped.Length);
            frame[frame.Length - 1] = EndMarker;
            return frame;
        }

        public static SonyFrame UnpackFrame(byte[] bodyBetweenMarkers)
        {
            byte[] raw = Unescape(bodyBetweenMarkers);
            if (raw == null || raw.Length < 7) return null;

            int sum = 0;
            for (int i = 0; i < raw.Length - 1; i++)
                sum += raw[i];
            if ((byte)(sum & 0xFF) != raw[raw.Length - 1])
                return null;

            int payloadLen = (raw[2] << 24) | (raw[3] << 16) | (raw[4] << 8) | raw[5];
            if (payloadLen < 0 || 6 + payloadLen + 1 != raw.Length)
                return null;

            var payload = new byte[payloadLen];
            if (payloadLen > 0)
                Buffer.BlockCopy(raw, 6, payload, 0, payloadLen);

            return new SonyFrame
            {
                DataType = raw[0],
                Seq = raw[1],
                Payload = payload
            };
        }

        public static byte[] BuildV2NcAsmSet(byte inquiredType, AmbientMode mode)
        {
            byte totalEffect;
            byte ncAsmMode;
            byte asmLevel;

            if (mode == AmbientMode.NoiseCanceling)
            {
                totalEffect = 0x01;
                ncAsmMode = 0x00; // NC
                asmLevel = 0x00;
            }
            else if (mode == AmbientMode.Transparency)
            {
                totalEffect = 0x01;
                ncAsmMode = 0x01; // ASM
                asmLevel = 0x14;  // 20 (max ambient)
            }
            else
            {
                totalEffect = 0x00; // Off / Normal
                ncAsmMode = 0x00;
                asmLevel = 0x00;
            }

            if (inquiredType == TypeV2Na)
                return new byte[] { CmdNcAsmSet, inquiredType, 0x01, totalEffect, ncAsmMode, 0x00, asmLevel, 0x00, 0x00 };

            return new byte[] { CmdNcAsmSet, inquiredType, 0x01, totalEffect, ncAsmMode, 0x00, asmLevel };
        }

        public static byte[] BuildV1NcAsmSet(AmbientMode mode)
        {
            byte effect;
            byte dualSingle;
            byte asmLevel;

            if (mode == AmbientMode.NoiseCanceling)
            {
                effect = 0x01;
                dualSingle = 0x02; // DUAL
                asmLevel = 0x00;
            }
            else if (mode == AmbientMode.Transparency)
            {
                effect = 0x01;
                dualSingle = 0x00; // OFF (asmLevel > 1)
                asmLevel = 0x13;   // 19 (max WH-1000XM3)
            }
            else
            {
                effect = 0x00;
                dualSingle = 0x02;
                asmLevel = 0x00;
            }

            return new byte[] { CmdNcAsmSet, 0x02, effect, 0x02, dualSingle, 0x01, 0x00, asmLevel };
        }

        public static AmbientMode? ParseV2NcAsmRet(byte[] payload)
        {
            if (payload == null || payload.Length < 7) return null;
            if (payload[0] != CmdNcAsmRet) return null;
            byte totalEffect = payload[3];
            byte ncAsmMode = payload[4];
            if (totalEffect == 0x00) return AmbientMode.Normal;
            if (ncAsmMode == 0x00) return AmbientMode.NoiseCanceling;
            if (ncAsmMode == 0x01) return AmbientMode.Transparency;
            return null;
        }

        public static List<Guid> DiscoverSonyUuids(string macAddress)
        {
            var found = RfcommClient.DiscoverServiceUuids(macAddress);
            var ordered = new List<Guid>();
            if (found.Contains(ServiceUuidV2)) ordered.Add(ServiceUuidV2);
            if (found.Contains(ServiceUuidV1)) ordered.Add(ServiceUuidV1);
            if (!ordered.Contains(ServiceUuidV2)) ordered.Add(ServiceUuidV2);
            if (!ordered.Contains(ServiceUuidV1)) ordered.Add(ServiceUuidV1);
            return ordered;
        }

        public static AmbientStateResult ReadState(BluetoothDeviceInfo device, CancellationToken ct)
        {
            var res = new AmbientStateResult();
            string err;
            Guid usedUuid;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, DiscoverSonyUuids(device.MacAddress), 2500, out usedUuid, out err))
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

                bool isV2 = usedUuid == ServiceUuidV2;
                res.ModelTag = isV2 ? "V2" : "V1";
                if (!isV2)
                {
                    res.Success = true;
                    return res;
                }

                byte[] types = { TypeV2Standard, TypeV2Na };
                byte seq = 0;
                for (int i = 0; i < types.Length; i++)
                {
                    byte t = types[i];
                    byte[] pkt = PackFrame(DataTypeMdr, seq, new byte[] { CmdNcAsmGet, t });
                    seq = (byte)(1 - seq);
                    if (!client.SendAll(pkt))
                        break;

                    var reply = WaitForCommand(client, CmdNcAsmRet, 1200);
                    if (reply != null && reply.Payload != null && reply.Payload.Length >= 7 && reply.Payload[1] == t)
                    {
                        res.Success = true;
                        res.CurrentMode = ParseV2NcAsmRet(reply.Payload);
                        res.RawState = new byte[] { t };
                        return res;
                    }
                }

                res.ErrorDetail = "No NCASM state response";
                return res;
            }
        }

        public static OperationResult SetMode(BluetoothDeviceInfo device, AmbientMode mode)
        {
            string err;
            Guid usedUuid;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, DiscoverSonyUuids(device.MacAddress), 2500, out usedUuid, out err))
            {
                if (client == null)
                    return new OperationResult(false, "MsgAmbientFailed", err);

                bool isV2 = usedUuid == ServiceUuidV2;
                byte[] cmdPayload;
                if (isV2)
                {
                    byte inquiredType = TypeV2Standard;
                    byte[] probe = PackFrame(DataTypeMdr, 0, new byte[] { CmdNcAsmGet, TypeV2Standard });
                    if (client.SendAll(probe))
                    {
                        var ret = WaitForCommand(client, CmdNcAsmRet, 900);
                        if (ret == null)
                        {
                            byte[] probeNa = PackFrame(DataTypeMdr, 1, new byte[] { CmdNcAsmGet, TypeV2Na });
                            if (client.SendAll(probeNa) && WaitForCommand(client, CmdNcAsmRet, 900) != null)
                                inquiredType = TypeV2Na;
                        }
                    }
                    cmdPayload = BuildV2NcAsmSet(inquiredType, mode);
                }
                else
                {
                    cmdPayload = BuildV1NcAsmSet(mode);
                }

                byte[] pkt = PackFrame(DataTypeMdr, 0, cmdPayload);
                if (!client.SendAll(pkt))
                    return new OperationResult(false, "MsgAmbientFailed", "Winsock error " + RfcommClient.LastError());

                WaitForAck(client, 1000);
                return new OperationResult(true, "MsgAmbientApplied");
            }
        }

        private static SonyFrame WaitForCommand(RfcommClient client, byte expectedCmd, int maxWaitMs)
        {
            var acc = new List<byte>();
            var buf = new byte[512];
            var deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);

            while (DateTime.UtcNow < deadline)
            {
                int rem = (int)Math.Max(150, (deadline - DateTime.UtcNow).TotalMilliseconds);
                int n = client.Receive(buf, Math.Min(rem, 900));
                if (n <= 0) break;

                for (int i = 0; i < n; i++)
                    acc.Add(buf[i]);

                SonyFrame frame;
                while ((frame = TryPopFrame(acc)) != null)
                {
                    if (frame.DataType == DataTypeMdr)
                    {
                        byte[] ack = PackFrame(DataTypeAck, (byte)(1 - (frame.Seq & 1)), new byte[0]);
                        client.SendAll(ack);

                        if (frame.Payload != null && frame.Payload.Length > 0 && frame.Payload[0] == expectedCmd)
                            return frame;
                    }
                }
            }
            return null;
        }

        private static bool WaitForAck(RfcommClient client, int maxWaitMs)
        {
            var acc = new List<byte>();
            var buf = new byte[256];
            var deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);

            while (DateTime.UtcNow < deadline)
            {
                int rem = (int)Math.Max(150, (deadline - DateTime.UtcNow).TotalMilliseconds);
                int n = client.Receive(buf, Math.Min(rem, 700));
                if (n <= 0) break;

                for (int i = 0; i < n; i++)
                    acc.Add(buf[i]);

                SonyFrame frame;
                while ((frame = TryPopFrame(acc)) != null)
                {
                    if (frame.DataType == DataTypeAck)
                        return true;
                }
            }
            return false;
        }

        private static SonyFrame TryPopFrame(List<byte> acc)
        {
            while (acc.Count > 0)
            {
                int start = acc.IndexOf(StartMarker);
                if (start < 0)
                {
                    acc.Clear();
                    return null;
                }
                if (start > 0)
                    acc.RemoveRange(0, start);

                int end = acc.IndexOf(EndMarker, 1);
                if (end < 0)
                    return null;

                int bodyLen = end - 1;
                var body = new byte[bodyLen];
                for (int i = 0; i < bodyLen; i++)
                    body[i] = acc[1 + i];
                acc.RemoveRange(0, end + 1);

                var parsed = UnpackFrame(body);
                if (parsed != null)
                    return parsed;
            }
            return null;
        }
    }
}
