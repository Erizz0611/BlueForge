using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace BlueForge.Models
{
    public sealed class BluetoothDeviceInfo : INotifyPropertyChanged
    {
        private string _currentName = string.Empty;
        private string _originalName = string.Empty;
        private string _customName = string.Empty;
        private string _note = string.Empty;
        private string _protocol = "Classic";
        private DeviceConnectionStatus _status = DeviceConnectionStatus.Paired;
        private int? _batteryPercent;
        private DeviceCategory _detectedCategory = DeviceCategory.Other;
        private DeviceCategory _userCategory = DeviceCategory.Auto;
        private DeviceBrand _detectedBrand = DeviceBrand.Unknown;
        private DeviceBrand? _userBrand;
        private bool _hasPendingRestart;
        private bool _hasRegistryName;

        public event PropertyChangedEventHandler PropertyChanged;

        public string MacAddress { get; set; }
        public string RegistrySubKeyName { get; set; }
        public uint ClassOfDevice { get; set; }
        public bool IsRemembered { get; set; }
        public bool IsAuthenticated { get; set; }
        public bool HasRegistryEntry { get; set; }
        public List<string> PnpInstanceIds { get; private set; }
        public string ContainerId { get; set; }

        public BluetoothDeviceInfo()
        {
            MacAddress = string.Empty;
            RegistrySubKeyName = string.Empty;
            ContainerId = string.Empty;
            PnpInstanceIds = new List<string>();
        }

        public string FormattedMac
        {
            get
            {
                if (string.IsNullOrEmpty(MacAddress) || MacAddress.Length != 12)
                    return MacAddress ?? string.Empty;
                return string.Format("{0}:{1}:{2}:{3}:{4}:{5}",
                    MacAddress.Substring(0, 2),
                    MacAddress.Substring(2, 2),
                    MacAddress.Substring(4, 2),
                    MacAddress.Substring(6, 2),
                    MacAddress.Substring(8, 2),
                    MacAddress.Substring(10, 2));
            }
        }

        public string CurrentName
        {
            get { return _currentName; }
            set
            {
                var v = value ?? string.Empty;
                if (_currentName != v)
                {
                    _currentName = v;
                    Raise("CurrentName");
                    Raise("IsRenamed");
                    Raise("NeedsReapply");
                }
            }
        }

        public string OriginalName
        {
            get { return _originalName; }
            set
            {
                var v = value ?? string.Empty;
                if (_originalName != v)
                {
                    _originalName = v;
                    Raise("OriginalName");
                    Raise("IsRenamed");
                }
            }
        }

        public string CustomName
        {
            get { return _customName; }
            set
            {
                var v = value ?? string.Empty;
                if (_customName != v)
                {
                    _customName = v;
                    Raise("CustomName");
                    Raise("NeedsReapply");
                }
            }
        }

        public string Note
        {
            get { return _note; }
            set
            {
                var v = value ?? string.Empty;
                if (_note != v)
                {
                    _note = v;
                    Raise("Note");
                }
            }
        }

        public string Protocol
        {
            get { return _protocol; }
            set
            {
                var v = string.IsNullOrEmpty(value) ? "Unknown" : value;
                if (_protocol != v)
                {
                    _protocol = v;
                    Raise("Protocol");
                }
            }
        }

        public DeviceConnectionStatus Status
        {
            get { return _status; }
            set
            {
                if (_status != value)
                {
                    _status = value;
                    Raise("Status");
                }
            }
        }

        public int? BatteryPercent
        {
            get { return _batteryPercent; }
            set
            {
                if (_batteryPercent != value)
                {
                    _batteryPercent = value;
                    Raise("BatteryPercent");
                    Raise("BatteryText");
                }
            }
        }

        public string BatteryText
        {
            get
            {
                return _batteryPercent.HasValue
                    ? (_batteryPercent.Value.ToString() + "%")
                    : "—";
            }
        }

        public DeviceCategory DetectedCategory
        {
            get { return _detectedCategory; }
            set
            {
                if (_detectedCategory != value)
                {
                    _detectedCategory = value;
                    Raise("DetectedCategory");
                    Raise("EffectiveCategory");
                }
            }
        }

        public DeviceCategory UserCategory
        {
            get { return _userCategory; }
            set
            {
                if (_userCategory != value)
                {
                    _userCategory = value;
                    Raise("UserCategory");
                    Raise("EffectiveCategory");
                }
            }
        }

        public DeviceCategory EffectiveCategory
        {
            get
            {
                return _userCategory != DeviceCategory.Auto ? _userCategory : _detectedCategory;
            }
        }

        public DeviceBrand DetectedBrand
        {
            get { return _detectedBrand; }
            set
            {
                if (_detectedBrand != value)
                {
                    _detectedBrand = value;
                    Raise("DetectedBrand");
                    Raise("EffectiveBrand");
                }
            }
        }

        public DeviceBrand? UserBrand
        {
            get { return _userBrand; }
            set
            {
                if (_userBrand != value)
                {
                    _userBrand = value;
                    Raise("UserBrand");
                    Raise("EffectiveBrand");
                }
            }
        }

        public DeviceBrand EffectiveBrand
        {
            get
            {
                return _userBrand.HasValue ? _userBrand.Value : _detectedBrand;
            }
        }

        public bool HasRegistryName
        {
            get { return _hasRegistryName; }
            set
            {
                if (_hasRegistryName != value)
                {
                    _hasRegistryName = value;
                    Raise("HasRegistryName");
                }
            }
        }

        public bool IsRenamed
        {
            get
            {
                return !string.IsNullOrEmpty(_originalName)
                    && !string.Equals(_currentName, _originalName, StringComparison.Ordinal);
            }
        }

        public bool NeedsReapply
        {
            get
            {
                return !string.IsNullOrEmpty(_customName)
                    && !string.Equals(_currentName, _customName, StringComparison.Ordinal);
            }
        }

        public bool HasPendingRestart
        {
            get { return _hasPendingRestart; }
            set
            {
                if (_hasPendingRestart != value)
                {
                    _hasPendingRestart = value;
                    Raise("HasPendingRestart");
                }
            }
        }

        public void Raise(string name)
        {
            var handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
