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
