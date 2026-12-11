using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using ProcessExplorerPro.Models;

namespace ProcessExplorerPro.Helpers
{
    public static class WinApi
    {
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;
        public const uint PROCESS_VM_READ = 0x0010;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetProcessHandleCount(IntPtr hProcess, out uint pdwHandleCount);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        public const uint TOKEN_QUERY = 0x0008;

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool GetTokenInformation(
            IntPtr TokenHandle,
            int TokenInformationClass,
            IntPtr TokenInformation,
            int TokenInformationLength,
            out int ReturnLength);

        // TokenInformationClass values
        public const int TokenIntegrityLevel = 25;

        [StructLayout(LayoutKind.Sequential)]
        public struct SID_AND_ATTRIBUTES
        {
            public IntPtr Sid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct TOKEN_MANDATORY_LABEL
        {
            public SID_AND_ATTRIBUTES Label;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

        public const uint SECURITY_MANDATORY_UNTRUSTED_RID = 0x00000000;
        public const uint SECURITY_MANDATORY_LOW_RID = 0x00001000;
        public const uint SECURITY_MANDATORY_MEDIUM_RID = 0x00002000;
        public const uint SECURITY_MANDATORY_HIGH_RID = 0x00003000;
        public const uint SECURITY_MANDATORY_SYSTEM_RID = 0x00004000;
        public const uint SECURITY_MANDATORY_PROTECTED_PROCESS_RID = 0x00005000;

        // ============================================================
        // Toolhelp32 Snapshot (replaces slow WMI Win32_Process query)
        // ============================================================
        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        public static Dictionary<int, (int ParentPid, int ThreadCount)> GetProcessSnapshot()
        {
            var result = new Dictionary<int, (int ParentPid, int ThreadCount)>(384);
            IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (snapshot == INVALID_HANDLE_VALUE || snapshot == IntPtr.Zero)
                return result;

            try
            {
                var entry = new PROCESSENTRY32W
                {
                    dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>()
                };

                if (Process32FirstW(snapshot, ref entry))
                {
                    do
                    {
                        result[(int)entry.th32ProcessID] = ((int)entry.th32ParentProcessID, (int)entry.cntThreads);
                    } while (Process32NextW(snapshot, ref entry));
                }
            }
            finally
            {
                CloseHandle(snapshot);
            }

            return result;
        }

        // Single-handle fast IO + HandleCount query
        public static (long ReadBytes, long WriteBytes, int Handles) GetProcessFastCounters(int processId)
        {
            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (hProcess == IntPtr.Zero)
                return (0, 0, 0);

            try
            {
                long read = 0, write = 0;
                int handles = 0;

                if (GetProcessIoCounters(hProcess, out IO_COUNTERS io))
                {
                    read = (long)io.ReadTransferCount;
                    write = (long)io.WriteTransferCount;
                }

                if (GetProcessHandleCount(hProcess, out uint hc))
                {
                    handles = (int)hc;
                }

                return (read, write, handles);
            }
            finally
            {
                CloseHandle(hProcess);
            }
        }

        public static string GetProcessImageName(int processId)
        {
            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (hProcess == IntPtr.Zero)
            {
                return "Access Denied";
            }

            try
            {
                int capacity = 2048;
                StringBuilder sb = new StringBuilder(capacity);
                if (QueryFullProcessImageName(hProcess, 0, sb, ref capacity))
                {
                    return sb.ToString();
                }
            }
            finally
            {
                CloseHandle(hProcess);
            }

            return "Unknown";
        }

        public static int GetProcessHandles(int processId)
        {
            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (hProcess == IntPtr.Zero)
            {
                return 0;
            }

            try
            {
                if (GetProcessHandleCount(hProcess, out uint handleCount))
                {
                    return (int)handleCount;
                }
            }
            finally
            {
                CloseHandle(hProcess);
            }

            return 0;
        }

        public static string GetProcessIntegrityLevel(int processId)
        {
            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (hProcess == IntPtr.Zero)
            {
                return "Unknown (Access Denied)";
            }

            IntPtr hToken = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(hProcess, TOKEN_QUERY, out hToken))
                {
                    return "Unknown (Token Access Denied)";
                }

                int dwLength = 0;
                GetTokenInformation(hToken, TokenIntegrityLevel, IntPtr.Zero, 0, out dwLength);
                if (dwLength == 0) return "Medium";

                IntPtr pTokenInfo = Marshal.AllocHGlobal(dwLength);
                try
                {
                    if (GetTokenInformation(hToken, TokenIntegrityLevel, pTokenInfo, dwLength, out dwLength))
                    {
                        TOKEN_MANDATORY_LABEL tml = Marshal.PtrToStructure<TOKEN_MANDATORY_LABEL>(pTokenInfo);
                        IntPtr pSubAuthorityCount = GetSidSubAuthorityCount(tml.Label.Sid);
                        int subAuthorityCount = Marshal.ReadByte(pSubAuthorityCount);
                        IntPtr pRid = GetSidSubAuthority(tml.Label.Sid, (uint)subAuthorityCount - 1);
                        uint rid = (uint)Marshal.ReadInt32(pRid);

                        if (rid >= SECURITY_MANDATORY_PROTECTED_PROCESS_RID) return "Protected";
                        if (rid >= SECURITY_MANDATORY_SYSTEM_RID) return "System";
                        if (rid >= SECURITY_MANDATORY_HIGH_RID) return "High";
                        if (rid >= SECURITY_MANDATORY_MEDIUM_RID) return "Medium";
                        if (rid >= SECURITY_MANDATORY_LOW_RID) return "Low";
                        return "Untrusted";
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(pTokenInfo);
                }
            }
            catch
            {
                // Fallback
            }
            finally
            {
                if (hToken != IntPtr.Zero) CloseHandle(hToken);
                CloseHandle(hProcess);
            }

            return "Medium";
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS lpIoCounters);

