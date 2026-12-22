using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace BlueForge.Models
{
    [DataContract]
    public sealed class SavedDeviceRecord
    {
        [DataMember(Name = "originalName", EmitDefaultValue = false)]
        public string OriginalName { get; set; }

        [DataMember(Name = "customName", EmitDefaultValue = false)]
        public string CustomName { get; set; }

        [DataMember(Name = "note", EmitDefaultValue = false)]
        public string Note { get; set; }

        [DataMember(Name = "category", EmitDefaultValue = false)]
        public string Category { get; set; }

        [DataMember(Name = "brand", EmitDefaultValue = false)]
        public string Brand { get; set; }

        [DataMember(Name = "updatedAtUtc", EmitDefaultValue = false)]
        public string UpdatedAtUtc { get; set; }

        public SavedDeviceRecord()
        {
            OriginalName = string.Empty;
            CustomName = string.Empty;
            Note = string.Empty;
            Category = DeviceCategory.Auto.ToString();
            Brand = string.Empty;
            UpdatedAtUtc = string.Empty;
        }
    }

    [DataContract]
    public sealed class AppConfig
    {
        [DataMember(Name = "language")]
        public string Language { get; set; }

        [DataMember(Name = "theme")]
        public string Theme { get; set; }

        [DataMember(Name = "hideGhosts", EmitDefaultValue = false)]
        public bool? HideGhosts { get; set; }

        [DataMember(Name = "advancedBrandEdit", EmitDefaultValue = false)]
        public bool? AdvancedBrandEdit { get; set; }

        [DataMember(Name = "devices")]
        public Dictionary<string, SavedDeviceRecord> Devices { get; set; }

        public AppConfig()
        {
            Language = "vi";
            Theme = "auto";
            HideGhosts = true;
            AdvancedBrandEdit = false;
            Devices = new Dictionary<string, SavedDeviceRecord>(StringComparer.OrdinalIgnoreCase);
        }

        public void EnsureInitialized()
        {
            if (string.IsNullOrWhiteSpace(Language))
                Language = "vi";
            if (string.IsNullOrWhiteSpace(Theme))
                Theme = "auto";
            if (!HideGhosts.HasValue)
                HideGhosts = true;
            if (!AdvancedBrandEdit.HasValue)
                AdvancedBrandEdit = false;
            if (Devices == null)
                Devices = new Dictionary<string, SavedDeviceRecord>(StringComparer.OrdinalIgnoreCase);
            else if (!(Devices.Comparer == StringComparer.OrdinalIgnoreCase))
                Devices = new Dictionary<string, SavedDeviceRecord>(Devices, StringComparer.OrdinalIgnoreCase);
        }
    }

    [DataContract]
    public sealed class ExportBundle
    {
        [DataMember(Name = "schemaVersion")]
        public int SchemaVersion { get; set; }

        [DataMember(Name = "appVersion")]
        public string AppVersion { get; set; }

        [DataMember(Name = "exportedAtUtc")]
        public string ExportedAtUtc { get; set; }

        [DataMember(Name = "devices")]
        public Dictionary<string, SavedDeviceRecord> Devices { get; set; }

        public ExportBundle()
        {
            SchemaVersion = 1;
            AppVersion = "1.0.0";
            ExportedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            Devices = new Dictionary<string, SavedDeviceRecord>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
