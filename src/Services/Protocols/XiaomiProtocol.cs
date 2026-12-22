using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using BlueForge.Models;

namespace BlueForge.Services.Protocols
{
    /// <summary>
    /// Xiaomi / Redmi Buds RFCOMM protocol (Redmi Buds 3 Pro - 8 series).
    /// Framing, opcodes, and SAFER+ auth verified against Apechi/XiaomayEarbudsWin (Gadgetbridge port).
    /// </summary>
    public static class XiaomiProtocol
    {
        public static readonly Guid ServiceUuid = new Guid("0000fd2d-0000-1000-8000-00805f9b34fb");

        private static readonly byte[] Header = { 0xFE, 0xDC, 0xBA };
        private const byte Trailer = 0xEF;

        public const byte TypePhoneRequest = 0xC4;
        public const byte TypeResponse = 0x04;
        public const byte TypeEarbudsRequest = 0xC0;
        public const byte TypeEarbudsNotify = 0xC7;

        public const byte OpcodeGetDeviceInfo = 0x02;
        public const byte OpcodeAnc = 0x08;
        public const byte OpcodeAuthChallenge = 0x50;
        public const byte OpcodeAuthConfirm = 0x51;

        public sealed class XiaomiFrame
        {
            public byte MsgType;
            public byte Opcode;
            public byte Seq;
            public byte[] Payload;

            public bool IsRequest { get { return (MsgType & 0x40) != 0; } }
        }

        public static byte[] EncodeFrame(byte msgType, byte opcode, byte seq, byte[] payload)
        {
            byte[] data = payload ?? new byte[0];
            bool isReq = (msgType & 0x40) != 0;
            int sizeAdd = isReq ? 1 : 2;
            int payloadLen = data.Length + sizeAdd;

            var buf = new byte[payloadLen + 8];
            buf[0] = Header[0];
            buf[1] = Header[1];
            buf[2] = Header[2];
            buf[3] = msgType;
            buf[4] = opcode;
            buf[5] = (byte)((payloadLen >> 8) & 0xFF);
            buf[6] = (byte)(payloadLen & 0xFF);

            int idx = 7;
            if (!isReq)
                buf[idx++] = 0x00;
            buf[idx++] = seq;
            if (data.Length > 0)
                Buffer.BlockCopy(data, 0, buf, idx, data.Length);
            buf[buf.Length - 1] = Trailer;
            return buf;
        }

        public static bool TryDecodeFrame(List<byte> buffer, out XiaomiFrame frame)
        {
            frame = null;
            while (buffer.Count > 0)
            {
                int start = -1;
                for (int i = 0; i <= buffer.Count - 3; i++)
                {
                    if (buffer[i] == Header[0] && buffer[i + 1] == Header[1] && buffer[i + 2] == Header[2])
                    {
                        start = i;
                        break;
                    }
                }

                if (start < 0)
                {
                    int keep = Math.Min(2, buffer.Count);
                    if (buffer.Count > keep)
                        buffer.RemoveRange(0, buffer.Count - keep);
                    return false;
                }

                if (start > 0)
                    buffer.RemoveRange(0, start);
                if (buffer.Count < 7)
                    return false;

                byte msgType = buffer[3];
                bool isReq = (msgType & 0x40) != 0;
                int declared = (buffer[5] << 8) | buffer[6];
                int minDeclared = isReq ? 1 : 2;
                if (declared < minDeclared || declared + 8 > 4096)
                {
                    buffer.RemoveRange(0, 3);
                    continue;
                }

                int total = declared + 8;
                if (buffer.Count < total)
                    return false;

                if (buffer[total - 1] != Trailer)
                {
                    buffer.RemoveRange(0, 3);
                    continue;
                }

                int payloadOffset = 3 + (isReq ? 5 : 6);
                byte seq = buffer[payloadOffset - 1];
                int payloadLen = total - 1 - payloadOffset;
                var payload = new byte[payloadLen];
                for (int i = 0; i < payloadLen; i++)
                    payload[i] = buffer[payloadOffset + i];

                frame = new XiaomiFrame
                {
                    MsgType = msgType,
                    Opcode = buffer[4],
                    Seq = seq,
                    Payload = payload
                };
                buffer.RemoveRange(0, total);
                return true;
            }
            return false;
        }

