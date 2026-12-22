using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BlueForge.Models;

namespace BlueForge.Services
{
    public sealed class UpdateCheckResult
    {
        public bool HasUpdate { get; set; }
        public UpdateManifest Manifest { get; set; }
        public string ErrorMessage { get; set; }
    }

    public sealed class UpdateService
    {
        public const string LatestJsonUrl = "https://github.com/Erizz0611/BlueForge/releases/latest/download/latest.json";

        static UpdateService()
        {
            // Explicitly enable TLS 1.2 on .NET Framework 4.8
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;
        }

        public static string GetCurrentVersionString()
        {
            var asm = Assembly.GetExecutingAssembly();
            var infoAttr = asm.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
            if (infoAttr.Length > 0)
            {
                string v = ((AssemblyInformationalVersionAttribute)infoAttr[0]).InformationalVersion;
                if (!string.IsNullOrWhiteSpace(v))
                    return v.Trim().TrimStart('v', 'V');
            }
            var ver = asm.GetName().Version;
            return string.Format("{0}.{1}.{2}", ver.Major, ver.Minor, ver.Build);
        }

        public static string GetCurrentExecutablePath()
        {
            try
            {
                string p = Process.GetCurrentProcess().MainModule.FileName;
                if (!string.IsNullOrEmpty(p) && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            catch
            {
            }
            return Assembly.GetExecutingAssembly().Location;
        }

        public static void CleanupOldBinary()
        {
            try
            {
                string exePath = GetCurrentExecutablePath();
                if (string.IsNullOrEmpty(exePath)) return;
                string oldPath = exePath + ".old";
                if (File.Exists(oldPath))
                    File.Delete(oldPath);
            }
            catch
            {
            }
        }

        public Task<UpdateCheckResult> CheckForUpdateAsync(string currentVersion, bool silent)
        {
            return Task.Run(() =>
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(LatestJsonUrl);
                    req.Method = "GET";
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 8000;
                    req.AllowAutoRedirect = true;
                    req.UserAgent = "BlueForge/" + currentVersion;
                    req.Accept = "application/json";

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var stream = resp.GetResponseStream())
                    {
                        if (stream == null)
                            return new UpdateCheckResult { ErrorMessage = silent ? null : "Empty response" };

                        var serializer = new DataContractJsonSerializer(typeof(UpdateManifest));
                        var manifest = serializer.ReadObject(stream) as UpdateManifest;
                        if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
                            return new UpdateCheckResult { ErrorMessage = silent ? null : "Invalid manifest" };

                        bool newer = IsNewerVersion(manifest.Version, currentVersion);
                        return new UpdateCheckResult
                        {
                            HasUpdate = newer,
                            Manifest = manifest
                        };
                    }
                }
                catch (Exception ex)
                {
                    return new UpdateCheckResult
                    {
                        HasUpdate = false,
                        ErrorMessage = silent ? null : ex.Message
                    };
                }
            });
        }

        public Task<string> DownloadAndApplyUpdateAsync(
            UpdateManifest manifest,
            IProgress<int> progress,
            CancellationToken ct)
        {
            return Task.Run(() =>
            {
                if (manifest == null || string.IsNullOrWhiteSpace(manifest.DownloadUrl))
                    throw new InvalidOperationException("Missing update download URL.");

                string currentExe = GetCurrentExecutablePath();
                if (string.IsNullOrEmpty(currentExe) || !currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Cannot determine running executable path.");

                string newExe = currentExe + ".new";
                string oldExe = currentExe + ".old";

                try
                {
                    if (File.Exists(newExe))
                        File.Delete(newExe);

                    var req = (HttpWebRequest)WebRequest.Create(manifest.DownloadUrl);
                    req.Method = "GET";
                    req.Timeout = 20000;
                    req.ReadWriteTimeout = 20000;
                    req.AllowAutoRedirect = true;
                    req.UserAgent = "BlueForge/" + GetCurrentVersionString();

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var src = resp.GetResponseStream())
                    using (var dst = new FileStream(newExe, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        if (src == null)
                            throw new IOException("Empty download stream.");

                        long totalBytes = resp.ContentLength;
                        long readBytes = 0;
                        var buffer = new byte[16384];
                        int lastReported = -1;

                        while (true)
                        {
                            ct.ThrowIfCancellationRequested();
                            int n = src.Read(buffer, 0, buffer.Length);
                            if (n <= 0) break;
                            dst.Write(buffer, 0, n);
                            readBytes += n;

                            if (totalBytes > 0 && progress != null)
                            {
                                int pct = (int)Math.Min(100, (readBytes * 100L) / totalBytes);
                                if (pct != lastReported)
                                {
                                    lastReported = pct;
                                    progress.Report(pct);
                                }
                            }
                        }
                    }

                    // Verify SHA-256 before touching the running binary
                    string actualHash = ComputeSha256(newExe);
                    string expectedHash = (manifest.Sha256 ?? string.Empty).Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(expectedHash) ||
                        !string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(newExe);
                        throw new InvalidDataException("SHA-256 mismatch: expected " + expectedHash + ", got " + actualHash);
                    }

                    if (progress != null)
                        progress.Report(100);

                    // Zero-script self-swap: running exe -> .old, .new -> exe, launch new exe
                    if (File.Exists(oldExe))
                    {
                        try { File.Delete(oldExe); } catch { }
                    }
                    File.Move(currentExe, oldExe);
                    try
                    {
                        File.Move(newExe, currentExe);
                    }
                    catch
                    {
                        // Rollback if move fails
                        if (File.Exists(oldExe) && !File.Exists(currentExe))
                            File.Move(oldExe, currentExe);
                        throw;
                    }

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = currentExe,
                        UseShellExecute = true,
                        WorkingDirectory = Path.GetDirectoryName(currentExe) ?? Environment.CurrentDirectory
                    });

                    return currentExe;
                }
                catch
                {
                    if (File.Exists(newExe))
                    {
                        try { File.Delete(newExe); } catch { }
                    }
                    throw;
                }
            }, ct);
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                    sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool IsNewerVersion(string remote, string local)
        {
            Version rv, lv;
            string rClean = (remote ?? string.Empty).Trim().TrimStart('v', 'V');
            string lClean = (local ?? string.Empty).Trim().TrimStart('v', 'V');
            if (!Version.TryParse(NormalizeVersionString(rClean), out rv))
                return false;
            if (!Version.TryParse(NormalizeVersionString(lClean), out lv))
                return false;
            return rv > lv;
        }

        private static string NormalizeVersionString(string v)
        {
            int dash = v.IndexOf('-');
            if (dash > 0) v = v.Substring(0, dash);
            var parts = v.Split('.');
            if (parts.Length == 2) return v + ".0.0";
            if (parts.Length == 3) return v + ".0";
            return v;
        }
    }
}
