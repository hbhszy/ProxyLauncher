using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ProxyLauncher
{
    public sealed class ProxyBridgeController : IDisposable
    {
        public event Action<ProxyBridgeEngineState> StateChanged;
        public event Action<ProxyBridgeLogLine> LogAppended;
        public event Action<string> WarningRaised;

        private readonly string _profileDir;
        private readonly string _logFilePath;
        private readonly object _logFileLock = new object();
        private long _logApproxBytes = -1;
        private const long MaxLogBytes = 512 * 1024;
        private const long KeepLogBytes = 256 * 1024;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private Win32Interop.ChildProcessJob _job;
        private Process _currentProcess;
        private int _activeAppCount;
        private bool _expectedStop;
        private int _generation;
        private bool _hasReportedRunning;
        private string _lastErrorLine = "";
        private readonly object _procLock = new object();

        public string LogFilePath { get { return _logFilePath; } }

        public ProxyBridgeController(string profileDir)
        {
            _profileDir = profileDir;
            _logFilePath = string.IsNullOrEmpty(profileDir) ? null : Path.Combine(profileDir, "proxybridge.log");
            _job = new Win32Interop.ChildProcessJob();
        }

        private static readonly object ExeCacheLock = new object();
        private static bool _exeCacheValid;
        private static string _exeCacheCustomDir;
        private static string _exeCacheResult;
        private static bool _verCacheValid;
        private static string _verCacheCustomDir;
        private static string _verCacheResult;

        public static void InvalidateExecutablePathCache()
        {
            lock (ExeCacheLock)
            {
                _exeCacheValid = false;
                _exeCacheCustomDir = null;
                _exeCacheResult = null;
                _verCacheValid = false;
                _verCacheCustomDir = null;
                _verCacheResult = null;
            }
        }

        public static string FindExecutablePath(string customDir)
        {
            string normalizedCustom = (customDir ?? "").Trim();
            lock (ExeCacheLock)
            {
                if (_exeCacheValid && string.Equals(_exeCacheCustomDir, normalizedCustom, StringComparison.OrdinalIgnoreCase))
                {
                    return _exeCacheResult;
                }
            }

            string found = FindExecutablePathUncached(normalizedCustom);
            lock (ExeCacheLock)
            {
                _exeCacheValid = true;
                _exeCacheCustomDir = normalizedCustom;
                _exeCacheResult = found;
            }
            return found;
        }

        private static string FindExecutablePathUncached(string customDir)
        {
            List<string> candidateDirs = new List<string>();

            if (!string.IsNullOrWhiteSpace(customDir))
            {
                string trimmed = customDir.Trim().Trim('"');
                if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(trimmed))
                {
                    candidateDirs.Add(Path.GetDirectoryName(trimmed));
                }
                else
                {
                    candidateDirs.Add(trimmed);
                }
            }

            candidateDirs.Add(@"C:\Program Files\ProxyBridge");
            candidateDirs.Add(@"C:\Program Files (x86)\ProxyBridge");

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                candidateDirs.Add(Path.Combine(localAppData, "Programs", "ProxyBridge"));
                candidateDirs.Add(Path.Combine(localAppData, "ProxyBridge"));
            }

            try
            {
                string selfDir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
                if (!string.IsNullOrEmpty(selfDir))
                {
                    candidateDirs.Add(selfDir);
                    candidateDirs.Add(Path.Combine(selfDir, "ProxyBridge"));
                }
            }
            catch { }

            string pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathEnv))
            {
                string[] parts = pathEnv.Split(';');
                for (int i = 0; i < parts.Length; i++)
                {
                    string p = parts[i].Trim().Trim('"');
                    if (!string.IsNullOrEmpty(p)) candidateDirs.Add(p);
                }
            }

            HashSet<string> checkedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < candidateDirs.Count; i++)
            {
                string dir = candidateDirs[i];
                if (string.IsNullOrWhiteSpace(dir)) continue;
                string stdDir = ProxyURLParser.StandardizePath(dir);
                if (!checkedDirs.Add(stdDir)) continue;

                string cliPath = Path.Combine(stdDir, "ProxyBridge_CLI.exe");
                string dllPath = Path.Combine(stdDir, "ProxyBridgeCore.dll");
                if (File.Exists(cliPath) && File.Exists(dllPath))
                {
                    return cliPath;
                }
            }

            // Slow fallback: only scan Windows Uninstall registry if not found in standard/PATH locations
            string regDir = FindInstallDirFromRegistry();
            if (!string.IsNullOrEmpty(regDir))
            {
                string stdDir = ProxyURLParser.StandardizePath(regDir);
                if (checkedDirs.Add(stdDir))
                {
                    string cliPath = Path.Combine(stdDir, "ProxyBridge_CLI.exe");
                    string dllPath = Path.Combine(stdDir, "ProxyBridgeCore.dll");
                    if (File.Exists(cliPath) && File.Exists(dllPath))
                    {
                        return cliPath;
                    }
                }
            }

            return null;
        }

        private static string FindInstallDirFromRegistry()
        {
            string[] keys = new string[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            RegistryKey[] hives = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };

            for (int h = 0; h < hives.Length; h++)
            {
                for (int k = 0; k < keys.Length; k++)
                {
                    try
                    {
                        using (RegistryKey root = hives[h].OpenSubKey(keys[k]))
                        {
                            if (root == null) continue;
                            string[] subNames = root.GetSubKeyNames();
                            for (int i = 0; i < subNames.Length; i++)
                            {
                                try
                                {
                                    using (RegistryKey sub = root.OpenSubKey(subNames[i]))
                                    {
                                        if (sub == null) continue;
                                        string disp = sub.GetValue("DisplayName") as string;
                                        if (disp != null && disp.IndexOf("ProxyBridge", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            string loc = sub.GetValue("InstallLocation") as string;
                                            if (!string.IsNullOrWhiteSpace(loc)) return loc;
                                            string icon = sub.GetValue("DisplayIcon") as string;
                                            if (!string.IsNullOrWhiteSpace(icon))
                                            {
                                                int comma = icon.IndexOf(',');
                                                if (comma > 0) icon = icon.Substring(0, comma);
                                                icon = icon.Trim().Trim('"');
                                                if (File.Exists(icon)) return Path.GetDirectoryName(icon);
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
            return null;
        }

        public static bool IsInstalled(string customDir)
        {
            return !string.IsNullOrEmpty(FindExecutablePath(customDir));
        }

        public static string GetInstalledVersion(string customDir)
        {
            string normalizedCustom = (customDir ?? "").Trim();
            lock (ExeCacheLock)
            {
                if (_verCacheValid && string.Equals(_verCacheCustomDir, normalizedCustom, StringComparison.OrdinalIgnoreCase))
                {
                    return _verCacheResult;
                }
            }

            string detected = DetectInstalledVersionUncached(normalizedCustom);
            lock (ExeCacheLock)
            {
                _verCacheValid = true;
                _verCacheCustomDir = normalizedCustom;
                _verCacheResult = detected;
            }
            return detected;
        }

        private static string DetectInstalledVersionUncached(string customDir)
        {
            string cliPath = FindExecutablePath(customDir);
            if (string.IsNullOrEmpty(cliPath)) return "";

            string dir = Path.GetDirectoryName(cliPath);
            List<string> binaries = new List<string>();
            binaries.Add(cliPath);
            if (!string.IsNullOrEmpty(dir))
            {
                binaries.Add(Path.Combine(dir, "ProxyBridge.exe"));
                binaries.Add(Path.Combine(dir, "ProxyBridgeCore.dll"));
            }

            for (int i = 0; i < binaries.Count; i++)
            {
                string ver = ReadFileVersionSafe(binaries[i]);
                if (!string.IsNullOrEmpty(ver)) return ver;
            }

            string regVer = FindDisplayVersionFromRegistry();
            if (!string.IsNullOrEmpty(regVer)) return regVer;
            return "";
        }

        private static string ReadFileVersionSafe(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return "";
            try
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(filePath);
                if (fvi == null) return "";
                string norm;
                if (AppUpdater.TryParseValidVersion(fvi.ProductVersion, out norm)) return norm;
                if (AppUpdater.TryParseValidVersion(fvi.FileVersion, out norm)) return norm;
            }
            catch { }
            return "";
        }

        private static string FindDisplayVersionFromRegistry()
        {
            string[] keys = new string[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };
            RegistryKey[] hives = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };

            for (int h = 0; h < hives.Length; h++)
            {
                for (int k = 0; k < keys.Length; k++)
                {
                    try
                    {
                        using (RegistryKey root = hives[h].OpenSubKey(keys[k]))
                        {
                            if (root == null) continue;
                            string[] subNames = root.GetSubKeyNames();
                            for (int i = 0; i < subNames.Length; i++)
                            {
                                try
                                {
                                    using (RegistryKey sub = root.OpenSubKey(subNames[i]))
                                    {
                                        if (sub == null) continue;
                                        string disp = sub.GetValue("DisplayName") as string;
                                        if (disp != null && disp.IndexOf("ProxyBridge", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            string dispVer = sub.GetValue("DisplayVersion") as string;
                                            string norm;
                                            if (AppUpdater.TryParseValidVersion(dispVer, out norm))
                                            {
                                                return norm;
                                            }
                                            // Fallback: parse trailing version from DisplayName such as "ProxyBridge 4.3.0"
                                            string[] tokens = disp.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                                            for (int t = tokens.Length - 1; t >= 0; t--)
                                            {
                                                if (AppUpdater.TryParseValidVersion(tokens[t], out norm))
                                                {
                                                    return norm;
                                                }
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
            return "";
        }

        private const int MaxProcessListUtf8Bytes = 20000;

        /// <summary>
        /// 为指定 Windows 应用自动推导精准的 ProxyBridge 匹配规则（兼容旧签名重载）
        /// </summary>
        public static string AutoProcessPatterns(AppEntry entry, string extra)
        {
            PerAppConfig temp = new PerAppConfig();
            temp.PbExtraPatterns = extra ?? "";
            bool truncated;
            return AutoProcessPatterns(entry, temp, out truncated);
        }

        public static string AutoProcessPatterns(AppEntry entry, PerAppConfig perApp)
        {
            bool truncated;
            return AutoProcessPatterns(entry, perApp, out truncated);
        }

        /// <summary>
        /// 为指定 Windows 应用自动推导精准的 ProxyBridge 匹配规则：
        /// 1) 独立安装目录 / MSIX 主通配符；2) 主可执行文件名；3) 用户手写高优规则；
        /// 4) 第 1 层静态伴生提取；5) 常见多进程生态补充；6) 第 2 层运行时自动发现规则。
        /// </summary>
        public static string AutoProcessPatterns(AppEntry entry, PerAppConfig perApp, out bool truncated)
        {
            truncated = false;
            if (entry == null) return "";

            PerAppConfig cfg = perApp ?? new PerAppConfig();
            HashSet<string> ignoredSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cfg.PbIgnoredPatterns != null)
            {
                for (int i = 0; i < cfg.PbIgnoredPatterns.Count; i++)
                {
                    string ig = (cfg.PbIgnoredPatterns[i] ?? "").Trim();
                    if (ig.Length > 0) ignoredSet.Add(ig);
                }
            }

            List<string> patterns = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int totalUtf8Bytes = 0;
            bool hitLimit = false;

            Action<string, bool> add = delegate(string raw, bool respectIgnored)
            {
                if (hitLimit || string.IsNullOrWhiteSpace(raw)) return;
                string trimmed = raw.Trim();
                if (respectIgnored && ignoredSet.Contains(trimmed)) return;
                if (!seen.Add(trimmed)) return;

                int sepBytes = patterns.Count > 0 ? 2 : 0; // "; "
                int addBytes = Encoding.UTF8.GetByteCount(trimmed);
                if (totalUtf8Bytes + sepBytes + addBytes > MaxProcessListUtf8Bytes)
                {
                    hitLimit = true;
                    return;
                }
                patterns.Add(trimmed);
                totalUtf8Bytes += sepBytes + addBytes;
            };

            // 1. 若应用位于独立安装目录，生成 <AppDir>\* 覆盖所有 Helper / Renderer / language_server 子进程
            // 对 MSIX/WindowsApps 应用生成跨盘符+跨版本通配符（如 *\WindowsApps\Claude_*\*）兼容 D:\WindowsApps 符号链接与商店自动更新
            string msixSegment = AppScanner.GetWindowsAppsPackageSegment(entry.Path);
            if (!string.IsNullOrEmpty(msixSegment))
            {
                add("*" + msixSegment + @"*\*", false);
            }
            else
            {
                string dedicatedDir = ResolveDedicatedAppDir(entry.Path);
                if (!string.IsNullOrEmpty(dedicatedDir))
                {
                    add(dedicatedDir + @"\*", false);
                }
            }

            // 2. 主可执行文件名（如 Antigravity.exe / chrome.exe）
            if (!string.IsNullOrWhiteSpace(entry.ExecutableName))
            {
                add(entry.ExecutableName, false);
            }

            // 3. 用户自定义补充规则（最高用户优先级，不受忽略列表过滤，也不被护栏优先截断）
            if (!string.IsNullOrWhiteSpace(cfg.PbExtraPatterns))
            {
                string[] tokens = cfg.PbExtraPatterns.Split(new char[] { ';', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < tokens.Length; i++)
                {
                    add(tokens[i], false);
                }
            }

            // 4. 第 1 层静态安装目录伴生提取（受忽略列表过滤）
            List<string> bundled = CompanionDiscovery.ScanBundledCompanionExeNames(entry);
            for (int i = 0; i < bundled.Count; i++)
            {
                add(bundled[i], true);
            }

            // 5. 常见多进程应用补充（避免宽泛全域通配符误伤其他 IDE / CLI / 浏览器工具，受忽略列表过滤）
            string lowerExe = (entry.ExecutableName ?? "").ToLowerInvariant();
            string lowerName = (entry.Name ?? "").ToLowerInvariant();
            string lowerPkg = (entry.PackageName ?? "").ToLowerInvariant();
            string dedicatedFolder = "";
            string dedicatedDirForMatch = ResolveDedicatedAppDir(entry.Path);
            if (!string.IsNullOrEmpty(dedicatedDirForMatch))
            {
                dedicatedFolder = (Path.GetFileName(dedicatedDirForMatch) ?? "").ToLowerInvariant();
            }

            if (entry.IsAntigravity)
            {
                add(@"*\antigravity\*language_server*", true);
                add("agy.exe", true);
            }
            else if (lowerExe == "chrome.exe")
            {
                add("chrome_proxy.exe", true);
            }
            else if (lowerExe == "msedge.exe")
            {
                add("msedgewebview2.exe", true);
            }
            else if (lowerName.Contains("opencode") || lowerExe.Contains("opencode") || dedicatedFolder.Contains("opencode"))
            {
                add("opencode-cli.exe", true);
                add("opencode-pty.exe", true);
                add("opencode-browser-engine.exe", true);
            }
            else if (lowerPkg.Contains("codex") || lowerName.Contains("codex") || lowerExe.Contains("codex") || dedicatedFolder.Contains("codex"))
            {
                add(@"*\.codex\*", true);
                add("codex.exe", true);
                add("codex-*.exe", true);
            }

            // 6. 第 2 层运行时自动发现并持久化的伴生规则（受忽略列表过滤）
            if (cfg.PbAutoPatterns != null)
            {
                for (int i = 0; i < cfg.PbAutoPatterns.Count; i++)
                {
                    add(cfg.PbAutoPatterns[i], true);
                }
            }

            truncated = hitLimit;
            return string.Join("; ", patterns.ToArray());
        }

        internal static string ResolveDedicatedAppDir(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return null;
            string dir;
            try { dir = Path.GetDirectoryName(ProxyURLParser.StandardizePath(exePath)); }
            catch { return null; }
            if (string.IsNullOrEmpty(dir)) return null;

            // Squirrel app-* folder (e.g. Discord\app-1.0.9xxx) -> step up to Discord so auto-updates don't break rules
            string folderName = Path.GetFileName(dir);
            if (!string.IsNullOrEmpty(folderName) && folderName.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
            {
                string parent = Path.GetDirectoryName(dir);
                if (!string.IsNullOrEmpty(parent) && !IsSharedOrSystemDirectory(parent))
                {
                    return parent;
                }
            }

            if (IsSharedOrSystemDirectory(dir)) return null;
            return dir;
        }

        private static bool IsSharedOrSystemDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return true;
            string std = ProxyURLParser.StandardizePath(dir);
            if (std.Length <= 3) return true; // Drive root like C:\

            HashSet<string> shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> addShared = delegate(string p)
            {
                if (!string.IsNullOrWhiteSpace(p)) shared.Add(ProxyURLParser.StandardizePath(p));
            };

            addShared(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.System));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.SystemX86));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            addShared(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            addShared(Path.GetTempPath());

            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProfile))
            {
                addShared(Path.Combine(userProfile, "Downloads"));
                addShared(Path.Combine(userProfile, "scoop", "shims"));
            }
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localApp))
            {
                addShared(Path.Combine(localApp, "Programs"));
                addShared(Path.Combine(localApp, "Microsoft", "WindowsApps"));
            }

            if (shared.Contains(std)) return true;

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(winDir) && std.StartsWith(winDir + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// 生成标准 Windows ProxyBridge .pbprofile JSON（严格兼容 ProxyBridge_CLI.exe v4.x）
        /// </summary>
        public static string BuildProfileJson(ProxyConfig config, List<AppEntry> selectedApps)
        {
            int dropped;
            return BuildProfileJson(config, selectedApps, out dropped);
        }

        public static string BuildProfileJson(ProxyConfig config, List<AppEntry> selectedApps, out int droppedCustomProxyApps)
        {
            return BuildProfileJson(config, selectedApps, out droppedCustomProxyApps, null);
        }

        public static string BuildProfileJson(ProxyConfig config, List<AppEntry> selectedApps, out int droppedCustomProxyApps, List<string> warnings)
        {
            droppedCustomProxyApps = 0;
            string defaultHost;
            int defaultPort;
            string defaultNorm;
            if (!ProxyURLParser.TryParseHostPort(config.ProxyURL, out defaultHost, out defaultPort, out defaultNorm))
            {
                throw new InvalidOperationException("全局代理地址无效：" + config.ProxyURL);
            }

            List<object> proxyConfigs = new List<object>();
            Dictionary<string, object> defaultCfg = new Dictionary<string, object>();
            defaultCfg["Id"] = 1;
            defaultCfg["Type"] = EnumHelpers.ToConfigString(config.ProxyBridgeProxyType);
            defaultCfg["Host"] = defaultHost;
            defaultCfg["Port"] = defaultPort.ToString(); // MUST be string for ProxyBridge_CLI.exe jstr()
            defaultCfg["Username"] = "";
            defaultCfg["Password"] = "";
            defaultCfg["SendDomainToProxy"] = config.ProxyBridgeEnableDNS;
            proxyConfigs.Add(defaultCfg);

            Dictionary<string, int> customProxyIdMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int nextProxyId = 2;

            List<object> proxyRules = new List<object>();

            // Built-in Localhost DIRECT rule
            Dictionary<string, object> localhostRule = new Dictionary<string, object>();
            localhostRule["ProcessName"] = "*";
            localhostRule["TargetHosts"] = "127.0.0.1; ::1";
            localhostRule["TargetPorts"] = "*";
            localhostRule["TargetDomains"] = "*";
            localhostRule["Protocol"] = "BOTH";
            localhostRule["Action"] = "DIRECT";
            localhostRule["IsEnabled"] = true;
            localhostRule["LocalhostViaProxy"] = false;
            localhostRule["ProxyConfigId"] = 0;
            proxyRules.Add(localhostRule);

            // Built-in LAN DIRECT rule
            Dictionary<string, object> lanRule = new Dictionary<string, object>();
            lanRule["ProcessName"] = "*";
            lanRule["TargetHosts"] = "10.*.*.*; 172.16.0.0-172.31.255.255; 192.168.*.*";
            lanRule["TargetPorts"] = "*";
            lanRule["TargetDomains"] = "*";
            lanRule["Protocol"] = "BOTH";
            lanRule["Action"] = "DIRECT";
            lanRule["IsEnabled"] = true;
            lanRule["LocalhostViaProxy"] = false;
            lanRule["ProxyConfigId"] = 0;
            proxyRules.Add(lanRule);

            for (int i = 0; i < selectedApps.Count; i++)
            {
                AppEntry entry = selectedApps[i];
                PerAppConfig perApp;
                if (!config.PerAppConfigs.TryGetValue(entry.Path, out perApp))
                {
                    perApp = new PerAppConfig();
                }

                int configId = 1;
                string customRaw = (perApp.CustomProxyURL ?? "").Trim();
                if (!string.IsNullOrEmpty(customRaw))
                {
                    string cHost;
                    int cPort;
                    string cNorm;
                    if (ProxyURLParser.TryParseHostPort(customRaw, out cHost, out cPort, out cNorm))
                    {
                        string lowerNorm = cNorm.ToLowerInvariant();
                        string schemeType = lowerNorm.StartsWith("socks")
                            ? "socks5"
                            : (lowerNorm.StartsWith("http") ? "http" : EnumHelpers.ToConfigString(config.ProxyBridgeProxyType));
                        string mapKey = string.Format("{0}://{1}:{2}", schemeType, cHost, cPort);

                        int existingId;
                        if (customProxyIdMap.TryGetValue(mapKey, out existingId))
                        {
                            configId = existingId;
                        }
                        else if (proxyConfigs.Count < 32)
                        {
                            int newId = nextProxyId++;
                            customProxyIdMap[mapKey] = newId;
                            Dictionary<string, object> customCfg = new Dictionary<string, object>();
                            customCfg["Id"] = newId;
                            customCfg["Type"] = schemeType;
                            customCfg["Host"] = cHost;
                            customCfg["Port"] = cPort.ToString();
                            customCfg["Username"] = "";
                            customCfg["Password"] = "";
                            customCfg["SendDomainToProxy"] = config.ProxyBridgeEnableDNS;
                            proxyConfigs.Add(customCfg);
                            configId = newId;
                        }
                        else
                        {
                            droppedCustomProxyApps++;
                        }
                    }
                }

                bool truncated;
                string patterns = AutoProcessPatterns(entry, perApp, out truncated);
                if (truncated && warnings != null)
                {
                    warnings.Add(string.Format("「{0}」进程规则超出 {1} 字节安全上限，已截断低优先级条目", entry.Name, MaxProcessListUtf8Bytes));
                }
                Dictionary<string, object> rule = new Dictionary<string, object>();
                rule["ProcessName"] = patterns;
                rule["TargetHosts"] = "*";
                rule["TargetPorts"] = "*";
                rule["TargetDomains"] = "*";
                rule["Protocol"] = EnumHelpers.ToConfigString(perApp.PbProtocol);
                rule["Action"] = "PROXY";
                rule["IsEnabled"] = true;
                rule["LocalhostViaProxy"] = false;
                rule["ProxyConfigId"] = configId;
                proxyRules.Add(rule);
            }

            Dictionary<string, object> profile = new Dictionary<string, object>();
            profile["Version"] = "1.0";
            profile["IsTrafficLoggingEnabled"] = true;
            profile["LocalhostViaProxy"] = false;
            profile["ProxyConfigs"] = proxyConfigs;
            profile["ProxyRules"] = proxyRules;

            return JsonWriter.SerializePretty(profile);
        }

        public async Task ApplyAsync(ProxyConfig config, List<AppEntry> selectedApps)
        {
            string cliExe = FindExecutablePath(config.ProxyBridgeCustomDir);
            if (string.IsNullOrEmpty(cliExe))
            {
                RaiseState(ProxyBridgeEngineState.NotInstalled());
                return;
            }

            if (!Win32Interop.IsRunningAsAdmin())
            {
                RaiseState(ProxyBridgeEngineState.NeedAdmin());
                return;
            }

            int myGen = Interlocked.Increment(ref _generation);
            _activeAppCount = selectedApps.Count;
            _hasReportedRunning = false;
            _lastErrorLine = "";

            RaiseState(ProxyBridgeEngineState.Starting());

            await StopInternalAsync(false);
            if (myGen != _generation) return;

            await QuitConflictingProxyBridgeInstancesAsync();
            if (myGen != _generation) return;

            string profileJson;
            int droppedCustomProxyApps = 0;
            List<string> profileWarnings = new List<string>();
            try
            {
                profileJson = BuildProfileJson(config, selectedApps, out droppedCustomProxyApps, profileWarnings);
            }
            catch (Exception ex)
            {
                RaiseState(ProxyBridgeEngineState.Error(ex.Message));
                return;
            }
            if (droppedCustomProxyApps > 0)
            {
                string warn = string.Format("自定义代理节点已达 ProxyBridge 上限（32 个），有 {0} 个应用已回退到默认代理", droppedCustomProxyApps);
                AppendLog("[WARN] " + warn, true);
                RaiseWarning(warn);
            }
            for (int w = 0; w < profileWarnings.Count; w++)
            {
                AppendLog("[WARN] " + profileWarnings[w], false);
            }

            string profileFile;
            try
            {
                if (!Directory.Exists(_profileDir)) Directory.CreateDirectory(_profileDir);
                profileFile = Path.Combine(_profileDir, "active.pbprofile");
                File.WriteAllText(profileFile, profileJson, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                RaiseState(ProxyBridgeEngineState.Error("写入规则配置失败：" + ex.Message));
                return;
            }

            string safeProfilePath = Win32Interop.GetAnsiSafePath(profileFile);

            Process proc = new Process();
            proc.StartInfo.FileName = cliExe;
            proc.StartInfo.Arguments = string.Format("--profile \"{0}\" --verbose 3", safeProfilePath);
            proc.StartInfo.WorkingDirectory = Path.GetDirectoryName(cliExe);
            proc.StartInfo.UseShellExecute = false;
            proc.StartInfo.CreateNoWindow = true;
            proc.StartInfo.RedirectStandardOutput = true;
            proc.StartInfo.RedirectStandardError = true;
            proc.StartInfo.StandardOutputEncoding = Encoding.UTF8;
            proc.StartInfo.StandardErrorEncoding = Encoding.UTF8;
            proc.EnableRaisingEvents = true;

            lock (_procLock)
            {
                _expectedStop = false;
                _currentProcess = proc;
            }

            proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                if (_generation != myGen) return;
                HandleOutputLine(e.Data, false);
            };
            proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                if (_generation != myGen) return;
                HandleOutputLine(e.Data, true);
            };
            proc.Exited += delegate(object s, EventArgs e)
            {
                int exitCode = -1;
                try { exitCode = proc.ExitCode; } catch { }
                bool expected;
                lock (_procLock)
                {
                    expected = _expectedStop;
                    if (_currentProcess == proc) _currentProcess = null;
                }
                if (_generation != myGen) return;

                if (expected)
                {
                    RaiseState(ProxyBridgeEngineState.Stopped());
                }
                else
                {
                    string msg = string.IsNullOrEmpty(_lastErrorLine)
                        ? string.Format("引擎意外退出（状态码 {0}）", exitCode)
                        : _lastErrorLine;
                    RaiseState(ProxyBridgeEngineState.Error(msg));
                }
            };

            try
            {
                proc.Start();
                if (_job != null) _job.Assign(proc);
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                // Fallback for ProxyBridge v4.0.0 where stdout to redirected pipes is 4KB block-buffered
                // until enough connection logs accumulate: if process is still alive & error-free after 1.8s,
                // WinDivert & ProxyBridge_Start() have succeeded.
                Task watchdog = Task.Run(async delegate()
                {
                    await Task.Delay(1800);
                    if (_generation != myGen || _hasReportedRunning) return;
                    bool alive = false;
                    lock (_procLock)
                    {
                        try { alive = (_currentProcess == proc && !proc.HasExited); }
                        catch { alive = false; }
                    }
                    if (alive && string.IsNullOrEmpty(_lastErrorLine))
                    {
                        _hasReportedRunning = true;
                        AppendLog(string.Format("ProxyBridge 系统级分流已启动（已加载 {0} 个应用规则）", _activeAppCount), false);
                        RaiseState(ProxyBridgeEngineState.Running(_activeAppCount));
                    }
                });
                if (watchdog == null) { }
            }
            catch (Exception ex)
            {
                lock (_procLock)
                {
                    if (_currentProcess == proc) _currentProcess = null;
                }
                RaiseState(ProxyBridgeEngineState.Error("无法启动 ProxyBridge_CLI：" + ex.Message));
            }
        }

        public async Task StopAsync()
        {
            Interlocked.Increment(ref _generation);
            await StopInternalAsync(true);
        }

        public void StopSyncForTermination()
        {
            Process proc;
            lock (_procLock)
            {
                _expectedStop = true;
                proc = _currentProcess;
                _currentProcess = null;
            }
            if (proc != null)
            {
                TerminateProcessCleanlySync(proc);
            }
        }

        private async Task StopInternalAsync(bool updateState)
        {
            Process proc;
            lock (_procLock)
            {
                _expectedStop = true;
                proc = _currentProcess;
                _currentProcess = null;
            }

            if (proc != null)
            {
                await Task.Run(delegate() { TerminateProcessCleanlySync(proc); });
            }

            if (updateState)
            {
                RaiseState(ProxyBridgeEngineState.Stopped());
            }
        }

        private static void TerminateProcessCleanlySync(Process proc)
        {
            try
            {
                if (!proc.HasExited)
                {
                    Win32Interop.TrySendCtrlC(proc.Id);
                    if (!proc.WaitForExit(2500))
                    {
                        try { proc.Kill(); } catch { }
                        try { proc.WaitForExit(1500); } catch { }
                    }
                }
            }
            catch { }
            finally
            {
                try { proc.Dispose(); } catch { }
            }
        }

        private async Task QuitConflictingProxyBridgeInstancesAsync()
        {
            int ownPid = 0;
            lock (_procLock)
            {
                if (_currentProcess != null)
                {
                    try { ownPid = _currentProcess.Id; } catch { }
                }
            }

            await Task.Run(delegate()
            {
                // 1. Gracefully close running ProxyBridge GUI window to prevent WinDivert conflict
                Process[] guis = Process.GetProcessesByName("ProxyBridge");
                bool closedGui = false;
                for (int i = 0; i < guis.Length; i++)
                {
                    try
                    {
                        if (guis[i].Id == ownPid || guis[i].HasExited) continue;
                        if (!closedGui)
                        {
                            AppendLog("检测到 ProxyBridge 窗口正在运行，正在接管控制权...", false);
                            closedGui = true;
                        }
                        guis[i].CloseMainWindow();
                        if (!guis[i].WaitForExit(2000))
                        {
                            guis[i].Kill();
                            guis[i].WaitForExit(1000);
                        }
                    }
                    catch { }
                    finally { guis[i].Dispose(); }
                }

                // 2. Clean up stale ProxyBridge_CLI processes
                Process[] clis = Process.GetProcessesByName("ProxyBridge_CLI");
                bool closedCli = false;
                for (int i = 0; i < clis.Length; i++)
                {
                    try
                    {
                        if (clis[i].Id == ownPid || clis[i].HasExited) continue;
                        if (!closedCli)
                        {
                            AppendLog("清理残留的 ProxyBridge_CLI 进程...", false);
                            closedCli = true;
                        }
                        Win32Interop.TrySendCtrlC(clis[i].Id);
                        if (!clis[i].WaitForExit(2000))
                        {
                            clis[i].Kill();
                            clis[i].WaitForExit(1000);
                        }
                    }
                    catch { }
                    finally { clis[i].Dispose(); }
                }
            });
        }

        private void HandleOutputLine(string rawLine, bool isError)
        {
            string line = (rawLine ?? "").Trim();
            if (line.Length == 0) return;

            bool err = isError || line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase);

            // Filter ASCII banner noise out of connection logs
            if (!IsBannerLine(line))
            {
                AppendLog(line, err);
            }

            if (line.IndexOf("ProxyBridge started", StringComparison.OrdinalIgnoreCase) >= 0
                || line.IndexOf("ProxyBridge is running", StringComparison.OrdinalIgnoreCase) >= 0
                || line.IndexOf("Redirecting traffic", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _hasReportedRunning = true;
                RaiseState(ProxyBridgeEngineState.Running(_activeAppCount));
            }
            else if (line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
            {
                _lastErrorLine = line.Substring(6).Trim();
            }
        }

        private static bool IsBannerLine(string line)
        {
            if (line.Contains("____") || line.Contains("|  _") || line.Contains("| |_") || line.Contains("|  __") || line.Contains("|_|") || line.Contains("|___/"))
                return true;
            if (line.StartsWith("Author:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("GitHub:", StringComparison.OrdinalIgnoreCase))
                return true;
            if (line.StartsWith("Universal proxy client", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        private void RaiseState(ProxyBridgeEngineState state)
        {
            Action<ProxyBridgeEngineState> handler = StateChanged;
            if (handler != null) handler(state);
        }

        private void RaiseWarning(string message)
        {
            Action<string> handler = WarningRaised;
            if (handler != null) handler(message);
        }

        public void AppendExternalLog(string text, bool isError)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            AppendLog(text, isError);
        }

        private void AppendLog(string text, bool isError)
        {
            DateTime now = DateTime.Now;
            PersistLogLine(now, text, isError);
            Action<ProxyBridgeLogLine> handler = LogAppended;
            if (handler != null)
            {
                handler(new ProxyBridgeLogLine(now.ToString("HH:mm:ss"), text, isError));
            }
        }

        public void ClearLogFile()
        {
            if (string.IsNullOrEmpty(_logFilePath)) return;
            lock (_logFileLock)
            {
                try
                {
                    if (File.Exists(_logFilePath))
                    {
                        File.WriteAllText(_logFilePath, "", Utf8NoBom);
                    }
                    _logApproxBytes = 0;
                }
                catch { }
            }
        }

        private void PersistLogLine(DateTime timestamp, string text, bool isError)
        {
            if (string.IsNullOrEmpty(_logFilePath)) return;
            string formatted = isError
                ? string.Format("[{0:yyyy-MM-dd HH:mm:ss}] [ERR] {1}{2}", timestamp, text, Environment.NewLine)
                : string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}{2}", timestamp, text, Environment.NewLine);

            lock (_logFileLock)
            {
                try
                {
                    if (!Directory.Exists(_profileDir)) Directory.CreateDirectory(_profileDir);
                    if (_logApproxBytes < 0)
                    {
                        _logApproxBytes = File.Exists(_logFilePath) ? new FileInfo(_logFilePath).Length : 0;
                    }

                    byte[] bytes = Utf8NoBom.GetBytes(formatted);
                    using (FileStream fs = new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                    }
                    _logApproxBytes += bytes.Length;

                    if (_logApproxBytes > MaxLogBytes)
                    {
                        TrimLogFileLocked();
                    }
                }
                catch { }
            }
        }

        private void TrimLogFileLocked()
        {
            try
            {
                byte[] all = File.ReadAllBytes(_logFilePath);
                if (all.Length <= KeepLogBytes)
                {
                    _logApproxBytes = all.Length;
                    return;
                }

                int start = all.Length - (int)KeepLogBytes;
                while (start < all.Length && all[start] != (byte)'\n')
                {
                    start++;
                }
                if (start < all.Length && all[start] == (byte)'\n')
                {
                    start++;
                }
                if (start >= all.Length)
                {
                    start = all.Length - (int)KeepLogBytes;
                }

                int keepLen = all.Length - start;
                using (FileStream fs = new FileStream(_logFilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
                {
                    fs.Write(all, start, keepLen);
                }
                _logApproxBytes = keepLen;
            }
            catch { }
        }

        public void Dispose()
        {
            StopSyncForTermination();
            if (_job != null)
            {
                _job.Dispose();
                _job = null;
            }
        }
    }
}
