using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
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
        public sealed class InterfaceSnapshot
        {
            public int InterfaceIndex;
            public string Name;
            public string Description;
            public List<byte[]> Ipv4Addresses;
        }

        private static readonly string[] ExcludedKeywords = new string[]
        {
            "npcap", "filter", "scheduler", "miniport", "teredo", "6to4",
            "ip-https", "loopback", "hyper-v", "vmware", "virtualbox",
            "tailscale", "zerotier", "sangfor", "f5 networks",
            "wireguard", "cloudflare", "warp", "openvpn", "nordlynx",
            "mullvad", "proton", "easytier"
        };

        private static readonly string[] ExplicitProxyTunKeywords = new string[]
        {
            "meta tunnel", "clash", "mihomo", "sing-box",
            "sing-tun", "flclash", "hiddify", "nekobox", "nekoray", "v2rayn"
        };

        private static readonly string[] GenericTunKeywords = new string[]
        {
            "wintun", "utun"
        };

        /// <summary>
        /// Returns a short display name of the active proxy TUN adapter (e.g. "Mihomo"),
        /// or null if no active proxy TUN adapter is detected.
        /// Mirrors macOS TunDetector: validates IPv4 proxy subnets and IPv4 routing table
        /// so split-tunnel VPNs (WireGuard / WARP / OpenVPN / Tailscale) are not misclassified.
        /// </summary>
        public static string DetectActiveTunAdapter()
        {
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                List<InterfaceSnapshot> snapshots = new List<InterfaceSnapshot>();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic == null) continue;
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    InterfaceSnapshot snap = new InterfaceSnapshot();
                    snap.Name = nic.Name ?? "";
                    snap.Description = nic.Description ?? "";
                    snap.InterfaceIndex = -1;
                    snap.Ipv4Addresses = new List<byte[]>();

                    try
                    {
                        IPInterfaceProperties ipProps = nic.GetIPProperties();
                        if (ipProps != null)
                        {
                            try
                            {
                                IPv4InterfaceProperties v4Props = ipProps.GetIPv4Properties();
                                if (v4Props != null) snap.InterfaceIndex = v4Props.Index;
                            }
                            catch { }

                            UnicastIPAddressInformationCollection unicasts = ipProps.UnicastAddresses;
                            if (unicasts != null)
                            {
                                for (int j = 0; j < unicasts.Count; j++)
                                {
                                    IPAddress addr = unicasts[j].Address;
                                    if (addr != null && addr.AddressFamily == AddressFamily.InterNetwork)
                                    {
                                        byte[] bytes = addr.GetAddressBytes();
                                        if (bytes != null && bytes.Length == 4)
                                        {
                                            snap.Ipv4Addresses.Add(bytes);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }

                    snapshots.Add(snap);
                }

                return DetectFromSnapshot(snapshots, Win32Interop.SnapshotIpv4Routes);
            }
            catch { }
            return null;
        }

        public static string DetectFromSnapshot(List<InterfaceSnapshot> upInterfaces, List<Win32Interop.Ipv4RouteEntry> routes)
        {
            return DetectFromSnapshot(upInterfaces, delegate() { return routes; });
        }

        private static string DetectFromSnapshot(List<InterfaceSnapshot> upInterfaces, Func<List<Win32Interop.Ipv4RouteEntry>> routeProvider)
        {
            if (upInterfaces == null || upInterfaces.Count == 0) return null;

            List<InterfaceSnapshot> routingCandidates = new List<InterfaceSnapshot>();

            for (int i = 0; i < upInterfaces.Count; i++)
            {
                InterfaceSnapshot nic = upInterfaces[i];
                if (nic == null) continue;

                string name = nic.Name ?? "";
                string desc = nic.Description ?? "";
                string nameLower = name.ToLowerInvariant();
                string descLower = desc.ToLowerInvariant();

                if (ContainsAny(nameLower, ExcludedKeywords) || ContainsAny(descLower, ExcludedKeywords))
                {
                    continue;
                }

                bool isExplicitProxyTun = ContainsAny(nameLower, ExplicitProxyTunKeywords)
                    || ContainsAny(descLower, ExplicitProxyTunKeywords);
                bool isGenericTun = ContainsAny(nameLower, GenericTunKeywords)
                    || ContainsAny(descLower, GenericTunKeywords)
                    || IsTunNamePrefix(nameLower);

                if (!isExplicitProxyTun && !isGenericTun)
                {
                    continue;
                }

                bool hasValidIpv4 = false;
                bool hasHighConfidenceProxyIp = false;
                if (nic.Ipv4Addresses != null)
                {
                    for (int j = 0; j < nic.Ipv4Addresses.Count; j++)
                    {
                        byte[] b = nic.Ipv4Addresses[j];
                        if (b == null || b.Length != 4) continue;
                        if (b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] == 0) continue;
                        // Exclude loopback (127/8), APIPA (169.254/16), and CGNAT/Tailscale (100.64/10)
                        if (b[0] == 127) continue;
                        if (b[0] == 169 && b[1] == 254) continue;
                        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) continue;

                        hasValidIpv4 = true;

                        // Clash / Mihomo / FlClash / Surge / Stash standard TUN subnet: 198.18.0.0/15
                        if (b[0] == 198 && (b[1] == 18 || b[1] == 19))
                        {
                            hasHighConfidenceProxyIp = true;
                            break;
                        }
                        // sing-box / Hiddify / NekoBox / v2rayN standard TUN gateway: 172.18.0.1-2 / 172.19.0.1-2
                        if (b[0] == 172 && (b[1] == 18 || b[1] == 19) && b[2] == 0 && b[3] <= 2)
                        {
                            hasHighConfidenceProxyIp = true;
                            break;
                        }
                    }
                }

                if (hasHighConfidenceProxyIp)
                {
                    return FormatAdapterLabel(name, desc);
                }

                if (isExplicitProxyTun && hasValidIpv4)
                {
                    return FormatAdapterLabel(name, desc);
                }

                if (hasValidIpv4 && nic.InterfaceIndex > 0)
                {
                    routingCandidates.Add(nic);
                }
            }

            if (routingCandidates.Count > 0 && routeProvider != null)
            {
                List<Win32Interop.Ipv4RouteEntry> routes = routeProvider();
                if (routes != null && routes.Count > 0)
                {
                    HashSet<uint> hijackingIfs = FindGlobalRouteInterfaces(routes);
                    for (int i = 0; i < routingCandidates.Count; i++)
                    {
                        InterfaceSnapshot cand = routingCandidates[i];
                        if (hijackingIfs.Contains((uint)cand.InterfaceIndex))
                        {
                            return FormatAdapterLabel(cand.Name, cand.Description);
                        }
                    }
                }
            }

            return null;
        }

        private static HashSet<uint> FindGlobalRouteInterfaces(List<Win32Interop.Ipv4RouteEntry> routes)
        {
            HashSet<uint> result = new HashSet<uint>();
            HashSet<uint> splitLow = new HashSet<uint>();
            HashSet<uint> splitHigh = new HashSet<uint>();
            uint minDefaultMetric = uint.MaxValue;
            List<Win32Interop.Ipv4RouteEntry> defaultRoutes = new List<Win32Interop.Ipv4RouteEntry>();

            // Network byte order uint constants on little-endian Windows:
            // 0.0.0.0 -> 0x00000000, 128.0.0.0 (/1 mask or high-half dest) -> 0x00000080
            const uint HalfMask = 0x00000080u;
            const uint HighHalfDest = 0x00000080u;

            for (int i = 0; i < routes.Count; i++)
            {
                Win32Interop.Ipv4RouteEntry r = routes[i];
                if (r == null) continue;
                if (r.Dest == 0u && r.Mask == 0u)
                {
                    defaultRoutes.Add(r);
                    if (r.Metric < minDefaultMetric)
                    {
                        minDefaultMetric = r.Metric;
                    }
                }
                else if (r.Dest == 0u && r.Mask == HalfMask)
                {
                    splitLow.Add(r.IfIndex);
                }
                else if (r.Dest == HighHalfDest && r.Mask == HalfMask)
                {
                    splitHigh.Add(r.IfIndex);
                }
            }

            foreach (uint ifIdx in splitLow)
            {
                if (splitHigh.Contains(ifIdx))
                {
                    result.Add(ifIdx);
                }
            }

            if (defaultRoutes.Count > 0)
            {
                for (int i = 0; i < defaultRoutes.Count; i++)
                {
                    if (defaultRoutes[i].Metric == minDefaultMetric)
                    {
                        result.Add(defaultRoutes[i].IfIndex);
                    }
                }
            }

            return result;
        }

        private static bool IsTunNamePrefix(string nameLower)
        {
            if (string.IsNullOrEmpty(nameLower)) return false;
            if (!nameLower.StartsWith("tun", StringComparison.Ordinal)) return false;
            if (nameLower.Length == 3) return true;
            char next = nameLower[3];
            return char.IsDigit(next) || next == '-' || next == '_';
        }

        private static string FormatAdapterLabel(string name, string desc)
        {
            string label = !string.IsNullOrWhiteSpace(name) ? name.Trim() : (desc ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(desc)
                && !string.Equals(label, desc.Trim(), StringComparison.OrdinalIgnoreCase)
                && label.Length <= 20)
            {
                return label;
            }
            return string.IsNullOrWhiteSpace(label) ? "TUN" : label;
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

        /// <summary>
        /// Returns a version-agnostic stable key for auto-updating packaged apps whose install
        /// directory embeds a version number (MSIX / WindowsApps packages and Squirrel/Velopack
        /// app-* folders), or null for ordinary fixed-path executables.
        /// </summary>
        public static string GetVersionAgnosticAppKey(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return null;
            string std = ProxyURLParser.StandardizePath(exePath);
            string exeName = Path.GetFileName(std);
            if (string.IsNullOrWhiteSpace(exeName)) return null;

            string msixSegment = GetWindowsAppsPackageSegment(std);
            if (!string.IsNullOrEmpty(msixSegment))
            {
                return "msix|" + msixSegment.ToLowerInvariant() + "|" + exeName.ToLowerInvariant();
            }

            string dir = Path.GetDirectoryName(std);
            if (!string.IsNullOrEmpty(dir))
            {
                string folderName = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(folderName) && folderName.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
                {
                    string parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        return "squirrel|" + parent.ToLowerInvariant() + "|" + exeName.ToLowerInvariant();
                    }
                }
            }

            return null;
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

        public static Task<bool> QuitAppAsync(AppEntry entry, bool force)
        {
            return QuitAppAsync(entry, force, null);
        }

        public static async Task<bool> QuitAppAsync(AppEntry entry, bool force, CompanionCleanupContext cleanupCtx)
        {
            List<Process> targets = FindRunningProcesses(entry);
            if (targets.Count == 0) return true;

            bool hadVisibleWindow = HasVisibleWindow(targets);
            List<CompanionQuitTarget> companionTargets = null;
            if (cleanupCtx != null)
            {
                List<int> mainPids = new List<int>(targets.Count);
                for (int i = 0; i < targets.Count; i++)
                {
                    try { mainPids.Add(targets[i].Id); } catch { }
                }
                try
                {
                    companionTargets = CompanionDiscovery.SnapshotCompanionTargetsForQuit(entry, mainPids, cleanupCtx);
                }
                catch { }
            }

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
                    if (companionTargets != null && companionTargets.Count > 0)
                    {
                        await CleanupResidualCompanionsAsync(companionTargets);
                    }
                    return true;
                }
            }

            List<Process> finalCheck = FindRunningProcesses(entry);
            bool exited = (finalCheck.Count == 0);
            DisposeList(finalCheck);
            if (exited && companionTargets != null && companionTargets.Count > 0)
            {
                await CleanupResidualCompanionsAsync(companionTargets);
            }
            return exited;
        }

        private static async Task CleanupResidualCompanionsAsync(List<CompanionQuitTarget> targets)
        {
            if (targets == null || targets.Count == 0) return;

            List<CompanionQuitTarget> alive = new List<CompanionQuitTarget>();
            for (int i = 0; i < targets.Count; i++)
            {
                CompanionQuitTarget t = targets[i];
                if (IsSameProcessStillAlive(t))
                {
                    alive.Add(t);
                }
            }
            if (alive.Count == 0) return;

            await Task.Run(delegate()
            {
                for (int i = 0; i < alive.Count; i++)
                {
                    CompanionQuitTarget t = alive[i];
                    if (!IsSameProcessStillAlive(t)) continue;
                    Process proc = null;
                    try
                    {
                        proc = Process.GetProcessById(t.Pid);
                        if (proc.HasExited) continue;
                        if (!proc.CloseMainWindow())
                        {
                            KillProcessTree(proc);
                        }
                    }
                    catch { }
                    finally
                    {
                        if (proc != null) { try { proc.Dispose(); } catch { } }
                    }
                }
            });

            // Best-effort bounded wait (~1.2s) for companions to finish exiting; escalate remaining to kill once.
            for (int attempt = 0; attempt < 12; attempt++)
            {
                await Task.Delay(100);
                bool anyAlive = false;
                for (int i = 0; i < alive.Count; i++)
                {
                    if (IsSameProcessStillAlive(alive[i]))
                    {
                        anyAlive = true;
                        if (attempt == 5)
                        {
                            Process proc = null;
                            try
                            {
                                proc = Process.GetProcessById(alive[i].Pid);
                                if (!proc.HasExited) KillProcessTree(proc);
                            }
                            catch { }
                            finally
                            {
                                if (proc != null) { try { proc.Dispose(); } catch { } }
                            }
                        }
                    }
                }
                if (!anyAlive) break;
            }
        }

        private static bool IsSameProcessStillAlive(CompanionQuitTarget target)
        {
            if (target == null || target.Pid <= 4) return false;
            string currentImg = Win32Interop.GetProcessImagePath(target.Pid);
            if (string.IsNullOrEmpty(currentImg)) return false;
            string std = ProxyURLParser.StandardizePath(currentImg);
            if (!string.Equals(std, target.ImagePath, StringComparison.OrdinalIgnoreCase)) return false;
            if (target.CreationTimeTicks > 0)
            {
                long currentTicks = Win32Interop.GetProcessCreationTimeUtcTicks(target.Pid);
                if (currentTicks > 0 && currentTicks != target.CreationTimeTicks) return false;
            }
            return true;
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

        public static Task<LaunchResult> LaunchAsync(
            AppEntry entry,
            bool useProxy,
            ProxyConfig globalConfig,
            PerAppConfig perApp,
            bool restartIfRunning,
            bool forceQuit)
        {
            return LaunchAsync(entry, useProxy, globalConfig, perApp, restartIfRunning, forceQuit, null);
        }

        public static async Task<LaunchResult> LaunchAsync(
            AppEntry entry,
            bool useProxy,
            ProxyConfig globalConfig,
            PerAppConfig perApp,
            bool restartIfRunning,
            bool forceQuit,
            CompanionCleanupContext cleanupCtx)
        {
            if (restartIfRunning)
            {
                List<Process> running = FindRunningProcesses(entry);
                bool hasRunning = running.Count > 0;
                DisposeList(running);
                if (hasRunning)
                {
                    bool exited = await QuitAppAsync(entry, forceQuit, cleanupCtx);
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

        public static void SyncAutostartPathIfInstalled()
        {
            if (!AppInstaller.IsRunningFromInstallDir) return;
            string installedExe = AppInstaller.InstallExePath;
            try
            {
                if (HasRegistryRunEntry())
                {
                    string existing = GetRegistryRunValue();
                    if (!string.IsNullOrEmpty(existing)
                        && existing.IndexOf(installedExe, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        string err;
                        SetRegistryRunEntry(installedExe, out err);
                    }
                }
                if (Win32Interop.IsRunningAsAdmin() && HasScheduledTask())
                {
                    string taskXml = QueryScheduledTaskXml();
                    if (!string.IsNullOrEmpty(taskXml)
                        && taskXml.IndexOf(installedExe, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        string err;
                        CreateElevatedScheduledTask(installedExe, out err);
                    }
                }
            }
            catch { }
        }

        public static bool RemoveScheduledTaskOnly()
        {
            if (!HasScheduledTask()) return true;
            try
            {
                int code = RunSchtasks("/Delete /TN \"" + TaskName + "\" /F");
                return code == 0 || !HasScheduledTask();
            }
            catch
            {
                return false;
            }
        }

        public static void RemoveRegistryRunEntryOnly()
        {
            RemoveRegistryRunEntry();
        }

        public static bool SetEnabled(bool enabled, out string errorMessage)
        {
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
            return SetEnabledForPath(enabled, exePath, out errorMessage);
        }

        public static bool SetEnabledForPath(bool enabled, string exePath, out string errorMessage)
        {
            errorMessage = "";
            if (!enabled)
            {
                RemoveRegistryRunEntry();
                RemoveScheduledTask();
                return true;
            }

            if (string.IsNullOrWhiteSpace(exePath))
            {
                errorMessage = "无效的程序路径";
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

        private static string GetRegistryRunValue()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return "";
                    object val = key.GetValue(ValueName);
                    return val == null ? "" : val.ToString();
                }
            }
            catch
            {
                return "";
            }
        }

        private static bool HasRegistryRunEntry()
        {
            return !string.IsNullOrWhiteSpace(GetRegistryRunValue());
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

                string winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
                string taskTempDir = Path.Combine(winTemp, "ProxyLauncher-task-" + Guid.NewGuid().ToString("N"));
                DirectorySecurity dirSec = new DirectorySecurity();
                dirSec.SetAccessRuleProtection(true, false);
                dirSec.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                dirSec.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));

                Directory.CreateDirectory(taskTempDir, dirSec);
                if ((File.GetAttributes(taskTempDir) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException("临时计划任务目录异常");
                }

                string tempXml = Path.Combine(taskTempDir, "task.xml");
                try
                {
                    byte[] bom = System.Text.Encoding.Unicode.GetPreamble();
                    byte[] xmlBytes = System.Text.Encoding.Unicode.GetBytes(xml);
                    using (FileStream fs = new FileStream(tempXml, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                    {
                        if (bom != null && bom.Length > 0) fs.Write(bom, 0, bom.Length);
                        fs.Write(xmlBytes, 0, xmlBytes.Length);
                    }

                    int code = RunSchtasks("/Create /TN \"" + TaskName + "\" /XML \"" + tempXml + "\" /F");
                    if (code == 0) return true;
                    errorMessage = "计划任务创建失败（退出码 " + code + "）";
                    return false;
                }
                finally
                {
                    try { if (File.Exists(tempXml)) File.Delete(tempXml); } catch { }
                    try { if (Directory.Exists(taskTempDir)) Directory.Delete(taskTempDir, true); } catch { }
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

        private static string QueryScheduledTaskXml()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "schtasks.exe";
                psi.Arguments = "/Query /TN \"" + TaskName + "\" /XML";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process proc = Process.Start(psi))
                {
                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(5000);
                    return proc.HasExited && proc.ExitCode == 0 ? output : "";
                }
            }
            catch
            {
                return "";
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

    public static class AppInstaller
    {
        public const string QuitEventName = @"Local\ProxyLauncher_Quit_Event";
        private const string UninstallRegSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ProxyLauncher";

        public static string InstallDir
        {
            get
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(localAppData, "Programs", "ProxyLauncher");
            }
        }

        public static string InstallExePath
        {
            get { return Path.Combine(InstallDir, "ProxyLauncher.exe"); }
        }

        public static string StartMenuShortcutPath
        {
            get
            {
                string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                return Path.Combine(startMenu, "ProxyLauncher.lnk");
            }
        }

        public static string ConfigDir
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(appData, "ProxyLauncher");
            }
        }

        public static string CurrentExePath
        {
            get
            {
                try
                {
                    return ProxyURLParser.StandardizePath(Process.GetCurrentProcess().MainModule.FileName);
                }
                catch
                {
                    return "";
                }
            }
        }

        public static bool IsRunningFromInstallDir
        {
            get
            {
                string cur = CurrentExePath;
                if (string.IsNullOrEmpty(cur)) return false;
                return string.Equals(cur, ProxyURLParser.StandardizePath(InstallExePath), StringComparison.OrdinalIgnoreCase);
            }
        }

        public static bool IsInstalled
        {
            get { return File.Exists(InstallExePath); }
        }

        public static string AppVersionString
        {
            get
            {
                try
                {
                    Version v = typeof(AppInstaller).Assembly.GetName().Version;
                    if (v != null)
                    {
                        return string.Format("{0}.{1}.{2}", v.Major, v.Minor, v.Build);
                    }
                }
                catch { }
                return "1.0.0";
            }
        }

        /// <summary>
        /// Signals any running ProxyLauncher instance(s) via the user-accessible IPC Quit event
        /// (works even when the running instance is elevated as Administrator) and waits for them to exit.
        /// </summary>
        public static bool SignalQuitAndWait(int timeoutMs, out bool blockedByElevation)
        {
            blockedByElevation = false;
            int myPid = Process.GetCurrentProcess().Id;

            if (!HasOtherProxyLauncherProcess(myPid))
            {
                return true;
            }

            // 1. Graceful IPC quit signal (crosses UIPI / elevation boundary because event ACL grants current user SID FullControl)
            try
            {
                System.Threading.EventWaitHandle quitEvt;
                if (System.Threading.EventWaitHandle.TryOpenExisting(
                    QuitEventName,
                    System.Security.AccessControl.EventWaitHandleRights.Modify,
                    out quitEvt))
                {
                    quitEvt.Set();
                    quitEvt.Dispose();
                }
            }
            catch { }

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(500, timeoutMs));
            while (DateTime.UtcNow < deadline)
            {
                if (!HasOtherProxyLauncherProcess(myPid))
                {
                    return true;
                }
                System.Threading.Thread.Sleep(150);
            }

            // 2. Fallback for older versions that do not listen to QuitEventName
            Process[] procs = Process.GetProcessesByName("ProxyLauncher");
            for (int i = 0; i < procs.Length; i++)
            {
                Process p = procs[i];
                try
                {
                    if (p.Id == myPid) continue;
                    try
                    {
                        p.CloseMainWindow();
                        if (!p.WaitForExit(800))
                        {
                            p.Kill();
                            p.WaitForExit(1500);
                        }
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        blockedByElevation = true;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        blockedByElevation = true;
                    }
                }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }

            System.Threading.Thread.Sleep(200);
            bool gone = !HasOtherProxyLauncherProcess(myPid);
            if (gone) blockedByElevation = false;
            return gone;
        }

        private static bool HasOtherProxyLauncherProcess(int myPid)
        {
            Process[] procs = Process.GetProcessesByName("ProxyLauncher");
            bool found = false;
            for (int i = 0; i < procs.Length; i++)
            {
                try
                {
                    if (procs[i].Id != myPid && !procs[i].HasExited)
                    {
                        found = true;
                    }
                }
                catch
                {
                    // Access denied when inspecting HasExited means another elevated instance exists
                    if (procs[i].Id != myPid) found = true;
                }
                finally
                {
                    try { procs[i].Dispose(); } catch { }
                }
            }
            return found;
        }

        public static bool InstallSelf(bool launchAfter, out string errorMessage)
        {
            return InstallInternal(launchAfter, true, "", out errorMessage);
        }

        /// <summary>
        /// Copies the currently running portable binary to the standard install directory,
        /// registers shortcut/uninstall metadata, and spawns the installed binary with handoff.
        /// Caller should call PerformShutdown() immediately when this returns true.
        /// </summary>
        public static bool InstallFromRunningInstance(out string errorMessage)
        {
            return InstallInternal(true, false, "--elevated-handoff", out errorMessage);
        }

        private static bool InstallInternal(bool launchAfter, bool quitExistingFirst, string launchArgs, out string errorMessage)
        {
            errorMessage = "";
            string srcExe = CurrentExePath;
            string dstExe = ProxyURLParser.StandardizePath(InstallExePath);

            if (string.IsNullOrEmpty(srcExe) || !File.Exists(srcExe))
            {
                errorMessage = "无法定位当前程序路径";
                return false;
            }

            if (quitExistingFirst)
            {
                bool blockedByElevation;
                if (!SignalQuitAndWait(5000, out blockedByElevation))
                {
                    errorMessage = blockedByElevation
                        ? "检测到正在以管理员权限运行的旧版 ProxyLauncher，请先右键托盘图标退出它后重试。"
                        : "无法关闭正在运行的 ProxyLauncher 实例，请先退出后重试。";
                    return false;
                }
            }

            try
            {
                Directory.CreateDirectory(InstallDir);

                if (!string.Equals(srcExe, dstExe, StringComparison.OrdinalIgnoreCase))
                {
                    Exception lastCopyErr = null;
                    bool copied = false;
                    for (int attempt = 0; attempt < 8; attempt++)
                    {
                        try
                        {
                            File.Copy(srcExe, dstExe, true);
                            copied = true;
                            break;
                        }
                        catch (IOException ex)
                        {
                            lastCopyErr = ex;
                            System.Threading.Thread.Sleep(250);
                        }
                        catch (UnauthorizedAccessException ex)
                        {
                            lastCopyErr = ex;
                            System.Threading.Thread.Sleep(250);
                        }
                    }
                    if (!copied)
                    {
                        errorMessage = "复制程序文件失败：" + (lastCopyErr != null ? lastCopyErr.Message : "目标文件被占用");
                        return false;
                    }
                }

                CreateStartMenuShortcut(dstExe);
                RegisterUninstallEntry(dstExe);

                // Keep existing autostart entry pointing to the installed binary
                if (LaunchAtLoginManager.IsEnabled)
                {
                    if (Win32Interop.IsRunningAsAdmin() || !LaunchAtLoginManager.IsElevatedTaskEnabled)
                    {
                        string runErr;
                        LaunchAtLoginManager.SetEnabledForPath(true, dstExe, out runErr);
                    }
                }

                if (launchAfter)
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = dstExe;
                    psi.Arguments = launchArgs ?? "";
                    psi.WorkingDirectory = InstallDir;
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public static void CreateStartMenuShortcut(string targetExe)
        {
            string shortcutPath = StartMenuShortcutPath;
            string parentDir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;

            object shell = null;
            object shortcut = null;
            try
            {
                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    System.Reflection.BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { shortcutPath });

                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetExe });
                scType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(targetExe) });
                scType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { targetExe + ",0" });
                scType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { "ProxyLauncher - Per-app proxy launcher and ProxyBridge control panel" });
                scType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                try { if (shortcut != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut); } catch { }
                try { if (shell != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); } catch { }
            }
        }

        public static void RegisterUninstallEntry(string installedExe)
        {
            try
            {
                int sizeKb = 256;
                try
                {
                    FileInfo fi = new FileInfo(installedExe);
                    if (fi.Exists) sizeKb = Math.Max(256, (int)Math.Ceiling(fi.Length / 1024.0));
                }
                catch { }

                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallRegSubKey))
                {
                    if (key == null) return;
                    key.SetValue("DisplayName", "ProxyLauncher", RegistryValueKind.String);
                    key.SetValue("DisplayVersion", AppVersionString, RegistryValueKind.String);
                    key.SetValue("Publisher", "ProxyLauncher", RegistryValueKind.String);
                    key.SetValue("DisplayIcon", installedExe + ",0", RegistryValueKind.String);
                    key.SetValue("InstallLocation", Path.GetDirectoryName(installedExe), RegistryValueKind.String);
                    key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
                    key.SetValue("UninstallString", "\"" + installedExe + "\" --uninstall", RegistryValueKind.String);
                    key.SetValue("QuietUninstallString", "\"" + installedExe + "\" --uninstall --quiet", RegistryValueKind.String);
                    key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        public static void EnsureUninstallEntryRegistered()
        {
            if (!IsRunningFromInstallDir) return;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallRegSubKey, false))
                {
                    if (key != null)
                    {
                        string existingVer = key.GetValue("DisplayVersion") as string;
                        if (string.Equals(existingVer, AppVersionString, StringComparison.Ordinal))
                        {
                            return;
                        }
                    }
                }
                RegisterUninstallEntry(InstallExePath);
            }
            catch { }
        }

        public static void UnregisterUninstallEntry()
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegSubKey, false);
            }
            catch { }
        }

        public static int RunInteractiveUninstall(bool quiet, bool purgeConfig)
        {
            if (!quiet)
            {
                MessageBoxResult confirm = MessageBox.Show(
                    "确定要卸载 ProxyLauncher 吗？\n\n将停止正在运行的服务，并移除程序文件、开始菜单快捷方式、系统应用记录与开机自启项。",
                    "卸载 ProxyLauncher",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes)
                {
                    return 0;
                }

                if (!purgeConfig && Directory.Exists(ConfigDir))
                {
                    MessageBoxResult cfgRes = MessageBox.Show(
                        "是否同时删除个人配置与连接日志？\n\n配置目录：" + ConfigDir + "\n\n选「否」可保留应用列表和规则，方便日后重装恢复。",
                        "清理用户配置",
                        MessageBoxButton.YesNoCancel,
                        MessageBoxImage.Question);
                    if (cfgRes == MessageBoxResult.Cancel)
                    {
                        return 0;
                    }
                    purgeConfig = (cfgRes == MessageBoxResult.Yes);
                }
            }

            // 1. Gracefully stop any running ProxyLauncher instance
            bool blockedByElevation;
            if (!SignalQuitAndWait(5000, out blockedByElevation))
            {
                if (!quiet)
                {
                    MessageBox.Show(
                        blockedByElevation
                            ? "检测到正在以管理员权限运行的旧版 ProxyLauncher，请先在托盘右键退出它，然后重新运行卸载。"
                            : "未能停止正在运行的 ProxyLauncher，请先手动退出后再卸载。",
                        "卸载中止",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                return 1;
            }

            // 2. Remove Registry Run entry & elevated Scheduled Task (requesting UAC once if needed)
            LaunchAtLoginManager.RemoveRegistryRunEntryOnly();
            bool taskStillExists = false;
            if (LaunchAtLoginManager.IsElevatedTaskEnabled)
            {
                if (Win32Interop.IsRunningAsAdmin())
                {
                    taskStillExists = !LaunchAtLoginManager.RemoveScheduledTaskOnly();
                }
                else
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = CurrentExePath;
                        psi.Arguments = "--remove-autostart-task";
                        psi.UseShellExecute = true;
                        psi.Verb = "runas";
                        using (Process helper = Process.Start(psi))
                        {
                            if (helper != null) helper.WaitForExit(10000);
                        }
                    }
                    catch { }
                    taskStillExists = LaunchAtLoginManager.IsElevatedTaskEnabled;
                }
            }

            // 3. Remove Start Menu shortcut & Uninstall registry entry
            try
            {
                if (File.Exists(StartMenuShortcutPath)) File.Delete(StartMenuShortcutPath);
            }
            catch { }
            UnregisterUninstallEntry();

            // 4. Optional config directory cleanup
            if (purgeConfig)
            {
                try
                {
                    if (Directory.Exists(ConfigDir)) Directory.Delete(ConfigDir, true);
                }
                catch { }
            }

            // 5. Remove installed binary & directory
            string curExe = CurrentExePath;
            string instDir = ProxyURLParser.StandardizePath(InstallDir);
            bool runningInsideInstallDir = !string.IsNullOrEmpty(curExe)
                && curExe.StartsWith(instDir + "\\", StringComparison.OrdinalIgnoreCase);

            if (!runningInsideInstallDir)
            {
                try
                {
                    if (Directory.Exists(instDir)) Directory.Delete(instDir, true);
                }
                catch { }
            }

            if (!quiet)
            {
                string msg = "ProxyLauncher 已卸载完成。";
                if (taskStillExists)
                {
                    msg += "\n\n注意：管理员开机计划任务未能移除（可能取消了 UAC），你可稍后以管理员运行：schtasks /Delete /TN ProxyLauncher /F";
                }
                MessageBox.Show(msg, "卸载完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            if (runningInsideInstallDir)
            {
                ScheduleSelfDirectoryCleanup(curExe, instDir);
            }

            return 0;
        }

        private static void ScheduleSelfDirectoryCleanup(string exePath, string installDir)
        {
            try
            {
                // Safety guard: only clean the expected ProxyLauncher directory under LocalAppData\Programs
                string expected = ProxyURLParser.StandardizePath(InstallDir);
                if (!string.Equals(ProxyURLParser.StandardizePath(installDir), expected, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string cmdArgs = string.Format(
                    "/c ping 127.0.0.1 -n 2 >nul & del /f /q \"{0}\" >nul 2>&1 & rmdir /s /q \"{1}\" >nul 2>&1",
                    exePath.Replace("\"", ""),
                    installDir.Replace("\"", ""));

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "cmd.exe";
                psi.Arguments = cmdArgs;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch { }
        }
    }

    public sealed class UpdateCheckResult
    {
        public bool HasUpdate { get; private set; }
        public UpdateReleaseInfo Release { get; private set; }
        public string ErrorMessage { get; private set; }

        private UpdateCheckResult(bool hasUpdate, UpdateReleaseInfo release, string err)
        {
            HasUpdate = hasUpdate;
            Release = release;
            ErrorMessage = err ?? "";
        }

        public static UpdateCheckResult UpToDate()
        {
            return new UpdateCheckResult(false, null, "");
        }

        public static UpdateCheckResult Available(UpdateReleaseInfo release)
        {
            return new UpdateCheckResult(true, release, "");
        }

        public static UpdateCheckResult Failed(string err)
        {
            return new UpdateCheckResult(false, null, err);
        }
    }

    public static class AppUpdater
    {
        public const string RepoOwner = "hbhszy";
        public const string RepoName = "ProxyLauncher";
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/hbhszy/ProxyLauncher/releases/latest";
        public const string ReleasesPageUrl = "https://github.com/hbhszy/ProxyLauncher/releases/latest";

        private static bool _tlsInitialized;

        private static void EnsureTls12()
        {
            if (_tlsInitialized) return;
            _tlsInitialized = true;
            try
            {
                // Prefer OS SystemDefault (0) so Schannel negotiates TLS 1.2 / TLS 1.3 and keeps legacy SSL3/TLS1.0/TLS1.1 disabled.
                if (ServicePointManager.SecurityProtocol != (SecurityProtocolType)0)
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)0;
                    }
                    catch
                    {
                        // Older .NET runtimes without SystemDefault: explicitly assign TLS 1.2 (+ TLS 1.3 if supported) without |= legacy bits.
                        try
                        {
                            // 3072 = Tls12, 12288 = Tls13
                            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
                        }
                        catch
                        {
                            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                        }
                    }
                }
            }
            catch { }
        }

        public static string NormalizeVersion(string raw)
        {
            string normalized;
            if (TryParseValidVersion(raw, out normalized))
            {
                return normalized;
            }
            return "0.0.0";
        }

        public static bool TryParseValidVersion(string raw, out string normalized)
        {
            normalized = "";
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(1);
            }
            int sep = s.IndexOfAny(new char[] { '-', '+', '_' });
            if (sep >= 0) s = s.Substring(0, sep);
            s = s.Trim();
            if (string.IsNullOrEmpty(s)) return false;

            string[] parts = s.Split('.');
            if (parts.Length == 0) return false;
            int major = 0, minor = 0, patch = 0;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out major) || major < 0)
            {
                return false;
            }
            if (parts.Length > 1)
            {
                if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out minor) || minor < 0)
                {
                    return false;
                }
            }
            if (parts.Length > 2)
            {
                if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out patch) || patch < 0)
                {
                    return false;
                }
            }
            if (major == 0 && minor == 0 && patch == 0)
            {
                return false;
            }
            normalized = string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}", major, minor, patch);
            return true;
        }

        public static int GetMajorVersion(string raw)
        {
            int[] parts = ParseVersionTriplet(raw);
            return parts[0];
        }

        public static int CompareVersions(string left, string right)
        {
            int[] a = ParseVersionTriplet(left);
            int[] b = ParseVersionTriplet(right);
            for (int i = 0; i < 3; i++)
            {
                if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            }
            return 0;
        }

        private static int[] ParseVersionTriplet(string raw)
        {
            int[] result = new int[3];
            string norm = NormalizeVersion(raw);
            string[] parts = norm.Split('.');
            for (int i = 0; i < 3 && i < parts.Length; i++)
            {
                int val;
                if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
                {
                    result[i] = val;
                }
            }
            return result;
        }

        public static bool IsTrustedGitHubUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            string host = (uri.Host ?? "").ToLowerInvariant();
            return host == "github.com"
                || host == "api.github.com"
                || host.EndsWith(".github.com")
                || host.EndsWith(".githubusercontent.com");
        }

        private static IWebProxy BuildLocalProxy(string rawProxyUrl)
        {
            string host;
            int port;
            string norm;
            if (!ProxyURLParser.TryParseHostPort(rawProxyUrl, out host, out port, out norm))
            {
                return null;
            }
            try
            {
                Uri proxyUri = new Uri(string.Format(CultureInfo.InvariantCulture, "http://{0}:{1}", host, port));
                return new WebProxy(proxyUri, false);
            }
            catch
            {
                return null;
            }
        }

        private static async Task<T> ExecuteWithProxyFallbackAsync<T>(
            string proxyUrl,
            bool proxyOnline,
            CancellationToken ct,
            Func<IWebProxy, Task<T>> action)
        {
            EnsureTls12();
            IWebProxy localProxy = proxyOnline ? BuildLocalProxy(proxyUrl) : null;
            if (localProxy != null)
            {
                try
                {
                    return await action(localProxy);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    ct.ThrowIfCancellationRequested();
                }
            }
            return await action(WebRequest.GetSystemWebProxy());
        }

        private static bool IsRedirectStatusCode(int statusCode)
        {
            return statusCode == 301 || statusCode == 302 || statusCode == 303 || statusCode == 307 || statusCode == 308;
        }

        private static Task<HttpWebResponse> SendWithTrustedRedirectsAsync(
            string url,
            string acceptHeader,
            IWebProxy proxy,
            int timeoutMs,
            int readWriteTimeoutMs,
            CancellationToken ct)
        {
            return SendWithTrustedRedirectsAsync(url, acceptHeader, IsTrustedGitHubUrl, proxy, timeoutMs, readWriteTimeoutMs, ct);
        }

        private static async Task<HttpWebResponse> SendWithTrustedRedirectsAsync(
            string url,
            string acceptHeader,
            Func<string, bool> urlValidator,
            IWebProxy proxy,
            int timeoutMs,
            int readWriteTimeoutMs,
            CancellationToken ct)
        {
            Func<string, bool> validator = urlValidator ?? IsTrustedGitHubUrl;
            Uri currentUri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out currentUri) || !validator(currentUri.AbsoluteUri))
            {
                throw new InvalidOperationException("更新请求地址无效或不受信任");
            }

            const int maxRedirects = 6;
            for (int hop = 0; hop <= maxRedirects; hop++)
            {
                ct.ThrowIfCancellationRequested();

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(currentUri);
                req.Method = "GET";
                req.UserAgent = "ProxyLauncher/" + AppInstaller.AppVersionString;
                if (!string.IsNullOrEmpty(acceptHeader) && hop == 0)
                {
                    req.Accept = acceptHeader;
                }
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = readWriteTimeoutMs;
                req.AllowAutoRedirect = false;
                req.Proxy = proxy;

                HttpWebResponse httpResp = null;
                using (ct.Register(delegate() { try { req.Abort(); } catch { } }))
                {
                    try
                    {
                        httpResp = (HttpWebResponse)(await req.GetResponseAsync());
                    }
                    catch (WebException ex)
                    {
                        if (ct.IsCancellationRequested)
                        {
                            throw new OperationCanceledException(ct);
                        }
                        HttpWebResponse errResp = ex.Response as HttpWebResponse;
                        if (errResp != null && IsRedirectStatusCode((int)errResp.StatusCode))
                        {
                            httpResp = errResp;
                        }
                        else
                        {
                            throw;
                        }
                    }
                }

                int code = (int)httpResp.StatusCode;
                if (IsRedirectStatusCode(code))
                {
                    string location = httpResp.Headers["Location"];
                    httpResp.Dispose();

                    if (hop >= maxRedirects)
                    {
                        throw new InvalidOperationException("更新请求重定向次数过多");
                    }
                    Uri nextUri;
                    if (string.IsNullOrWhiteSpace(location) || !Uri.TryCreate(currentUri, location, out nextUri))
                    {
                        throw new InvalidOperationException("更新服务器返回无效重定向地址");
                    }
                    if (!validator(nextUri.AbsoluteUri))
                    {
                        throw new InvalidOperationException("更新请求被重定向到不受信任的地址（" + nextUri.Host + "）");
                    }
                    currentUri = nextUri;
                    continue;
                }

                if (httpResp.ResponseUri == null || !validator(httpResp.ResponseUri.AbsoluteUri))
                {
                    httpResp.Dispose();
                    throw new InvalidOperationException("更新请求最终地址不受信任");
                }
                return httpResp;
            }

            throw new InvalidOperationException("更新请求重定向次数过多");
        }

        private static Task<string> FetchStringAsync(string url, IWebProxy proxy, int timeoutMs, CancellationToken ct)
        {
            return FetchStringAsync(url, "application/vnd.github+json", IsTrustedGitHubUrl, proxy, timeoutMs, ct);
        }

        private static async Task<string> FetchStringAsync(
            string url,
            string acceptHeader,
            Func<string, bool> urlValidator,
            IWebProxy proxy,
            int timeoutMs,
            CancellationToken ct)
        {
            try
            {
                using (HttpWebResponse resp = await SendWithTrustedRedirectsAsync(url, acceptHeader, urlValidator, proxy, timeoutMs, timeoutMs, ct))
                using (Stream stream = resp.GetResponseStream())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return await reader.ReadToEndAsync();
                }
            }
            catch (WebException ex)
            {
                if (ct.IsCancellationRequested)
                {
                    throw new OperationCanceledException(ct);
                }
                HttpWebResponse httpResp = ex.Response as HttpWebResponse;
                if (httpResp != null)
                {
                    int code = (int)httpResp.StatusCode;
                    if (code == 403)
                    {
                        throw new InvalidOperationException("GitHub API 访问受限（HTTP 403），请稍后再试");
                    }
                    if (code == 404)
                    {
                        throw new InvalidOperationException("未找到可用的正式发行版（HTTP 404，若仓库为私有请先设为公开）");
                    }
                    throw new InvalidOperationException(string.Format("服务器返回异常（HTTP {0}）", code));
                }
                throw new InvalidOperationException(ex.Message);
            }
        }

        internal static Task<string> FetchStringWithProxyFallbackAsync(
            string url,
            string acceptHeader,
            Func<string, bool> urlValidator,
            string proxyUrl,
            bool proxyOnline,
            int timeoutMs,
            CancellationToken ct)
        {
            return ExecuteWithProxyFallbackAsync(proxyUrl, proxyOnline, ct, delegate(IWebProxy proxy)
            {
                return FetchStringAsync(url, acceptHeader, urlValidator, proxy, timeoutMs, ct);
            });
        }

        public static async Task<UpdateCheckResult> CheckForUpdatesAsync(
            string currentVersion,
            string proxyUrl,
            bool proxyOnline,
            CancellationToken ct)
        {
            try
            {
                string json = await ExecuteWithProxyFallbackAsync(proxyUrl, proxyOnline, ct, delegate(IWebProxy proxy)
                {
                    return FetchStringAsync(LatestReleaseApiUrl, proxy, 15000, ct);
                });

                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 4 * 1024 * 1024;
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null)
                {
                    return UpdateCheckResult.Failed("无法解析 GitHub Release 响应");
                }

                if (ReadJsonBool(root, "draft") || ReadJsonBool(root, "prerelease"))
                {
                    return UpdateCheckResult.UpToDate();
                }

                string tagName = ReadJsonString(root, "tag_name");
                string remoteVersion = NormalizeVersion(tagName);
                if (CompareVersions(remoteVersion, currentVersion) <= 0)
                {
                    return UpdateCheckResult.UpToDate();
                }

                string htmlUrl = ReadJsonString(root, "html_url");
                if (string.IsNullOrWhiteSpace(htmlUrl) || !IsTrustedGitHubUrl(htmlUrl))
                {
                    htmlUrl = ReleasesPageUrl;
                }

                string expectedExactExe = string.Format("ProxyLauncher-{0}-windows-x64.exe", remoteVersion);
                string assetName = "";
                string assetUrl = "";
                long assetSize = 0;
                string checksumsUrl = "";

                object assetsObj;
                if (root.TryGetValue("assets", out assetsObj))
                {
                    object[] assets = assetsObj as object[];
                    if (assets != null)
                    {
                        for (int i = 0; i < assets.Length; i++)
                        {
                            Dictionary<string, object> item = assets[i] as Dictionary<string, object>;
                            if (item == null) continue;
                            string name = ReadJsonString(item, "name");
                            string dl = ReadJsonString(item, "browser_download_url");
                            long size = ReadJsonLong(item, "size");

                            if (string.Equals(name, "checksums-sha256.txt", StringComparison.OrdinalIgnoreCase))
                            {
                                checksumsUrl = dl;
                            }
                            else if (string.Equals(name, expectedExactExe, StringComparison.OrdinalIgnoreCase))
                            {
                                assetName = name;
                                assetUrl = dl;
                                assetSize = size;
                            }
                            else if (string.IsNullOrEmpty(assetUrl)
                                && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                && name.IndexOf("windows", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                assetName = name;
                                assetUrl = dl;
                                assetSize = size;
                            }
                        }
                    }
                }

                if (string.IsNullOrEmpty(assetUrl) || !IsTrustedGitHubUrl(assetUrl))
                {
                    return UpdateCheckResult.Failed("新版本 v" + remoteVersion + " 尚未发布 Windows 安装包");
                }
                if (string.IsNullOrEmpty(checksumsUrl) || !IsTrustedGitHubUrl(checksumsUrl))
                {
                    return UpdateCheckResult.Failed("新版本 v" + remoteVersion + " 缺少 SHA-256 校验文件，已阻止自动更新");
                }

                UpdateReleaseInfo info = new UpdateReleaseInfo();
                info.Version = remoteVersion;
                info.TagName = string.IsNullOrWhiteSpace(tagName) ? ("v" + remoteVersion) : tagName;
                info.HtmlUrl = htmlUrl;
                info.AssetName = assetName;
                info.AssetDownloadUrl = assetUrl;
                info.AssetSize = assetSize;
                info.ChecksumsDownloadUrl = checksumsUrl;
                return UpdateCheckResult.Available(info);
            }
            catch (OperationCanceledException)
            {
                return UpdateCheckResult.Failed("已取消检查更新");
            }
            catch (Exception ex)
            {
                return UpdateCheckResult.Failed(ex.Message);
            }
        }

        public static string ParseExpectedSha256(string checksumsText, string targetAssetName)
        {
            if (string.IsNullOrWhiteSpace(checksumsText) || string.IsNullOrWhiteSpace(targetAssetName))
            {
                return "";
            }
            string[] lines = checksumsText.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length < 66) continue;
                int splitIdx = -1;
                for (int j = 0; j < line.Length; j++)
                {
                    if (char.IsWhiteSpace(line[j]))
                    {
                        splitIdx = j;
                        break;
                    }
                }
                if (splitIdx != 64) continue;
                string hash = line.Substring(0, 64);
                if (!IsHex64(hash)) continue;
                string filePart = line.Substring(splitIdx).Trim();
                if (filePart.StartsWith("*", StringComparison.Ordinal))
                {
                    filePart = filePart.Substring(1).Trim();
                }
                string fileName = Path.GetFileName(filePart);
                if (string.Equals(fileName, targetAssetName, StringComparison.OrdinalIgnoreCase))
                {
                    return hash.ToLowerInvariant();
                }
            }
            return "";
        }

        private static bool IsHex64(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length != 64) return false;
            for (int i = 0; i < 64; i++)
            {
                char c = s[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return false;
            }
            return true;
        }

        public static async Task<string> DownloadAndVerifyAsync(
            UpdateReleaseInfo release,
            string proxyUrl,
            bool proxyOnline,
            Action<double, long, long> onProgress,
            Action onVerifying,
            CancellationToken ct)
        {
            if (release == null || !IsTrustedGitHubUrl(release.AssetDownloadUrl) || !IsTrustedGitHubUrl(release.ChecksumsDownloadUrl))
            {
                throw new InvalidOperationException("更新下载地址无效或不安全");
            }

            string checksumsText = await ExecuteWithProxyFallbackAsync(proxyUrl, proxyOnline, ct, delegate(IWebProxy proxy)
            {
                return FetchStringAsync(release.ChecksumsDownloadUrl, proxy, 15000, ct);
            });

            string expectedSha = ParseExpectedSha256(checksumsText, release.AssetName);
            if (string.IsNullOrEmpty(expectedSha))
            {
                throw new InvalidOperationException("checksums-sha256.txt 中缺少 " + release.AssetName + " 的哈希记录");
            }

            string tempDir = Path.Combine(
                Path.GetTempPath(),
                "ProxyLauncher-update-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(tempDir);
            string tempFile = Path.Combine(
                tempDir,
                string.Format("ProxyLauncher-{0}.exe", release.Version));

            try
            {
                await ExecuteWithProxyFallbackAsync(proxyUrl, proxyOnline, ct, delegate(IWebProxy proxy)
                {
                    return DownloadFileToPathAsync(release.AssetDownloadUrl, tempFile, release.AssetSize, proxy, onProgress, ct);
                });

                ct.ThrowIfCancellationRequested();
                if (onVerifying != null) onVerifying();

                FileInfo fi = new FileInfo(tempFile);
                if (!fi.Exists || fi.Length < 65536)
                {
                    throw new InvalidOperationException("下载文件不完整");
                }

                // Verify MZ PE header and SHA-256 checksum
                string actualSha;
                using (FileStream fs = File.OpenRead(tempFile))
                {
                    int b0 = fs.ReadByte();
                    int b1 = fs.ReadByte();
                    if (b0 != 0x4D || b1 != 0x5A)
                    {
                        throw new InvalidOperationException("下载的文件不是有效的 Windows 可执行程序");
                    }
                    fs.Position = 0;
                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] hashBytes = sha.ComputeHash(fs);
                        StringBuilder sb = new StringBuilder(64);
                        for (int i = 0; i < hashBytes.Length; i++)
                        {
                            sb.Append(hashBytes[i].ToString("x2", CultureInfo.InvariantCulture));
                        }
                        actualSha = sb.ToString();
                    }
                }

                if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("安装包 SHA-256 校验失败，已中止更新");
                }

                return tempFile;
            }
            catch
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
                throw;
            }
        }

        private static async Task<bool> DownloadFileToPathAsync(
            string url,
            string destinationPath,
            long fallbackTotalBytes,
            IWebProxy proxy,
            Action<double, long, long> onProgress,
            CancellationToken ct)
        {
            try
            {
                using (HttpWebResponse resp = await SendWithTrustedRedirectsAsync(url, null, proxy, 20000, 30000, ct))
                using (Stream respStream = resp.GetResponseStream())
                using (FileStream outStream = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16384, true))
                {
                    long total = resp.ContentLength > 0 ? resp.ContentLength : fallbackTotalBytes;
                    long downloaded = 0;
                    byte[] buffer = new byte[16384];
                    DateTime lastReport = DateTime.MinValue;

                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        int read = await respStream.ReadAsync(buffer, 0, buffer.Length, ct);
                        if (read <= 0) break;
                        await outStream.WriteAsync(buffer, 0, read, ct);
                        downloaded += read;

                        DateTime now = DateTime.UtcNow;
                        if (onProgress != null && (now - lastReport).TotalMilliseconds >= 120)
                        {
                            lastReport = now;
                            double pct = total > 0 ? Math.Min(1.0, (double)downloaded / total) : 0.0;
                            onProgress(pct, downloaded, total);
                        }
                    }

                    if (onProgress != null)
                    {
                        onProgress(1.0, downloaded, total > 0 ? total : downloaded);
                    }
                    return true;
                }
            }
            catch (WebException ex)
            {
                if (ct.IsCancellationRequested)
                {
                    throw new OperationCanceledException(ct);
                }
                throw new InvalidOperationException("下载失败：" + ex.Message);
            }
        }

        private static bool CanWriteToDirectory(string dirPath)
        {
            if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath)) return false;
            string probe = Path.Combine(dirPath, ".pl_upd_probe_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            try
            {
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return true;
            }
            catch
            {
                try { if (File.Exists(probe)) File.Delete(probe); } catch { }
                return false;
            }
        }

        public static bool LaunchSelfUpdateInstaller(
            string downloadedExePath,
            string targetExePath,
            int currentPid,
            string previousVersion,
            out string errorMessage)
        {
            errorMessage = "";
            if (string.IsNullOrEmpty(downloadedExePath) || !File.Exists(downloadedExePath))
            {
                errorMessage = "更新临时文件不存在";
                return false;
            }
            if (string.IsNullOrEmpty(targetExePath))
            {
                errorMessage = "无法确定当前程序路径";
                return false;
            }

            string targetDir = Path.GetDirectoryName(targetExePath);
            bool writable = CanWriteToDirectory(targetDir);
            bool wasElevated = Win32Interop.IsRunningAsAdmin();
            bool deElevateAfterUpdate = !writable && !wasElevated;
            string args = string.Format(
                CultureInfo.InvariantCulture,
                "--apply-update {0} --wait-pid {1} --prev-version {2}{3}",
                ProxyURLParser.QuoteWindowsArg(targetExePath),
                currentPid,
                ProxyURLParser.QuoteWindowsArg(previousVersion ?? ""),
                deElevateAfterUpdate ? " --de-elevate" : "");

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = downloadedExePath;
                psi.Arguments = args;
                psi.WorkingDirectory = Path.GetDirectoryName(downloadedExePath);
                if (writable)
                {
                    // Inherit current token directly (so Admin stays Admin with ZERO extra UAC prompts)
                    psi.UseShellExecute = false;
                }
                else
                {
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                }
                Process.Start(psi);
                return true;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                {
                    errorMessage = "已取消管理员授权";
                }
                else
                {
                    errorMessage = ex.Message;
                }
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        public static int RunApplyUpdate(string targetExePath, int waitPid, string previousVersion)
        {
            return RunApplyUpdate(targetExePath, waitPid, previousVersion, false);
        }

        public static int RunApplyUpdate(string targetExePath, int waitPid, string previousVersion, bool deElevateAfterUpdate)
        {
            string currentTempExe = AppInstaller.CurrentExePath;
            string stdTarget = ProxyURLParser.StandardizePath(targetExePath);
            if (string.IsNullOrEmpty(currentTempExe) || string.IsNullOrEmpty(stdTarget))
            {
                return 1;
            }
            if (string.Equals(currentTempExe, stdTarget, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            // 1. Wait for previous ProxyLauncher process to stop ProxyBridge and exit cleanly
            if (waitPid > 0)
            {
                DateTime deadline = DateTime.UtcNow.AddSeconds(15);
                while (DateTime.UtcNow < deadline)
                {
                    bool stillAlive = false;
                    try
                    {
                        using (Process p = Process.GetProcessById(waitPid))
                        {
                            stillAlive = !p.HasExited;
                        }
                    }
                    catch (ArgumentException)
                    {
                        stillAlive = false;
                    }
                    catch
                    {
                        stillAlive = true;
                    }

                    if (!stillAlive) break;
                    Thread.Sleep(150);
                }
            }
            Thread.Sleep(300);

            string targetDir = Path.GetDirectoryName(stdTarget);
            string backupPath = stdTarget + ".bak";
            bool movedOriginalToBackup = false;

            try
            {
                if (!string.IsNullOrEmpty(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                // 2. Move old executable to backup with retries in case AV/OS holds the image briefly
                if (File.Exists(stdTarget))
                {
                    Exception lastMoveErr = null;
                    for (int attempt = 0; attempt < 25; attempt++)
                    {
                        try
                        {
                            if (File.Exists(backupPath)) File.Delete(backupPath);
                            File.Move(stdTarget, backupPath);
                            movedOriginalToBackup = true;
                            lastMoveErr = null;
                            break;
                        }
                        catch (Exception ex)
                        {
                            lastMoveErr = ex;
                            Thread.Sleep(200);
                        }
                    }
                    if (!movedOriginalToBackup)
                    {
                        throw lastMoveErr ?? new IOException("无法替换目标程序文件（可能仍被占用）");
                    }
                }

                // 3. Copy verified new binary into place
                File.Copy(currentTempExe, stdTarget, true);

                try
                {
                    if (movedOriginalToBackup && File.Exists(backupPath))
                    {
                        File.Delete(backupPath);
                    }
                }
                catch { }

                // 4. Keep Start Menu shortcut & Uninstall registry DisplayVersion synced when installed
                if (string.Equals(stdTarget, ProxyURLParser.StandardizePath(AppInstaller.InstallExePath), StringComparison.OrdinalIgnoreCase))
                {
                    try { AppInstaller.CreateStartMenuShortcut(stdTarget); } catch { }
                    try { AppInstaller.RegisterUninstallEntry(stdTarget); } catch { }
                }

                // 5. Relaunch updated binary (preserving original privilege level) and clean up temp exe
                string relaunchArgs = string.Format(
                    CultureInfo.InvariantCulture,
                    "--elevated-handoff --cleanup-update {0} --updated-from {1}",
                    ProxyURLParser.QuoteWindowsArg(currentTempExe),
                    ProxyURLParser.QuoteWindowsArg(previousVersion ?? ""));

                RelaunchAfterUpdate(stdTarget, relaunchArgs, targetDir, deElevateAfterUpdate);
                return 0;
            }
            catch (Exception ex)
            {
                // Atomic rollback to backup if anything failed after moving original exe
                if (movedOriginalToBackup && File.Exists(backupPath))
                {
                    try
                    {
                        if (File.Exists(stdTarget)) File.Delete(stdTarget);
                        File.Move(backupPath, stdTarget);
                    }
                    catch { }
                }

                try
                {
                    MessageBox.Show(
                        "自动更新替换程序文件失败，已恢复原版本：\n\n" + ex.Message,
                        "ProxyLauncher 更新失败",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                catch { }

                try
                {
                    if (File.Exists(stdTarget))
                    {
                        RelaunchAfterUpdate(stdTarget, "--elevated-handoff", targetDir, deElevateAfterUpdate);
                    }
                }
                catch { }
                return 1;
            }
        }

        private static void RelaunchAfterUpdate(string targetExePath, string args, string workingDir, bool deElevate)
        {
            if (deElevate && Win32Interop.IsRunningAsAdmin())
            {
                string deElevArgs = string.IsNullOrWhiteSpace(args)
                    ? "--no-auto-elevate"
                    : (args + " --no-auto-elevate");
                Dictionary<string, string> env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                IDictionary curEnv = Environment.GetEnvironmentVariables();
                foreach (DictionaryEntry de in curEnv)
                {
                    if (de.Key != null)
                    {
                        env[de.Key.ToString()] = de.Value == null ? "" : de.Value.ToString();
                    }
                }
                string deElevErr;
                if (Win32Interop.TryLaunchDeElevated(targetExePath, deElevArgs, workingDir, env, out deElevErr))
                {
                    return;
                }
            }

            ProcessStartInfo relaunchPsi = new ProcessStartInfo();
            relaunchPsi.FileName = targetExePath;
            relaunchPsi.Arguments = args ?? "";
            relaunchPsi.WorkingDirectory = string.IsNullOrEmpty(workingDir) ? "" : workingDir;
            relaunchPsi.UseShellExecute = false;
            Process.Start(relaunchPsi);
        }

        public static void ScheduleTempCleanup(string tempExePath)
        {
            if (string.IsNullOrWhiteSpace(tempExePath)) return;
            string tempRoot = ProxyURLParser.StandardizePath(Path.GetTempPath());
            string stdFile = ProxyURLParser.StandardizePath(tempExePath);
            string parentDir;
            try
            {
                parentDir = ProxyURLParser.StandardizePath(Path.GetDirectoryName(stdFile));
            }
            catch
            {
                return;
            }
            if (string.IsNullOrEmpty(parentDir)) return;

            string parentName = Path.GetFileName(parentDir) ?? "";
            string grandParent;
            try
            {
                grandParent = ProxyURLParser.StandardizePath(Path.GetDirectoryName(parentDir));
            }
            catch
            {
                return;
            }
            bool isExpectedDir = string.Equals(grandParent, tempRoot, StringComparison.OrdinalIgnoreCase)
                && (string.Equals(parentName, "ProxyLauncher-update", StringComparison.OrdinalIgnoreCase)
                    || parentName.StartsWith("ProxyLauncher-update-", StringComparison.OrdinalIgnoreCase));
            if (!isExpectedDir)
            {
                return;
            }

            bool removeParentDir = parentName.StartsWith("ProxyLauncher-update-", StringComparison.OrdinalIgnoreCase);

            Task.Run(async delegate()
            {
                for (int i = 0; i < 12; i++)
                {
                    await Task.Delay(500);
                    try
                    {
                        if (File.Exists(stdFile)) File.Delete(stdFile);
                        if (!File.Exists(stdFile))
                        {
                            if (removeParentDir && Directory.Exists(parentDir))
                            {
                                try { Directory.Delete(parentDir, false); } catch { }
                            }
                            break;
                        }
                    }
                    catch { }
                }
            });
        }

        private static string ReadJsonString(Dictionary<string, object> dict, string key)
        {
            object v;
            if (dict != null && dict.TryGetValue(key, out v) && v != null)
            {
                return v.ToString();
            }
            return "";
        }

        private static bool ReadJsonBool(Dictionary<string, object> dict, string key)
        {
            object v;
            if (dict != null && dict.TryGetValue(key, out v) && v is bool)
            {
                return (bool)v;
            }
            return false;
        }

        private static long ReadJsonLong(Dictionary<string, object> dict, string key)
        {
            object v;
            if (dict != null && dict.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { }
            }
            return 0;
        }
    }

    public enum ProxyBridgeCheckStatus
    {
        UpToDate,
        Available,
        MajorVersionNotice,
        Failed
    }

    public sealed class ProxyBridgeCheckResult
    {
        public ProxyBridgeCheckStatus Status { get; private set; }
        public ProxyBridgeReleaseInfo Release { get; private set; }
        public string ErrorMessage { get; private set; }

        private ProxyBridgeCheckResult(ProxyBridgeCheckStatus status, ProxyBridgeReleaseInfo release, string err)
        {
            Status = status;
            Release = release;
            ErrorMessage = err ?? "";
        }

        public static ProxyBridgeCheckResult UpToDate()
        {
            return new ProxyBridgeCheckResult(ProxyBridgeCheckStatus.UpToDate, null, "");
        }

        public static ProxyBridgeCheckResult Available(ProxyBridgeReleaseInfo release)
        {
            return new ProxyBridgeCheckResult(ProxyBridgeCheckStatus.Available, release, "");
        }

        public static ProxyBridgeCheckResult MajorVersionNotice(ProxyBridgeReleaseInfo release)
        {
            return new ProxyBridgeCheckResult(ProxyBridgeCheckStatus.MajorVersionNotice, release, "");
        }

        public static ProxyBridgeCheckResult Failed(string err)
        {
            return new ProxyBridgeCheckResult(ProxyBridgeCheckStatus.Failed, null, err);
        }
    }

    public static class ProxyBridgeUpdater
    {
        public const string ManifestUrl = "https://download.interceptsuite.com/proxybridge.json";
        public const string GitHubReleasesApiUrl = "https://api.github.com/repos/InterceptSuite/ProxyBridge/releases?per_page=15";
        public const string ReleasesPageUrl = "https://github.com/InterceptSuite/ProxyBridge/releases";
        public const string MinSupportedVersion = "4.0.0";
        public const int MaxSupportedMajorVersion = 4;

        public static bool IsTrustedManifestUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            string host = (uri.Host ?? "").ToLowerInvariant();
            return host == "download.interceptsuite.com" || AppUpdater.IsTrustedGitHubUrl(url);
        }

        public static bool IsTrustedReleaseUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            string host = (uri.Host ?? "").ToLowerInvariant();
            if (host != "github.com") return false;
            string path = uri.AbsolutePath ?? "";
            return path.StartsWith("/InterceptSuite/ProxyBridge/", StringComparison.OrdinalIgnoreCase)
                || string.Equals(path, "/InterceptSuite/ProxyBridge", StringComparison.OrdinalIgnoreCase);
        }

        public static string SanitizeReleaseUrl(string rawUrl)
        {
            if (!string.IsNullOrWhiteSpace(rawUrl) && IsTrustedReleaseUrl(rawUrl.Trim()))
            {
                return rawUrl.Trim();
            }
            return ReleasesPageUrl;
        }

        public static bool IsVersionTooOld(string installedVersion)
        {
            string norm;
            if (!AppUpdater.TryParseValidVersion(installedVersion, out norm))
            {
                return false;
            }
            return AppUpdater.CompareVersions(norm, MinSupportedVersion) < 0;
        }

        public static bool ParseManifestJson(string json, out ProxyBridgeReleaseInfo release)
        {
            release = null;
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 2 * 1024 * 1024;
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return false;

                object winObj;
                if (!root.TryGetValue("windows", out winObj)) return false;
                Dictionary<string, object> win = winObj as Dictionary<string, object>;
                if (win == null) return false;

                string rawVer = ReadString(win, "version");
                string normVer;
                if (!AppUpdater.TryParseValidVersion(rawVer, out normVer)) return false;

                string notesUrl = SanitizeReleaseUrl(ReadString(win, "release_notes"));
                string relDate = ReadString(win, "release_date");

                ProxyBridgeReleaseInfo info = new ProxyBridgeReleaseInfo();
                info.Version = normVer;
                info.TagName = "v" + normVer + "_Windows";
                info.HtmlUrl = notesUrl;
                info.ReleaseDate = relDate;
                info.Note = "";
                release = info;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool ParseGitHubReleasesJson(string json, out ProxyBridgeReleaseInfo release)
        {
            release = null;
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 4 * 1024 * 1024;
                object[] items = ser.DeserializeObject(json) as object[];
                if (items == null || items.Length == 0) return false;

                ProxyBridgeReleaseInfo best = null;
                for (int i = 0; i < items.Length; i++)
                {
                    Dictionary<string, object> rel = items[i] as Dictionary<string, object>;
                    if (rel == null) continue;
                    if (ReadBool(rel, "draft") || ReadBool(rel, "prerelease")) continue;

                    string tagName = ReadString(rel, "tag_name");
                    bool isWindows = tagName.EndsWith("_windows", StringComparison.OrdinalIgnoreCase);

                    if (!isWindows)
                    {
                        // Check asset names only if tag does not explicitly target another OS
                        bool otherOsTag = tagName.EndsWith("_macos", StringComparison.OrdinalIgnoreCase)
                            || tagName.EndsWith("_linux", StringComparison.OrdinalIgnoreCase)
                            || tagName.EndsWith("_android", StringComparison.OrdinalIgnoreCase)
                            || tagName.EndsWith("_ios", StringComparison.OrdinalIgnoreCase);
                        if (!otherOsTag)
                        {
                            object assetsObj;
                            if (rel.TryGetValue("assets", out assetsObj))
                            {
                                object[] assets = assetsObj as object[];
                                if (assets != null)
                                {
                                    for (int a = 0; a < assets.Length; a++)
                                    {
                                        Dictionary<string, object> asset = assets[a] as Dictionary<string, object>;
                                        string name = ReadString(asset, "name");
                                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                            || name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                                        {
                                            isWindows = true;
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }

                    if (!isWindows) continue;

                    string normVer;
                    if (!AppUpdater.TryParseValidVersion(tagName, out normVer)) continue;

                    if (best == null || AppUpdater.CompareVersions(normVer, best.Version) > 0)
                    {
                        ProxyBridgeReleaseInfo cand = new ProxyBridgeReleaseInfo();
                        cand.Version = normVer;
                        cand.TagName = tagName;
                        cand.HtmlUrl = SanitizeReleaseUrl(ReadString(rel, "html_url"));
                        cand.ReleaseDate = ReadString(rel, "published_at");
                        cand.Note = "";
                        best = cand;
                    }
                }

                if (best != null)
                {
                    release = best;
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static ProxyBridgeCheckResult EvaluateRelease(string installedVersion, ProxyBridgeReleaseInfo remote)
        {
            if (remote == null)
            {
                return ProxyBridgeCheckResult.Failed("未找到有效的 ProxyBridge 发行版信息");
            }

            string normRemote;
            if (!AppUpdater.TryParseValidVersion(remote.Version, out normRemote))
            {
                return ProxyBridgeCheckResult.Failed("无法解析 ProxyBridge 远端版本号");
            }
            remote.Version = normRemote;
            remote.HtmlUrl = SanitizeReleaseUrl(remote.HtmlUrl);

            string normInstalled;
            bool hasInstalled = AppUpdater.TryParseValidVersion(installedVersion, out normInstalled);
            if (hasInstalled && AppUpdater.CompareVersions(normRemote, normInstalled) <= 0)
            {
                return ProxyBridgeCheckResult.UpToDate();
            }

            int remoteMajor = AppUpdater.GetMajorVersion(normRemote);
            if (remoteMajor > MaxSupportedMajorVersion)
            {
                return ProxyBridgeCheckResult.MajorVersionNotice(remote);
            }

            return ProxyBridgeCheckResult.Available(remote);
        }

        public static async Task<ProxyBridgeCheckResult> CheckForUpdatesAsync(
            string installedVersion,
            string proxyUrl,
            bool proxyOnline,
            CancellationToken ct)
        {
            string primaryError = "";
            try
            {
                string manifestJson = await AppUpdater.FetchStringWithProxyFallbackAsync(
                    ManifestUrl,
                    "application/json",
                    IsTrustedManifestUrl,
                    proxyUrl,
                    proxyOnline,
                    12000,
                    ct);

                ProxyBridgeReleaseInfo fromManifest;
                if (ParseManifestJson(manifestJson, out fromManifest))
                {
                    return EvaluateRelease(installedVersion, fromManifest);
                }
                primaryError = "无法解析 ProxyBridge 官方版本清单";
            }
            catch (OperationCanceledException)
            {
                return ProxyBridgeCheckResult.Failed("已取消检查更新");
            }
            catch (Exception ex)
            {
                primaryError = ex.Message;
            }

            try
            {
                ct.ThrowIfCancellationRequested();
                string ghJson = await AppUpdater.FetchStringWithProxyFallbackAsync(
                    GitHubReleasesApiUrl,
                    "application/vnd.github+json",
                    AppUpdater.IsTrustedGitHubUrl,
                    proxyUrl,
                    proxyOnline,
                    15000,
                    ct);

                ProxyBridgeReleaseInfo fromGh;
                if (ParseGitHubReleasesJson(ghJson, out fromGh))
                {
                    return EvaluateRelease(installedVersion, fromGh);
                }
                return ProxyBridgeCheckResult.Failed("未找到 ProxyBridge Windows 正式版");
            }
            catch (OperationCanceledException)
            {
                return ProxyBridgeCheckResult.Failed("已取消检查更新");
            }
            catch (Exception ex)
            {
                string msg = !string.IsNullOrEmpty(ex.Message) ? ex.Message : primaryError;
                return ProxyBridgeCheckResult.Failed(string.IsNullOrEmpty(msg) ? "检查 ProxyBridge 更新失败" : msg);
            }
        }

        private static string ReadString(Dictionary<string, object> dict, string key)
        {
            object v;
            if (dict != null && dict.TryGetValue(key, out v) && v != null)
            {
                return v.ToString();
            }
            return "";
        }

        private static bool ReadBool(Dictionary<string, object> dict, string key)
        {
            object v;
            if (dict != null && dict.TryGetValue(key, out v) && v is bool)
            {
                return (bool)v;
            }
            return false;
        }
    }
}
