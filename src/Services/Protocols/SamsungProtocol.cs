using System;
using System.Collections.Generic;
using System.Threading;
using BlueForge.Models;

namespace BlueForge.Services.Protocols
{
    /// <summary>
    /// Samsung Galaxy Buds SPP/RFCOMM protocol (verified against timschneeb/GalaxyBudsClient).
    /// </summary>
    public static class SamsungProtocol
    {
        public static readonly Guid SppNewUuid = new Guid("2e73a4ad-332d-41fc-90e2-16bef06523f2");

        private const byte Som = 0xFD;
        private const byte Eom = 0xDD;

        public const byte MsgNoiseControlsUpdate = 119; // 0x77
        public const byte MsgNoiseControls = 120;       // 0x78
        public const byte MsgSetAmbientMode = 128;      // 0x80 (Buds+)
        public const byte MsgSetNoiseReduction = 152;   // 0x98 (Buds Live)

        // CRC-16 CCITT table matching GalaxyBudsClient/Utils/Crc16.cs (poly 0x1021, init 0)
        private static readonly int[] Crc16Tab =
        {
            0, 4129, 8258, 12387, 16516, 20645, 24774, 28903, 33032, 37161, 41290,
            45419, 49548, 53677, 57806, 61935, 4657, 528, 12915, 8786, 21173, 17044, 29431, 25302,
            37689, 33560, 45947, 41818, 54205, 50076, 62463, 58334, 9314, 13379, 1056, 5121, 25830,
            29895, 17572, 21637, 42346, 46411, 34088, 38153, 58862, 62927, 50604, 54669, 13907,
            9842, 5649, 1584, 30423, 26358, 22165, 18100, 46939, 42874, 38681, 34616, 63455, 59390,
            55197, 51132, 18628, 22757, 26758, 30887, 2112, 6241, 10242, 14371, 51660, 55789,
            59790, 63919, 35144, 39273, 43274, 47403, 23285, 19156, 31415, 27286, 6769, 2640,
            14899, 10770, 56317, 52188, 64447, 60318, 39801, 35672, 47931, 43802, 27814, 31879,
            19684, 23749, 11298, 15363, 3168, 7233, 60846, 64911, 52716, 56781, 44330, 48395,
            36200, 40265, 32407, 28342, 24277, 20212, 15891, 11826, 7761, 3696, 65439, 61374,
            57309, 53244, 48923, 44858, 40793, 36728, 37256, 33193, 45514, 41451, 53516, 49453,
            61774, 57711, 4224, 161, 12482, 8419, 20484, 16421, 28742, 24679, 33721, 37784, 41979,
            46042, 49981, 54044, 58239, 62302, 689, 4752, 8947, 13010, 16949, 21012, 25207, 29270,
            46570, 42443, 38312, 34185, 62830, 58703, 54572, 50445, 13538, 9411, 5280, 1153, 29798,
            25671, 21540, 17413, 42971, 47098, 34713, 38840, 59231, 63358, 50973, 55100, 9939,
            14066, 1681, 5808, 26199, 30326, 17941, 22068, 55628, 51565, 63758, 59695, 39368,
            35305, 47498, 43435, 22596, 18533, 30726, 26663, 6336, 2273, 14466, 10403, 52093,
            56156, 60223, 64286, 35833, 39896, 43963, 48026, 19061, 23124, 27191, 31254, 2801,
            6864, 10931, 14994, 64814, 60687, 56684, 52557, 48554, 44427, 40424, 36297, 31782,
            27655, 23652, 19525, 15522, 11395, 7392, 3265, 61215, 65342, 53085, 57212, 44955,
            49082, 36825, 40952, 28183, 32310, 20053, 24180, 11923, 16050, 3793, 7920
        };

        public static ushort ComputeCrc16(byte msgId, byte[] payload)
        {
            byte[] data = payload ?? new byte[0];
            int crc = Crc16Tab[((0 >> 8) ^ msgId) & 0xFF];
            for (int i = 0; i < data.Length; i++)
                crc = (Crc16Tab[((crc >> 8) ^ data[i]) & 0xFF] ^ (crc << 8)) & 0xFFFF;
            return (ushort)(crc & 0xFFFF);
        }

        public static byte[] EncodePacket(byte msgId, byte[] payload)
        {
            byte[] data = payload ?? new byte[0];
            int size = 1 + data.Length + 2; // msgId + payload + crc16
            ushort crc = ComputeCrc16(msgId, data);

            var frame = new byte[1 + 2 + size + 1];
            frame[0] = Som;
            frame[1] = (byte)(size & 0xFF);
            frame[2] = (byte)((size >> 8) & 0xFF);
            frame[3] = msgId;
            if (data.Length > 0)
                Buffer.BlockCopy(data, 0, frame, 4, data.Length);
            frame[4 + data.Length] = (byte)(crc & 0xFF);
            frame[5 + data.Length] = (byte)((crc >> 8) & 0xFF);
            frame[frame.Length - 1] = Eom;
            return frame;
        }

