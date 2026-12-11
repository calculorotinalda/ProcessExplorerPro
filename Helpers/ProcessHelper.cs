using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography.X509Certificates;

namespace ProcessExplorerPro.Helpers
{
    public static class ProcessHelper
    {
        // Cache digital signatures by file path so we don't re-read/parse 250+ EXEs from disk every tick
        private static readonly ConcurrentDictionary<string, (bool IsSigned, string Publisher, string CertificateDetails)> _signatureCache
            = new(StringComparer.OrdinalIgnoreCase);

        private static readonly ConcurrentDictionary<string, string> _fileDescriptionCache
            = new(StringComparer.OrdinalIgnoreCase);

        public static string GetFileDescription(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return string.Empty;

            return _fileDescriptionCache.GetOrAdd(filePath, path =>
            {
                if (!File.Exists(path)) return string.Empty;
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(path);
                    return fvi.FileDescription?.Trim() ?? string.Empty;
                }
                catch
                {
                    return string.Empty;
                }
            });
        }

        public static (bool IsSigned, string Publisher, string CertificateDetails) GetDigitalSignature(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return (false, "Unsigned", "File not found");
            }

            return _signatureCache.GetOrAdd(filePath, path =>
            {
                if (!File.Exists(path))
                {
                    return (false, "Unsigned", "File not found");
                }

                try
                {
                    using var cert2 = X509CertificateLoader.LoadCertificateFromFile(path);
                    string publisher = cert2.SubjectName.Name;

                    if (publisher.Contains("CN="))
                    {
                        int start = publisher.IndexOf("CN=") + 3;
                        int end = publisher.IndexOf(',', start);
                        publisher = end > start
                            ? publisher.Substring(start, end - start)
                            : publisher.Substring(start);
                    }

                    return (true, publisher, $"Issuer: {cert2.IssuerName.Name}, Serial: {cert2.SerialNumber}");
                }
                catch
                {
                    return (false, "Unsigned", "No valid digital signature found");
                }
            });
        }

        public static List<string> GetLoadedModules(int processId)
        {
            var modules = new List<string>();
            try
            {
                using var process = Process.GetProcessById(processId);
                foreach (ProcessModule module in process.Modules)
                {
                    if (module.FileName != null)
                        modules.Add(module.FileName);
                }
            }
            catch (Exception ex)
            {
                modules.Add($"Access Denied ({ex.Message}). Run as Administrator to view dlls.");
            }
            return modules;
        }

        public static List<ProcessThreadInfo> GetProcessThreads(int processId)
        {
            var threads = new List<ProcessThreadInfo>();
            try
            {
                using var process = Process.GetProcessById(processId);
                foreach (ProcessThread thread in process.Threads)
                {
                    string startTimeStr = "N/A";
                    try { startTimeStr = thread.StartTime.ToString("yyyy-MM-dd HH:mm:ss"); } catch { }

                    threads.Add(new ProcessThreadInfo
                    {
                        Id = thread.Id,
                        State = thread.ThreadState.ToString(),
                        Priority = thread.PriorityLevel.ToString(),
                        StartTime = startTimeStr,
                        BasePriority = thread.BasePriority,
                        CurrentPriority = thread.CurrentPriority
                    });
                }
            }
            catch (Exception ex)
            {
                threads.Add(new ProcessThreadInfo
                {
                    Id = -1,
                    State = "Access Denied",
                    Priority = ex.Message,
                    StartTime = "N/A"
                });
            }
            return threads;
        }
    }

    public class ProcessThreadInfo
    {
        public int Id { get; set; }
        public string State { get; set; } = string.Empty;
        public string Priority { get; set; } = string.Empty;
        public string StartTime { get; set; } = string.Empty;
        public int BasePriority { get; set; }
        public int CurrentPriority { get; set; }
    }
}
