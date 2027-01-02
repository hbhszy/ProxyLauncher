using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Web.Script.Serialization;
using ProxyLauncher;

internal static class WindowsTests
{
    private static int _passed;
    private static int _failed;

    private static void RunTest(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine("  [PASS] " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.Error.WriteLine("  [FAIL] " + name + ": " + ex.Message);
        }
    }

    private static void AssertTrue(bool cond, string message)
    {
        if (!cond) throw new Exception(message);
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception(string.Format("{0} (expected={1}, actual={2})", message, expected, actual));
        }
    }

    public static int Main()
    {
        Console.WriteLine("==> Running ProxyLauncher Windows core unit tests...");

        RunTest("TLS default starts as SystemDefault (0) and stays clean after EnsureTls12", delegate()
        {
            AssertEqual(0, (int)ServicePointManager.SecurityProtocol, "Initial SecurityProtocol must be SystemDefault (0)");
            MethodInfo mi = typeof(AppUpdater).GetMethod("EnsureTls12", BindingFlags.NonPublic | BindingFlags.Static);
            AssertTrue(mi != null, "EnsureTls12 method not found");
            mi.Invoke(null, null);
            AssertEqual(0, (int)ServicePointManager.SecurityProtocol, "SecurityProtocol after EnsureTls12 must remain SystemDefault (0)");
        });

        RunTest("ProxyURLParser.Normalize and TryParseHostPort handle schemes and default ports", delegate()
        {
            AssertEqual("", ProxyURLParser.Normalize("   "), "Whitespace normalizes to empty");
            AssertEqual("http://127.0.0.1:7897", ProxyURLParser.Normalize("127.0.0.1:7897"), "Bare host:port gets http://");
            AssertEqual("socks5://127.0.0.1:1080", ProxyURLParser.Normalize("socks5://127.0.0.1:1080"), "Existing scheme preserved");

            string host;
            int port;
            string norm;

            AssertTrue(ProxyURLParser.TryParseHostPort("127.0.0.1:7897", out host, out port, out norm), "Parse bare host:port");
            AssertEqual("127.0.0.1", host, "Host mismatch");
            AssertEqual(7897, port, "Port mismatch");

            AssertTrue(ProxyURLParser.TryParseHostPort("https://proxy.example.com", out host, out port, out norm), "Parse https default port");
            AssertEqual(443, port, "HTTPS default port should be 443");

            AssertTrue(ProxyURLParser.TryParseHostPort("socks5://127.0.0.1", out host, out port, out norm), "Parse socks5 default port");
            AssertEqual(1080, port, "SOCKS5 default port should be 1080");

            AssertTrue(ProxyURLParser.TryParseHostPort("socks5h://127.0.0.1", out host, out port, out norm), "Parse socks5h default port");
            AssertEqual(1080, port, "SOCKS5h default port should be 1080");

            AssertTrue(ProxyURLParser.TryParseHostPort("http://proxy.local", out host, out port, out norm), "Parse http default port");
            AssertEqual(80, port, "HTTP default port should be 80");

            AssertTrue(!ProxyURLParser.TryParseHostPort("", out host, out port, out norm), "Empty string must fail");
            AssertTrue(!ProxyURLParser.TryParseHostPort("http://:7897", out host, out port, out norm), "Missing host must fail");
            AssertTrue(!ProxyURLParser.TryParseHostPort("http://127.0.0.1:99999", out host, out port, out norm), "Port > 65535 must fail");
        });

        RunTest("ProxyURLParser auxiliary parsers (ChromiumBypassList, ExtraEnv, ExtraArgs)", delegate()
        {
            AssertEqual("localhost;127.0.0.1;[::1];*.local", ProxyURLParser.ChromiumBypassList("localhost, 127.0.0.1, ::1, *.local"), "Chromium bypass list formatting");

            List<KeyValuePair<string, string>> env = ProxyURLParser.ParseExtraEnv("# comment\nFOO = bar\r\nBAZ=1=2\nINVALID_LINE");
            AssertEqual(2, env.Count, "ExtraEnv count");
            AssertEqual("FOO", env[0].Key, "Env[0] key");
            AssertEqual("bar", env[0].Value, "Env[0] val");
            AssertEqual("BAZ", env[1].Key, "Env[1] key");
            AssertEqual("1=2", env[1].Value, "Env[1] val");

            List<string> args = ProxyURLParser.ParseExtraArgs("--flag \"hello world\" 'single arg'");
            AssertEqual(3, args.Count, "ExtraArgs count");
            AssertEqual("--flag", args[0], "Arg 0");
            AssertEqual("hello world", args[1], "Arg 1");
            AssertEqual("single arg", args[2], "Arg 2");
        });

        RunTest("AppUpdater version normalization and comparison", delegate()
        {
            AssertEqual("1.2.3", AppUpdater.NormalizeVersion("v1.2.3"), "Strip lowercase v");
            AssertEqual("1.2.3", AppUpdater.NormalizeVersion("V1.2.3-beta.1+build42"), "Strip V, prerelease, build");
            AssertEqual("2.1.0", AppUpdater.NormalizeVersion("2.1"), "Pad missing patch");
            AssertEqual("0.0.0", AppUpdater.NormalizeVersion(""), "Empty version");

            AssertEqual(-1, AppUpdater.CompareVersions("1.2.0", "1.2.1"), "1.2.0 < 1.2.1");
            AssertEqual(1, AppUpdater.CompareVersions("1.10.0", "1.2.9"), "1.10.0 > 1.2.9");
            AssertEqual(0, AppUpdater.CompareVersions("v1.2.0", "1.2.0-rc1"), "Equal normalized versions");
        });

        RunTest("AppUpdater SHA-256 checksum parser", delegate()
        {
            string shaA = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            string shaB = "ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef0123456789";
            string text =
                "invalid line\n" +
                shaA + "  ProxyLauncher-1.2.0-windows-x64.exe\r\n" +
                shaB + " *dist/ProxyLauncher-1.2.0-macos-universal.zip\n" +
                "zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz  badhex.exe\n";

            AssertEqual(shaA, AppUpdater.ParseExpectedSha256(text, "ProxyLauncher-1.2.0-windows-x64.exe"), "Parse standard line");
            AssertEqual(shaB.ToLowerInvariant(), AppUpdater.ParseExpectedSha256(text, "proxylauncher-1.2.0-macos-universal.zip"), "Parse asterisk + path + case-insensitive");
            AssertEqual("", AppUpdater.ParseExpectedSha256(text, "badhex.exe"), "Reject non-hex hash");
            AssertEqual("", AppUpdater.ParseExpectedSha256(text, "missing.exe"), "Missing asset returns empty");
        });

        RunTest("AppUpdater.IsTrustedGitHubUrl allows GitHub HTTPS and rejects spoofing/downgrade", delegate()
        {
            AssertTrue(AppUpdater.IsTrustedGitHubUrl("https://api.github.com/repos/hbhszy/ProxyLauncher/releases/latest"), "Allow api.github.com");
            AssertTrue(AppUpdater.IsTrustedGitHubUrl("https://github.com/hbhszy/ProxyLauncher/releases/download/v1.2.0/app.exe"), "Allow github.com");
            AssertTrue(AppUpdater.IsTrustedGitHubUrl("https://objects.githubusercontent.com/github-production-release-asset/foo"), "Allow objects.githubusercontent.com");
            AssertTrue(AppUpdater.IsTrustedGitHubUrl("https://release-assets.githubusercontent.com/foo"), "Allow release-assets.githubusercontent.com");

            AssertTrue(!AppUpdater.IsTrustedGitHubUrl("http://github.com/hbhszy/ProxyLauncher"), "Reject HTTP downgrade");
            AssertTrue(!AppUpdater.IsTrustedGitHubUrl("https://evilgithub.com/a"), "Reject suffix spoof without dot");
            AssertTrue(!AppUpdater.IsTrustedGitHubUrl("https://github.com.evil.com/a"), "Reject subdomain spoof");
            AssertTrue(!AppUpdater.IsTrustedGitHubUrl("https://example.com/a.exe"), "Reject unrelated domain");
        });

        RunTest("AppUpdater.ScheduleTempCleanup cleans per-run dir and blocks unrelated paths", delegate()
        {
            string updDir = Path.Combine(Path.GetTempPath(), "ProxyLauncher-update-ut" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(updDir);
            string updExe = Path.Combine(updDir, "ProxyLauncher-9.9.9.exe");
            File.WriteAllText(updExe, "dummy");

            string outsideFile = Path.Combine(Path.GetTempPath(), "pl_ut_keep_" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(outsideFile, "keep");

            try
            {
                AppUpdater.ScheduleTempCleanup(updExe);
                AppUpdater.ScheduleTempCleanup(outsideFile);
                Thread.Sleep(850);

                AssertTrue(!File.Exists(updExe), "Temp exe should be deleted");
                AssertTrue(!Directory.Exists(updDir), "Empty per-run update dir should be removed");
                AssertTrue(File.Exists(outsideFile), "Outside file must never be deleted");
            }
            finally
            {
                try { if (File.Exists(outsideFile)) File.Delete(outsideFile); } catch { }
                try { if (Directory.Exists(updDir)) Directory.Delete(updDir, true); } catch { }
            }
        });

        RunTest("ProxyBridgeController.AutoProcessPatterns uses narrow rules", delegate()
        {
            AppEntry agy = new AppEntry
            {
                Path = @"C:\Users\demo\AppData\Local\Programs\Antigravity\Antigravity.exe",
                Name = "Antigravity",
                ExecutableName = "Antigravity.exe",
                IsAntigravity = true
            };
            string agyPat = ProxyBridgeController.AutoProcessPatterns(agy, "custom.exe; agy.exe");
            AssertTrue(!agyPat.Contains("; *language_server*"), "Must not emit global *language_server*");
            AssertTrue(agyPat.Contains(@"*\antigravity\*language_server*"), "Should include scoped antigravity language_server");
            AssertTrue(agyPat.Contains("agy.exe"), "Should include agy.exe");
            AssertTrue(agyPat.Contains("custom.exe"), "Should include extra pattern");

            AppEntry chrome = new AppEntry
            {
                Path = @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                Name = "Google Chrome",
                ExecutableName = "chrome.exe"
            };
            string chromePat = ProxyBridgeController.AutoProcessPatterns(chrome, "");
            AssertTrue(!chromePat.Contains("*chrome*"), "Must not emit broad *chrome*");
            AssertTrue(chromePat.Contains("chrome_proxy.exe"), "Should include chrome_proxy.exe");

            AppEntry gemini = new AppEntry
            {
                Path = @"C:\Program Files\Gemini\Gemini.exe",
                Name = "Gemini",
                ExecutableName = "Gemini.exe"
            };
            string geminiPat = ProxyBridgeController.AutoProcessPatterns(gemini, "");
            AssertTrue(!geminiPat.Contains("*gemini*"), "Must not emit broad *gemini*");

            AppEntry squirrel = new AppEntry
            {
                Path = @"C:\Users\demo\AppData\Local\Discord\app-1.0.9162\Discord.exe",
                Name = "Discord",
                ExecutableName = "Discord.exe"
            };
            string sqPat = ProxyBridgeController.AutoProcessPatterns(squirrel, "");
            AssertTrue(sqPat.Contains(@"C:\Users\demo\AppData\Local\Discord\*"), "Squirrel app-* should step up to parent dir");
        });

        RunTest("ProxyBridgeController.BuildProfileJson binds DNS, BOTH direct rules, and 32-proxy cap", delegate()
        {
            ProxyConfig cfg = new ProxyConfig();
            cfg.ProxyURL = "http://127.0.0.1:7897";
            cfg.ProxyBridgeEnableDNS = false;
            cfg.ProxyBridgeProxyType = ProxyBridgeProxyType.Socks5;

            List<AppEntry> apps = new List<AppEntry>();
            for (int i = 0; i < 35; i++)
            {
                string path = @"C:\Apps\App" + i + @"\app" + i + ".exe";
                apps.Add(new AppEntry { Path = path, Name = "App" + i, ExecutableName = "app" + i + ".exe" });
                PerAppConfig pa = new PerAppConfig();
                pa.CustomProxyURL = "socks5://127.0.0.1:" + (20000 + i);
                pa.PbProtocol = ProxyBridgeProtocol.Both;
                cfg.PerAppConfigs[path] = pa;
            }

            int dropped;
            string json = ProxyBridgeController.BuildProfileJson(cfg, apps, out dropped);
            AssertEqual(4, dropped, "35 unique custom proxies -> 31 custom + 1 default = 32 max, 4 apps fall back");

            JavaScriptSerializer ser = new JavaScriptSerializer();
            Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
            AssertTrue(root != null, "Valid JSON object");

            object[] proxyConfigs = root["ProxyConfigs"] as object[];
            AssertEqual(32, proxyConfigs.Length, "ProxyConfigs capped at 32");
            Dictionary<string, object> firstProxy = proxyConfigs[0] as Dictionary<string, object>;
            AssertEqual(false, (bool)firstProxy["SendDomainToProxy"], "SendDomainToProxy must reflect ProxyBridgeEnableDNS=false");

            object[] rules = root["ProxyRules"] as object[];
            AssertEqual(37, rules.Length, "2 built-in DIRECT rules + 35 app rules");
            Dictionary<string, object> localhostRule = rules[0] as Dictionary<string, object>;
            Dictionary<string, object> lanRule = rules[1] as Dictionary<string, object>;
            AssertEqual("BOTH", (string)localhostRule["Protocol"], "Localhost rule protocol must be BOTH");
            AssertEqual("BOTH", (string)lanRule["Protocol"], "LAN rule protocol must be BOTH");
            AssertEqual("DIRECT", (string)localhostRule["Action"], "Localhost rule action must be DIRECT");
        });

        RunTest("ProxyConfig.Clone and ConfigStore Save/Load round-trip + error logging", delegate()
        {
            ProxyConfig orig = new ProxyConfig();
            orig.ProxyURL = "socks5://127.0.0.1:1080";
            orig.ProxyBridgeAppPaths.Add(@"C:\Apps\A\a.exe");
            PerAppConfig pa = new PerAppConfig();
            pa.CustomProxyURL = "http://127.0.0.1:8080";
            pa.PbProtocol = ProxyBridgeProtocol.Both;
            orig.PerAppConfigs[@"C:\Apps\A\a.exe"] = pa;

            ProxyConfig copy = orig.Clone();
            orig.ProxyBridgeAppPaths.Clear();
            pa.CustomProxyURL = "http://127.0.0.1:9999";
            orig.PerAppConfigs.Clear();

            AssertEqual(1, copy.ProxyBridgeAppPaths.Count, "Clone isolates ProxyBridgeAppPaths");
            AssertEqual("http://127.0.0.1:8080", copy.PerAppConfigs[@"C:\Apps\A\a.exe"].CustomProxyURL, "Clone deep-copies PerAppConfigs");

            string tmpDir = Path.Combine(Path.GetTempPath(), "pl_cfg_ut_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                ConfigStore store = new ConfigStore(tmpDir);
                AssertTrue(store.Save(copy), "ConfigStore.Save succeeds");
                AssertEqual("", store.LastError, "LastError cleared on success");
                ProxyConfig loaded = store.Load();
                AssertEqual("socks5://127.0.0.1:1080", loaded.ProxyURL, "Loaded ProxyURL matches");
                AssertEqual("http://127.0.0.1:8080", loaded.PerAppConfigs[@"C:\Apps\A\a.exe"].CustomProxyURL, "Loaded PerAppConfig matches");

                // Corrupt JSON triggers error log instead of silently dropping diagnostic info
                File.WriteAllText(store.ConfigPath, "{not-valid-json");
                ProxyConfig fallback = store.Load();
                AssertTrue(fallback != null, "Corrupt config returns default ProxyConfig");
                AssertTrue(!string.IsNullOrEmpty(store.LastError), "Corrupt config populates LastError");
                AssertTrue(File.Exists(store.ErrorLogPath), "Corrupt config writes error.log");
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }
        });

        RunTest("TunDetector distinguishes proxy TUN from WARP/WireGuard/OpenVPN/split-tunnel", delegate()
        {
            // 1. Clash/Mihomo Meta Tunnel (198.18.0.1) -> detected
            List<TunDetector.InterfaceSnapshot> clashNics = new List<TunDetector.InterfaceSnapshot>
            {
                MakeNic(52, "Meta", "Meta Tunnel", new byte[] { 198, 18, 0, 1 })
            };
            AssertEqual("Meta", TunDetector.DetectFromSnapshot(clashNics, new List<Win32Interop.Ipv4RouteEntry>()), "Detect Clash Meta Tunnel 198.18.0.1");

            // 2. sing-box on generic Wintun (172.19.0.1) -> detected
            List<TunDetector.InterfaceSnapshot> sbNics = new List<TunDetector.InterfaceSnapshot>
            {
                MakeNic(33, "MyTunnel", "Wintun Userspace Tunnel", new byte[] { 172, 19, 0, 1 })
            };
            AssertEqual("MyTunnel", TunDetector.DetectFromSnapshot(sbNics, new List<Win32Interop.Ipv4RouteEntry>()), "Detect sing-box 172.19.0.1 on Wintun");

            // 3. Cloudflare WARP / WireGuard / OpenVPN / Tailscale CGNAT -> NOT detected
            List<TunDetector.InterfaceSnapshot> vpnNics = new List<TunDetector.InterfaceSnapshot>
            {
                MakeNic(10, "CloudflareWARP", "Wintun Userspace Tunnel", new byte[] { 172, 16, 0, 2 }),
                MakeNic(11, "wg0", "WireGuard Tunnel", new byte[] { 10, 8, 0, 2 }),
                MakeNic(12, "OpenVPN Wintun", "Wintun Userspace Tunnel", new byte[] { 10, 9, 0, 2 }),
                MakeNic(13, "utun5", "Wintun Userspace Tunnel", new byte[] { 100, 64, 1, 5 })
            };
            AssertEqual((string)null, TunDetector.DetectFromSnapshot(vpnNics, new List<Win32Interop.Ipv4RouteEntry>()), "Exclude WARP, WireGuard, OpenVPN, and CGNAT 100.64/10");

            // 4. Generic Wintun split-tunnel (custom IP 10.255.0.1, higher metric than Ethernet) -> NOT detected
            List<TunDetector.InterfaceSnapshot> customNics = new List<TunDetector.InterfaceSnapshot>
            {
                MakeNic(22, "Ethernet", "Realtek PCIe GbE", new byte[] { 192, 168, 1, 10 }),
                MakeNic(40, "CorpTunnel", "Wintun Userspace Tunnel", new byte[] { 10, 255, 0, 2 })
            };
            List<Win32Interop.Ipv4RouteEntry> splitRoutes = new List<Win32Interop.Ipv4RouteEntry>
            {
                new Win32Interop.Ipv4RouteEntry { Dest = 0u, Mask = 0u, IfIndex = 22u, Metric = 25u },
                new Win32Interop.Ipv4RouteEntry { Dest = 0u, Mask = 0u, IfIndex = 40u, Metric = 50u }
            };
            AssertEqual((string)null, TunDetector.DetectFromSnapshot(customNics, splitRoutes), "Split-tunnel Wintun with higher default metric must not trigger");

            // 5. Generic Wintun hijacking default route (metric 0 vs Ethernet 25) -> detected
            List<Win32Interop.Ipv4RouteEntry> hijackDefaultRoutes = new List<Win32Interop.Ipv4RouteEntry>
            {
                new Win32Interop.Ipv4RouteEntry { Dest = 0u, Mask = 0u, IfIndex = 22u, Metric = 25u },
                new Win32Interop.Ipv4RouteEntry { Dest = 0u, Mask = 0u, IfIndex = 40u, Metric = 0u }
            };
            AssertEqual("CorpTunnel", TunDetector.DetectFromSnapshot(customNics, hijackDefaultRoutes), "Wintun owning lowest-metric 0.0.0.0/0 must trigger");

            // 6. Generic Wintun hijacking split /1 routes (0.0.0.0/1 + 128.0.0.0/1) -> detected
            List<Win32Interop.Ipv4RouteEntry> hijackHalfRoutes = new List<Win32Interop.Ipv4RouteEntry>
            {
                new Win32Interop.Ipv4RouteEntry { Dest = 0u, Mask = 0u, IfIndex = 22u, Metric = 25u },
                new Win32Interop.Ipv4RouteEntry { Dest = 0u, Mask = 0x00000080u, IfIndex = 40u, Metric = 5u },
                new Win32Interop.Ipv4RouteEntry { Dest = 0x00000080u, Mask = 0x00000080u, IfIndex = 40u, Metric = 5u }
            };
            AssertEqual("CorpTunnel", TunDetector.DetectFromSnapshot(customNics, hijackHalfRoutes), "Wintun owning 0.0.0.0/1 + 128.0.0.0/1 must trigger");
        });

        RunTest("PerAppConfig auto/ignored patterns and AutoDiscoverCompanions round-trip & isolation", delegate()
        {
            ProxyConfig cfg = new ProxyConfig();
            AssertTrue(cfg.AutoDiscoverCompanions, "AutoDiscoverCompanions defaults to true");
            cfg.AutoDiscoverCompanions = false;

            PerAppConfig autoOnly = new PerAppConfig();
            autoOnly.PbAutoPatterns.Add("opencode-cli.exe");
            autoOnly.PbAutoPatterns.Add(@"*\.codex\*");
            AssertTrue(autoOnly.IsCustomized, "Non-empty PbAutoPatterns marks IsCustomized");

            PerAppConfig ignoredOnly = new PerAppConfig();
            ignoredOnly.PbIgnoredPatterns.Add("opencode-pty.exe");
            AssertTrue(ignoredOnly.IsCustomized, "Non-empty PbIgnoredPatterns marks IsCustomized");

            cfg.PerAppConfigs[@"C:\Apps\OpenCode\opencode-desktop.exe"] = autoOnly;
            cfg.PerAppConfigs[@"C:\Apps\Other\other.exe"] = ignoredOnly;

            ProxyConfig cloned = cfg.Clone();
            AssertEqual(false, cloned.AutoDiscoverCompanions, "Clone preserves AutoDiscoverCompanions");
            autoOnly.PbAutoPatterns.Clear();
            ignoredOnly.PbIgnoredPatterns.Clear();

            AssertEqual(2, cloned.PerAppConfigs[@"C:\Apps\OpenCode\opencode-desktop.exe"].PbAutoPatterns.Count, "Clone deep-copies PbAutoPatterns");
            AssertEqual(1, cloned.PerAppConfigs[@"C:\Apps\Other\other.exe"].PbIgnoredPatterns.Count, "Clone deep-copies PbIgnoredPatterns");

            string tmpDir = Path.Combine(Path.GetTempPath(), "pl_auto_ut_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                ConfigStore store = new ConfigStore(tmpDir);
                AssertTrue(store.Save(cloned), "ConfigStore.Save succeeds with new fields");
                ProxyConfig loaded = store.Load();
                AssertEqual(false, loaded.AutoDiscoverCompanions, "Loaded AutoDiscoverCompanions matches");
                List<string> loadedAuto = loaded.PerAppConfigs[@"C:\Apps\OpenCode\opencode-desktop.exe"].PbAutoPatterns;
                AssertEqual(2, loadedAuto.Count, "Loaded PbAutoPatterns count");
                AssertEqual("opencode-cli.exe", loadedAuto[0], "Bare filename preserved without path mangling");
                AssertEqual(@"*\.codex\*", loadedAuto[1], "Wildcard pattern preserved without path mangling");
                List<string> loadedIgnored = loaded.PerAppConfigs[@"C:\Apps\Other\other.exe"].PbIgnoredPatterns;
                AssertEqual(1, loadedIgnored.Count, "Loaded PbIgnoredPatterns count");
                AssertEqual("opencode-pty.exe", loadedIgnored[0], "Ignored pattern preserved");
            }
            finally
            {
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }
        });

        RunTest("AutoProcessPatterns OpenCode/Codex rules, ignore filtering, extra priority, and 20KB guardrail", delegate()
        {
            AppEntry opencode = new AppEntry
            {
                Path = @"C:\Apps\ai.opencode.desktop\opencode-desktop.exe",
                Name = "OpenCode",
                ExecutableName = "opencode-desktop.exe"
            };
            PerAppConfig ocCfg = new PerAppConfig();
            ocCfg.PbAutoPatterns.Add("opencode-sidecar.exe");
            ocCfg.PbIgnoredPatterns.Add("opencode-pty.exe");
            ocCfg.PbExtraPatterns = "opencode-pty.exe; manual-override.exe"; // extra ignores ignore-list

            bool truncated;
            string ocPat = ProxyBridgeController.AutoProcessPatterns(opencode, ocCfg, out truncated);
            AssertTrue(!truncated, "Normal rule must not truncate");
            AssertTrue(ocPat.Contains("opencode-cli.exe"), "OpenCode should include opencode-cli.exe");
            AssertTrue(ocPat.Contains("opencode-browser-engine.exe"), "OpenCode should include opencode-browser-engine.exe");
            AssertTrue(ocPat.Contains("opencode-sidecar.exe"), "OpenCode should include auto-learned pattern");
            AssertTrue(!ocPat.Contains("*opencode*"), "OpenCode must not emit broad *opencode* that bypasses ignore list");
            AssertTrue(ocPat.Contains("manual-override.exe"), "User extra pattern included");
            AssertTrue(ocPat.Contains("opencode-pty.exe"), "User explicit extra pattern overrides ignore list");

            // Without extra override, ignore list filters family rule cleanly
            PerAppConfig ocIgnored = new PerAppConfig();
            ocIgnored.PbIgnoredPatterns.Add("opencode-cli.exe");
            string ocIgnoredPat = ProxyBridgeController.AutoProcessPatterns(opencode, ocIgnored);
            AssertTrue(!ocIgnoredPat.Contains("opencode-cli.exe"), "Ignored family pattern must be excluded");

            // OpenAI Codex MSIX rules
            AppEntry codex = new AppEntry
            {
                Path = @"C:\Program Files\WindowsApps\OpenAI.Codex_26.1.0.0_x64__abc\app\ChatGPT.exe",
                Name = "Codex",
                ExecutableName = "ChatGPT.exe",
                PackageName = "OpenAI.Codex"
            };
            string codexPat = ProxyBridgeController.AutoProcessPatterns(codex, new PerAppConfig());
            AssertTrue(codexPat.Contains(@"*\WindowsApps\OpenAI.Codex_*\*"), "Codex MSIX wildcard");
            AssertTrue(codexPat.Contains(@"*\.codex\*"), "Codex external .codex wildcard");
            AssertTrue(codexPat.Contains("codex.exe"), "Codex CLI rule");
            AssertTrue(codexPat.Contains("codex-*.exe"), "Codex helper wildcard");

            // 20KB guardrail preserves user PbExtraPatterns over massive low-priority auto list
            PerAppConfig hugeCfg = new PerAppConfig();
            hugeCfg.PbExtraPatterns = "priority-user.exe";
            for (int i = 0; i < 600; i++)
            {
                hugeCfg.PbAutoPatterns.Add("very-long-auto-companion-process-name-" + i.ToString("D4") + "-abcdefghij.exe");
            }
            bool hitCap;
            string cappedPat = ProxyBridgeController.AutoProcessPatterns(opencode, hugeCfg, out hitCap);
            AssertTrue(hitCap, "Oversized rule list must set truncated=true");
            AssertTrue(System.Text.Encoding.UTF8.GetByteCount(cappedPat) <= 20000, "UTF-8 byte length must stay <= 20000");
            AssertTrue(cappedPat.Contains("priority-user.exe"), "User extra pattern must survive truncation");
        });

        RunTest("CompanionDiscovery static scan filters Chromium boilerplate and generic names", delegate()
        {
            string tmpAppDir = Path.Combine(Path.GetTempPath(), "pl_scan_ut_" + Guid.NewGuid().ToString("N").Substring(0, 8), "ai.opencode.desktop");
            Directory.CreateDirectory(Path.Combine(tmpAppDir, "resources", "bin"));
            try
            {
                string mainExe = Path.Combine(tmpAppDir, "opencode-desktop.exe");
                File.WriteAllText(mainExe, "");
                File.WriteAllText(Path.Combine(tmpAppDir, "opencode-cli.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "chrome_proxy.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "elevation_service.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "Uninstall OpenCode.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "resources", "bin", "language_server.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "resources", "bin", "extension-host.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "resources", "bin", "rg.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "resources", "bin", "ffmpeg.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "resources", "bin", "node.exe"), "");
                File.WriteAllText(Path.Combine(tmpAppDir, "resources", "bin", "unrelated.exe"), "");

                AppEntry entry = new AppEntry
                {
                    Path = mainExe,
                    Name = "OpenCode",
                    ExecutableName = "opencode-desktop.exe"
                };

                List<string> bundled = CompanionDiscovery.ScanBundledCompanionExeNames(entry);
                AssertEqual(1, bundled.Count, "Should extract only opencode-cli.exe");
                AssertEqual("opencode-cli.exe", bundled[0], "Extracted bundled companion name");
            }
            finally
            {
                string root = Path.GetDirectoryName(tmpAppDir);
                try { if (!string.IsNullOrEmpty(root) && Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        });

        RunTest("CompanionDiscovery.GeneralizeCompanionPattern handles specific, versioned, generic, and temp paths", delegate()
        {
            AssertEqual(
                "opencode-cli.exe",
                CompanionDiscovery.GeneralizeCompanionPattern(@"C:\Users\demo\AppData\Roaming\rune-opencode.stable\cli\2.7.0-x64-c03b5d19a6ea\opencode-cli.exe", "opencode-cli.exe"),
                "Specific companion name generalizes to bare filename");

            AssertEqual(
                "codex-runner-*.exe",
                CompanionDiscovery.GeneralizeCompanionPattern(@"C:\Users\demo\.codex\bin\codex-runner-0.6.1.exe", "codex-runner-0.6.1.exe"),
                "Version-suffixed filename generalizes version suffix");

            string userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string extHostPath = Path.Combine(userHome, @".codex\plugins\cache\openai-bundled\chrome\26.1120.50957\extension-host\windows\x64\extension-host.exe");
            string extHostPat = CompanionDiscovery.GeneralizeCompanionPattern(extHostPath, "extension-host.exe");
            string expectedExtHostPat = Path.Combine(userHome, @".codex\plugins\cache\openai-bundled\chrome\*\extension-host\windows\x64\extension-host.exe");
            AssertEqual(expectedExtHostPat, extHostPat, "Generic extension-host generalizes version segment with anchor");

            // Underscore variant extension_host.exe also treated as generic
            string extUnderPat = CompanionDiscovery.GeneralizeCompanionPattern(
                Path.Combine(userHome, @".codex\0.6.1-5c2be84c8d57ec65\extension_host.exe"),
                "extension_host.exe");
            AssertTrue(extUnderPat != null && extUnderPat.Contains(@"\*\extension_host.exe") && extUnderPat.Contains(@"\.codex\"), "Underscore generic variant uses path rule");

            // Temp root generic worker must be rejected (null)
            string tempWorker = Path.Combine(Path.GetTempPath(), "worker.exe");
            AssertEqual((string)null, CompanionDiscovery.GeneralizeCompanionPattern(tempWorker, "worker.exe"), "Generic binary in %TEMP% must be skipped");

            // Generic binary with no dedicated anchor under %LOCALAPPDATA%\2.0.0\helper.exe must be rejected
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string noAnchor = Path.Combine(localApp, "2.0.0", "helper.exe");
            AssertEqual((string)null, CompanionDiscovery.GeneralizeCompanionPattern(noAnchor, "helper.exe"), "Generic path without dedicated anchor must be skipped");
        });

        RunTest("CompanionDiscovery.MatchesRulePattern mirrors ProxyBridge path vs filename semantics", delegate()
        {
            AssertTrue(CompanionDiscovery.MatchesRulePattern("opencode-cli.exe", @"C:\a\b\opencode-cli.exe", "opencode-cli.exe"), "Exact filename match");
            AssertTrue(CompanionDiscovery.MatchesRulePattern("*opencode*", @"C:\a\opencode-cli.exe", "opencode-cli.exe"), "Wildcard filename match");
            AssertTrue(!CompanionDiscovery.MatchesRulePattern("*opencode*", @"C:\Users\u\.cache\opencode\python.exe", "python.exe"), "Filename pattern must not match directory name");
            AssertTrue(CompanionDiscovery.MatchesRulePattern(@"*\.codex\*", @"C:\Users\u\.codex\plugins\extension-host.exe", "extension-host.exe"), "Path pattern matches full path");
            AssertTrue(CompanionDiscovery.MatchesRulePattern("*/.codex/*", @"C:\Users\u\.codex\bin\codex.exe", "codex.exe"), "Forward slashes normalized on Windows");
        });

        RunTest("Win32Interop snapshots and quote-aware Authenticode DN parser", delegate()
        {
            int selfPid = System.Diagnostics.Process.GetCurrentProcess().Id;
            List<Win32Interop.ProcessTreeEntry> tree = Win32Interop.SnapshotProcessTree();
            AssertTrue(tree.Count > 5, "Process snapshot must return active OS processes");
            bool foundSelf = false;
            for (int i = 0; i < tree.Count; i++)
            {
                if (tree[i].Pid == selfPid) { foundSelf = true; break; }
            }
            AssertTrue(foundSelf, "Process snapshot must include current process");
            AssertTrue(Win32Interop.GetProcessCreationTimeUtcTicks(selfPid) > 0, "Creation time ticks > 0 for current process");

            Win32Interop.LoopbackTcpSnapshot tcpSnap = Win32Interop.SnapshotLoopbackTcpConnections();
            AssertTrue(tcpSnap != null && tcpSnap.ListenersByPort != null && tcpSnap.Pairs != null, "Loopback TCP snapshot succeeds");

            // Quote-aware DN parsing with commas inside O=
            MethodInfo parseQuoted = typeof(Win32Interop).GetMethod("ParseOrgFromQuotedDn", BindingFlags.NonPublic | BindingFlags.Static);
            AssertTrue(parseQuoted != null, "ParseOrgFromQuotedDn method exists");
            AssertEqual(
                "Anomaly Innovations, Inc https://anoma.ly/",
                (string)parseQuoted.Invoke(null, new object[] { "CN=\"Anomaly Innovations, Inc https://anoma.ly/\", O=\"Anomaly Innovations, Inc https://anoma.ly/\", L=Dover, C=US" }),
                "Quoted DN with embedded comma");
            AssertEqual(
                "OpenAI OpCo, LLC",
                (string)parseQuoted.Invoke(null, new object[] { "CN=\"OpenAI OpCo, LLC\", O=\"OpenAI OpCo, LLC\", L=San Francisco, C=US" }),
                "OpenAI quoted DN with comma");
            AssertEqual(
                "Anthropic, PBC",
                (string)parseQuoted.Invoke(null, new object[] { "CN=\"Anthropic, PBC\", O=\"Anthropic, PBC\", L=San Francisco, C=US" }),
                "Anthropic quoted DN with comma");
        });

        RunTest("ProxyBridgeUpdater version parsing, URL trust, manifest/GitHub parsing, and guardrails", delegate()
        {
            // Underscore-suffixed ProxyBridge tags & version validation
            string norm;
            AssertTrue(AppUpdater.TryParseValidVersion("v4.4.1_Windows", out norm), "Parse v4.4.1_Windows");
            AssertEqual("4.4.1", norm, "Underscore suffix must not corrupt patch digit");
            AssertTrue(AppUpdater.TryParseValidVersion("v4.1.2_MacOS", out norm), "Parse v4.1.2_MacOS");
            AssertEqual("4.1.2", norm, "Mixed-case underscore tag parsed");
            AssertTrue(AppUpdater.TryParseValidVersion("4.3.0.0", out norm), "Parse 4-part PE FileVersion");
            AssertEqual("4.3.0", norm, "4-part FileVersion normalized to triplet");
            AssertTrue(!AppUpdater.TryParseValidVersion("", out norm), "Empty string rejected");
            AssertTrue(!AppUpdater.TryParseValidVersion("0.0.0", out norm), "All-zero version rejected");
            AssertTrue(!AppUpdater.TryParseValidVersion("unknown", out norm), "Garbage string rejected");

            // Minimum compatible version check
            AssertTrue(ProxyBridgeUpdater.IsVersionTooOld("3.9.9"), "3.9.9 < 4.0.0 is too old");
            AssertTrue(!ProxyBridgeUpdater.IsVersionTooOld("4.0.0"), "4.0.0 is supported");
            AssertTrue(!ProxyBridgeUpdater.IsVersionTooOld("4.3.0"), "4.3.0 is supported");
            AssertTrue(!ProxyBridgeUpdater.IsVersionTooOld(""), "Unknown version must not false-alarm");
            AssertTrue(!ProxyBridgeUpdater.IsVersionTooOld("bad"), "Unparseable version must not false-alarm");

            // URL trust & sanitization
            AssertTrue(ProxyBridgeUpdater.IsTrustedManifestUrl("https://download.interceptsuite.com/proxybridge.json"), "Allow official manifest");
            AssertTrue(!ProxyBridgeUpdater.IsTrustedManifestUrl("http://download.interceptsuite.com/proxybridge.json"), "Reject HTTP manifest");
            AssertTrue(!ProxyBridgeUpdater.IsTrustedManifestUrl("https://download.interceptsuite.com.evil.com/proxybridge.json"), "Reject spoofed manifest host");

            AssertTrue(ProxyBridgeUpdater.IsTrustedReleaseUrl("https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.1_Windows"), "Allow official ProxyBridge release URL");
            AssertTrue(!ProxyBridgeUpdater.IsTrustedReleaseUrl("https://github.com/OtherUser/ProxyBridge/releases"), "Reject other GitHub repo");
            AssertTrue(!ProxyBridgeUpdater.IsTrustedReleaseUrl("https://evil.example.com/InterceptSuite/ProxyBridge/releases"), "Reject non-GitHub host");
            AssertEqual(
                ProxyBridgeUpdater.ReleasesPageUrl,
                ProxyBridgeUpdater.SanitizeReleaseUrl("https://evil.example.com/phish"),
                "Untrusted release URL falls back to official releases page");

            // Manifest JSON parsing
            string manifestJson =
                "{\"windows\":{\"version\":\"4.4.1\",\"release_date\":\"2027-01-01\"," +
                "\"download\":\"https://github.com/InterceptSuite/ProxyBridge/releases/download/v4.4.1_Windows/ProxyBridge-Setup-4.4.1.exe\"," +
                "\"release_notes\":\"https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.1_Windows\"}," +
                "\"macos\":{\"version\":\"4.4.0\",\"release_notes\":\"https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.0_Macos\"}}";
            ProxyBridgeReleaseInfo parsedManifest;
            AssertTrue(ProxyBridgeUpdater.ParseManifestJson(manifestJson, out parsedManifest), "Parse official manifest JSON");
            AssertEqual("4.4.1", parsedManifest.Version, "Windows manifest version");
            AssertEqual("https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.1_Windows", parsedManifest.HtmlUrl, "Windows manifest release_notes");

            // Manifest with spoofed release_notes gets sanitized
            string spoofedManifest = "{\"windows\":{\"version\":\"4.4.1\",\"release_notes\":\"https://evil.com/bad\"}}";
            ProxyBridgeReleaseInfo sanitizedManifest;
            AssertTrue(ProxyBridgeUpdater.ParseManifestJson(spoofedManifest, out sanitizedManifest), "Parse manifest with untrusted URL");
            AssertEqual(ProxyBridgeUpdater.ReleasesPageUrl, sanitizedManifest.HtmlUrl, "Spoofed release_notes must sanitize to official releases page");

            // GitHub Releases fallback JSON parsing (multi-platform tags, drafts, prereleases, highest version selection)
            string ghJson = "[" +
                "{\"tag_name\":\"v1.0.0_iOS\",\"draft\":false,\"prerelease\":false,\"html_url\":\"https://github.com/InterceptSuite/ProxyBridge/releases/tag/v1.0.0_iOS\",\"assets\":[{\"name\":\"ProxyBridge.ipa\"}]}," +
                "{\"tag_name\":\"v4.9.0_Windows\",\"draft\":false,\"prerelease\":true,\"html_url\":\"https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.9.0_Windows\",\"assets\":[{\"name\":\"ProxyBridge-Setup-4.9.0.exe\"}]}," +
                "{\"tag_name\":\"v4.3.0_Windows\",\"draft\":false,\"prerelease\":false,\"html_url\":\"https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.3.0_Windows\",\"assets\":[{\"name\":\"ProxyBridge-Setup-4.3.0.exe\"}]}," +
                "{\"tag_name\":\"v4.4.1_Windows\",\"draft\":false,\"prerelease\":false,\"html_url\":\"https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.1_Windows\",\"assets\":[{\"name\":\"ProxyBridge-Setup-4.4.1.exe\"}]}," +
                "{\"tag_name\":\"v4.4.0_Macos\",\"draft\":false,\"prerelease\":false,\"html_url\":\"https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.0_Macos\",\"assets\":[{\"name\":\"ProxyBridge.pkg\"}]}" +
                "]";
            ProxyBridgeReleaseInfo parsedGh;
            AssertTrue(ProxyBridgeUpdater.ParseGitHubReleasesJson(ghJson, out parsedGh), "Parse GitHub multi-platform releases");
            AssertEqual("4.4.1", parsedGh.Version, "Should pick highest stable Windows release and ignore iOS/macOS/prerelease");
            AssertEqual("https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.1_Windows", parsedGh.HtmlUrl, "GitHub fallback html_url");

            // Evaluation & major-version guardrail
            ProxyBridgeCheckResult avail = ProxyBridgeUpdater.EvaluateRelease("4.3.0", parsedManifest);
            AssertEqual(ProxyBridgeCheckStatus.Available, avail.Status, "4.3.0 -> 4.4.1 is Available");
            AssertEqual("4.4.1", avail.Release.Version, "Available version is 4.4.1");

            ProxyBridgeCheckResult upToDate = ProxyBridgeUpdater.EvaluateRelease("4.4.1", parsedManifest);
            AssertEqual(ProxyBridgeCheckStatus.UpToDate, upToDate.Status, "4.4.1 vs 4.4.1 is UpToDate");

            ProxyBridgeCheckResult newerLocal = ProxyBridgeUpdater.EvaluateRelease("4.5.0", parsedManifest);
            AssertEqual(ProxyBridgeCheckStatus.UpToDate, newerLocal.Status, "4.5.0 vs 4.4.1 is UpToDate");

            ProxyBridgeReleaseInfo v5 = new ProxyBridgeReleaseInfo { Version = "5.0.0", TagName = "v5.0.0_Windows", HtmlUrl = "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v5.0.0_Windows" };
            ProxyBridgeCheckResult majorNotice = ProxyBridgeUpdater.EvaluateRelease("4.4.1", v5);
            AssertEqual(ProxyBridgeCheckStatus.MajorVersionNotice, majorNotice.Status, "4.4.1 -> 5.0.0 triggers MajorVersionNotice");

            ProxyBridgeCheckResult majorAlreadyInstalled = ProxyBridgeUpdater.EvaluateRelease("5.0.0", v5);
            AssertEqual(ProxyBridgeCheckStatus.UpToDate, majorAlreadyInstalled.Status, "5.0.0 vs 5.0.0 is UpToDate");

            ProxyBridgeCheckResult unknownLocal = ProxyBridgeUpdater.EvaluateRelease("", parsedManifest);
            AssertEqual(ProxyBridgeCheckStatus.Available, unknownLocal.Status, "Unknown local version reports latest stable release");

            // Config round-trip for LastProxyBridgeUpdateCheckAt
            string tmpCfgDir = Path.Combine(Path.GetTempPath(), "pl_pbupd_cfg_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                ConfigStore store = new ConfigStore(tmpCfgDir);
                ProxyConfig cfg = new ProxyConfig();
                cfg.LastProxyBridgeUpdateCheckAt = 1798800000.0;
                AssertTrue(store.Save(cfg), "Save config with LastProxyBridgeUpdateCheckAt");
                ProxyConfig loaded = store.Load();
                AssertEqual(1798800000.0, loaded.LastProxyBridgeUpdateCheckAt, "Round-trip LastProxyBridgeUpdateCheckAt");
                AssertEqual(1798800000.0, loaded.Clone().LastProxyBridgeUpdateCheckAt, "Clone preserves LastProxyBridgeUpdateCheckAt");
            }
            finally
            {
                try { if (Directory.Exists(tmpCfgDir)) Directory.Delete(tmpCfgDir, true); } catch { }
            }
        });

        Console.WriteLine(string.Format("==> Windows tests finished: {0} passed, {1} failed", _passed, _failed));
        return _failed == 0 ? 0 : 1;
    }

    private static TunDetector.InterfaceSnapshot MakeNic(int ifIdx, string name, string desc, byte[] ipv4)
    {
        TunDetector.InterfaceSnapshot snap = new TunDetector.InterfaceSnapshot();
        snap.InterfaceIndex = ifIdx;
        snap.Name = name;
        snap.Description = desc;
        snap.Ipv4Addresses = new List<byte[]>();
        if (ipv4 != null) snap.Ipv4Addresses.Add(ipv4);
        return snap;
    }
}