        public static byte[] BuildSetAncPayload(AmbientMode mode)
        {
            // AncMode: Off=0x00, NoiseCancelling=0x01, Transparency=0x02
            byte code = 0x00;
            if (mode == AmbientMode.NoiseCanceling) code = 0x01;
            else if (mode == AmbientMode.Transparency) code = 0x02;
            return new byte[] { 0x02, 0x04, code };
        }

        public static byte[] ComputeChallengeResponse(byte[] challenge)
        {
            return SaferPlus.ComputeChallengeResponse(challenge);
        }

        public static List<Guid> DiscoverXiaomiUuids(string macAddress)
        {
            var found = RfcommClient.DiscoverServiceUuids(macAddress);
            var ordered = new List<Guid>();
            if (found.Contains(ServiceUuid)) ordered.Add(ServiceUuid);
            if (!ordered.Contains(ServiceUuid)) ordered.Add(ServiceUuid);
            if (!ordered.Contains(RfcommClient.StandardSppUuid)) ordered.Add(RfcommClient.StandardSppUuid);
            return ordered;
        }

        public static AmbientStateResult ReadState(BluetoothDeviceInfo device, CancellationToken ct)
        {
            var res = new AmbientStateResult();
            string err;
            Guid used;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, DiscoverXiaomiUuids(device.MacAddress), 2500, out used, out err))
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

                byte seq = 0;
                if (!PerformAuth(client, ref seq))
                {
                    res.ErrorDetail = "Xiaomi auth failed";
                    return res;
                }

