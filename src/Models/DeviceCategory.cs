using System;

namespace BlueForge.Models
{
    public enum DeviceCategory
    {
        Auto = 0,
        Headphones = 1,
        Mouse = 2,
        Keyboard = 3,
        Speaker = 4,
        Gamepad = 5,
        Phone = 6,
        Other = 7
    }

    public enum DeviceConnectionStatus
    {
        Connected = 0,
        Paired = 1,
        Ghost = 2
    }
}
