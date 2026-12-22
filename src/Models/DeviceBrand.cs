namespace BlueForge.Models
{
    public enum DeviceBrand
    {
        Unknown = 0,
        Soundcore = 1,
        Apple = 2,
        Sony = 3,
        Samsung = 4,
        JBL = 5,
        Bose = 6,
        Sennheiser = 7,
        Logitech = 8,
        UGREEN = 9,
        Xiaomi = 10
    }

    public enum AmbientMode
    {
        NoiseCanceling = 0,
        Transparency = 1,
        Normal = 2
    }

    public static class DeviceBrandHelper
    {
        public static bool SupportsAmbientControl(DeviceBrand brand)
        {
            switch (brand)
            {
                case DeviceBrand.Soundcore:
                case DeviceBrand.Sony:
                case DeviceBrand.Samsung:
                case DeviceBrand.Bose:
                case DeviceBrand.Sennheiser:
                case DeviceBrand.Xiaomi:
                    return true;
                default:
                    return false;
            }
        }
    }
}
