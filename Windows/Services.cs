using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using Microsoft.Win32;

namespace ProxyLauncher
{
    public sealed class IconCache
    {
        public static readonly IconCache Shared = new IconCache();

        private sealed class CachedPair
        {
            public BitmapSource Normal;
            public BitmapSource Grayscale;
        }

        private readonly Dictionary<string, CachedPair> _cache = new Dictionary<string, CachedPair>(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new object();
        private BitmapSource _fallbackNormal;
        private BitmapSource _fallbackGray;

        private IconCache() { }

        public BitmapSource GetIcon(string path, bool grayscale)
        {
            string key = ProxyURLParser.StandardizePath(path);
            lock (_lock)
            {
                CachedPair existing;
                if (_cache.TryGetValue(key, out existing))
                {
                    return grayscale ? existing.Grayscale : existing.Normal;
                }
            }

            BitmapSource normal = null;
            if (key.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && File.Exists(key))
            {
                normal = LoadPngIcon(key);
            }
            if (normal == null)
            {
                normal = Win32Interop.ExtractHighResIcon(key, 96);
            }
            if (normal == null)
            {
                normal = GetFallbackIcon(false);
            }
            BitmapSource gray = Win32Interop.CreateGrayscalePreservingAlpha(normal) ?? GetFallbackIcon(true);

            CachedPair pair = new CachedPair { Normal = normal, Grayscale = gray };
            lock (_lock)
            {
                _cache[key] = pair;
            }
            return grayscale ? pair.Grayscale : pair.Normal;
        }

        private static BitmapSource LoadPngIcon(string pngPath)
        {
            try
            {
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 96;
                bmp.UriSource = new Uri(pngPath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private BitmapSource GetFallbackIcon(bool grayscale)
        {
            if (_fallbackNormal == null)
            {
                DrawingVisual dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    LinearGradientBrush bg = new LinearGradientBrush(
                        Color.FromRgb(75, 130, 225),
                        Color.FromRgb(45, 88, 185),
                        45.0);
                    dc.DrawRoundedRectangle(bg, null, new Rect(4, 4, 56, 56), 12, 12);
                    Pen pen = new Pen(Brushes.White, 3);
                    dc.DrawEllipse(null, pen, new Point(32, 32), 14, 14);
                }
                RenderTargetBitmap rtb = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                _fallbackNormal = rtb;
                _fallbackGray = Win32Interop.CreateGrayscalePreservingAlpha(rtb);
            }
            return grayscale ? _fallbackGray : _fallbackNormal;
        }
    }

    public static class TunDetector
    {
        private static readonly string[] ExcludedKeywords = new string[]
        {
            "npcap", "filter", "scheduler", "miniport", "teredo", "6to4",
            "ip-https", "loopback", "hyper-v", "vmware", "virtualbox",
            "tailscale", "zerotier", "sangfor", "f5 networks"
        };

        private static readonly string[] TunDescriptionKeywords = new string[]
        {
            "meta tunnel", "wintun", "clash", "mihomo", "sing-box",
            "sing-tun", "flclash", "hiddify", "nekobox", "nekoray", "v2rayn"
        };

        private static readonly string[] TunNameKeywords = new string[]
        {
            "mihomo", "clash", "sing-tun", "flclash", "hiddify", "utun"
        };

        /// <summary>
        /// Returns a short display name of the active proxy TUN adapter (e.g. "Mihomo"),
        /// or null if no active proxy TUN adapter is detected.
        /// </summary>
        public static string DetectActiveTunAdapter()
        {
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic == null) continue;
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    string name = nic.Name ?? "";
                    string desc = nic.Description ?? "";
                    string nameLower = name.ToLowerInvariant();
                    string descLower = desc.ToLowerInvariant();

                    if (ContainsAny(nameLower, ExcludedKeywords) || ContainsAny(descLower, ExcludedKeywords))
                    {
                        continue;
                    }

                    bool matchedDesc = ContainsAny(descLower, TunDescriptionKeywords);
                    bool matchedName = ContainsAny(nameLower, TunNameKeywords);

                    if (matchedDesc || matchedName)
                    {
                        string label = !string.IsNullOrWhiteSpace(name) ? name.Trim() : desc.Trim();
                        if (!string.IsNullOrWhiteSpace(desc)
                            && !string.Equals(label, desc.Trim(), StringComparison.OrdinalIgnoreCase)
                            && label.Length <= 20)
                        {
                            return label;
                        }
                        return string.IsNullOrWhiteSpace(label) ? "TUN" : label;
                    }
                }
            }
            catch { }
            return null;
        }

