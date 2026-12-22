using System.Runtime.Serialization;

namespace BlueForge.Models
{
    [DataContract]
    public sealed class UpdateManifest
    {
        [DataMember(Name = "version")]
        public string Version { get; set; }

        [DataMember(Name = "downloadUrl")]
        public string DownloadUrl { get; set; }

        [DataMember(Name = "sha256")]
        public string Sha256 { get; set; }

        [DataMember(Name = "changelog")]
        public string Changelog { get; set; }

        [DataMember(Name = "publishedAt")]
        public string PublishedAt { get; set; }

        public UpdateManifest()
        {
            Version = string.Empty;
            DownloadUrl = string.Empty;
            Sha256 = string.Empty;
            Changelog = string.Empty;
            PublishedAt = string.Empty;
        }
    }
}
