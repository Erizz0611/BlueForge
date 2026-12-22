using System;
using System.Runtime.InteropServices;
using System.Text;

namespace BlueForge.Services
{
    internal static class NativeBluetooth
    {
        public const int ERROR_SUCCESS = 0;
        public const int ERROR_NO_MORE_ITEMS = 259;
        public const int ERROR_INSUFFICIENT_BUFFER = 122;
        public const int ERROR_MORE_DATA = 234;

        public const uint DIGCF_PRESENT = 0x00000002;
        public const uint DIGCF_ALLCLASSES = 0x00000004;

        public const uint SPDRP_FRIENDLYNAME = 0x0000000C;

        public const uint BLUETOOTH_SERVICE_DISABLE = 0x00;
        public const uint BLUETOOTH_SERVICE_ENABLE = 0x01;

        public const uint DEVPROP_TYPE_BOOLEAN = 0x00000011;
        public const uint DEVPROP_TYPE_BYTE = 0x00000003;
        public const uint DEVPROP_TYPE_GUID = 0x0000000D;
        public const uint DEVPROP_TYPE_STRING = 0x00000012;

        public const uint CM_REENUMERATE_NORMAL = 0x00000000;

        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        // Standard Bluetooth Service GUIDs
        public static readonly Guid AudioSinkServiceGuid = new Guid("0000110B-0000-1000-8000-00805F9B34FB");
        public static readonly Guid HandsfreeServiceGuid = new Guid("0000111E-0000-1000-8000-00805F9B34FB");
        public static readonly Guid HeadsetServiceGuid = new Guid("00001108-0000-1000-8000-00805F9B34FB");
        public static readonly Guid AVRemoteControlServiceGuid = new Guid("0000110E-0000-1000-8000-00805F9B34FB");
        public static readonly Guid HumanInterfaceDeviceServiceGuid = new Guid("00001124-0000-1000-8000-00805F9B34FB");

        // PnP DEVPROPKEYs
        public static readonly DEVPROPKEY DEVPKEY_Device_DeviceDesc =
            new DEVPROPKEY(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 2);

        public static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName =
            new DEVPROPKEY(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

        public static readonly DEVPROPKEY DEVPKEY_Device_ContainerId =
            new DEVPROPKEY(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);

        public static readonly DEVPROPKEY DEVPKEY_Device_IsConnected =
            new DEVPROPKEY(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 15);

        public static readonly DEVPROPKEY DEVPKEY_Bluetooth_Battery =
            new DEVPROPKEY(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);

        public static readonly DEVPROPKEY DEVPKEY_Bluetooth_DeviceAddressA =
            new DEVPROPKEY(new Guid("A92F26CA-EDA7-4B1D-9DB2-27B68AA5A2EB"), 1);

        public static readonly DEVPROPKEY DEVPKEY_Bluetooth_DeviceAddressB =
            new DEVPROPKEY(new Guid("2BD67D8B-8BEB-48D5-87E0-6CDA3428040A"), 1);

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEMTIME
        {
            public ushort wYear;
            public ushort wMonth;
            public ushort wDayOfWeek;
            public ushort wDay;
            public ushort wHour;
            public ushort wMinute;
            public ushort wSecond;
            public ushort wMilliseconds;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BLUETOOTH_FIND_RADIO_PARAMS
        {
            public uint dwSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BLUETOOTH_DEVICE_SEARCH_PARAMS
        {
            public uint dwSize;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fReturnAuthenticated;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fReturnRemembered;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fReturnUnknown;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fReturnConnected;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fIssueInquiry;
            public byte cTimeoutMultiplier;
            public IntPtr hRadio;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct BLUETOOTH_DEVICE_INFO
        {
            public uint dwSize;
            public ulong Address;
            public uint ulClassofDevice;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fConnected;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fRemembered;
            [MarshalAs(UnmanagedType.Bool)]
            public bool fAuthenticated;
            public SYSTEMTIME stLastSeen;
            public SYSTEMTIME stLastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
            public string szName;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;

            public DEVPROPKEY(Guid formatId, uint propertyId)
            {
                fmtid = formatId;
                pid = propertyId;
            }
        }

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        public static extern IntPtr BluetoothFindFirstRadio(
            ref BLUETOOTH_FIND_RADIO_PARAMS pbtfrp,
            out IntPtr phRadio);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BluetoothFindNextRadio(
            IntPtr hFind,
            out IntPtr phRadio);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BluetoothFindRadioClose(IntPtr hFind);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        public static extern IntPtr BluetoothFindFirstDevice(
            ref BLUETOOTH_DEVICE_SEARCH_PARAMS pbtsp,
            ref BLUETOOTH_DEVICE_INFO pbtdi);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BluetoothFindNextDevice(
            IntPtr hFind,
            ref BLUETOOTH_DEVICE_INFO pbtdi);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BluetoothFindDeviceClose(IntPtr hFind);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        public static extern uint BluetoothGetDeviceInfo(
            IntPtr hRadio,
            ref BLUETOOTH_DEVICE_INFO pbtdi);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        public static extern uint BluetoothUpdateDeviceRecord(
            ref BLUETOOTH_DEVICE_INFO pbtdi);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        public static extern uint BluetoothRemoveDevice(ref ulong pAddress);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        public static extern uint BluetoothEnumerateInstalledServices(
            IntPtr hRadio,
            ref BLUETOOTH_DEVICE_INFO pbtdi,
            ref uint pcServiceInout,
            [Out] Guid[] pGuidServices);

        [DllImport("BluetoothAPIs.dll", SetLastError = true)]
        public static extern uint BluetoothSetServiceState(
            IntPtr hRadio,
            ref BLUETOOTH_DEVICE_INFO pbtdi,
            ref Guid pGuidService,
            uint dwServiceFlags);

        [DllImport("SetupAPI.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SetupDiGetClassDevsW(
            IntPtr classGuid,
            string enumerator,
            IntPtr hwndParent,
            uint flags);

        [DllImport("SetupAPI.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiEnumDeviceInfo(
            IntPtr deviceInfoSet,
            uint memberIndex,
            ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("SetupAPI.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiGetDeviceInstanceIdW(
            IntPtr deviceInfoSet,
            ref SP_DEVINFO_DATA deviceInfoData,
            StringBuilder deviceInstanceId,
            int deviceInstanceIdSize,
            out int requiredSize);

        [DllImport("SetupAPI.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiGetDevicePropertyW(
            IntPtr deviceInfoSet,
            ref SP_DEVINFO_DATA deviceInfoData,
            ref DEVPROPKEY propertyKey,
            out uint propertyType,
            byte[] propertyBuffer,
            int propertyBufferSize,
            out int requiredSize,
            uint flags);

        [DllImport("SetupAPI.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiSetDeviceRegistryPropertyW(
            IntPtr deviceInfoSet,
            ref SP_DEVINFO_DATA deviceInfoData,
            uint property,
            byte[] propertyBuffer,
            int propertyBufferSize);

        [DllImport("SetupAPI.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiSetDevicePropertyW(
            IntPtr deviceInfoSet,
            ref SP_DEVINFO_DATA deviceInfoData,
            ref DEVPROPKEY propertyKey,
            uint propertyType,
            byte[] propertyBuffer,
            int propertyBufferSize,
            uint flags);

        [DllImport("SetupAPI.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode)]
        public static extern uint CM_Locate_DevNodeW(
            out uint pdnDevInst,
            string pDeviceID,
            uint ulFlags);

        [DllImport("CfgMgr32.dll")]
        public static extern uint CM_Reenumerate_DevNode(
            uint dnDevInst,
            uint ulFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);
    }
}