        private static bool ContainsAny(string haystack, string[] needles)
        {
            if (string.IsNullOrEmpty(haystack)) return false;
            for (int i = 0; i < needles.Length; i++)
            {
                if (haystack.IndexOf(needles[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }
    }

    public static class ProxyProbe
    {
        public static async Task<ProxyStatus> CheckAsync(string rawURL)
        {
            string host;
            int port;
            string normalized;
            if (!ProxyURLParser.TryParseHostPort(rawURL, out host, out port, out normalized))
            {
                return ProxyStatus.Invalid("代理地址格式无效");
            }

            bool reachable = await TcpCanConnectAsync(host, port, 700);
            return reachable ? ProxyStatus.Online(host, port) : ProxyStatus.Offline(host, port);
        }

        private static async Task<bool> TcpCanConnectAsync(string host, int port, int timeoutMs)
        {
            TcpClient client = null;
            try
            {
                client = new TcpClient();
                Task connectTask = client.ConnectAsync(host, port);
                Task completed = await Task.WhenAny(connectTask, Task.Delay(timeoutMs));
                if (completed != connectTask)
                {
                    return false;
                }
                await connectTask; // observe any exception
                return client.Connected;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (client != null)
                {
                    try { client.Close(); } catch { }
                }
            }
        }
    }

    public static class AppScanner
    {
        private static readonly HashSet<string> IgnoredStartMenuFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Administrative Tools",
            "Windows Administrative Tools",
            "Accessibility",
            "Windows Ease of Access",
            "System Tools",
            "Windows System",
            "Maintenance",
            "Startup",
            "Windows PowerShell",
            "Windows Accessories"
        };

        private static readonly HashSet<string> IgnoredExeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ProxyLauncher.exe",
            "ProxyBridge.exe",
            "ProxyBridge_CLI.exe",
            "cmd.exe",
            "powershell.exe",
            "pwsh.exe",
            "conhost.exe",
            "msiexec.exe",
            "rundll32.exe",
            "regedit.exe",
            "mmc.exe",
            "explorer.exe",
            "control.exe",
            "wscript.exe",
            "cscript.exe",
            "mshta.exe",
            "unins000.exe",
            "unins001.exe",
            "uninstall.exe",
            "setup.exe",
            "installer.exe",
            "updater.exe",
            "update.exe",
            "squirrel.exe",
            "elevate.exe",
            "crashpad_handler.exe",
            "dfrgui.exe",
            "psr.exe",
            "charmap.exe",
            "narrator.exe",
            "magnify.exe",
            "osk.exe",
            "livecaptions.exe",
            "wslg.exe"
        };

        private static readonly string[] IgnoredShortcutKeywords = new string[]
        {
            "uninstall", "卸载", "readme", "help", "帮助", "website", "homepage",
            "documentation", "manual", "release notes", "license", "changelog",
            "command prompt", "developer command", "developer powershell", "check for updates",
            "error reporter", "crash reporter", "更新程序"
        };

        private sealed class DiscoveredApp
        {
            public string ExePath;
            public string DisplayName;
            public string ShortcutPath;
            public string IconPath;
            public string IconPathLight;
            public string Aumid;
            public string PackageName;
            public bool IsCustom;
            public bool HasArgs;
        }

        public static List<AppEntry> Scan(
            HashSet<string> pinnedPaths,
            List<string> customAppPaths,
            HashSet<string> runningPaths,
            HashSet<string> proxiedPaths,
            HashSet<string> proxyBridgeSelectedPaths)
        {
            Dictionary<string, DiscoveredApp> discovered = new Dictionary<string, DiscoveredApp>(StringComparer.OrdinalIgnoreCase);

            // 1. Scan Start Menu (.lnk) for clean user-facing desktop applications
            List<string> startMenuRoots = new List<string>();
            string commonPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            string userPrograms = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (!string.IsNullOrEmpty(commonPrograms) && Directory.Exists(commonPrograms)) startMenuRoots.Add(commonPrograms);
            if (!string.IsNullOrEmpty(userPrograms) && Directory.Exists(userPrograms)) startMenuRoots.Add(userPrograms);

            for (int r = 0; r < startMenuRoots.Count; r++)
            {
                ScanStartMenuDir(startMenuRoots[r], 0, discovered);
            }

            // 2. Scan Desktop shortcuts (.lnk) for apps that only place shortcuts on Desktop
            string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string publicDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            if (!string.IsNullOrEmpty(userDesktop) && Directory.Exists(userDesktop)) ScanStartMenuDir(userDesktop, 3, discovered);
            if (!string.IsNullOrEmpty(publicDesktop) && Directory.Exists(publicDesktop)) ScanStartMenuDir(publicDesktop, 3, discovered);

            // 3. Scan %LOCALAPPDATA%\Programs for modern user-installed apps (Antigravity, Cursor, VS Code, Gemini, etc.)
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                string userLocalPrograms = Path.Combine(localAppData, "Programs");
                if (Directory.Exists(userLocalPrograms))
                {
                    ScanUserProgramsDir(userLocalPrograms, discovered);
                }
            }

            // 4. Scan MSIX / Microsoft Store desktop apps (Claude, ChatGPT/OpenAI.Codex, WhatsApp, Spotify, etc.)
            ScanMsixPackages(discovered);

            // 5. Include custom added apps
            if (customAppPaths != null)
            {
                for (int i = 0; i < customAppPaths.Count; i++)
                {
                    string raw = customAppPaths[i];
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string resolved = ResolvePotentialShortcut(raw);
                    if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved)) continue;
                    if (!resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                    string std = ProxyURLParser.StandardizePath(resolved);
                    if (!discovered.ContainsKey(std))
                    {
                        discovered[std] = new DiscoveredApp
                        {
                            ExePath = std,
                            DisplayName = ResolveDisplayName(std, null),
                            ShortcutPath = "",
                            IsCustom = true,
                            HasArgs = false
                        };
                    }
                }
            }

            List<AppEntry> entries = new List<AppEntry>(discovered.Count);
            foreach (KeyValuePair<string, DiscoveredApp> kv in discovered)
            {
                DiscoveredApp item = kv.Value;
                string exeName = Path.GetFileName(item.ExePath);
                if (IgnoredExeNames.Contains(exeName) && !item.IsCustom) continue;

                bool isChromium = DetectChromiumOrElectron(item.ExePath, exeName);
                bool isAntigravity = item.DisplayName.IndexOf("antigravity", StringComparison.OrdinalIgnoreCase) >= 0
                    || exeName.IndexOf("antigravity", StringComparison.OrdinalIgnoreCase) >= 0;

                bool isRunning = IsPathRunning(item.ExePath, runningPaths);
                bool isProxied = isRunning && proxiedPaths.Contains(item.ExePath);

                AppEntry entry = new AppEntry();
                entry.Id = item.ExePath;
                entry.Path = item.ExePath;
                entry.Name = item.DisplayName;
                entry.ExecutableName = exeName;
                entry.ShortcutPath = item.ShortcutPath ?? "";
                entry.IconSourcePath = !string.IsNullOrEmpty(item.IconPath) ? item.IconPath : item.ExePath;
                entry.IconSourcePathLight = !string.IsNullOrEmpty(item.IconPathLight) ? item.IconPathLight : entry.IconSourcePath;
                entry.Aumid = item.Aumid ?? "";
                entry.PackageName = item.PackageName ?? "";
                entry.IsChromiumBased = isChromium;
                entry.IsAntigravity = isAntigravity;
                entry.IsCustomAdded = item.IsCustom;
                entry.IsPinned = pinnedPaths.Contains(item.ExePath);
                entry.IsRunning = isRunning;
                entry.IsProxiedByUs = isProxied;
                entry.IsProxyBridgeSelected = proxyBridgeSelectedPaths.Contains(item.ExePath);
                entries.Add(entry);
            }

            entries.Sort(delegate(AppEntry lhs, AppEntry rhs)
            {
                if (lhs.IsPinned != rhs.IsPinned) return lhs.IsPinned ? -1 : 1;
                return StringComparer.CurrentCultureIgnoreCase.Compare(lhs.Name, rhs.Name);
            });

            return entries;
        }