        public static bool TryDecodePacket(byte[] frame, out byte msgId, out byte[] payload)
        {
            msgId = 0;
            payload = null;
            if (frame == null || frame.Length < 7) return false;
            if (frame[0] != Som || frame[frame.Length - 1] != Eom) return false;

            int rawHeader = frame[1] | (frame[2] << 8);
            int size = rawHeader & 0x03FF; // strip fragment (bit 13) & response (bit 12) flags
            if (size < 3 || 1 + 2 + size + 1 != frame.Length) return false;

            msgId = frame[3];
            int payloadLen = size - 3;
            payload = new byte[payloadLen];
            if (payloadLen > 0)
                Buffer.BlockCopy(frame, 4, payload, 0, payloadLen);

            ushort expectedCrc = ComputeCrc16(msgId, payload);
            ushort actualCrc = (ushort)(frame[4 + payloadLen] | (frame[5 + payloadLen] << 8));
            return expectedCrc == actualCrc;
        }

        public static byte[] BuildSetNoiseControls(string deviceName, AmbientMode mode)
        {
            string lower = (deviceName ?? string.Empty).ToLowerInvariant();
            if (lower.Contains("buds live"))
            {
                byte on = (mode == AmbientMode.NoiseCanceling) ? (byte)1 : (byte)0;
                return EncodePacket(MsgSetNoiseReduction, new byte[] { on });
            }
            if (lower.Contains("buds+"))
            {
                byte on = (mode == AmbientMode.Transparency) ? (byte)1 : (byte)0;
                return EncodePacket(MsgSetAmbientMode, new byte[] { on });
            }

            // NoiseControlModes: Off=0, NoiseReduction=1, AmbientSound=2, Adaptive=3
            byte modeVal = 0;
            if (mode == AmbientMode.NoiseCanceling) modeVal = 1;
            else if (mode == AmbientMode.Transparency) modeVal = 2;
            return EncodePacket(MsgNoiseControls, new byte[] { modeVal });
        }

        public static List<Guid> DiscoverSamsungUuids(string macAddress)
        {
            var found = RfcommClient.DiscoverServiceUuids(macAddress);
            var ordered = new List<Guid>();
            if (found.Contains(SppNewUuid)) ordered.Add(SppNewUuid);
            if (found.Contains(RfcommClient.StandardSppUuid)) ordered.Add(RfcommClient.StandardSppUuid);
            if (!ordered.Contains(SppNewUuid)) ordered.Add(SppNewUuid);
            if (!ordered.Contains(RfcommClient.StandardSppUuid)) ordered.Add(RfcommClient.StandardSppUuid);
            return ordered;
        }

        public static AmbientStateResult ReadState(BluetoothDeviceInfo device, CancellationToken ct)
        {
            var res = new AmbientStateResult();
            string err;
            Guid usedUuid;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, DiscoverSamsungUuids(device.MacAddress), 2500, out usedUuid, out err))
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

                // Galaxy Buds emit status/noise-control frames shortly after connect
                var mode = WaitForNoiseControlUpdate(client, 1200);
                res.Success = true;
                res.CurrentMode = mode;
                return res;
            }
        }

        public static OperationResult SetMode(BluetoothDeviceInfo device, AmbientMode mode)
        {
            string err;
            Guid usedUuid;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, DiscoverSamsungUuids(device.MacAddress), 2500, out usedUuid, out err))
            {
                if (client == null)
                    return new OperationResult(false, "MsgAmbientFailed", err);

                string name = (device.OriginalName ?? "") + " " + (device.CurrentName ?? "");
                byte[] pkt = BuildSetNoiseControls(name, mode);
                if (!client.SendAll(pkt))
                    return new OperationResult(false, "MsgAmbientFailed", "Winsock error " + RfcommClient.LastError());

                WaitForNoiseControlUpdate(client, 900);
                return new OperationResult(true, "MsgAmbientApplied");
            }
        }

        private static AmbientMode? WaitForNoiseControlUpdate(RfcommClient client, int maxWaitMs)
        {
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

                while (acc.Count >= 7)
                {
                    int start = acc.IndexOf(Som);
                    if (start < 0)
                    {
                        acc.Clear();
                        break;
                    }
                    if (start > 0) acc.RemoveRange(0, start);
                    if (acc.Count < 4) break;

                    int rawHeader = acc[1] | (acc[2] << 8);
                    int size = rawHeader & 0x03FF;
                    int totalLen = 1 + 2 + size + 1;
                    if (size < 3 || totalLen > 1024)
                    {
                        acc.RemoveAt(0);
                        continue;
                    }
                    if (acc.Count < totalLen) break;

                    var frame = new byte[totalLen];
                    for (int i = 0; i < totalLen; i++)
                        frame[i] = acc[i];
                    acc.RemoveRange(0, totalLen);

                    byte msgId;
                    byte[] payload;
                    if (TryDecodePacket(frame, out msgId, out payload))
                    {
                        if (msgId == MsgNoiseControlsUpdate && payload != null && payload.Length >= 1)
                        {
                            if (payload[0] == 0) return AmbientMode.Normal;
                            if (payload[0] == 1) return AmbientMode.NoiseCanceling;
                            if (payload[0] == 2) return AmbientMode.Transparency;
                            if (payload[0] == 3) return AmbientMode.NoiseCanceling;
                        }
                    }
                }
            }
            return null;
        }
    }
}