                res.Success = true;
                return res;
            }
        }

        public static OperationResult SetMode(BluetoothDeviceInfo device, AmbientMode mode)
        {
            string err;
            Guid used;
            using (var client = RfcommClient.ConnectByUuids(device.MacAddress, DiscoverXiaomiUuids(device.MacAddress), 2500, out used, out err))
            {
                if (client == null)
                    return new OperationResult(false, "MsgAmbientFailed", err);

                byte seq = 0;
                if (!PerformAuth(client, ref seq))
                    return new OperationResult(false, "MsgAmbientFailed", "Xiaomi auth handshake failed");

                byte[] cmd = EncodeFrame(TypePhoneRequest, OpcodeAnc, seq++, BuildSetAncPayload(mode));
                if (!client.SendAll(cmd))
                    return new OperationResult(false, "MsgAmbientFailed", "Winsock error " + RfcommClient.LastError());

                // Briefly wait for ACK
                var acc = new List<byte>();
                WaitForFrame(client, acc, OpcodeAnc, TypeResponse, 1000);
                return new OperationResult(true, "MsgAmbientApplied");
            }
        }

        private static bool PerformAuth(RfcommClient client, ref byte seq)
        {
            var acc = new List<byte>();
            var rnd = new byte[16];
            using (var rng = new RNGCryptoServiceProvider())
                rng.GetBytes(rnd);

            var initPayload = new byte[17];
            initPayload[0] = 0x01;
            Buffer.BlockCopy(rnd, 0, initPayload, 1, 16);

            if (!client.SendAll(EncodeFrame(TypePhoneRequest, OpcodeAuthChallenge, seq++, initPayload)))
                return false;

            var deadline = DateTime.UtcNow.AddMilliseconds(3500);
            var buf = new byte[512];
            bool gotConfirm = false;
            bool sentConfirm = false;

            while (DateTime.UtcNow < deadline && !gotConfirm)
            {
                int rem = (int)Math.Max(150, (deadline - DateTime.UtcNow).TotalMilliseconds);
                int n = client.Receive(buf, Math.Min(rem, 900));
                if (n <= 0) break;

                for (int i = 0; i < n; i++)
                    acc.Add(buf[i]);

                XiaomiFrame f;
                while (TryDecodeFrame(acc, out f))
                {
                    if (f.Opcode == OpcodeAuthChallenge && f.MsgType == TypeEarbudsRequest && f.Payload.Length >= 17)
                    {
                        var challenge = new byte[16];
                        Buffer.BlockCopy(f.Payload, 1, challenge, 0, 16);
                        byte[] answer = SaferPlus.ComputeChallengeResponse(challenge);
                        var respPayload = new byte[17];
                        respPayload[0] = 0x01;
                        Buffer.BlockCopy(answer, 0, respPayload, 1, 16);
                        client.SendAll(EncodeFrame(TypeResponse, OpcodeAuthChallenge, f.Seq, respPayload));

                        if (!sentConfirm)
                        {
                            sentConfirm = true;
                            client.SendAll(EncodeFrame(TypePhoneRequest, OpcodeAuthConfirm, seq++, new byte[] { 0x01, 0x00 }));
                        }
                    }
                    else if (f.Opcode == OpcodeAuthConfirm && f.MsgType == TypeEarbudsRequest)
                    {
                        client.SendAll(EncodeFrame(TypeResponse, OpcodeAuthConfirm, f.Seq, new byte[] { 0x01 }));
                        gotConfirm = true;
                    }
                    else if (f.Opcode == OpcodeAuthConfirm && f.MsgType == TypeResponse)
                    {
                        gotConfirm = true;
                    }
                }
            }

            return gotConfirm;
        }

        private static XiaomiFrame WaitForFrame(RfcommClient client, List<byte> acc, byte opcode, byte msgType, int maxWaitMs)
        {
            var buf = new byte[512];
            var deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);
            while (DateTime.UtcNow < deadline)
            {
                int rem = (int)Math.Max(150, (deadline - DateTime.UtcNow).TotalMilliseconds);
                int n = client.Receive(buf, Math.Min(rem, 700));
                if (n <= 0) break;

                for (int i = 0; i < n; i++)
                    acc.Add(buf[i]);

                XiaomiFrame f;
                while (TryDecodeFrame(acc, out f))
                {
                    if (f.Opcode == opcode && f.MsgType == msgType)
                        return f;
                }
            }
            return null;
        }

        /// <summary>
        /// Custom Bluetooth SAFER+ (128-bit key, 8 rounds) used by Xiaomi/Redmi Buds authentication.
        /// </summary>
        private static class SaferPlus
        {
            private const uint Pattern = 0x9999;
            private const int BlockSize = 16;

            private static readonly byte[] Seq =
            {
                0x11, 0x22, 0x33, 0x33, 0x22, 0x11, 0x11, 0x22,
                0x33, 0x33, 0x22, 0x11, 0x11, 0x22, 0x33, 0x33
            };

            private static readonly int[,] Coefficients =
            {
                { 2,1,1,1,4,2,1,1,2,2,4,2,4,4,16,8 },
                { 2,1,1,1,4,2,1,1,1,1,2,1,2,2,8,4 },
                { 1,1,4,2,2,2,4,2,16,8,4,4,2,1,1,1 },
                { 1,1,4,2,1,1,2,1,8,4,2,2,2,1,1,1 },
                { 16,8,2,2,4,2,4,4,1,1,4,2,1,1,2,1 },
                { 8,4,1,1,2,1,2,2,1,1,4,2,1,1,2,1 },
                { 2,2,4,2,4,4,16,8,2,1,1,1,4,2,1,1 },
                { 1,1,2,1,2,2,8,4,2,1,1,1,4,2,1,1 },
                { 4,2,4,4,16,8,2,2,1,1,2,1,1,1,4,2 },
                { 2,1,2,2,8,4,1,1,1,1,2,1,1,1,4,2 },
                { 4,4,16,8,1,1,2,1,4,2,1,1,4,2,2,2 },
                { 2,2,8,4,1,1,2,1,4,2,1,1,2,1,1,1 },
                { 1,1,2,1,1,1,4,2,4,4,16,8,2,2,4,2 },
                { 1,1,2,1,1,1,4,2,2,2,8,4,1,1,2,1 },
                { 4,2,1,1,2,1,1,1,4,2,2,2,16,8,4,4 },
                { 4,2,1,1,2,1,1,1,2,1,1,1,8,4,2,2 }
            };

            private static readonly byte[,] BiasMatrix = new byte[BlockSize, BlockSize];
            private static readonly byte[] ExpTab = new byte[256];
            private static readonly byte[] LogTab = new byte[256];

            static SaferPlus()
            {
                for (int i = 0; i < BlockSize; i++)
                {
                    for (int j = 0; j < BlockSize; j++)
                    {
                        int exponent = 17 * (i + 2) + (j + 1);
                        int inner = PowMod(45, exponent, 257);
                        int outer = PowMod(45, inner, 257);
                        BiasMatrix[i, j] = (byte)(outer % 256);
                    }
                }

                for (int i = 0; i < 256; i++)
                {
                    int exp = PowMod(45, i, 257);
                    ExpTab[i] = (i == 128) ? (byte)0 : (byte)(exp % 256);
                }

                LogTab[0] = 128;
                for (int i = 0; i < 256; i++)
                {
                    int exp = PowMod(45, i, 257);
                    if (exp != 256)
                        LogTab[exp] = (byte)(i % 256);
                }
            }

            public static byte[] ComputeChallengeResponse(byte[] challenge)
            {
                if (challenge == null || challenge.Length != BlockSize)
                    throw new ArgumentException("Challenge must be 16 bytes.");

                byte[][] keys = KeySchedule(challenge);
                return Encrypt(Seq, keys);
            }

            private static byte[][] KeySchedule(byte[] challenge)
            {
                var keyInit = new byte[BlockSize];
                Buffer.BlockCopy(challenge, 0, keyInit, 0, BlockSize);
                keyInit[15] ^= 6;

                var reg = new byte[17];
                Buffer.BlockCopy(keyInit, 0, reg, 0, BlockSize);
                byte xorAll = 0;
                for (int i = 0; i < BlockSize; i++)
                    xorAll ^= keyInit[i];
                reg[16] = xorAll;

                var keys = new byte[17][];
                keys[0] = keyInit;

                for (int keyIdx = 1; keyIdx < 17; keyIdx++)
                {
                    for (int r = 0; r < 17; r++)
                        reg[r] = (byte)((reg[r] >> 5) | (reg[r] << 3));

                    keys[keyIdx] = new byte[BlockSize];
                    for (int i = 0; i < BlockSize; i++)
                        keys[keyIdx][i] = (byte)(reg[(keyIdx + i) % 17] + BiasMatrix[keyIdx - 1, i]);
                }
                return keys;
            }

            private static byte[] Encrypt(byte[] plaintext, byte[][] keys)
            {
                var ct = new byte[BlockSize];
                Buffer.BlockCopy(plaintext, 0, ct, 0, BlockSize);
                var copy = new byte[BlockSize];

                for (int round = 0; round < 8; round++)
                {
                    if (round == 2)
                    {
                        for (int i = 0; i < BlockSize; i++)
                            ct[i] = XorOrAdd(ct[i], plaintext[i], i);
                    }
                    for (int i = 0; i < BlockSize; i++)
                        ct[i] = XorOrAdd(ct[i], keys[round * 2][i], i);
                    for (int i = 0; i < BlockSize; i++)
                        ct[i] = PatternBit(i) ? ExpTab[ct[i]] : LogTab[ct[i]];
                    for (int i = 0; i < BlockSize; i++)
                        ct[i] = PatternBit(i)
                            ? (byte)(keys[round * 2 + 1][i] + ct[i])
                            : (byte)(keys[round * 2 + 1][i] ^ ct[i]);

                    Buffer.BlockCopy(ct, 0, copy, 0, BlockSize);
                    for (int i = 0; i < BlockSize; i++)
                    {
                        int sum = 0;
                        for (int j = 0; j < BlockSize; j++)
                            sum += Coefficients[i, j] * (sbyte)copy[j];
                        ct[i] = (byte)(sum & 0xFF);
                    }
                }

                for (int i = 0; i < BlockSize; i++)
                {
                    ct[i] = PatternBit(i)
                        ? (byte)(keys[16][i] ^ ct[i])
                        : (byte)(keys[16][i] + ct[i]);
                }
                return ct;
            }

            private static bool PatternBit(int i)
            {
                return (Pattern & (1u << i)) != 0;
            }

            private static byte XorOrAdd(byte a, byte b, int i)
            {
                return PatternBit(i) ? (byte)(a ^ b) : (byte)(a + b);
            }

            private static int PowMod(int baseVal, int exp, int modulus)
            {
                long result = 1;
                long b = baseVal % modulus;
                int e = exp;
                while (e > 0)
                {
                    if ((e & 1) == 1)
                        result = (result * b) % modulus;
                    b = (b * b) % modulus;
                    e >>= 1;
                }
                return (int)result;
            }
        }
    }
}