        public static (long ReadBytes, long WriteBytes) GetProcessIoBytes(int processId)
        {
            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (hProcess == IntPtr.Zero)
            {
                return (0, 0);
            }

            try
            {
                if (GetProcessIoCounters(hProcess, out IO_COUNTERS ioCounters))
                {
                    return ((long)ioCounters.ReadTransferCount, (long)ioCounters.WriteTransferCount);
                }
            }
            finally
            {
                CloseHandle(hProcess);
            }

            return (0, 0);
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool LookupAccountSid(
            string? lpSystemName,
            IntPtr lpSid,
            StringBuilder lpName,
            ref int cchName,
            StringBuilder lpReferencedDomainName,
            ref int cchReferencedDomainName,
            out int peUse);

        public static string GetProcessOwner(int processId)
        {
            if (processId <= 4) return "SYSTEM";

            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
            if (hProcess == IntPtr.Zero)
            {
                return "SYSTEM";
            }

            IntPtr hToken = IntPtr.Zero;
            try
            {
                if (OpenProcessToken(hProcess, TOKEN_QUERY, out hToken))
                {
                    int tokenInfoLength = 0;
                    GetTokenInformation(hToken, 1, IntPtr.Zero, 0, out tokenInfoLength);
                    if (tokenInfoLength > 0)
                    {
                        IntPtr pTokenUser = Marshal.AllocHGlobal(tokenInfoLength);
                        try
                        {
                            if (GetTokenInformation(hToken, 1, pTokenUser, tokenInfoLength, out tokenInfoLength))
                            {
                                IntPtr pSid = Marshal.ReadIntPtr(pTokenUser);
                                StringBuilder name = new StringBuilder(256);
                                int nameLen = name.Capacity;
                                StringBuilder domain = new StringBuilder(256);
                                int domainLen = domain.Capacity;
                                int use;

                                if (LookupAccountSid(null, pSid, name, ref nameLen, domain, ref domainLen, out use))
                                {
                                    string user = name.ToString();
                                    string dom = domain.ToString();
                                    return string.IsNullOrEmpty(dom) ? user : $"{dom}\\{user}";
                                }
                            }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(pTokenUser);
                        }
                    }
                }
            }
            catch
            {
                // Fallback
            }
            finally
            {
                if (hToken != IntPtr.Zero) CloseHandle(hToken);
                CloseHandle(hProcess);
            }

            return "SYSTEM";
        }

        // ============================================================
        // Native Windows Service Control Manager (SCM) APIs
        // (50x faster than WMI Win32_Service + full StartType support)
        // ============================================================
        private const uint SC_MANAGER_CONNECT = 0x0001;
        private const uint SC_MANAGER_ENUMERATE_SERVICE = 0x0004;
        private const uint SERVICE_QUERY_STATUS = 0x0004;
        private const uint SERVICE_CHANGE_CONFIG = 0x0002;
        private const uint SERVICE_START = 0x0010;
        private const uint SERVICE_STOP = 0x0020;

        private const uint SERVICE_WIN32 = 0x00000030;
        private const uint SERVICE_STATE_ALL = 0x00000003;
        private const int SC_ENUM_PROCESS_INFO = 0;

        private const uint SERVICE_CONTROL_STOP = 0x00000001;
        private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;
        private const uint SERVICE_AUTO_START = 0x00000002;
        private const uint SERVICE_DEMAND_START = 0x00000003;
        private const uint SERVICE_DISABLED = 0x00000004;
        private const uint SERVICE_CONFIG_DELAYED_AUTO_START_INFO = 3;

        private const uint SERVICE_STOPPED = 1;
        private const uint SERVICE_START_PENDING = 2;
        private const uint SERVICE_STOP_PENDING = 3;
        private const uint SERVICE_RUNNING = 4;
        private const uint SERVICE_CONTINUE_PENDING = 5;
        private const uint SERVICE_PAUSE_PENDING = 6;
        private const uint SERVICE_PAUSED = 7;

        [StructLayout(LayoutKind.Sequential)]
        private struct SERVICE_STATUS
        {
            public uint dwServiceType;
            public uint dwCurrentState;
            public uint dwControlsAccepted;
            public uint dwWin32ExitCode;
            public uint dwServiceSpecificExitCode;
            public uint dwCheckPoint;
            public uint dwWaitHint;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SERVICE_STATUS_PROCESS
        {
            public uint dwServiceType;
            public uint dwCurrentState;
            public uint dwControlsAccepted;
            public uint dwWin32ExitCode;
            public uint dwServiceSpecificExitCode;
            public uint dwCheckPoint;
            public uint dwWaitHint;
            public uint dwProcessId;
            public uint dwServiceFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ENUM_SERVICE_STATUS_PROCESS
        {
            public IntPtr lpServiceName;
            public IntPtr lpDisplayName;
            public SERVICE_STATUS_PROCESS ServiceStatusProcess;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SERVICE_DELAYED_AUTO_START_INFO
        {
            [MarshalAs(UnmanagedType.Bool)]
            public bool fDelayedAutostart;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenSCManagerW(string? lpMachineName, string? lpDatabaseName, uint dwDesiredAccess);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr OpenServiceW(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr hSCObject);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool EnumServicesStatusExW(
            IntPtr hSCManager,
            int InfoLevel,
            uint dwServiceType,
            uint dwServiceState,
            IntPtr lpServices,
            uint cbBufSize,
            out uint pcbBytesNeeded,
            out uint lpServicesReturned,
            ref uint lpResumeHandle,
            string? pszGroupName);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool StartServiceW(IntPtr hService, uint dwNumServiceArgs, IntPtr lpServiceArgVectors);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool ControlService(IntPtr hService, uint dwControl, out SERVICE_STATUS lpServiceStatus);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool QueryServiceStatus(IntPtr hService, out SERVICE_STATUS lpServiceStatus);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ChangeServiceConfigW(
            IntPtr hService,
            uint dwServiceType,
            uint dwStartType,
            uint dwErrorControl,
            string? lpBinaryPathName,
            string? lpLoadOrderGroup,
            IntPtr lpdwTagId,
            string? lpDependencies,
            string? lpServiceStartName,
            string? lpPassword,
            string? lpDisplayName);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ChangeServiceConfig2W(IntPtr hService, uint dwInfoLevel, IntPtr lpInfo);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _descriptionCache = new(StringComparer.OrdinalIgnoreCase);

        private static string ResolveServiceDescription(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "N/A";
            if (!raw.StartsWith('@')) return raw;

            return _descriptionCache.GetOrAdd(raw, key =>
            {
                try
                {
                    var sb = new StringBuilder(512);
                    if (SHLoadIndirectString(key, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0)
                    {
                        return sb.ToString();
                    }
                }
                catch
                {
                    // Fallback
                }
                return "N/A";
            });
        }

        private static string MapServiceState(uint state) => state switch
        {
            SERVICE_RUNNING => "Running",
            SERVICE_STOPPED => "Stopped",
            SERVICE_PAUSED => "Paused",
            SERVICE_START_PENDING => "Start Pending",
            SERVICE_STOP_PENDING => "Stop Pending",
            SERVICE_CONTINUE_PENDING => "Continue Pending",
            SERVICE_PAUSE_PENDING => "Pause Pending",
            _ => "Unknown"
        };

        public static List<ServiceItem> GetAllServicesFast()
        {
            var services = new List<ServiceItem>(300);
            IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT | SC_MANAGER_ENUMERATE_SERVICE);
            if (scm == IntPtr.Zero)
                return services;

            IntPtr buffer = IntPtr.Zero;
            try
            {
                uint bytesNeeded = 0;
                uint servicesReturned = 0;
                uint resumeHandle = 0;

                // First call gets required buffer size
                EnumServicesStatusExW(scm, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_STATE_ALL,
                    IntPtr.Zero, 0, out bytesNeeded, out servicesReturned, ref resumeHandle, null);

                if (bytesNeeded == 0)
                    return services;

                buffer = Marshal.AllocHGlobal((int)bytesNeeded);
                resumeHandle = 0;

                if (!EnumServicesStatusExW(scm, SC_ENUM_PROCESS_INFO, SERVICE_WIN32, SERVICE_STATE_ALL,
                    buffer, bytesNeeded, out bytesNeeded, out servicesReturned, ref resumeHandle, null))
                {
                    return services;
                }

                int structSize = Marshal.SizeOf<ENUM_SERVICE_STATUS_PROCESS>();
                using var servicesRootKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");

                for (int i = 0; i < servicesReturned; i++)
                {
                    IntPtr itemPtr = IntPtr.Add(buffer, i * structSize);
                    var entry = Marshal.PtrToStructure<ENUM_SERVICE_STATUS_PROCESS>(itemPtr);

                    string name = Marshal.PtrToStringUni(entry.lpServiceName) ?? string.Empty;
                    string displayName = Marshal.PtrToStringUni(entry.lpDisplayName) ?? name;
                    string status = MapServiceState(entry.ServiceStatusProcess.dwCurrentState);
                    int pid = (int)entry.ServiceStatusProcess.dwProcessId;

                    string startType = "Manual";
                    string logOnAs = "LocalSystem";
                    string description = "N/A";

                    if (servicesRootKey != null && !string.IsNullOrEmpty(name))
                    {
                        try
                        {
                            using var svcKey = servicesRootKey.OpenSubKey(name);
                            if (svcKey != null)
                            {
                                int startVal = Convert.ToInt32(svcKey.GetValue("Start", 3));
                                int delayedVal = Convert.ToInt32(svcKey.GetValue("DelayedAutostart", 0));
                                startType = startVal switch
                                {
                                    0 => "Boot",
                                    1 => "System",
                                    2 => delayedVal == 1 ? "Automatic (Delayed)" : "Automatic",
                                    3 => "Manual",
                                    4 => "Disabled",
                                    _ => "Manual"
                                };

                                logOnAs = svcKey.GetValue("ObjectName")?.ToString() ?? "LocalSystem";
                                description = ResolveServiceDescription(svcKey.GetValue("Description")?.ToString());
                            }
                        }
                        catch
                        {
                            // Keep safe defaults
                        }
                    }

                    services.Add(new ServiceItem
                    {
                        Name = name,
                        DisplayName = displayName,
                        Pid = pid,
                        Status = status,
                        StartType = startType,
                        LogOnAs = logOnAs,
                        Description = description
                    });
                }
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                CloseServiceHandle(scm);
            }

            return services;
        }

        public static (bool Success, int ErrorCode, string Message) StartWindowsService(string serviceName)
        {
            IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
            if (scm == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                return (false, err, FormatServiceError(err));
            }

            try
            {
                IntPtr svc = OpenServiceW(scm, serviceName, SERVICE_START | SERVICE_QUERY_STATUS);
                if (svc == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    return (false, err, FormatServiceError(err));
                }

                try
                {
                    if (!StartServiceW(svc, 0, IntPtr.Zero))
                    {
                        int err = Marshal.GetLastWin32Error();
                        return (false, err, FormatServiceError(err));
                    }

                    // Brief poll up to 5s so the UI sees Running right away
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 5000)
                    {
                        if (QueryServiceStatus(svc, out var st) && st.dwCurrentState == SERVICE_RUNNING)
                            break;
                        Thread.Sleep(100);
                    }

                    return (true, 0, "Serviço iniciado com sucesso.");
                }
                finally
                {
                    CloseServiceHandle(svc);
                }
            }
            finally
            {
                CloseServiceHandle(scm);
            }
        }

        public static (bool Success, int ErrorCode, string Message) StopWindowsService(string serviceName)
        {
            IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
            if (scm == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                return (false, err, FormatServiceError(err));
            }

            try
            {
                IntPtr svc = OpenServiceW(scm, serviceName, SERVICE_STOP | SERVICE_QUERY_STATUS);
                if (svc == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    return (false, err, FormatServiceError(err));
                }

                try
                {
                    if (!ControlService(svc, SERVICE_CONTROL_STOP, out _))
                    {
                        int err = Marshal.GetLastWin32Error();
                        return (false, err, FormatServiceError(err));
                    }

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 5000)
                    {
                        if (QueryServiceStatus(svc, out var st) && st.dwCurrentState == SERVICE_STOPPED)
                            break;
                        Thread.Sleep(100);
                    }

                    return (true, 0, "Serviço parado com sucesso.");
                }
                finally
                {
                    CloseServiceHandle(svc);
                }
            }
            finally
            {
                CloseServiceHandle(scm);
            }
        }

        public static (bool Success, int ErrorCode, string Message) SetServiceStartType(string serviceName, string startType)
        {
            uint winStartType;
            bool? setDelayed = null;

            switch (startType)
            {
                case "Automatic":
                case "Auto":
                case "Automático":
                    winStartType = SERVICE_AUTO_START;
                    setDelayed = false;
                    break;
                case "Automatic (Delayed)":
                case "Automático (Atrasado)":
                    winStartType = SERVICE_AUTO_START;
                    setDelayed = true;
                    break;
                case "Manual":
                    winStartType = SERVICE_DEMAND_START;
                    break;
                case "Disabled":
                case "Desativado":
                    winStartType = SERVICE_DISABLED;
                    break;
                default:
                    return (false, -1, $"Tipo de arranque inválido: {startType}");
            }

            IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
            if (scm == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                return (false, err, FormatServiceError(err));
            }

            try
            {
                IntPtr svc = OpenServiceW(scm, serviceName, SERVICE_CHANGE_CONFIG);
                if (svc == IntPtr.Zero)
                {
                    int err = Marshal.GetLastWin32Error();
                    return (false, err, FormatServiceError(err));
                }

                try
                {
                    if (!ChangeServiceConfigW(
                        svc,
                        SERVICE_NO_CHANGE,
                        winStartType,
                        SERVICE_NO_CHANGE,
                        null, null, IntPtr.Zero, null, null, null, null))
                    {
                        int err = Marshal.GetLastWin32Error();
                        return (false, err, FormatServiceError(err));
                    }

                    if (setDelayed.HasValue)
                    {
                        var info = new SERVICE_DELAYED_AUTO_START_INFO { fDelayedAutostart = setDelayed.Value };
                        IntPtr infoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(info));
                        try
                        {
                            Marshal.StructureToPtr(info, infoPtr, false);
                            ChangeServiceConfig2W(svc, SERVICE_CONFIG_DELAYED_AUTO_START_INFO, infoPtr);
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(infoPtr);
                        }
                    }

                    return (true, 0, "Tipo de arranque alterado com sucesso.");
                }
                finally
                {
                    CloseServiceHandle(svc);
                }
            }
            finally
            {
                CloseServiceHandle(scm);
            }
        }

        private static string FormatServiceError(int errorCode) => errorCode switch
        {
            5 => "Acesso negado. Execute o Process Explorer Pro como Administrador para gerir ou alterar serviços.",
            1051 => "Não é possível parar o serviço porque existem outros serviços dependentes em execução.",
            1052 => "Este serviço não aceita o comando solicitado.",
            1053 => "O serviço não respondeu ao pedido de início ou controlo a tempo.",
            1056 => "O serviço já está em execução.",
            1058 => "O serviço está desativado. Altere o tipo de arranque para Manual ou Automático antes de iniciar.",
            1060 => "O serviço especificado não existe.",
            1062 => "O serviço não está iniciado.",
            _ => $"Falha na operação do serviço (Código Win32: {errorCode})."
        };
    }
}
