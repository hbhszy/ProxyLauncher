using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ProxyLauncher
{
    public sealed class OtherAppOwnership
    {
        public string AppPath;
        public string DedicatedDirPrefix;
        public string MsixPackageSegment;
    }

    public sealed class DiscoveryAppSnapshot
    {
        public AppEntry Entry;
        public PerAppConfig PerApp;
        public List<string> CurrentPatterns;
        public string DedicatedDir;
        public string MsixPackageSegment;
        public string MsixPackageRoot;
    }

    public sealed class DiscoverySnapshot
    {
        public List<DiscoveryAppSnapshot> SelectedApps;
        public List<OtherAppOwnership> AllAppsOwnership;
        public HashSet<int> ProxyPorts;

        public DiscoverySnapshot()
        {
            SelectedApps = new List<DiscoveryAppSnapshot>();
            AllAppsOwnership = new List<OtherAppOwnership>();
            ProxyPorts = new HashSet<int>();
        }
    }

    public sealed class CompanionCleanupContext
    {
        public PerAppConfig PerApp;
        public List<OtherAppOwnership> AllAppsOwnership;
        public HashSet<int> ProxyPorts;
    }

    public sealed class CompanionQuitTarget
    {
        public int Pid;
        public long CreationTimeTicks;
        public string ImagePath;
        public string ExeName;
    }

    public static class CompanionDiscovery
    {
        public const int MaxAutoPatternsPerApp = 16;
        private const int MaxBundledCompanionsPerApp = 16;
        private const int MaxBundledScanDepth = 3;

        private static readonly string[] ProxyInfraWildcards = new string[]
        {
            "proxylauncher*", "proxybridge*", "clash*", "mihomo*", "verge*", "flclash*",
            "sing-box*", "v2ray*", "xray*", "hiddify*", "nekobox*", "nekoray*",
            "shadowsocks*", "trojan*", "surge*", "stash*", "tailscale*", "zerotier*",
            "wireguard*", "openvpn*", "warp-svc*", "cloudflare-warp*"
        };

        private static readonly string[] InstallerUpdaterWildcards = new string[]
        {
            "unins*", "uninstall*", "*uninstall*", "*setup*", "*installer*",
            "update", "updater", "*updater*", "squirrel", "*crashpad*",
            "*crashreporter*", "*elevate*"
        };

        private static readonly HashSet<string> CommonToolNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cmd", "powershell", "pwsh", "conhost", "wt", "openconsole",
            "bash", "zsh", "sh", "fish", "dash", "tcsh",
            "wsl", "wslhost", "wslg", "ssh", "scp", "sftp", "ssh-agent", "gpg", "gpg-agent",
            "node", "bun", "deno", "npm", "npx", "pnpm", "yarn", "corepack", "esbuild",
            "python", "python3", "pythonw", "py", "uv", "uvx", "pip", "pip3", "conda", "poetry",
            "ruby", "perl", "php", "java", "javaw", "javac", "dotnet", "go", "cargo", "rustc", "rustup",
            "git", "git-lfs", "git-remote-https", "git-credential-manager", "gh", "svn", "hg",
            "curl", "wget", "tar", "gzip", "unzip", "7z", "rg", "fd", "jq", "sed", "awk", "grep", "find",
            "ffmpeg", "ffprobe", "sqlite3", "adb", "fastboot",
            "make", "cmake", "ninja", "msbuild", "cl", "link", "csc", "gcc", "g++", "clang", "clang++", "lld",
            "docker", "podman", "kubectl", "helm",
            "ollama", "lmstudio", "llama-server", "vllm", "postgres", "mysqld", "mongod", "redis-server", "nginx", "caddy",
            "chrome_proxy", "chrome_pwa_launcher", "elevation_service", "elevated_tracing_service",
            "notification_helper", "chrome_crashpad_handler", "spawn-helper", "shipit", "autoupdate",
            "explorer", "svchost", "taskkill", "tasklist", "sc", "net", "netsh", "reg", "regedit", "msiexec",
            "rundll32", "dllhost", "werfault", "crashpad_handler", "smartscreen", "consent",
            "osascript", "launchctl", "open", "pbcopy", "pbpaste", "defaults", "plutil", "codesign", "xcrun",
            "wscript", "cscript", "mshta", "control", "mmc", "proxylauncher", "proxybridge", "proxybridge_cli"
        };

        private static readonly HashSet<string> ShellOrRuntimePruneNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cmd", "powershell", "pwsh", "conhost", "wt", "openconsole",
            "bash", "zsh", "sh", "fish", "dash", "tcsh",
            "wsl", "wslhost", "wslg",
            "python", "python3", "pythonw", "py", "uv", "uvx",
            "node", "bun", "deno", "npm", "npx", "pnpm", "yarn"
        };

        // Always normalized by lowercasing, stripping .exe, and replacing '_' with '-'
        private static readonly HashSet<string> GenericCompanionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "helper", "worker", "server", "daemon", "agent", "service", "runner", "host",
            "proxy", "bridge", "cli", "backend", "sidecar", "engine", "browser", "renderer",
            "plugin", "extension-host", "language-server", "mcp", "mcp-server", "pty", "pty-host",
            "sandbox", "sandbox-helper", "launcher", "bootstrap", "broker", "monitor", "watcher",
            "webview", "webview2", "native-host", "native-messaging-host"
        };

        private static readonly HashSet<string> BrandStopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "desktop", "client", "helper", "server", "engine", "launcher", "windows", "macos",
            "studio", "agent", "chat", "browser", "code", "google", "microsoft", "apple",
            "openai", "anthropic", "adobe", "jetbrains", "todesktop", "electron", "chromium",
            "local", "stable", "beta", "canary", "preview", "insider", "insiders", "portable",
            "apps", "application", "software", "tools", "utility", "manager", "service", "daemon",
            "host", "proxy", "bridge", "terminal", "shell", "editor", "workspace", "program",
            "programs", "files", "user", "users", "appdata", "roaming", "cache", "temp", "plugins",
            "extensions", "native", "resources", "bin", "win32", "win64", "x64", "arm64", "core",
            "main", "runtime", "shared", "common", "open", "free", "plus", "pro", "lite", "mini",
            "home", "work", "team", "enterprise", "windowsapps"
        };

        private static readonly HashSet<string> NonAnchorDirNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin", "bins", "cache", "caches", "temp", "tmp", "data", "local", "roaming",
            "appdata", "programs", "program files", "program files (x86)", "users", "user",
            "windows", "x64", "x86", "arm64", "win32", "win64", "release", "debug", "dist", "build",
            "current", "latest", "default", "common", "shared", "lib", "libs", "packages"
        };

        private static readonly Regex VersionSegmentRegex = new Regex(
            @"^(v|app-)?\d+\.\d+(\.\d+)?([._-].*)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex HexHashOrUuidRegex = new Regex(
            @"^[0-9a-fA-F]{8,}$|^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$",
            RegexOptions.Compiled);

        private static readonly Regex FilenameVersionSuffixRegex = new Regex(
            @"^(.+?)[-_]v?\d+\.\d+(?:\.\d+)?(?:[-._][a-zA-Z0-9]+)*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // ── Bundled Static Scan Cache ────────────────────────────────────────

        private sealed class BundledScanCacheEntry
        {
            public DateTime CachedAtUtc;
            public string DirSignature;
            public List<string> ExeNames;
        }

        private static readonly object BundledCacheLock = new object();
        private static readonly Dictionary<string, BundledScanCacheEntry> BundledCache =
            new Dictionary<string, BundledScanCacheEntry>(StringComparer.OrdinalIgnoreCase);

        // ── Public Snapshot Builders ─────────────────────────────────────────

        public static List<OtherAppOwnership> BuildOwnershipList(List<AppEntry> allApps)
        {
            List<OtherAppOwnership> list = new List<OtherAppOwnership>();
            if (allApps == null) return list;

            for (int i = 0; i < allApps.Count; i++)
            {
                AppEntry app = allApps[i];
                if (app == null || string.IsNullOrEmpty(app.Path)) continue;

                OtherAppOwnership own = new OtherAppOwnership();
                own.AppPath = ProxyURLParser.StandardizePath(app.Path);
                own.MsixPackageSegment = AppScanner.GetWindowsAppsPackageSegment(own.AppPath) ?? "";

                string msixRoot = GetWindowsAppsPackageRoot(own.AppPath);
                if (!string.IsNullOrEmpty(msixRoot))
                {
                    own.DedicatedDirPrefix = EnsureTrailingBackslash(msixRoot);
                }
                else
                {
                    string dedicated = ProxyBridgeController.ResolveDedicatedAppDir(own.AppPath);
                    own.DedicatedDirPrefix = !string.IsNullOrEmpty(dedicated) ? EnsureTrailingBackslash(dedicated) : "";
                }
                list.Add(own);
            }
            return list;
        }

        public static HashSet<int> CollectConfiguredProxyPorts(ProxyConfig config)
        {
            HashSet<int> ports = new HashSet<int>();
            if (config == null) return ports;

            string host;
            int port;
            string norm;
            if (ProxyURLParser.TryParseHostPort(config.ProxyURL, out host, out port, out norm) && port > 0)
            {
                ports.Add(port);
            }

            if (config.PerAppConfigs != null)
            {
                foreach (KeyValuePair<string, PerAppConfig> kv in config.PerAppConfigs)
                {
                    if (kv.Value == null || string.IsNullOrWhiteSpace(kv.Value.CustomProxyURL)) continue;
                    if (ProxyURLParser.TryParseHostPort(kv.Value.CustomProxyURL, out host, out port, out norm) && port > 0)
                    {
                        ports.Add(port);
                    }
                }
            }
            return ports;
        }

        public static DiscoverySnapshot BuildDiscoverySnapshot(
            ProxyConfig config,
            List<AppEntry> allApps,
            List<AppEntry> selectedApps)
        {
            DiscoverySnapshot snap = new DiscoverySnapshot();
            snap.ProxyPorts = CollectConfiguredProxyPorts(config);
            snap.AllAppsOwnership = BuildOwnershipList(allApps);

            if (selectedApps == null || config == null) return snap;

            for (int i = 0; i < selectedApps.Count; i++)
            {
                AppEntry app = selectedApps[i];
                if (app == null || string.IsNullOrEmpty(app.Path)) continue;

                PerAppConfig existing;
                PerAppConfig perApp = config.PerAppConfigs.TryGetValue(app.Path, out existing)
                    ? existing.Clone()
                    : new PerAppConfig();

                bool truncated;
                string joined = ProxyBridgeController.AutoProcessPatterns(app, perApp, out truncated);

                DiscoveryAppSnapshot item = new DiscoveryAppSnapshot();
                item.Entry = app;
                item.PerApp = perApp;
                item.CurrentPatterns = SplitPatternList(joined);
                item.DedicatedDir = ProxyBridgeController.ResolveDedicatedAppDir(app.Path) ?? "";
                item.MsixPackageSegment = AppScanner.GetWindowsAppsPackageSegment(app.Path) ?? "";
                item.MsixPackageRoot = GetWindowsAppsPackageRoot(app.Path) ?? "";
                snap.SelectedApps.Add(item);
            }

            return snap;
        }

        public static string GetWindowsAppsPackageRoot(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) return null;
            string std = ProxyURLParser.StandardizePath(exePath);
            const string marker = @"\WindowsApps\";
            int idx = std.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;

            int pkgStart = idx + marker.Length;
            int slashAfter = std.IndexOf('\\', pkgStart);
            if (slashAfter <= pkgStart) return null;
            return std.Substring(0, slashAfter);
        }

        // ── Layer 1: Static Bundled Companion Binary Extraction ──────────────

        public static List<string> ScanBundledCompanionExeNames(AppEntry entry)
        {
            List<string> empty = new List<string>();
            if (entry == null || string.IsNullOrWhiteSpace(entry.Path)) return empty;

            string rootDir = GetWindowsAppsPackageRoot(entry.Path);
            if (string.IsNullOrEmpty(rootDir))
            {
                rootDir = ProxyBridgeController.ResolveDedicatedAppDir(entry.Path);
            }
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir)) return empty;

            string cacheKey = ProxyURLParser.StandardizePath(rootDir) + "|" + (entry.ExecutableName ?? "").ToLowerInvariant();
            string dirSig = ComputeShallowDirSignature(rootDir);
            DateTime nowUtc = DateTime.UtcNow;

            lock (BundledCacheLock)
            {
                BundledScanCacheEntry cached;
                if (BundledCache.TryGetValue(cacheKey, out cached)
                    && (nowUtc - cached.CachedAtUtc).TotalMinutes < 6.0
                    && string.Equals(cached.DirSignature, dirSig, StringComparison.Ordinal))
                {
                    return new List<string>(cached.ExeNames);
                }
            }

            List<string> results = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string mainExe = entry.ExecutableName ?? "";
            List<string> brandTokens = ExtractBrandTokens(entry);
            string mainPrefix = ExtractPrimaryPrefix(mainExe);

            ScanBundledDirRecursive(rootDir, 0, mainExe, brandTokens, mainPrefix, entry.IsAntigravity, seen, results);

            lock (BundledCacheLock)
            {
                if (BundledCache.Count > 256) BundledCache.Clear();
                BundledScanCacheEntry item = new BundledScanCacheEntry();
                item.CachedAtUtc = nowUtc;
                item.DirSignature = dirSig;
                item.ExeNames = new List<string>(results);
                BundledCache[cacheKey] = item;
            }
            return results;
        }

        private static string ComputeShallowDirSignature(string rootDir)
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                sb.Append(Directory.GetLastWriteTimeUtc(rootDir).Ticks);
                string[] subDirs = Directory.GetDirectories(rootDir);
                Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
                int max = Math.Min(subDirs.Length, 16);
                for (int i = 0; i < max; i++)
                {
                    sb.Append('|');
                    sb.Append(Path.GetFileName(subDirs[i]));
                    sb.Append(':');
                    try { sb.Append(Directory.GetLastWriteTimeUtc(subDirs[i]).Ticks); } catch { }
                }
            }
            catch { }
            return sb.ToString();
        }

        private static void ScanBundledDirRecursive(
            string dir,
            int depth,
            string mainExe,
            List<string> brandTokens,
            string mainPrefix,
            bool isAntigravity,
            HashSet<string> seen,
            List<string> results)
        {
            if (depth > MaxBundledScanDepth || results.Count >= MaxBundledCompanionsPerApp) return;

            string[] files;
            try { files = Directory.GetFiles(dir, "*.exe"); }
            catch { files = new string[0]; }

            for (int i = 0; i < files.Length && results.Count < MaxBundledCompanionsPerApp; i++)
            {
                string exeName = Path.GetFileName(files[i]);
                if (string.IsNullOrEmpty(exeName)) continue;
                if (string.Equals(exeName, mainExe, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsProxyInfraName(exeName) || IsInstallerOrUpdaterName(exeName) || IsCommonToolName(exeName)) continue;

                string normStem = NormalizeCompanionStem(exeName);
                if (normStem.Length < 5) continue;
                if (GenericCompanionNames.Contains(normStem)) continue;

                bool hasAffinity = MatchesAnyBrandToken(exeName, brandTokens)
                    || (!string.IsNullOrEmpty(mainPrefix) && exeName.StartsWith(mainPrefix, StringComparison.OrdinalIgnoreCase))
                    || (isAntigravity && normStem.StartsWith("agy-", StringComparison.OrdinalIgnoreCase));
                if (!hasAffinity) continue;

                if (seen.Add(exeName))
                {
                    results.Add(exeName);
                }
            }

            if (depth >= MaxBundledScanDepth || results.Count >= MaxBundledCompanionsPerApp) return;

            string[] subDirs;
            try { subDirs = Directory.GetDirectories(dir); }
            catch { subDirs = new string[0]; }

            for (int i = 0; i < subDirs.Length && results.Count < MaxBundledCompanionsPerApp; i++)
            {
                string folder = Path.GetFileName(subDirs[i]);
                if (string.IsNullOrEmpty(folder)) continue;
                if (string.Equals(folder, "node_modules", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(folder, ".git", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(folder, "locales", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                ScanBundledDirRecursive(subDirs[i], depth + 1, mainExe, brandTokens, mainPrefix, isAntigravity, seen, results);
            }
        }

        // ── Layer 2: Runtime Companion Discovery Engine ──────────────────────

        private sealed class PollContext
        {
            public Dictionary<int, Win32Interop.ProcessTreeEntry> PidToProc;
            public Dictionary<int, List<int>> ParentToChildren;
            public Win32Interop.LoopbackTcpSnapshot TcpSnap;
            public Dictionary<int, List<Win32Interop.LoopbackTcpPair>> PidToLoopbackPairs;
            public HashSet<int> ProxyListenerPids;
            public Dictionary<int, string> ImagePathCache;
            public Dictionary<int, long> CreateTimeCache;

            public PollContext()
            {
                PidToProc = new Dictionary<int, Win32Interop.ProcessTreeEntry>();
                ParentToChildren = new Dictionary<int, List<int>>();
                PidToLoopbackPairs = new Dictionary<int, List<Win32Interop.LoopbackTcpPair>>();
                ProxyListenerPids = new HashSet<int>();
                ImagePathCache = new Dictionary<int, string>();
                CreateTimeCache = new Dictionary<int, long>();
            }

            public string GetImagePath(int pid)
            {
                string cached;
                if (ImagePathCache.TryGetValue(pid, out cached)) return cached;
                string raw = Win32Interop.GetProcessImagePath(pid);
                string std = string.IsNullOrEmpty(raw) ? "" : ProxyURLParser.StandardizePath(raw);
                ImagePathCache[pid] = std;
                return std;
            }

            public long GetCreateTime(int pid)
            {
                long cached;
                if (CreateTimeCache.TryGetValue(pid, out cached)) return cached;
                long t = Win32Interop.GetProcessCreationTimeUtcTicks(pid);
                CreateTimeCache[pid] = t;
                return t;
            }
        }

        private static PollContext BuildPollContext(HashSet<int> proxyPorts)
        {
            PollContext ctx = new PollContext();
            List<Win32Interop.ProcessTreeEntry> tree = Win32Interop.SnapshotProcessTree();
            for (int i = 0; i < tree.Count; i++)
            {
                Win32Interop.ProcessTreeEntry p = tree[i];
                if (p.Pid <= 4) continue;
                ctx.PidToProc[p.Pid] = p;
                if (p.ParentPid > 4 && p.ParentPid != p.Pid)
                {
                    List<int> children;
                    if (!ctx.ParentToChildren.TryGetValue(p.ParentPid, out children))
                    {
                        children = new List<int>();
                        ctx.ParentToChildren[p.ParentPid] = children;
                    }
                    children.Add(p.Pid);
                }
            }

            ctx.TcpSnap = Win32Interop.SnapshotLoopbackTcpConnections();
            if (proxyPorts != null)
            {
                foreach (int port in proxyPorts)
                {
                    HashSet<int> listeners;
                    if (ctx.TcpSnap.ListenersByPort.TryGetValue(port, out listeners))
                    {
                        foreach (int lpid in listeners) ctx.ProxyListenerPids.Add(lpid);
                    }
                }
            }

            for (int i = 0; i < ctx.TcpSnap.Pairs.Count; i++)
            {
                Win32Interop.LoopbackTcpPair pair = ctx.TcpSnap.Pairs[i];
                AddPairIndex(ctx.PidToLoopbackPairs, pair.PidA, pair);
                AddPairIndex(ctx.PidToLoopbackPairs, pair.PidB, pair);
            }

            return ctx;
        }

        private static void AddPairIndex(
            Dictionary<int, List<Win32Interop.LoopbackTcpPair>> map,
            int pid,
            Win32Interop.LoopbackTcpPair pair)
        {
            List<Win32Interop.LoopbackTcpPair> list;
            if (!map.TryGetValue(pid, out list))
            {
                list = new List<Win32Interop.LoopbackTcpPair>();
                map[pid] = list;
            }
            list.Add(pair);
        }

        public static Dictionary<string, List<string>> DiscoverNewPatterns(DiscoverySnapshot snapshot)
        {
            Dictionary<string, List<string>> discovered = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (snapshot == null || snapshot.SelectedApps == null || snapshot.SelectedApps.Count == 0)
            {
                return discovered;
            }

            PollContext poll = BuildPollContext(snapshot.ProxyPorts);

            for (int i = 0; i < snapshot.SelectedApps.Count; i++)
            {
                DiscoveryAppSnapshot appSnap = snapshot.SelectedApps[i];
                if (appSnap == null || appSnap.Entry == null) continue;
                int existingAutoCount = appSnap.PerApp.PbAutoPatterns != null ? appSnap.PerApp.PbAutoPatterns.Count : 0;
                if (existingAutoCount >= MaxAutoPatternsPerApp) continue;

                HashSet<int> seedPids = FindSeedPidsForApp(appSnap, snapshot.AllAppsOwnership, poll);
                if (seedPids.Count == 0) continue;

                string appSignerOrg = Win32Interop.GetAuthenticodeSignerOrg(appSnap.Entry.Path);
                if (string.IsNullOrEmpty(appSignerOrg))
                {
                    foreach (int spid in seedPids)
                    {
                        string spath = poll.GetImagePath(spid);
                        if (!string.IsNullOrEmpty(spath))
                        {
                            appSignerOrg = Win32Interop.GetAuthenticodeSignerOrg(spath);
                            if (!string.IsNullOrEmpty(appSignerOrg)) break;
                        }
                    }
                }
                List<string> brandTokens = ExtractBrandTokens(appSnap.Entry);

                List<string> newPatterns = new List<string>();
                HashSet<string> newPatternSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<int> evaluatedPids = new HashSet<int>();

                // Signal A: Process tree BFS from seeds (max depth 4, prune at shells/runtimes)
                ExploreProcessTreeCandidates(
                    seedPids,
                    4,
                    appSnap,
                    snapshot.AllAppsOwnership,
                    poll,
                    appSignerOrg,
                    brandTokens,
                    evaluatedPids,
                    existingAutoCount,
                    newPatterns,
                    newPatternSet);

                // Signal B: Bidirectional loopback TCP peers of seeds (must pass 4a or 4b)
                HashSet<int> verifiedPeers = new HashSet<int>();
                foreach (int seedPid in seedPids)
                {
                    List<Win32Interop.LoopbackTcpPair> pairs;
                    if (!poll.PidToLoopbackPairs.TryGetValue(seedPid, out pairs)) continue;

                    for (int p = 0; p < pairs.Count; p++)
                    {
                        Win32Interop.LoopbackTcpPair pair = pairs[p];
                        if (snapshot.ProxyPorts.Contains(pair.PortA) || snapshot.ProxyPorts.Contains(pair.PortB))
                        {
                            continue;
                        }

                        int peerPid = (pair.PidA == seedPid) ? pair.PidB : pair.PidA;
                        if (peerPid <= 4 || seedPids.Contains(peerPid)) continue;

                        string peerPath = poll.GetImagePath(peerPid);
                        if (string.IsNullOrEmpty(peerPath)) continue;
                        string peerExe = Path.GetFileName(peerPath);

                        if (!PassesSafetyGates123(peerPid, peerPath, peerExe, appSnap.Entry.Path, appSnap.PerApp.PbIgnoredPatterns, snapshot.AllAppsOwnership, poll))
                        {
                            continue;
                        }
                        if (!PassesAffinityGate(peerPath, peerExe, false, 0, appSignerOrg, brandTokens))
                        {
                            continue;
                        }

                        verifiedPeers.Add(peerPid);

                        if (!evaluatedPids.Add(peerPid)) continue;
                        if (MatchesAnyPattern(appSnap.CurrentPatterns, peerPath, peerExe)) continue;

                        TryAddGeneralizedPattern(peerPath, peerExe, appSnap, existingAutoCount, newPatterns, newPatternSet);
                    }
                }

                // Secondary Signal A (depth <= 2) from verified loopback peers (e.g. desktop -> cli -> pty)
                if (verifiedPeers.Count > 0 && existingAutoCount + newPatterns.Count < MaxAutoPatternsPerApp)
                {
                    ExploreProcessTreeCandidates(
                        verifiedPeers,
                        2,
                        appSnap,
                        snapshot.AllAppsOwnership,
                        poll,
                        appSignerOrg,
                        brandTokens,
                        evaluatedPids,
                        existingAutoCount,
                        newPatterns,
                        newPatternSet);
                }

                if (newPatterns.Count > 0)
                {
                    discovered[appSnap.Entry.Path] = newPatterns;
                }
            }

            return discovered;
        }

        private sealed class TreeQueueNode
        {
            public int Pid;
            public int Depth;
        }

        private static void ExploreProcessTreeCandidates(
            HashSet<int> startPids,
            int maxDepth,
            DiscoveryAppSnapshot appSnap,
            List<OtherAppOwnership> allOwnership,
            PollContext poll,
            string appSignerOrg,
            List<string> brandTokens,
            HashSet<int> evaluatedPids,
            int existingAutoCount,
            List<string> newPatterns,
            HashSet<string> newPatternSet)
        {
            Queue<TreeQueueNode> queue = new Queue<TreeQueueNode>();
            HashSet<int> visited = new HashSet<int>();

            foreach (int pid in startPids)
            {
                if (visited.Add(pid))
                {
                    TreeQueueNode root = new TreeQueueNode();
                    root.Pid = pid;
                    root.Depth = 0;
                    queue.Enqueue(root);
                }
            }

            while (queue.Count > 0)
            {
                if (existingAutoCount + newPatterns.Count >= MaxAutoPatternsPerApp) break;

                TreeQueueNode node = queue.Dequeue();
                if (node.Depth >= maxDepth) continue;

                List<int> children;
                if (!poll.ParentToChildren.TryGetValue(node.Pid, out children)) continue;

                long parentTime = poll.GetCreateTime(node.Pid);
                for (int i = 0; i < children.Count; i++)
                {
                    int childPid = children[i];
                    if (!visited.Add(childPid)) continue;

                    // Prevent PID reuse false parent-child links
                    long childTime = poll.GetCreateTime(childPid);
                    if (parentTime > 0 && childTime > 0 && parentTime > childTime)
                    {
                        continue;
                    }

                    Win32Interop.ProcessTreeEntry procEntry;
                    string treeExeName = poll.PidToProc.TryGetValue(childPid, out procEntry) ? procEntry.ExeName : "";
                    if (IsShellOrRuntimePruneNode(treeExeName))
                    {
                        continue;
                    }

                    string childPath = poll.GetImagePath(childPid);
                    if (string.IsNullOrEmpty(childPath)) continue;
                    string childExe = Path.GetFileName(childPath);
                    if (IsShellOrRuntimePruneNode(childExe))
                    {
                        continue;
                    }

                    int nextDepth = node.Depth + 1;
                    if (nextDepth < maxDepth)
                    {
                        TreeQueueNode next = new TreeQueueNode();
                        next.Pid = childPid;
                        next.Depth = nextDepth;
                        queue.Enqueue(next);
                    }

                    if (startPids.Contains(childPid)) continue;
                    if (!evaluatedPids.Add(childPid)) continue;
                    if (MatchesAnyPattern(appSnap.CurrentPatterns, childPath, childExe)) continue;

                    if (!PassesSafetyGates123(childPid, childPath, childExe, appSnap.Entry.Path, appSnap.PerApp.PbIgnoredPatterns, allOwnership, poll))
                    {
                        continue;
                    }
                    if (!PassesAffinityGate(childPath, childExe, true, nextDepth, appSignerOrg, brandTokens))
                    {
                        continue;
                    }

                    TryAddGeneralizedPattern(childPath, childExe, appSnap, existingAutoCount, newPatterns, newPatternSet);
                }
            }
        }

        private static void TryAddGeneralizedPattern(
            string candPath,
            string candExe,
            DiscoveryAppSnapshot appSnap,
            int existingAutoCount,
            List<string> newPatterns,
            HashSet<string> newPatternSet)
        {
            if (existingAutoCount + newPatterns.Count >= MaxAutoPatternsPerApp) return;

            string pattern = GeneralizeCompanionPattern(candPath, candExe);
            if (string.IsNullOrEmpty(pattern)) return;

            if (MatchesAnyPattern(appSnap.PerApp.PbIgnoredPatterns, candPath, candExe)) return;
            if (ContainsExactIgnoreCase(appSnap.PerApp.PbIgnoredPatterns, pattern)) return;
            if (ContainsExactIgnoreCase(appSnap.CurrentPatterns, pattern)) return;
            if (ContainsExactIgnoreCase(appSnap.PerApp.PbAutoPatterns, pattern)) return;

            if (newPatternSet.Add(pattern))
            {
                newPatterns.Add(pattern);
            }
        }

        private static HashSet<int> FindSeedPidsForApp(
            DiscoveryAppSnapshot appSnap,
            List<OtherAppOwnership> allOwnership,
            PollContext poll)
        {
            HashSet<int> seeds = new HashSet<int>();
            string targetStd = ProxyURLParser.StandardizePath(appSnap.Entry.Path);
            string targetExe = Path.GetFileName(targetStd);
            string msixSeg = appSnap.MsixPackageSegment;
            string msixRootPrefix = !string.IsNullOrEmpty(appSnap.MsixPackageRoot)
                ? EnsureTrailingBackslash(appSnap.MsixPackageRoot)
                : "";
            string dedicatedPrefix = !string.IsNullOrEmpty(appSnap.DedicatedDir)
                ? EnsureTrailingBackslash(appSnap.DedicatedDir)
                : "";

            string squirrelRootPrefix = null;
            string childAppPrefix = null;
            string dir = Path.GetDirectoryName(targetStd);
            if (!string.IsNullOrEmpty(dir))
            {
                string folder = Path.GetFileName(dir);
                if (!string.IsNullOrEmpty(folder) && folder.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
                {
                    string parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(parent)) squirrelRootPrefix = EnsureTrailingBackslash(parent);
                }
                else
                {
                    childAppPrefix = EnsureTrailingBackslash(dir) + "app-";
                }
            }

            List<string> autoPatterns = appSnap.PerApp.PbAutoPatterns;
            bool hasAuto = autoPatterns != null && autoPatterns.Count > 0;

            foreach (KeyValuePair<int, Win32Interop.ProcessTreeEntry> kv in poll.PidToProc)
            {
                int pid = kv.Key;
                string procExeHint = kv.Value.ExeName ?? "";

                // Fast pre-check when we only need to open processes that might match;
                // however dedicated dir / auto patterns may have any exe name, so query path cleanly.
                string img = poll.GetImagePath(pid);
                if (string.IsNullOrEmpty(img)) continue;
                string imgExe = Path.GetFileName(img);

                // 1. Main executable path match (never bare exe name)
                bool isMain = string.Equals(img, targetStd, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(msixSeg)
                        && img.IndexOf(msixSeg, StringComparison.OrdinalIgnoreCase) >= 0
                        && string.Equals(imgExe, targetExe, StringComparison.OrdinalIgnoreCase))
                    || (squirrelRootPrefix != null
                        && img.StartsWith(squirrelRootPrefix, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(imgExe, targetExe, StringComparison.OrdinalIgnoreCase))
                    || (childAppPrefix != null
                        && img.StartsWith(childAppPrefix, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(imgExe, targetExe, StringComparison.OrdinalIgnoreCase));

                if (isMain)
                {
                    seeds.Add(pid);
                    continue;
                }

                // 2. Process inside dedicated app directory / MSIX package
                bool inOwnDir = (!string.IsNullOrEmpty(msixRootPrefix) && img.StartsWith(msixRootPrefix, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(msixSeg) && img.IndexOf(msixSeg, StringComparison.OrdinalIgnoreCase) >= 0)
                    || (!string.IsNullOrEmpty(dedicatedPrefix) && img.StartsWith(dedicatedPrefix, StringComparison.OrdinalIgnoreCase));

                if (inOwnDir && !IsShellOrRuntimePruneNode(imgExe) && !IsCommonToolName(imgExe))
                {
                    seeds.Add(pid);
                    continue;
                }

                // 3. Previously auto-learned companion pattern that still passes Gates 1-3
                if (hasAuto && MatchesAnyPattern(autoPatterns, img, imgExe)
                    && PassesSafetyGates123(pid, img, imgExe, targetStd, appSnap.PerApp.PbIgnoredPatterns, allOwnership, poll))
                {
                    seeds.Add(pid);
                }
            }

            return seeds;
        }

        // ── Quit / Restart Two-Phase Companion Snapshot ──────────────────────

        public static List<CompanionQuitTarget> SnapshotCompanionTargetsForQuit(
            AppEntry entry,
            List<int> mainPids,
            CompanionCleanupContext cleanupCtx)
        {
            List<CompanionQuitTarget> targets = new List<CompanionQuitTarget>();
            if (entry == null || mainPids == null || mainPids.Count == 0 || cleanupCtx == null)
            {
                return targets;
            }

            HashSet<int> mainPidSet = new HashSet<int>(mainPids);
            PollContext poll = BuildPollContext(cleanupCtx.ProxyPorts);

            string appPathStd = ProxyURLParser.StandardizePath(entry.Path);
            string appSignerOrg = Win32Interop.GetAuthenticodeSignerOrg(appPathStd);
            if (string.IsNullOrEmpty(appSignerOrg))
            {
                for (int i = 0; i < mainPids.Count; i++)
                {
                    string mp = poll.GetImagePath(mainPids[i]);
                    if (!string.IsNullOrEmpty(mp))
                    {
                        appSignerOrg = Win32Interop.GetAuthenticodeSignerOrg(mp);
                        if (!string.IsNullOrEmpty(appSignerOrg)) break;
                    }
                }
            }

            List<string> brandTokens = ExtractBrandTokens(entry);
            List<string> autoPatterns = (cleanupCtx.PerApp != null && cleanupCtx.PerApp.PbAutoPatterns != null)
                ? cleanupCtx.PerApp.PbAutoPatterns
                : new List<string>();
            List<string> ignoredPatterns = (cleanupCtx.PerApp != null && cleanupCtx.PerApp.PbIgnoredPatterns != null)
                ? cleanupCtx.PerApp.PbIgnoredPatterns
                : new List<string>();
            List<string> bundledExes = ScanBundledCompanionExeNames(entry);

            HashSet<int> collectedPids = new HashSet<int>();

            // 1. Direct/indirect tree descendants of closing main PIDs (pruned at shells)
            CollectTreeTargetsForQuit(
                mainPidSet, 4, mainPidSet, appPathStd, appSignerOrg, brandTokens,
                autoPatterns, bundledExes, ignoredPatterns, cleanupCtx.AllAppsOwnership, poll, collectedPids, targets);

            // 2. Active loopback TCP peers of closing main PIDs (e.g. orphan opencode-cli)
            HashSet<int> peerRoots = new HashSet<int>();
            foreach (int mpid in mainPidSet)
            {
                List<Win32Interop.LoopbackTcpPair> pairs;
                if (!poll.PidToLoopbackPairs.TryGetValue(mpid, out pairs)) continue;
                for (int i = 0; i < pairs.Count; i++)
                {
                    Win32Interop.LoopbackTcpPair pair = pairs[i];
                    if (cleanupCtx.ProxyPorts != null && (cleanupCtx.ProxyPorts.Contains(pair.PortA) || cleanupCtx.ProxyPorts.Contains(pair.PortB)))
                    {
                        continue;
                    }
                    int peerPid = (pair.PidA == mpid) ? pair.PidB : pair.PidA;
                    if (peerPid <= 4 || mainPidSet.Contains(peerPid)) continue;

                    string peerPath = poll.GetImagePath(peerPid);
                    if (string.IsNullOrEmpty(peerPath)) continue;
                    string peerExe = Path.GetFileName(peerPath);

                    if (!PassesSafetyGates123(peerPid, peerPath, peerExe, appPathStd, ignoredPatterns, cleanupCtx.AllAppsOwnership, poll))
                    {
                        continue;
                    }

                    bool isHighConfidence = PassesAffinityGate(peerPath, peerExe, false, 0, appSignerOrg, brandTokens)
                        || MatchesAnyPattern(autoPatterns, peerPath, peerExe)
                        || ContainsExactIgnoreCase(bundledExes, peerExe);
                    if (!isHighConfidence) continue;

                    peerRoots.Add(peerPid);
                    if (collectedPids.Add(peerPid))
                    {
                        CompanionQuitTarget t = new CompanionQuitTarget();
                        t.Pid = peerPid;
                        t.CreationTimeTicks = poll.GetCreateTime(peerPid);
                        t.ImagePath = peerPath;
                        t.ExeName = peerExe;
                        targets.Add(t);
                    }
                }
            }

            // 3. Tree descendants of verified loopback peers (depth <= 2, e.g. opencode-cli -> opencode-pty)
            if (peerRoots.Count > 0)
            {
                CollectTreeTargetsForQuit(
                    peerRoots, 2, mainPidSet, appPathStd, appSignerOrg, brandTokens,
                    autoPatterns, bundledExes, ignoredPatterns, cleanupCtx.AllAppsOwnership, poll, collectedPids, targets);
            }

            return targets;
        }

        private static void CollectTreeTargetsForQuit(
            HashSet<int> startPids,
            int maxDepth,
            HashSet<int> mainPidSet,
            string appPathStd,
            string appSignerOrg,
            List<string> brandTokens,
            List<string> autoPatterns,
            List<string> bundledExes,
            List<string> ignoredPatterns,
            List<OtherAppOwnership> allOwnership,
            PollContext poll,
            HashSet<int> collectedPids,
            List<CompanionQuitTarget> targets)
        {
            Queue<TreeQueueNode> queue = new Queue<TreeQueueNode>();
            HashSet<int> visited = new HashSet<int>();
            foreach (int pid in startPids)
            {
                if (visited.Add(pid))
                {
                    TreeQueueNode root = new TreeQueueNode();
                    root.Pid = pid;
                    root.Depth = 0;
                    queue.Enqueue(root);
                }
            }

            while (queue.Count > 0)
            {
                TreeQueueNode node = queue.Dequeue();
                if (node.Depth >= maxDepth) continue;

                List<int> children;
                if (!poll.ParentToChildren.TryGetValue(node.Pid, out children)) continue;

                long parentTime = poll.GetCreateTime(node.Pid);
                for (int i = 0; i < children.Count; i++)
                {
                    int childPid = children[i];
                    if (!visited.Add(childPid)) continue;

                    long childTime = poll.GetCreateTime(childPid);
                    if (parentTime > 0 && childTime > 0 && parentTime > childTime) continue;

                    Win32Interop.ProcessTreeEntry procEntry;
                    string treeExe = poll.PidToProc.TryGetValue(childPid, out procEntry) ? procEntry.ExeName : "";
                    if (IsShellOrRuntimePruneNode(treeExe)) continue;

                    string childPath = poll.GetImagePath(childPid);
                    if (string.IsNullOrEmpty(childPath)) continue;
                    string childExe = Path.GetFileName(childPath);
                    if (IsShellOrRuntimePruneNode(childExe)) continue;

                    int nextDepth = node.Depth + 1;
                    if (nextDepth < maxDepth)
                    {
                        TreeQueueNode next = new TreeQueueNode();
                        next.Pid = childPid;
                        next.Depth = nextDepth;
                        queue.Enqueue(next);
                    }

                    if (mainPidSet.Contains(childPid)) continue;
                    if (!PassesSafetyGates123(childPid, childPath, childExe, appPathStd, ignoredPatterns, allOwnership, poll))
                    {
                        continue;
                    }

                    bool isHighConfidence = PassesAffinityGate(childPath, childExe, true, nextDepth, appSignerOrg, brandTokens)
                        || MatchesAnyPattern(autoPatterns, childPath, childExe)
                        || ContainsExactIgnoreCase(bundledExes, childExe);
                    if (!isHighConfidence) continue;

                    if (collectedPids.Add(childPid))
                    {
                        CompanionQuitTarget t = new CompanionQuitTarget();
                        t.Pid = childPid;
                        t.CreationTimeTicks = childTime;
                        t.ImagePath = childPath;
                        t.ExeName = childExe;
                        targets.Add(t);
                    }
                }
            }
        }

        // ── Safety Gates (Gates 1 - 4) ───────────────────────────────────────

        private static bool PassesSafetyGates123(
            int pid,
            string fullPath,
            string exeName,
            string currentAppPathStd,
            List<string> ignoredPatterns,
            List<OtherAppOwnership> allOwnership,
            PollContext poll)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || string.IsNullOrWhiteSpace(exeName)) return false;

            // Gate 1: System dir, proxy infra, proxy listening PID, ignored patterns
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(winDir))
            {
                string winPrefix = EnsureTrailingBackslash(ProxyURLParser.StandardizePath(winDir));
                if (fullPath.StartsWith(winPrefix, StringComparison.OrdinalIgnoreCase)) return false;
            }
            if (IsProxyInfraName(exeName)) return false;
            if (poll != null && poll.ProxyListenerPids.Contains(pid)) return false;
            if (MatchesAnyPattern(ignoredPatterns, fullPath, exeName)) return false;

            // Gate 2: Common runtimes / shells / dev tools / Chromium boilerplate / installers
            if (IsCommonToolName(exeName)) return false;
            if (IsInstallerOrUpdaterName(exeName)) return false;

            // Gate 3: Independent desktop app mutual exclusion (full ownership directory/package)
            if (allOwnership != null)
            {
                for (int i = 0; i < allOwnership.Count; i++)
                {
                    OtherAppOwnership other = allOwnership[i];
                    if (other == null || string.IsNullOrEmpty(other.AppPath)) continue;
                    if (string.Equals(other.AppPath, currentAppPathStd, StringComparison.OrdinalIgnoreCase)) continue;

                    if (string.Equals(fullPath, other.AppPath, StringComparison.OrdinalIgnoreCase)) return false;
                    if (!string.IsNullOrEmpty(other.DedicatedDirPrefix)
                        && fullPath.StartsWith(other.DedicatedDirPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    if (!string.IsNullOrEmpty(other.MsixPackageSegment)
                        && fullPath.IndexOf(other.MsixPackageSegment, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool PassesAffinityGate(
            string candPath,
            string candExe,
            bool isSignalA,
            int signalADepth,
            string appSignerOrg,
            List<string> brandTokens)
        {
            // Condition 4a: Authenticode Signer Organization match (strongest)
            if (!string.IsNullOrEmpty(appSignerOrg))
            {
                string candSignerOrg = Win32Interop.GetAuthenticodeSignerOrg(candPath);
                if (!string.IsNullOrEmpty(candSignerOrg)
                    && string.Equals(appSignerOrg, candSignerOrg, StringComparison.OrdinalIgnoreCase))
                {
                    bool isBroadMicrosoft = string.Equals(appSignerOrg, "Microsoft Corporation", StringComparison.OrdinalIgnoreCase);
                    if (!isBroadMicrosoft || MatchesAnyBrandTokenInPathOrName(candPath, candExe, brandTokens))
                    {
                        return true;
                    }
                }
            }

            // Condition 4b: Brand token match in filename or relative parent dir
            if (MatchesAnyBrandTokenInPathOrName(candPath, candExe, brandTokens))
            {
                return true;
            }

            // Condition 4c: Unsigned open-source fallback (ONLY Signal A direct child, user app-data/cache dir, non-generic name)
            if (isSignalA && signalADepth == 1 && string.IsNullOrEmpty(appSignerOrg))
            {
                if (IsInsideUserAppDataOrCacheDir(candPath))
                {
                    string normStem = NormalizeCompanionStem(candExe);
                    if (normStem.Length >= 5 && !GenericCompanionNames.Contains(normStem))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // ── Pattern Generalization (Upgrade-Resilient) ───────────────────────

        public static string GeneralizeCompanionPattern(string candPath, string candExe)
        {
            if (string.IsNullOrWhiteSpace(candPath) || string.IsNullOrWhiteSpace(candExe)) return null;

            string normStem = NormalizeCompanionStem(candExe);

            // Branch A: Specific companion binary name -> filename rule (optionally generalizing version suffix)
            if (normStem.Length >= 5 && !GenericCompanionNames.Contains(normStem))
            {
                string rawStem = Path.GetFileNameWithoutExtension(candExe) ?? "";
                string ext = Path.GetExtension(candExe) ?? "";
                Match verMatch = FilenameVersionSuffixRegex.Match(rawStem);
                if (verMatch.Success)
                {
                    string prefix = verMatch.Groups[1].Value;
                    string normPrefix = prefix.ToLowerInvariant().Replace('_', '-');
                    if (normPrefix.Length >= 4 && !GenericCompanionNames.Contains(normPrefix) && !CommonToolNames.Contains(prefix))
                    {
                        return prefix + "-*" + ext;
                    }
                }
                return candExe;
            }

            // Branch B: Generic companion filename -> version/hash-wildcarded path rule with mandatory dedicated anchor
            string std = ProxyURLParser.StandardizePath(candPath);
            string[] segments = std.Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length < 4) return null;

            // Never generalize binaries directly under %TEMP%
            string tempDir = Path.GetTempPath();
            if (!string.IsNullOrEmpty(tempDir))
            {
                string tempPrefix = EnsureTrailingBackslash(ProxyURLParser.StandardizePath(tempDir));
                if (std.StartsWith(tempPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
            }

            int userRootSegCount = CountUserDataRootSegments(std);
            List<string> outSegs = new List<string>(segments.Length);
            bool hasDedicatedAnchor = false;

            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                bool isLast = (i == segments.Length - 1);
                bool isDrive = (i == 0 && seg.EndsWith(":"));

                if (!isLast && !isDrive && i >= userRootSegCount && IsVersionOrHashSegment(seg))
                {
                    if (outSegs.Count == 0 || outSegs[outSegs.Count - 1] != "*")
                    {
                        outSegs.Add("*");
                    }
                }
                else
                {
                    outSegs.Add(seg);
                    if (!isLast && !isDrive && i >= userRootSegCount && !NonAnchorDirNames.Contains(seg))
                    {
                        hasDedicatedAnchor = true;
                    }
                }
            }

            if (!hasDedicatedAnchor) return null;
            return string.Join("\\", outSegs.ToArray());
        }

        private static bool IsVersionOrHashSegment(string segment)
        {
            if (string.IsNullOrEmpty(segment)) return false;
            if (VersionSegmentRegex.IsMatch(segment)) return true;
            if (HexHashOrUuidRegex.IsMatch(segment))
            {
                for (int i = 0; i < segment.Length; i++)
                {
                    if (segment[i] >= '0' && segment[i] <= '9') return true;
                }
            }
            return false;
        }

        private static int CountUserDataRootSegments(string stdPath)
        {
            string[] roots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };

            int best = 2; // Fallback: drive + first folder
            for (int i = 0; i < roots.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(roots[i])) continue;
                string rootStd = ProxyURLParser.StandardizePath(roots[i]);
                string prefix = EnsureTrailingBackslash(rootStd);
                if (stdPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    int segCount = rootStd.Split(new char[] { '\\' }, StringSplitOptions.RemoveEmptyEntries).Length;
                    if (segCount > best) best = segCount;
                }
            }
            return best;
        }

        private static bool IsInsideUserAppDataOrCacheDir(string stdPath)
        {
            string[] roots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            };
            for (int i = 0; i < roots.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(roots[i])) continue;
                string prefix = EnsureTrailingBackslash(ProxyURLParser.StandardizePath(roots[i]));
                if (stdPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            }

            // Dot-directories under %USERPROFILE% (e.g. %USERPROFILE%\.codex, %USERPROFILE%\.cache)
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                string userPrefix = EnsureTrailingBackslash(ProxyURLParser.StandardizePath(userProfile));
                if (stdPath.StartsWith(userPrefix, StringComparison.OrdinalIgnoreCase) && stdPath.Length > userPrefix.Length)
                {
                    if (stdPath[userPrefix.Length] == '.') return true;
                }
            }
            return false;
        }

        // ── Brand Token Extraction & Matching ────────────────────────────────

        public static List<string> ExtractBrandTokens(AppEntry entry)
        {
            List<string> tokens = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (entry == null) return tokens;

            CollectTokensFromSource(entry.Name, seen, tokens);
            CollectTokensFromSource(Path.GetFileNameWithoutExtension(entry.ExecutableName ?? ""), seen, tokens);
            CollectTokensFromSource(entry.PackageName, seen, tokens);

            string dedicatedDir = ProxyBridgeController.ResolveDedicatedAppDir(entry.Path);
            if (!string.IsNullOrEmpty(dedicatedDir))
            {
                CollectTokensFromSource(Path.GetFileName(dedicatedDir), seen, tokens);
            }

            return tokens;
        }

        private static void CollectTokensFromSource(string raw, HashSet<string> seen, List<string> output)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string[] parts = raw.Split(new char[] { ' ', '.', '-', '_', '/', '\\', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim().ToLowerInvariant();
                if (t.Length < 4) continue;
                if (BrandStopWords.Contains(t)) continue;
                if (seen.Add(t)) output.Add(t);
            }
        }

        private static string ExtractPrimaryPrefix(string mainExe)
        {
            string stem = Path.GetFileNameWithoutExtension(mainExe ?? "");
            if (string.IsNullOrWhiteSpace(stem)) return "";
            string[] parts = stem.Split(new char[] { '-', '_', '.', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "";
            string first = parts[0].Trim().ToLowerInvariant();
            if (first.Length < 4 || BrandStopWords.Contains(first) || GenericCompanionNames.Contains(first)) return "";
            return first;
        }

        private static bool MatchesAnyBrandToken(string text, List<string> brandTokens)
        {
            if (string.IsNullOrEmpty(text) || brandTokens == null || brandTokens.Count == 0) return false;
            string lower = text.ToLowerInvariant();
            string[] segs = lower.Split(new char[] { ' ', '.', '-', '_', '/', '\\', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);

            for (int i = 0; i < brandTokens.Count; i++)
            {
                string token = brandTokens[i];
                if (token.Length >= 5)
                {
                    if (lower.IndexOf(token, StringComparison.Ordinal) >= 0) return true;
                }
                else if (token.Length == 4)
                {
                    for (int s = 0; s < segs.Length; s++)
                    {
                        if (string.Equals(segs[s], token, StringComparison.Ordinal)) return true;
                    }
                }
            }
            return false;
        }

        private static bool MatchesAnyBrandTokenInPathOrName(string candPath, string candExe, List<string> brandTokens)
        {
            if (brandTokens == null || brandTokens.Count == 0) return false;
            if (MatchesAnyBrandToken(candExe, brandTokens)) return true;

            // Strip %USERPROFILE% prefix so OS username never causes a false brand match
            string relDir = Path.GetDirectoryName(candPath) ?? "";
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                string userPrefix = EnsureTrailingBackslash(ProxyURLParser.StandardizePath(userProfile));
                if (relDir.StartsWith(userPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    relDir = relDir.Substring(userPrefix.Length);
                }
            }

            if (string.IsNullOrEmpty(relDir)) return false;
            return MatchesAnyBrandToken(relDir, brandTokens);
        }

        // ── Glob Matcher (Iterative Two-Pointer, Matches ProxyBridge pb_rules.c) ─

        public static bool MatchesRulePattern(string pattern, string fullPath, string exeName)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return false;
            string p = pattern.Trim();
            if (p.IndexOf('\\') >= 0 || p.IndexOf('/') >= 0)
            {
                if (string.IsNullOrEmpty(fullPath)) return false;
                return WildcardMatchIgnoreCase(p.Replace('/', '\\'), fullPath.Replace('/', '\\'));
            }
            if (string.IsNullOrEmpty(exeName)) return false;
            return WildcardMatchIgnoreCase(p, exeName);
        }

        public static bool MatchesAnyPattern(List<string> patterns, string fullPath, string exeName)
        {
            if (patterns == null || patterns.Count == 0) return false;
            for (int i = 0; i < patterns.Count; i++)
            {
                if (MatchesRulePattern(patterns[i], fullPath, exeName)) return true;
            }
            return false;
        }

        public static bool WildcardMatchIgnoreCase(string pattern, string text)
        {
            if (pattern == null || text == null) return false;
            int pi = 0;
            int ti = 0;
            int starIdx = -1;
            int matchIdx = 0;
            int pLen = pattern.Length;
            int tLen = text.Length;

            while (ti < tLen)
            {
                if (pi < pLen && char.ToLowerInvariant(pattern[pi]) == char.ToLowerInvariant(text[ti]))
                {
                    pi++;
                    ti++;
                }
                else if (pi < pLen && pattern[pi] == '*')
                {
                    starIdx = pi;
                    matchIdx = ti;
                    pi++;
                }
                else if (starIdx != -1)
                {
                    pi = starIdx + 1;
                    matchIdx++;
                    ti = matchIdx;
                }
                else
                {
                    return false;
                }
            }

            while (pi < pLen && pattern[pi] == '*')
            {
                pi++;
            }
            return pi == pLen;
        }

        // ── Helper Classifiers ───────────────────────────────────────────────

        private static string NormalizeCompanionStem(string exeName)
        {
            string stem = Path.GetFileNameWithoutExtension(exeName ?? "") ?? "";
            return stem.Trim().ToLowerInvariant().Replace('_', '-');
        }

        private static bool IsProxyInfraName(string exeName)
        {
            string stem = Path.GetFileNameWithoutExtension(exeName ?? "") ?? "";
            for (int i = 0; i < ProxyInfraWildcards.Length; i++)
            {
                if (WildcardMatchIgnoreCase(ProxyInfraWildcards[i], stem)
                    || WildcardMatchIgnoreCase(ProxyInfraWildcards[i], exeName))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsInstallerOrUpdaterName(string exeName)
        {
            string stem = Path.GetFileNameWithoutExtension(exeName ?? "") ?? "";
            for (int i = 0; i < InstallerUpdaterWildcards.Length; i++)
            {
                if (WildcardMatchIgnoreCase(InstallerUpdaterWildcards[i], stem)
                    || WildcardMatchIgnoreCase(InstallerUpdaterWildcards[i], exeName))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsCommonToolName(string exeName)
        {
            string stem = Path.GetFileNameWithoutExtension(exeName ?? "") ?? "";
            return CommonToolNames.Contains(stem);
        }

        private static bool IsShellOrRuntimePruneNode(string exeName)
        {
            string stem = Path.GetFileNameWithoutExtension(exeName ?? "") ?? "";
            return ShellOrRuntimePruneNames.Contains(stem);
        }

        private static bool ContainsExactIgnoreCase(List<string> list, string target)
        {
            if (list == null || string.IsNullOrEmpty(target)) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static List<string> SplitPatternList(string joined)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrWhiteSpace(joined)) return list;
            string[] parts = joined.Split(new char[] { ';', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length > 0) list.Add(t);
            }
            return list;
        }

        private static string EnsureTrailingBackslash(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return "";
            return dir.EndsWith("\\") ? dir : (dir + "\\");
        }
    }
}
