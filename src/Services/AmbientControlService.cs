using System;
using System.Threading;
using System.Threading.Tasks;
using BlueForge.Models;
using BlueForge.Services.Protocols;

namespace BlueForge.Services
{
    /// <summary>
    /// Multi-brand RFCOMM dispatcher for ANC / Transparency / Normal control across
    /// Soundcore, Sony, Samsung, Bose, Sennheiser, and Xiaomi/Redmi.
    /// </summary>
    public sealed class AmbientControlService
    {
        public Task<AmbientStateResult> ReadStateAsync(BluetoothDeviceInfo device, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var empty = new AmbientStateResult();
                if (device == null || !DeviceBrandHelper.SupportsAmbientControl(device.EffectiveBrand))
                {
                    empty.ErrorDetail = "Unsupported brand";
                    return empty;
                }

                try
                {
                    switch (device.EffectiveBrand)
                    {
                        case DeviceBrand.Soundcore:
                            return SoundcoreProtocol.ReadState(device, ct);
                        case DeviceBrand.Sony:
                            return SonyProtocol.ReadState(device, ct);
                        case DeviceBrand.Samsung:
                            return SamsungProtocol.ReadState(device, ct);
                        case DeviceBrand.Bose:
                            return BoseProtocol.ReadState(device, ct);
                        case DeviceBrand.Sennheiser:
                            return SennheiserProtocol.ReadState(device, ct);
                        case DeviceBrand.Xiaomi:
                            return XiaomiProtocol.ReadState(device, ct);
                        default:
                            empty.ErrorDetail = "Unsupported brand";
                            return empty;
                    }
                }
                catch (Exception ex)
                {
                    empty.ErrorDetail = ex.Message;
                    return empty;
                }
            }, ct);
        }

        public Task<OperationResult> SetAmbientModeAsync(BluetoothDeviceInfo device, AmbientMode mode)
        {
            return Task.Run(() =>
            {
                if (device == null || !DeviceBrandHelper.SupportsAmbientControl(device.EffectiveBrand))
                    return new OperationResult(false, "MsgAmbientFailed", "Unsupported brand");

                try
                {
                    switch (device.EffectiveBrand)
                    {
                        case DeviceBrand.Soundcore:
                            return SoundcoreProtocol.SetMode(device, mode);
                        case DeviceBrand.Sony:
                            return SonyProtocol.SetMode(device, mode);
                        case DeviceBrand.Samsung:
                            return SamsungProtocol.SetMode(device, mode);
                        case DeviceBrand.Bose:
                            return BoseProtocol.SetMode(device, mode);
                        case DeviceBrand.Sennheiser:
                            return SennheiserProtocol.SetMode(device, mode);
                        case DeviceBrand.Xiaomi:
                            return XiaomiProtocol.SetMode(device, mode);
                        default:
                            return new OperationResult(false, "MsgAmbientFailed", "Unsupported brand");
                    }
                }
                catch (Exception ex)
                {
                    return new OperationResult(false, "MsgAmbientFailed", ex.Message);
                }
            });
        }
    }
}