        public static bool IsPathRunning(string exePath, HashSet<string> runningPaths)
        {
            if (runningPaths == null || runningPaths.Count == 0 || string.IsNullOrEmpty(exePath)) return false;
            if (runningPaths.Contains(exePath)) return true;

            string exeName = Path.GetFileName(exePath);

            // Handle MSIX WindowsApps versioned & cross-drive/junction folders
            // (e.g. C:\Program Files\WindowsApps\Claude_5.x... -> real path D:\WindowsApps\Claude_5.x...)
            string msixSegment = GetWindowsAppsPackageSegment(exePath);
            if (!string.IsNullOrEmpty(msixSegment))
            {
                foreach (string rp in runningPaths)
                {
                    if (rp.IndexOf(msixSegment, StringComparison.OrdinalIgnoreCase) >= 0
                        && string.Equals(Path.GetFileName(rp), exeName, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            // Handle Squirrel / Velopack app-* version folders in BOTH directions:
            // 1) Entry is inside app-x.y.z\Foo.exe -> match sibling app-*\Foo.exe or root stub Foo.exe
            // 2) Entry is root stub Root\Foo.exe (e.g., Google\Gemini\Gemini.exe) -> match Root\app-*\Foo.exe
            string dir = Path.GetDirectoryName(exePath);
            if (!string.IsNullOrEmpty(dir))
            {
                string folderName = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(folderName) && folderName.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
                {
                    string parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        string prefix = parent.EndsWith("\\") ? parent : (parent + "\\");
                        foreach (string rp in runningPaths)
                        {
                            if (rp.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(Path.GetFileName(rp), exeName, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
                else
                {
                    string childAppPrefix = (dir.EndsWith("\\") ? dir : (dir + "\\")) + "app-";
                    foreach (string rp in runningPaths)
                    {
                        if (rp.StartsWith(childAppPrefix, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(Path.GetFileName(rp), exeName, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static void ScanStartMenuDir(string dir, int depth, Dictionary<string, DiscoveredApp> discovered)
        {
            if (depth > 3) return;

            string[] files;
            try { files = Directory.GetFiles(dir, "*.lnk"); }
            catch { files = new string[0]; }

            for (int i = 0; i < files.Length; i++)
            {
                string lnkPath = files[i];
                string lnkName = Path.GetFileNameWithoutExtension(lnkPath);
                if (ShouldIgnoreShortcutName(lnkName)) continue;

                ShellLinkInfo info = Win32Interop.ResolveShortcut(lnkPath);
                if (info == null || string.IsNullOrWhiteSpace(info.TargetPath)) continue;

                string target = info.TargetPath;
                bool hasArgs = !string.IsNullOrWhiteSpace(info.Arguments);

                // Resolve Squirrel Update.exe --processStart RealApp.exe
                if (string.Equals(Path.GetFileName(target), "Update.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string squirrelExe = ResolveSquirrelTarget(target, info.Arguments);
                    if (!string.IsNullOrEmpty(squirrelExe))
                    {
                        target = squirrelExe;
                        hasArgs = false;
                    }
                    else
                    {
                        continue;
                    }
                }

                if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (!File.Exists(target)) continue;

                string exeName = Path.GetFileName(target);
                if (IgnoredExeNames.Contains(exeName)) continue;
                if (IsSystemWindowsBinary(target)) continue;

                string std = ProxyURLParser.StandardizePath(target);
                DiscoveredApp existing;
                if (discovered.TryGetValue(std, out existing))
                {
                    // Prefer shortcut with no extra arguments (e.g. "Firefox" over "Firefox Private Browsing")
                    if (existing.HasArgs && !hasArgs)
                    {
                        existing.DisplayName = CleanDisplayName(lnkName, std);
                        existing.ShortcutPath = lnkPath;
                        existing.HasArgs = false;
                    }
                }
                else
                {
                    discovered[std] = new DiscoveredApp
                    {
                        ExePath = std,
                        DisplayName = CleanDisplayName(lnkName, std),
                        ShortcutPath = lnkPath,
                        IsCustom = false,
                        HasArgs = hasArgs
                    };
                }
            }

            string[] subDirs;
            try { subDirs = Directory.GetDirectories(dir); }
            catch { subDirs = new string[0]; }

            for (int i = 0; i < subDirs.Length; i++)
            {
                string folderName = Path.GetFileName(subDirs[i]);
                if (IgnoredStartMenuFolders.Contains(folderName)) continue;
                ScanStartMenuDir(subDirs[i], depth + 1, discovered);
            }
        }

        private static void ScanUserProgramsDir(string programsRoot, Dictionary<string, DiscoveredApp> discovered)
        {
            string[] appDirs;
            try { appDirs = Directory.GetDirectories(programsRoot); }
            catch { return; }

            for (int i = 0; i < appDirs.Length; i++)
            {
                string dir = appDirs[i];
                string folderName = Path.GetFileName(dir);
                if (string.Equals(folderName, "ProxyLauncher", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(folderName, "ProxyBridge", StringComparison.OrdinalIgnoreCase)) continue;

                string[] exes;
                try { exes = Directory.GetFiles(dir, "*.exe"); }
                catch { continue; }

                string bestExe = null;
                for (int j = 0; j < exes.Length; j++)
                {
                    string exeName = Path.GetFileName(exes[j]);
                    if (IgnoredExeNames.Contains(exeName)) continue;
                    if (exeName.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    string stem = Path.GetFileNameWithoutExtension(exeName);
                    if (string.Equals(stem, folderName, StringComparison.OrdinalIgnoreCase))
                    {
                        bestExe = exes[j];
                        break;
                    }
                    if (bestExe == null) bestExe = exes[j];
                }

                if (bestExe != null)
                {
                    string std = ProxyURLParser.StandardizePath(bestExe);
                    if (!discovered.ContainsKey(std))
                    {
                        discovered[std] = new DiscoveredApp
                        {
                            ExePath = std,
                            DisplayName = ResolveDisplayName(std, folderName),
                            ShortcutPath = "",
                            IsCustom = false,
                            HasArgs = false
                        };
                    }
                }
            }
        }

        /// <summary>
        /// Returns drive-independent segment like "\WindowsApps\Claude_" so NTFS junctions
        /// (e.g. C:\Program Files\WindowsApps -> D:\WindowsApps) and version upgrades always match.
        /// </summary>
        public static string GetWindowsAppsPackageSegment(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return null;
            string std = ProxyURLParser.StandardizePath(exePath);
            const string marker = @"\WindowsApps\";
            int idx = std.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;

            int pkgStart = idx + marker.Length;
            int slashAfter = std.IndexOf('\\', pkgStart);
            string pkgFolder = slashAfter > pkgStart ? std.Substring(pkgStart, slashAfter - pkgStart) : std.Substring(pkgStart);
            int firstUnderscore = pkgFolder.IndexOf('_');
            if (firstUnderscore <= 0) return null;

            string pkgName = pkgFolder.Substring(0, firstUnderscore);
            return marker + pkgName + "_";
        }

        private static bool ShouldSkipMsixPackageName(string pkgFullName)
        {
            if (string.IsNullOrWhiteSpace(pkgFullName)) return true;

            // Explicitly keep popular user-facing Microsoft tools
            if (pkgFullName.StartsWith("Microsoft.WindowsTerminal_", StringComparison.OrdinalIgnoreCase)
                || pkgFullName.StartsWith("Microsoft.PowerToys_", StringComparison.OrdinalIgnoreCase)
                || pkgFullName.StartsWith("MSTeams_", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string[] skipPrefixes = new string[]
            {
                "Microsoft.", "MicrosoftWindows.", "MicrosoftCorporationII.", "Windows.",
                "NVIDIACorp.", "Realtek", "AppUp.", "AdvancedMicroDevices",
                "B9ECED6F.", "DTSInc.", "Clipchamp.", "ElanMicroelectronics", "Synaptics"
            };
            for (int i = 0; i < skipPrefixes.Length; i++)
            {
                if (pkgFullName.StartsWith(skipPrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void ScanMsixPackages(Dictionary<string, DiscoveredApp> discovered)
        {
            const string repoKeyPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            try
            {
                using (RegistryKey root = Registry.CurrentUser.OpenSubKey(repoKeyPath, false))
                {
                    if (root == null) return;
                    string[] subNames = root.GetSubKeyNames();
                    for (int i = 0; i < subNames.Length; i++)
                    {
                        string pkgFullName = subNames[i];
                        if (ShouldSkipMsixPackageName(pkgFullName)) continue;

                        try
                        {
                            using (RegistryKey pkgKey = root.OpenSubKey(pkgFullName, false))
                            {
                                if (pkgKey == null) continue;
                                string rootFolder = pkgKey.GetValue("PackageRootFolder") as string;
                                if (string.IsNullOrWhiteSpace(rootFolder)) continue;
                                if (rootFolder.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0) continue;

                                string manifestPath = Path.Combine(rootFolder, "AppxManifest.xml");
                                if (!File.Exists(manifestPath)) continue;

                                ParseMsixManifest(pkgFullName, rootFolder, manifestPath, discovered);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static void ParseMsixManifest(
            string pkgFullName,
            string rootFolder,
            string manifestPath,
            Dictionary<string, DiscoveredApp> discovered)
        {
            string xmlText;
            try { xmlText = File.ReadAllText(manifestPath); }
            catch { return; }

            if (xmlText.IndexOf("Executable=", StringComparison.OrdinalIgnoreCase) < 0) return;

            XmlDocument doc = new XmlDocument();
            try { doc.LoadXml(xmlText); }
            catch { return; }

            // Skip framework / resource packages
            XmlNodeList propsNodes = doc.GetElementsByTagName("Framework");
            if (propsNodes.Count > 0 && string.Equals(propsNodes[0].InnerText.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                return;
            XmlNodeList resNodes = doc.GetElementsByTagName("ResourcePackage");
            if (resNodes.Count > 0 && string.Equals(resNodes[0].InnerText.Trim(), "true", StringComparison.OrdinalIgnoreCase))
                return;

            string pkgName = "";
            XmlNodeList idNodes = doc.GetElementsByTagName("Identity");
            if (idNodes.Count > 0 && idNodes[0].Attributes != null && idNodes[0].Attributes["Name"] != null)
            {
                pkgName = idNodes[0].Attributes["Name"].Value;
            }
            if (string.IsNullOrWhiteSpace(pkgName))
            {
                int us = pkgFullName.IndexOf('_');
                pkgName = us > 0 ? pkgFullName.Substring(0, us) : pkgFullName;
            }

            int lastUs = pkgFullName.LastIndexOf('_');
            string pubId = (lastUs > 0 && lastUs + 1 < pkgFullName.Length) ? pkgFullName.Substring(lastUs + 1) : "";
            string pkgFamilyName = string.IsNullOrEmpty(pubId) ? "" : (pkgName + "_" + pubId);

            XmlNodeList appNodes = doc.GetElementsByTagName("Application");
            for (int i = 0; i < appNodes.Count; i++)
            {
                XmlElement appEl = appNodes[i] as XmlElement;
                if (appEl == null) continue;

                string appId = appEl.GetAttribute("Id");
                string exeRel = appEl.GetAttribute("Executable");
                if (string.IsNullOrWhiteSpace(exeRel) || !exeRel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    continue;

                XmlElement veEl = FindChildByLocalName(appEl, "VisualElements");
                if (veEl == null) continue;

                string appListEntry = veEl.GetAttribute("AppListEntry");
                if (string.Equals(appListEntry, "none", StringComparison.OrdinalIgnoreCase))
                    continue;

                string fullExe = ProxyURLParser.StandardizePath(Path.Combine(rootFolder, exeRel.Replace('/', '\\')));
                if (!File.Exists(fullExe)) continue;

                string exeName = Path.GetFileName(fullExe);
                if (IgnoredExeNames.Contains(exeName)) continue;

                string displayName = (veEl.GetAttribute("DisplayName") ?? "").Trim();
                if (string.IsNullOrEmpty(displayName) || displayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                {
                    displayName = ResolveDisplayName(fullExe, Path.GetFileNameWithoutExtension(exeName));
                }

                string aumid = (!string.IsNullOrEmpty(pkgFamilyName) && !string.IsNullOrEmpty(appId))
                    ? (pkgFamilyName + "!" + appId)
                    : "";

                // Prefer official MSIX square logo PNG (theme-aware: lightunplated for light mode, unplated for dark mode)
                string logoRel = veEl.GetAttribute("Square44x44Logo");
                if (string.IsNullOrWhiteSpace(logoRel)) logoRel = veEl.GetAttribute("Square150x150Logo");
                string resolvedLogoDark = ResolveMsixLogoPath(rootFolder, logoRel, true);
                string resolvedLogoLight = ResolveMsixLogoPath(rootFolder, logoRel, false);

                if (!discovered.ContainsKey(fullExe))
                {
                    discovered[fullExe] = new DiscoveredApp
                    {
                        ExePath = fullExe,
                        DisplayName = displayName,
                        ShortcutPath = "",
                        IconPath = resolvedLogoDark ?? fullExe,
                        IconPathLight = resolvedLogoLight ?? resolvedLogoDark ?? fullExe,
                        Aumid = aumid,
                        PackageName = pkgName,
                        IsCustom = false,
                        HasArgs = false
                    };
                }
            }
        }

        private static XmlElement FindChildByLocalName(XmlElement parent, string localName)
        {
            for (int i = 0; i < parent.ChildNodes.Count; i++)
            {
                XmlElement el = parent.ChildNodes[i] as XmlElement;
                if (el != null && string.Equals(el.LocalName, localName, StringComparison.OrdinalIgnoreCase))
                {
                    return el;
                }
            }
            return null;
        }

        private static string ResolveMsixLogoPath(string rootFolder, string relLogo, bool darkTheme)
        {
            if (string.IsNullOrWhiteSpace(relLogo)) return null;
            string cleanRel = relLogo.Replace('/', '\\').TrimStart('\\');
            string baseFull = Path.Combine(rootFolder, cleanRel);
            string dir = Path.GetDirectoryName(baseFull);
            string stem = Path.GetFileNameWithoutExtension(baseFull);
            string ext = Path.GetExtension(baseFull);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;

            string primarySuffix = darkTheme ? "_altform-unplated" : "_altform-lightunplated";
            string fallbackSuffix = darkTheme ? "_altform-lightunplated" : "_altform-unplated";

            string[] candidates = new string[]
            {
                Path.Combine(dir, stem + ".targetsize-96" + primarySuffix + ext),
                Path.Combine(dir, stem + ".targetsize-48" + primarySuffix + ext),
                Path.Combine(dir, stem + ".targetsize-256" + primarySuffix + ext),
                Path.Combine(dir, stem + ".targetsize-96" + fallbackSuffix + ext),
                Path.Combine(dir, stem + ".targetsize-48" + fallbackSuffix + ext),
                Path.Combine(dir, stem + ".targetsize-256" + fallbackSuffix + ext),
                Path.Combine(dir, stem + ".targetsize-96" + ext),
                Path.Combine(dir, stem + ".targetsize-48" + ext),
                Path.Combine(dir, stem + ".scale-200" + ext),
                Path.Combine(dir, stem + ".scale-150" + ext),
                baseFull
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        public static string ResolvePotentialShortcut(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                ShellLinkInfo info = Win32Interop.ResolveShortcut(path);
                if (info == null || string.IsNullOrWhiteSpace(info.TargetPath)) return "";
                if (string.Equals(Path.GetFileName(info.TargetPath), "Update.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string resolved = ResolveSquirrelTarget(info.TargetPath, info.Arguments);
                    if (!string.IsNullOrEmpty(resolved)) return resolved;
                }
                return info.TargetPath;
            }
            return path;
        }

        private static string ResolveSquirrelTarget(string updateExePath, string arguments)
        {
            if (string.IsNullOrWhiteSpace(arguments)) return null;
            List<string> tokens = ProxyURLParser.ParseExtraArgs(arguments);
            string targetExeName = null;
            for (int i = 0; i < tokens.Count; i++)
            {
                if (string.Equals(tokens[i], "--processStart", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
                {
                    targetExeName = tokens[i + 1];
                    break;
                }
                if (tokens[i].StartsWith("--processStart=", StringComparison.OrdinalIgnoreCase))
                {
                    targetExeName = tokens[i].Substring("--processStart=".Length);
                    break;
                }
            }
            if (string.IsNullOrWhiteSpace(targetExeName)) return null;

            string rootDir = Path.GetDirectoryName(updateExePath);
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir)) return null;

            string[] appDirs;
            try { appDirs = Directory.GetDirectories(rootDir, "app-*"); }
            catch { return null; }

            Array.Sort(appDirs, StringComparer.OrdinalIgnoreCase);
            for (int i = appDirs.Length - 1; i >= 0; i--)
            {
                string candidate = Path.Combine(appDirs[i], targetExeName);
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        private static bool ShouldIgnoreShortcutName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            for (int i = 0; i < IgnoredShortcutKeywords.Length; i++)
            {
                if (name.IndexOf(IgnoredShortcutKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsSystemWindowsBinary(string exePath)
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (string.IsNullOrEmpty(winDir)) return false;
            return exePath.StartsWith(winDir + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static string CleanDisplayName(string lnkName, string exePath)
        {
            string cleaned = (lnkName ?? "").Trim();
            if (cleaned.Length > 0) return cleaned;
            return ResolveDisplayName(exePath, null);
        }

        private static string ResolveDisplayName(string exePath, string fallback)
        {
            try
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(fvi.ProductName) && fvi.ProductName.Length <= 40)
                {
                    return fvi.ProductName.Trim();
                }
                if (!string.IsNullOrWhiteSpace(fvi.FileDescription) && fvi.FileDescription.Length <= 40)
                {
                    return fvi.FileDescription.Trim();
                }
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(fallback)) return fallback.Trim();
            return Path.GetFileNameWithoutExtension(exePath);
        }

        public static bool DetectChromiumOrElectron(string exePath, string exeName)
        {
            string lower = (exeName ?? "").ToLowerInvariant();
            string[] knownNames = new string[]
            {
                "chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe", "opera.exe",
                "arc.exe", "chromium.exe", "electron.exe", "code.exe", "cursor.exe",
                "antigravity.exe", "discord.exe", "slack.exe", "notion.exe", "obsidian.exe",
                "figma.exe", "postman.exe", "insomnia.exe", "windsurf.exe", "claude.exe"
            };
            for (int i = 0; i < knownNames.Length; i++)
            {
                if (lower == knownNames[i]) return true;
            }

            try
            {
                string dir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    if (File.Exists(Path.Combine(dir, "chrome_elf.dll"))) return true;
                    if (File.Exists(Path.Combine(dir, "libcef.dll"))) return true;
                    if (File.Exists(Path.Combine(dir, "v8_context_snapshot.bin"))) return true;
                    if (File.Exists(Path.Combine(dir, "resources", "app.asar"))) return true;
                    if (File.Exists(Path.Combine(dir, "resources", "electron.asar"))) return true;
                }
            }
            catch { }

            return false;
        }
    }

    public enum LaunchResultKind
    {
        Launched,
        Failed,
        TimeoutWaitingForQuit
    }

    public sealed class LaunchResult
    {
        public LaunchResultKind Kind { get; private set; }
        public string ErrorMessage { get; private set; }

        private LaunchResult(LaunchResultKind kind, string err)
        {
            Kind = kind;
            ErrorMessage = err ?? "";
        }

        public static LaunchResult Launched() { return new LaunchResult(LaunchResultKind.Launched, ""); }
        public static LaunchResult Timeout() { return new LaunchResult(LaunchResultKind.TimeoutWaitingForQuit, ""); }
        public static LaunchResult Failed(string msg) { return new LaunchResult(LaunchResultKind.Failed, msg); }
    }

    public static class AppLauncher
    {
        public static HashSet<string> SnapshotRunningPaths()
        {
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return paths; }

            for (int i = 0; i < all.Length; i++)
            {
                Process p = all[i];
                try
                {
                    string img = Win32Interop.GetProcessImagePath(p.Id);
                    if (!string.IsNullOrEmpty(img))
                    {
                        paths.Add(ProxyURLParser.StandardizePath(img));
                    }
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }
            return paths;
        }

        public static List<Process> FindRunningProcesses(AppEntry entry)
        {
            List<Process> matches = new List<Process>();
            string targetStd = ProxyURLParser.StandardizePath(entry.Path);
            string targetExe = Path.GetFileName(targetStd);
            string msixSegment = AppScanner.GetWindowsAppsPackageSegment(targetStd);
            string squirrelRootPrefix = null;
            string childAppPrefix = null;

            string dir = Path.GetDirectoryName(targetStd);
            if (!string.IsNullOrEmpty(dir))
            {
                string folder = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(folder) && folder.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
                {
                    string parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        squirrelRootPrefix = parent.EndsWith("\\") ? parent : (parent + "\\");
                    }
                }
                else
                {
                    childAppPrefix = (dir.EndsWith("\\") ? dir : (dir + "\\")) + "app-";
                }
            }

            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return matches; }

            for (int i = 0; i < all.Length; i++)
            {
                Process p = all[i];
                bool matched = false;
                try
                {
                    string img = Win32Interop.GetProcessImagePath(p.Id);
                    if (!string.IsNullOrEmpty(img))
                    {
                        string std = ProxyURLParser.StandardizePath(img);
                        if (string.Equals(std, targetStd, StringComparison.OrdinalIgnoreCase))
                        {
                            matched = true;
                        }
                        else if (!string.IsNullOrEmpty(msixSegment)
                            && std.IndexOf(msixSegment, StringComparison.OrdinalIgnoreCase) >= 0
                            && string.Equals(Path.GetFileName(std), targetExe, StringComparison.OrdinalIgnoreCase))
                        {
                            matched = true;
                        }
                        else if (squirrelRootPrefix != null
                            && std.StartsWith(squirrelRootPrefix, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(Path.GetFileName(std), targetExe, StringComparison.OrdinalIgnoreCase))
                        {
                            matched = true;
                        }
                        else if (childAppPrefix != null
                            && std.StartsWith(childAppPrefix, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(Path.GetFileName(std), targetExe, StringComparison.OrdinalIgnoreCase))
                        {
                            matched = true;
                        }
                    }
                }
                catch { }

                if (matched)
                {
                    matches.Add(p);
                }
                else
                {
                    p.Dispose();
                }
            }
            return matches;
        }

        public static bool TryActivateApp(AppEntry entry)
        {
            List<Process> procs = FindRunningProcesses(entry);
            if (procs.Count == 0) return false;
            try
            {
                HashSet<int> pids = new HashSet<int>();
                for (int i = 0; i < procs.Count; i++) pids.Add(procs[i].Id);
                return Win32Interop.ActivateAnyWindowForPids(pids);
            }
            finally
            {
                DisposeList(procs);
            }
        }

        public static async Task<bool> QuitAppAsync(AppEntry entry, bool force)
        {
            List<Process> targets = FindRunningProcesses(entry);
            if (targets.Count == 0) return true;

            bool hadVisibleWindow = HasVisibleWindow(targets);

            try
            {
                // Seamless tray handling: if the app has NO visible window (already purely in tray/background),
                // terminate its process tree directly without nagging the user for a second confirmation.
                bool effectiveForce = force || !hadVisibleWindow;
                SendQuitSignal(targets, effectiveForce);
                force = effectiveForce;
            }
            finally
            {
                DisposeList(targets);
            }

            int maxAttempts = force ? 30 : 45; // 3.0s / 4.5s
            int hiddenToTrayStreak = 0;
            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                await Task.Delay(100);
                List<Process> remaining = FindRunningProcesses(entry);
                bool empty = (remaining.Count == 0);

                if (!empty && !force)
                {
                    bool anyVisible = HasVisibleWindow(remaining);
                    if (!anyVisible)
                    {
                        hiddenToTrayStreak++;
                        // Window closed cleanly without any "Save changes?" prompt and hid to tray:
                        // wait 0.8s grace period so the app finishes flushing state, then seamlessly end background process tree.
                        if (hiddenToTrayStreak >= 8)
                        {
                            SendQuitSignal(remaining, true);
                            force = true;
                            maxAttempts = attempt + 25;
                        }
                    }
                    else
                    {
                        hiddenToTrayStreak = 0;
                        if (attempt == 25) SendQuitSignal(remaining, false);
                    }
                }
                DisposeList(remaining);

                if (empty)
                {
                    // Give Electron single-instance lock and child processes (like language_server) time to clean up
                    await Task.Delay(350);
                    return true;
                }
            }

            List<Process> finalCheck = FindRunningProcesses(entry);
            bool exited = (finalCheck.Count == 0);
            DisposeList(finalCheck);
            return exited;
        }

        private static bool HasVisibleWindow(List<Process> procs)
        {
            HashSet<int> pids = new HashSet<int>();
            for (int i = 0; i < procs.Count; i++)
            {
                try
                {
                    if (!procs[i].HasExited) pids.Add(procs[i].Id);
                }
                catch { }
            }
            return Win32Interop.HasAnyVisibleWindowForPids(pids);
        }

        private static bool SendQuitSignal(List<Process> targets, bool force)
        {
            bool sentWindowClose = false;
            for (int i = 0; i < targets.Count; i++)
            {
                try
                {
                    if (targets[i].HasExited) continue;
                    if (force)
                    {
                        KillProcessTree(targets[i]);
                    }
                    else
                    {
                        if (targets[i].CloseMainWindow())
                        {
                            sentWindowClose = true;
                        }
                    }
                }
                catch { }
            }
            return sentWindowClose;
        }

        private static void KillProcessTree(Process proc)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "taskkill.exe";
                psi.Arguments = string.Format("/F /T /PID {0}", proc.Id);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process tk = Process.Start(psi))
                {
                    tk.WaitForExit(3000);
                }
            }
            catch { }

            try
            {
                if (!proc.HasExited) proc.Kill();
            }
            catch { }
        }

        private static void DisposeList(List<Process> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                try { list[i].Dispose(); } catch { }
            }
        }

        public static async Task<LaunchResult> LaunchAsync(
            AppEntry entry,
            bool useProxy,
            ProxyConfig globalConfig,
            PerAppConfig perApp,
            bool restartIfRunning,
            bool forceQuit)
        {
            if (restartIfRunning)
            {
                List<Process> running = FindRunningProcesses(entry);
                bool hasRunning = running.Count > 0;
                DisposeList(running);
                if (hasRunning)
                {
                    bool exited = await QuitAppAsync(entry, forceQuit);
                    if (!exited) return LaunchResult.Timeout();
                }
            }

            if (!File.Exists(entry.Path))
            {
                if (!string.IsNullOrEmpty(entry.Aumid))
                {
                    return SpawnMsixByAumid(entry.Aumid);
                }
                return LaunchResult.Failed("可执行文件不存在：" + entry.Path);
            }

            // MSIX packaged apps (Claude, ChatGPT, Store apps): in normal/ProxyBridge mode,
            // launch via Explorer shell:AppsFolder\<AUMID> to preserve MSIX package identity & stay non-elevated.
            if (!useProxy && !string.IsNullOrEmpty(entry.Aumid))
            {
                return await Task.Run(delegate() { return SpawnMsixByAumid(entry.Aumid); });
            }

            Dictionary<string, string> env = BuildCleanEnvironment();
            List<string> appArgs = new List<string>();

            if (useProxy)
            {
                string rawProxy = string.IsNullOrWhiteSpace(perApp.CustomProxyURL)
                    ? globalConfig.ProxyURL
                    : perApp.CustomProxyURL;

                string host;
                int port;
                string proxyURL;
                if (!ProxyURLParser.TryParseHostPort(rawProxy, out host, out port, out proxyURL))
                {
                    return LaunchResult.Failed("代理地址格式无效：" + rawProxy);
                }

                string noProxy = (globalConfig.NoProxy ?? "").Trim();
                env["HTTP_PROXY"] = proxyURL;
                env["HTTPS_PROXY"] = proxyURL;
                env["ALL_PROXY"] = proxyURL;
                env["http_proxy"] = proxyURL;
                env["https_proxy"] = proxyURL;
                env["all_proxy"] = proxyURL;

                if (!string.IsNullOrEmpty(noProxy))
                {
                    env["NO_PROXY"] = noProxy;
                    env["no_proxy"] = noProxy;
                }

                if (globalConfig.InjectAgyGatewayProxy || entry.IsAntigravity)
                {
                    env["AGY_LLM_GATEWAY_PROXY_URL"] = proxyURL;
                }

                List<KeyValuePair<string, string>> extraEnv = ProxyURLParser.ParseExtraEnv(perApp.ExtraEnvText);
                for (int i = 0; i < extraEnv.Count; i++)
                {
                    env[extraEnv[i].Key] = extraEnv[i].Value;
                }

                bool shouldAddChromiumFlags;
                switch (perApp.ChromiumFlagMode)
                {
                    case ChromiumFlagMode.ForceOn:
                        shouldAddChromiumFlags = true;
                        break;
                    case ChromiumFlagMode.ForceOff:
                        shouldAddChromiumFlags = false;
                        break;
                    default:
                        shouldAddChromiumFlags = globalConfig.AutoChromiumFlags && entry.IsChromiumBased;
                        break;
                }

                if (shouldAddChromiumFlags)
                {
                    appArgs.Add("--proxy-server=" + proxyURL);
                    string bypass = ProxyURLParser.ChromiumBypassList(noProxy);
                    if (!string.IsNullOrEmpty(bypass))
                    {
                        appArgs.Add("--proxy-bypass-list=" + bypass);
                    }
                }

                appArgs.AddRange(ProxyURLParser.ParseExtraArgs(perApp.ExtraArgsText));
            }
            else
            {
                // Direct launch / ProxyBridge mode: explicitly clear inherited proxy variables
                string[] clearKeys = new string[]
                {
                    "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY",
                    "http_proxy", "https_proxy", "all_proxy",
                    "AGY_LLM_GATEWAY_PROXY_URL"
                };
                for (int i = 0; i < clearKeys.Length; i++)
                {
                    env.Remove(clearKeys[i]);
                }
                appArgs.AddRange(ProxyURLParser.ParseExtraArgs(perApp.ExtraArgsText));
            }

            List<string> quotedArgs = new List<string>(appArgs.Count);
            for (int i = 0; i < appArgs.Count; i++)
            {
                quotedArgs.Add(ProxyURLParser.QuoteWindowsArg(appArgs[i]));
            }
            string argsJoined = string.Join(" ", quotedArgs.ToArray());
            string workingDir = Path.GetDirectoryName(entry.Path);

            return await Task.Run(delegate()
            {
                return SpawnApp(entry.Path, argsJoined, workingDir, env);
            });
        }

        private static Dictionary<string, string> BuildCleanEnvironment()
        {
            Dictionary<string, string> env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IDictionary current = Environment.GetEnvironmentVariables();
            foreach (DictionaryEntry de in current)
            {
                string k = de.Key as string;
                string v = de.Value as string;
                if (string.IsNullOrEmpty(k)) continue;
                if (k.StartsWith("DSH_", StringComparison.OrdinalIgnoreCase)) continue;
                env[k] = v ?? "";
            }
            env.Remove("ELECTRON_RUN_AS_NODE");
            env.Remove("ELECTRON_NO_ASAR");
            env.Remove("NODE_OPTIONS");
            return env;
        }

        private static LaunchResult SpawnMsixByAumid(string aumid)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "explorer.exe";
                psi.Arguments = "shell:AppsFolder\\" + aumid;
                psi.UseShellExecute = true;
                Process.Start(psi);
                return LaunchResult.Launched();
            }
            catch (Exception ex)
            {
                return LaunchResult.Failed(ex.Message);
            }
        }

        private static LaunchResult SpawnApp(
            string exePath,
            string arguments,
            string workingDir,
            Dictionary<string, string> env)
        {
            // If ProxyLauncher is running as Admin (for ProxyBridge/WinDivert), launch target app
            // de-elevated under the Explorer desktop token so apps don't inherit Admin privileges!
            if (Win32Interop.IsRunningAsAdmin())
            {
                string deElevErr;
                if (Win32Interop.TryLaunchDeElevated(exePath, arguments, workingDir, env, out deElevErr))
                {
                    return LaunchResult.Launched();
                }
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = arguments;
                psi.WorkingDirectory = string.IsNullOrEmpty(workingDir) ? "" : workingDir;
                psi.UseShellExecute = false;
                psi.EnvironmentVariables.Clear();
                foreach (KeyValuePair<string, string> kv in env)
                {
                    psi.EnvironmentVariables[kv.Key] = kv.Value;
                }
                Process.Start(psi);
                return LaunchResult.Launched();
            }
            catch (Exception ex)
            {
                return LaunchResult.Failed(ex.Message);
            }
        }
    }

    public static class LaunchAtLoginManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "ProxyLauncher";
        private const string TaskName = "ProxyLauncher";

        public static bool IsEnabled
        {
            get
            {
                return HasScheduledTask() || HasRegistryRunEntry();
            }
        }

        public static bool IsElevatedTaskEnabled
        {
            get
            {
                return HasScheduledTask();
            }
        }

        public static void UpgradeRegistryToElevatedTaskIfNeeded()
        {
            if (!Win32Interop.IsRunningAsAdmin()) return;
            if (!HasRegistryRunEntry() || HasScheduledTask()) return;
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                string err;
                if (CreateElevatedScheduledTask(exePath, out err))
                {
                    RemoveRegistryRunEntry();
                }
            }
            catch { }
        }

        public static bool SetEnabled(bool enabled, out string errorMessage)
        {
            errorMessage = "";
            if (!enabled)
            {
                RemoveRegistryRunEntry();
                RemoveScheduledTask();
                return true;
            }

            string exePath;
            try
            {
                exePath = Process.GetCurrentProcess().MainModule.FileName;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }

            // When running as Administrator, create a Highest-privilege logon Scheduled Task
            // so ProxyLauncher starts cleanly with WinDivert/ProxyBridge access and ZERO UAC prompts!
            if (Win32Interop.IsRunningAsAdmin())
            {
                RemoveRegistryRunEntry();
                string taskErr;
                if (CreateElevatedScheduledTask(exePath, out taskErr))
                {
                    return true;
                }
                // Fallback to registry Run entry if Task Scheduler fails
                return SetRegistryRunEntry(exePath, out errorMessage);
            }

            RemoveScheduledTask();
            return SetRegistryRunEntry(exePath, out errorMessage);
        }

        private static bool HasRegistryRunEntry()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(ValueName);
                    return val != null && !string.IsNullOrWhiteSpace(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool SetRegistryRunEntry(string exePath, out string errorMessage)
        {
            errorMessage = "";
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null)
                    {
                        errorMessage = "无法打开注册表启动项";
                        return false;
                    }
                    key.SetValue(ValueName, "\"" + exePath + "\" --minimized");
                    return true;
                }
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static void RemoveRegistryRunEntry()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null && key.GetValue(ValueName) != null)
                    {
                        key.DeleteValue(ValueName, false);
                    }
                }
            }
            catch { }
        }

        private static bool HasScheduledTask()
        {
            try
            {
                int exitCode = RunSchtasks("/Query /TN \"" + TaskName + "\"");
                return exitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool CreateElevatedScheduledTask(string exePath, out string errorMessage)
        {
            errorMessage = "";
            try
            {
                string userId = Environment.UserDomainName + "\\" + Environment.UserName;
                string xml =
                    "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                    "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                    "  <Triggers>\r\n" +
                    "    <LogonTrigger>\r\n" +
                    "      <Enabled>true</Enabled>\r\n" +
                    "      <UserId>" + EscapeXml(userId) + "</UserId>\r\n" +
                    "    </LogonTrigger>\r\n" +
                    "  </Triggers>\r\n" +
                    "  <Principals>\r\n" +
                    "    <Principal id=\"Author\">\r\n" +
                    "      <UserId>" + EscapeXml(userId) + "</UserId>\r\n" +
                    "      <LogonType>InteractiveToken</LogonType>\r\n" +
                    "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                    "    </Principal>\r\n" +
                    "  </Principals>\r\n" +
                    "  <Settings>\r\n" +
                    "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                    "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                    "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                    "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                    "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                    "    <Enabled>true</Enabled>\r\n" +
                    "  </Settings>\r\n" +
                    "  <Actions Context=\"Author\">\r\n" +
                    "    <Exec>\r\n" +
                    "      <Command>" + EscapeXml(exePath) + "</Command>\r\n" +
                    "      <Arguments>--minimized</Arguments>\r\n" +
                    "    </Exec>\r\n" +
                    "  </Actions>\r\n" +
                    "</Task>";

                string tempXml = Path.Combine(Path.GetTempPath(), "ProxyLauncher_Task.xml");
                File.WriteAllText(tempXml, xml, System.Text.Encoding.Unicode);
                try
                {
                    int code = RunSchtasks("/Create /TN \"" + TaskName + "\" /XML \"" + tempXml + "\" /F");
                    if (code == 0) return true;
                    errorMessage = "计划任务创建失败（退出码 " + code + "）";
                    return false;
                }
                finally
                {
                    try { File.Delete(tempXml); } catch { }
                }
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        private static void RemoveScheduledTask()
        {
            try
            {
                RunSchtasks("/Delete /TN \"" + TaskName + "\" /F");
            }
            catch { }
        }

        private static int RunSchtasks(string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "schtasks.exe";
            psi.Arguments = args;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process proc = Process.Start(psi))
            {
                proc.WaitForExit(5000);
                return proc.HasExited ? proc.ExitCode : -1;
            }
        }

        private static string EscapeXml(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;")
                    .Replace("<", "&lt;")
                    .Replace(">", "&gt;")
                    .Replace("\"", "&quot;")
                    .Replace("'", "&apos;");
        }
    }
}
