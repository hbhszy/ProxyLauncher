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

        runTest("PerAppConfig auto/ignored patterns and autoDiscoverCompanions Codable compatibility") {
            let legacyJSON = #"{"proxyURL":"http://127.0.0.1:7897"}"#.data(using: .utf8)!
            let legacy = try JSONDecoder().decode(ProxyConfig.self, from: legacyJSON)
            try assertTrue(legacy.autoDiscoverCompanions, "Legacy config defaults autoDiscoverCompanions to true")

            var autoOnly = PerAppConfig()
            autoOnly.pbAutoPatterns = ["opencode-cli", "*/.codex/*"]
            try assertTrue(autoOnly.isCustomized, "Non-empty pbAutoPatterns marks isCustomized")

            var ignoredOnly = PerAppConfig()
            ignoredOnly.pbIgnoredPatterns = ["opencode-pty"]
            try assertTrue(ignoredOnly.isCustomized, "Non-empty pbIgnoredPatterns marks isCustomized")

            var cfg = ProxyConfig()
            cfg.autoDiscoverCompanions = false
            cfg.perAppConfigs["/Applications/OpenCode.app"] = autoOnly
            let encoded = try JSONEncoder().encode(cfg)
            let decoded = try JSONDecoder().decode(ProxyConfig.self, from: encoded)
            try assertEqual(false, decoded.autoDiscoverCompanions, "Round-trip autoDiscoverCompanions")
            try assertEqual(["opencode-cli", "*/.codex/*"], decoded.perAppConfigs["/Applications/OpenCode.app"]?.pbAutoPatterns ?? [], "Round-trip pbAutoPatterns")
        }

        runTest("ProxyBridgeController OpenCode/Codex multi-process rules and ignore filtering") {
            let opencode = AppEntry(
                id: "/Applications/OpenCode.app",
                path: "/Applications/OpenCode.app",
                name: "OpenCode",
                bundleId: "ai.opencode.desktop",
                executableName: "opencode-desktop",
                isChromiumBased: false,
                isAntigravity: false,
                isCustomAdded: false,
                isPinned: false,
                isRunning: false,
                isProxiedByUs: false,
                isProxyBridgeSelected: true
            )
            let ocCfg = PerAppConfig(
                pbExtraPatterns: "manual-override",
                pbAutoPatterns: ["opencode-extra"],
                pbIgnoredPatterns: ["opencode-pty"]
            )
            let ocPat = ProxyBridgeController.autoProcessPatterns(for: opencode, perApp: ocCfg)
            try assertTrue(ocPat.contains("opencode-cli"), "OpenCode includes opencode-cli")
            try assertTrue(ocPat.contains("opencode-browser-engine"), "OpenCode includes opencode-browser-engine")
            try assertTrue(ocPat.contains("opencode-extra"), "OpenCode includes auto pattern")
            try assertTrue(ocPat.contains("manual-override"), "OpenCode includes user extra pattern")
            try assertTrue(!ocPat.contains("opencode-pty"), "Ignored family pattern must be excluded")
            try assertTrue(!ocPat.contains("*opencode*"), "Must not emit broad *opencode*")

            let codex = AppEntry(
                id: "/Applications/Codex.app",
                path: "/Applications/Codex.app",
                name: "Codex",
                bundleId: "com.openai.codex",
                executableName: "Codex",
                isChromiumBased: true,
                isAntigravity: false,
                isCustomAdded: false,
                isPinned: false,
                isRunning: false,
                isProxiedByUs: false,
                isProxyBridgeSelected: true
            )
            let codexPat = ProxyBridgeController.autoProcessPatterns(for: codex, perApp: PerAppConfig())
            try assertTrue(codexPat.contains("*/.codex/*"), "Codex includes */.codex/*")
            try assertTrue(codexPat.contains("codex"), "Codex includes codex")
            try assertTrue(codexPat.contains("codex-*"), "Codex includes codex-*")
        }

        runTest("CompanionDiscovery pattern generalization and wildcard matcher") {
            let cliPat = CompanionDiscovery.generalizeCompanionPattern(
                candPath: "/Users/demo/Library/Application Support/rune-opencode/2.7.0-arm64/opencode-cli",
                candExe: "opencode-cli"
            )
            try assertEqual("opencode-cli", cliPat ?? "", "Specific name generalizes to bare filename")

            let verFile = CompanionDiscovery.generalizeCompanionPattern(
                candPath: "/Users/demo/.codex/bin/codex-runner-0.6.1",
                candExe: "codex-runner-0.6.1"
            )
            try assertEqual("codex-runner-*", verFile ?? "", "Version-suffixed filename generalizes suffix")

            let home = URL(fileURLWithPath: NSHomeDirectory()).standardizedFileURL.path
            let extPath = "\(home)/.codex/plugins/cache/openai-bundled/chrome/26.1120.50957/extension-host/darwin/arm64/extension-host"
            let extPat = CompanionDiscovery.generalizeCompanionPattern(candPath: extPath, candExe: "extension-host")
            try assertEqual(
                "\(home)/.codex/plugins/cache/openai-bundled/chrome/*/extension-host/darwin/arm64/extension-host",
                extPat ?? "",
                "Generic extension-host generalizes version segment with anchor"
            )

            let tmpWorker = CompanionDiscovery.generalizeCompanionPattern(candPath: "/tmp/worker", candExe: "worker")
            try assertTrue(tmpWorker == nil, "Generic binary in /tmp must be skipped")

            try assertTrue(CompanionDiscovery.matchesRulePattern("opencode-cli", fullPath: "/a/b/opencode-cli", exeName: "opencode-cli"), "Filename match")
            try assertTrue(!CompanionDiscovery.matchesRulePattern("*opencode*", fullPath: "/Users/u/.cache/opencode/python3", exeName: "python3"), "Filename pattern must not match directory")
            try assertTrue(CompanionDiscovery.matchesRulePattern("*/.codex/*", fullPath: "/Users/u/.codex/plugins/extension-host", exeName: "extension-host"), "Path pattern matches full path")
        }

        runTest("ProxyBridgeUpdater parsing, URL trust, macOS < 15 guardrail, and major version guardrail") {
            // Underscore tag parsing & version validation
            try assertEqual("4.4.0", AppUpdater.parseValidVersion("v4.4.0_Macos") ?? "", "Parse v4.4.0_Macos")
            try assertEqual("4.1.2", AppUpdater.parseValidVersion("v4.1.2_MacOS") ?? "", "Parse mixed-case v4.1.2_MacOS")
            try assertTrue(AppUpdater.parseValidVersion("") == nil, "Empty version rejected")
            try assertTrue(AppUpdater.parseValidVersion("0.0.0") == nil, "Zero version rejected")
            try assertTrue(AppUpdater.parseValidVersion("invalid") == nil, "Invalid version rejected")

            // Minimum compatible version check (macOS 4.1.3+)
            try assertTrue(ProxyBridgeUpdater.isVersionTooOld("4.1.2"), "4.1.2 < 4.1.3 is too old")
            try assertTrue(!ProxyBridgeUpdater.isVersionTooOld("4.1.3"), "4.1.3 is supported")
            try assertTrue(!ProxyBridgeUpdater.isVersionTooOld("4.3.0"), "4.3.0 is supported")
            try assertTrue(!ProxyBridgeUpdater.isVersionTooOld(nil), "nil version must not false-alarm")

            // URL trust & sanitization
            try assertTrue(ProxyBridgeUpdater.isTrustedManifestURL("https://download.interceptsuite.com/proxybridge.json"), "Allow official manifest")
            try assertTrue(!ProxyBridgeUpdater.isTrustedManifestURL("http://download.interceptsuite.com/proxybridge.json"), "Reject HTTP manifest")
            try assertTrue(!ProxyBridgeUpdater.isTrustedManifestURL("https://download.interceptsuite.com.evil.com/proxybridge.json"), "Reject spoofed host")
            try assertTrue(ProxyBridgeUpdater.isTrustedReleaseURL("https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.0_Macos"), "Allow official release URL")
            try assertTrue(!ProxyBridgeUpdater.isTrustedReleaseURL("https://github.com/Other/ProxyBridge/releases"), "Reject unrelated repo")
            try assertEqual(ProxyBridgeUpdater.releasesPageURL, ProxyBridgeUpdater.sanitizeReleaseURL("https://evil.example/bad"), "Sanitize untrusted URL")

            // Manifest parsing
            let manifestJSON = """
            {
              "windows": {"version": "4.4.1", "release_notes": "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.1_Windows"},
              "macos": {"version": "4.4.0", "release_date": "2027-01-01", "release_notes": "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.0_Macos"}
            }
            """.data(using: .utf8)!
            let parsedManifest = ProxyBridgeUpdater.parseManifest(data: manifestJSON)
            try assertTrue(parsedManifest != nil, "Manifest parses macos entry")
            try assertEqual("4.4.0", parsedManifest?.version ?? "", "macOS manifest version")
            try assertEqual("https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.0_Macos", parsedManifest?.htmlURL ?? "", "macOS manifest release_notes")

            // GitHub releases fallback parsing
            let ghJSON = """
            [
              {"tag_name": "v4.4.1_Windows", "draft": false, "prerelease": false, "html_url": "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.1_Windows", "assets": [{"name": "ProxyBridge-Setup-4.4.1.exe"}]},
              {"tag_name": "v4.9.0_Macos", "draft": false, "prerelease": true, "html_url": "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.9.0_Macos", "assets": [{"name": "ProxyBridge.pkg"}]},
              {"tag_name": "v4.1.2_MacOS", "draft": false, "prerelease": false, "html_url": "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.1.2_MacOS", "assets": [{"name": "ProxyBridge.pkg"}]},
              {"tag_name": "v4.4.0_Macos", "draft": false, "prerelease": false, "html_url": "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.4.0_Macos", "assets": [{"name": "ProxyBridge.pkg"}]}
            ]
            """.data(using: .utf8)!
            let parsedGH = ProxyBridgeUpdater.parseGitHubReleases(data: ghJSON)
            try assertEqual("4.4.0", parsedGH?.version ?? "", "Pick highest stable macOS release")

            let rel440 = parsedManifest!
            // macOS 15+ normal upgrade
            if case let .available(r) = ProxyBridgeUpdater.evaluateRelease(installedVersion: "4.3.0", remote: rel440, macOSMajorVersion: 15) {
                try assertEqual("4.4.0", r.version, "macOS 15 gets 4.4.0")
            } else {
                try assertTrue(false, "Expected .available(4.4.0) on macOS 15")
            }
            try assertEqual(.upToDate, ProxyBridgeUpdater.evaluateRelease(installedVersion: "4.4.0", remote: rel440, macOSMajorVersion: 15), "4.4.0 vs 4.4.0 is upToDate")

            // macOS 14 on 4.3.0 encountering 4.4.0 -> osUnsupported
            try assertEqual(
                .osUnsupported(latestVersion: "4.4.0", minOSLabel: "macOS 15+"),
                ProxyBridgeUpdater.evaluateRelease(installedVersion: "4.3.0", remote: rel440, macOSMajorVersion: 14),
                "macOS 14 on 4.3.0 must not recommend 4.4.0"
            )

            // macOS 13 on 4.1.3 encountering 4.4.0 -> capped at 4.3.0
            if case let .available(capped) = ProxyBridgeUpdater.evaluateRelease(installedVersion: "4.1.3", remote: rel440, macOSMajorVersion: 13) {
                try assertEqual("4.3.0", capped.version, "macOS 13 < 4.3.0 capped at 4.3.0")
                try assertEqual(ProxyBridgeUpdater.macOSLegacyReleaseURL, capped.htmlURL, "Points to v4.3.0_Macos release tag")
            } else {
                try assertTrue(false, "Expected capped .available(4.3.0) on macOS 13")
            }

            // Major version >= 5 guardrail on macOS 15
            let rel500 = ProxyBridgeReleaseInfo(version: "5.0.0", tagName: "v5.0.0_Macos", htmlURL: "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v5.0.0_Macos", releaseDate: "", note: "")
            if case let .majorVersionNotice(r) = ProxyBridgeUpdater.evaluateRelease(installedVersion: "4.4.0", remote: rel500, macOSMajorVersion: 15) {
                try assertEqual("5.0.0", r.version, "5.0.0 triggers majorVersionNotice")
            } else {
                try assertTrue(false, "Expected .majorVersionNotice(5.0.0)")
            }

            // Config Codable backward compatibility for lastProxyBridgeUpdateCheckAt
            let legacyJSON = #"{"proxyURL":"http://127.0.0.1:7897"}"#.data(using: .utf8)!
            let legacyCfg = try JSONDecoder().decode(ProxyConfig.self, from: legacyJSON)
            try assertEqual(0, legacyCfg.lastProxyBridgeUpdateCheckAt, "Legacy config defaults lastProxyBridgeUpdateCheckAt to 0")
        }

        print("==> macOS tests finished: \(passed) passed, \(failed) failed")
        if failed > 0 {
            exit(1)
        }
    }
}
