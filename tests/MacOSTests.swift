import Foundation

private struct AssertionFailure: Error, CustomStringConvertible {
    let description: String
}

@MainActor
@main
struct MacOSTestRunner {
    private static var passed = 0
    private static var failed = 0

    private static func runTest(_ name: String, _ body: () throws -> Void) {
        do {
            try body()
            passed += 1
            print("  [PASS] \(name)")
        } catch {
            failed += 1
            fputs("  [FAIL] \(name): \(error)\n", stderr)
        }
    }

    private static func assertTrue(_ cond: Bool, _ msg: String) throws {
        if !cond {
            throw AssertionFailure(description: msg)
        }
    }

    private static func assertEqual<T: Equatable>(_ expected: T, _ actual: T, _ msg: String) throws {
        if expected != actual {
            throw AssertionFailure(description: "\(msg) (expected=\(expected), actual=\(actual))")
        }
    }

    static func main() {
        print("==> Running ProxyLauncher macOS core unit tests...")

        runTest("ProxyURLParser.normalize and parseHostPort default ports") {
            try assertEqual("", ProxyURLParser.normalize("   "), "Whitespace normalizes to empty")
            try assertEqual("http://127.0.0.1:7897", ProxyURLParser.normalize("127.0.0.1:7897"), "Bare host:port gets http://")

            let p1 = ProxyURLParser.parseHostPort("127.0.0.1:7897")
            try assertEqual("127.0.0.1", p1?.host ?? "", "Host mismatch")
            try assertEqual(7897, p1?.port ?? 0, "Port mismatch")

            let pHttps = ProxyURLParser.parseHostPort("HTTPS://proxy.example.com")
            try assertEqual(443, pHttps?.port ?? 0, "HTTPS default port should be 443 (case-insensitive)")

            let pSocks5 = ProxyURLParser.parseHostPort("socks5://127.0.0.1")
            try assertEqual(1080, pSocks5?.port ?? 0, "socks5 default port should be 1080")

            let pSocks5h = ProxyURLParser.parseHostPort("socks5h://127.0.0.1")
            try assertEqual(1080, pSocks5h?.port ?? 0, "socks5h default port should be 1080")

            let pHttp = ProxyURLParser.parseHostPort("http://proxy.local")
            try assertEqual(80, pHttp?.port ?? 0, "http default port should be 80")

            try assertTrue(ProxyURLParser.parseHostPort("") == nil, "Empty string must fail")
            try assertTrue(ProxyURLParser.parseHostPort("http://127.0.0.1:99999") == nil, "Port > 65535 must fail")
        }

        runTest("ProxyURLParser auxiliary parsers") {
            try assertEqual(
                "localhost;127.0.0.1;[::1];*.local",
                ProxyURLParser.chromiumBypassList(from: "localhost, 127.0.0.1, ::1, *.local"),
                "Chromium bypass list"
            )
            let env = ProxyURLParser.parseExtraEnv("# comment\nFOO = bar\nBAZ=1=2\nBAD")
            try assertEqual(2, env.count, "ExtraEnv count")
            try assertEqual("FOO", env[0].0, "Env[0] key")
            try assertEqual("bar", env[0].1, "Env[0] value")
            try assertEqual("1=2", env[1].1, "Env[1] value")

            let args = ProxyURLParser.parseExtraArgs("--flag \"hello world\" 'single arg'")
            try assertEqual(["--flag", "hello world", "single arg"], args, "ExtraArgs parsing")
        }

        runTest("AppUpdater version normalization, comparison, checksum, URL trust, and proxy dict") {
            try assertEqual("1.2.3", AppUpdater.normalizeVersion("v1.2.3"), "Strip v")
            try assertEqual("1.2.3", AppUpdater.normalizeVersion("V1.2.3-rc.1+42"), "Strip V, prerelease, build")
            try assertEqual(-1, AppUpdater.compareVersions("1.2.0", "1.2.1"), "1.2.0 < 1.2.1")
            try assertEqual(1, AppUpdater.compareVersions("1.10.0", "1.2.9"), "1.10.0 > 1.2.9")
            try assertEqual(0, AppUpdater.compareVersions("v1.2.0", "1.2.0-beta"), "Equal normalized")

            let shaA = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
            let shaB = "ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef0123456789"
            let checksums = """
            \(shaA)  ProxyLauncher-1.2.0-macos-universal.zip
            \(shaB) *dist/ProxyLauncher-1.2.0-windows-x64.exe
            """
            try assertEqual(shaA, AppUpdater.parseExpectedSHA256(checksumsText: checksums, targetAssetName: "ProxyLauncher-1.2.0-macos-universal.zip"), "Parse standard checksum")
            try assertEqual(shaB.lowercased(), AppUpdater.parseExpectedSHA256(checksumsText: checksums, targetAssetName: "proxylauncher-1.2.0-windows-x64.exe"), "Parse asterisk path checksum")
            try assertTrue(AppUpdater.parseExpectedSHA256(checksumsText: checksums, targetAssetName: "missing.zip") == nil, "Missing asset returns nil")

            try assertTrue(AppUpdater.isTrustedGitHubURL("https://api.github.com/repos/hbhszy/ProxyLauncher/releases/latest"), "Allow api.github.com")
            try assertTrue(AppUpdater.isTrustedGitHubURL("https://objects.githubusercontent.com/asset"), "Allow objects.githubusercontent.com")
            try assertTrue(!AppUpdater.isTrustedGitHubURL("http://github.com/hbhszy/ProxyLauncher"), "Reject HTTP downgrade")
            try assertTrue(!AppUpdater.isTrustedGitHubURL("https://github.com.evil.com/x"), "Reject spoofed host")

            let socksDict = AppUpdater.makeProxyDictionary(rawProxyURL: "socks5://127.0.0.1")
            try assertEqual(1, socksDict?["SOCKSEnable"] as? Int, "SOCKS proxy enabled")
            try assertEqual(1080, socksDict?["SOCKSPort"] as? Int, "SOCKS default port 1080")

            let httpDict = AppUpdater.makeProxyDictionary(rawProxyURL: "http://127.0.0.1:7897")
            try assertEqual(1, httpDict?["HTTPEnable"] as? Int, "HTTP proxy enabled")
            try assertEqual(7897, httpDict?["HTTPPort"] as? Int, "HTTP port 7897")
        }

        runTest("ProxyBridgeController.autoProcessPatterns uses narrow bundle and process rules") {
            let chrome = AppEntry(
                id: "/Applications/Google Chrome.app",
                path: "/Applications/Google Chrome.app",
                name: "Google Chrome",
                bundleId: "com.google.Chrome",
                executableName: "Google Chrome",
                isChromiumBased: true,
                isAntigravity: false,
                isCustomAdded: false,
                isPinned: false,
                isRunning: false,
                isProxiedByUs: false,
                isProxyBridgeSelected: true
            )
            let chromePat = ProxyBridgeController.autoProcessPatterns(for: chrome)
            try assertTrue(chromePat.contains("com.google.Chrome.*"), "Bundle wildcard must enforce dot boundary")
            try assertTrue(!chromePat.contains("com.google.Chrome*"), "Must not emit boundaryless bundleId*")
            try assertTrue(!chromePat.contains("*chrome*"), "Must not emit broad *chrome*")

            let agy = AppEntry(
                id: "/Applications/Antigravity.app",
                path: "/Applications/Antigravity.app",
                name: "Antigravity",
                bundleId: "com.google.antigravity",
                executableName: "Antigravity",
                isChromiumBased: true,
                isAntigravity: true,
                isCustomAdded: false,
                isPinned: false,
                isRunning: false,
                isProxiedByUs: false,
                isProxyBridgeSelected: true
            )
            let agyPat = ProxyBridgeController.autoProcessPatterns(for: agy)
            try assertTrue(agyPat.contains("*/antigravity/*language_server*"), "Should use scoped antigravity language_server")
            try assertTrue(agyPat.contains("agy"), "Should include agy")
        }

        runTest("ProxyBridgeController.buildProfileData binds sendDomain, dnsEnabled, and BOTH direct rules") {
            let appPath = "/Applications/Demo.app"
            let entry = AppEntry(
                id: appPath,
                path: appPath,
                name: "Demo",
                bundleId: "com.example.demo",
                executableName: "Demo",
                isChromiumBased: false,
                isAntigravity: false,
                isCustomAdded: false,
                isPinned: false,
                isRunning: false,
                isProxiedByUs: false,
                isProxyBridgeSelected: true
            )
            var config = ProxyConfig()
            config.proxyURL = "http://127.0.0.1:7897"
            config.proxyBridgeEnableDNS = false
            config.perAppConfigs[appPath] = PerAppConfig(
                customProxyURL: "socks5://127.0.0.1:1080",
                pbProtocol: .both
            )

            let data = try ProxyBridgeController.buildProfileData(config: config, selectedApps: [entry])
            let root = try JSONSerialization.jsonObject(with: data) as? [String: Any]
            try assertTrue(root != nil, "Valid profile JSON")
            try assertEqual(false, root?["dnsEnabled"] as? Bool, "dnsEnabled reflects proxyBridgeEnableDNS=false")

            let proxyConfigs = root?["proxyConfigs"] as? [[String: Any]] ?? []
            try assertEqual(2, proxyConfigs.count, "Default + 1 custom proxy")
            try assertEqual(false, proxyConfigs[0]["sendDomain"] as? Bool, "Default proxy sendDomain binds proxyBridgeEnableDNS")
            try assertEqual(false, proxyConfigs[1]["sendDomain"] as? Bool, "Custom proxy sendDomain binds proxyBridgeEnableDNS")

            let proxyRules = root?["proxyRules"] as? [[String: Any]] ?? []
            try assertEqual(3, proxyRules.count, "2 built-in direct rules + 1 app rule")
            try assertEqual("BOTH", proxyRules[0]["protocol"] as? String, "Localhost direct rule must be BOTH")
            try assertEqual("BOTH", proxyRules[1]["protocol"] as? String, "LAN direct rule must be BOTH")
            try assertEqual("BOTH", proxyRules[2]["protocol"] as? String, "Per-app rule protocol must be BOTH")
        }

        print("==> macOS tests finished: \(passed) passed, \(failed) failed")
        if failed > 0 {
            exit(1)
        }
    }
}
