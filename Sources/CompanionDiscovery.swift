import Darwin
import Foundation
import Security

struct OtherAppOwnership: Sendable {
    let appPath: String
    let bundlePrefix: String
}

struct DiscoveryAppSnapshot: Sendable {
    let entry: AppEntry
    let perApp: PerAppConfig
    let currentPatterns: [String]
}

struct DiscoverySnapshot: Sendable {
    let selectedApps: [DiscoveryAppSnapshot]
    let allAppsOwnership: [OtherAppOwnership]
    let proxyPorts: Set<Int>
}

struct CompanionCleanupContext: Sendable {
    let perApp: PerAppConfig
    let allAppsOwnership: [OtherAppOwnership]
    let proxyPorts: Set<Int>
}

struct CompanionQuitTarget: Sendable {
    let pid: pid_t
    let startTimeUs: UInt64
    let imagePath: String
    let exeName: String
}

private final class LockedDictCache<Key: Hashable, Value>: @unchecked Sendable {
    private let lock = NSLock()
    private var storage: [Key: Value] = [:]
    private let maxEntries: Int

    init(maxEntries: Int) {
        self.maxEntries = maxEntries
    }

    func get(_ key: Key) -> Value? {
        lock.lock()
        defer { lock.unlock() }
        return storage[key]
    }

    func set(_ key: Key, value: Value) {
        lock.lock()
        defer { lock.unlock() }
        if storage.count > maxEntries {
            storage.removeAll(keepingCapacity: false)
        }
        storage[key] = value
    }
}

enum CompanionDiscovery {
    static let maxAutoPatternsPerApp = 16
    private static let maxBundledCompanionsPerApp = 16
    private static let maxBundledScanDepth = 3

    private static let proxyInfraWildcards: [String] = [
        "proxylauncher*", "proxybridge*", "clash*", "mihomo*", "verge*", "flclash*",
        "sing-box*", "v2ray*", "xray*", "hiddify*", "nekobox*", "nekoray*",
        "shadowsocks*", "trojan*", "surge*", "stash*", "tailscale*", "zerotier*",
        "wireguard*", "openvpn*", "warp-svc*", "cloudflare-warp*"
    ]

    private static let installerUpdaterWildcards: [String] = [
        "unins*", "uninstall*", "*uninstall*", "*setup*", "*installer*",
        "update", "updater", "*updater*", "squirrel", "*crashpad*",
        "*crashreporter*", "*elevate*"
    ]

    private static let commonToolNames: Set<String> = [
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
        "proxylauncher", "proxybridge"
    ]

    private static let shellOrRuntimePruneNames: Set<String> = [
        "cmd", "powershell", "pwsh", "conhost", "wt", "openconsole",
        "bash", "zsh", "sh", "fish", "dash", "tcsh",
        "python", "python3", "pythonw", "py", "uv", "uvx",
        "node", "bun", "deno", "npm", "npx", "pnpm", "yarn"
    ]

    // Normalized: lowercase, '_' replaced with '-'
    private static let genericCompanionNames: Set<String> = [
        "helper", "worker", "server", "daemon", "agent", "service", "runner", "host",
        "proxy", "bridge", "cli", "backend", "sidecar", "engine", "browser", "renderer",
        "plugin", "extension-host", "language-server", "mcp", "mcp-server", "pty", "pty-host",
        "sandbox", "sandbox-helper", "launcher", "bootstrap", "broker", "monitor", "watcher",
        "webview", "webview2", "native-host", "native-messaging-host"
    ]

    private static let brandStopWords: Set<String> = [
        "desktop", "client", "helper", "server", "engine", "launcher", "windows", "macos",
        "studio", "agent", "chat", "browser", "code", "google", "microsoft", "apple",
        "openai", "anthropic", "adobe", "jetbrains", "todesktop", "electron", "chromium",
        "local", "stable", "beta", "canary", "preview", "insider", "insiders", "portable",
        "apps", "application", "applications", "software", "tools", "utility", "manager",
        "service", "daemon", "host", "proxy", "bridge", "terminal", "shell", "editor",
        "workspace", "program", "programs", "files", "user", "users", "library", "support",
        "cache", "caches", "temp", "plugins", "extensions", "native", "resources", "bin",
        "darwin", "x64", "arm64", "core", "main", "runtime", "shared", "common", "open",
        "free", "plus", "pro", "lite", "mini", "home", "work", "team", "enterprise", "com", "org", "net"
    ]

    private static let nonAnchorDirNames: Set<String> = [
        "bin", "bins", "cache", "caches", "temp", "tmp", "data", "local", "library",
        "application support", "applications", "users", "user", "opt", "var", "private",
        "x64", "x86", "arm64", "universal", "darwin", "macos", "release", "debug",
        "dist", "build", "current", "latest", "default", "common", "shared", "lib", "libs", "packages"
    ]

    private static let skippedBundledExtensions: Set<String> = [
        "sh", "zsh", "bash", "py", "rb", "pl", "js", "mjs", "cjs", "ts",
        "dylib", "so", "node", "a", "o", "framework", "plist", "json", "txt",
        "md", "icns", "png", "jpg", "jpeg", "svg", "asar", "pak", "bin",
        "dat", "html", "css", "xml", "yml", "yaml", "nib", "car", "strings"
    ]

    private static let versionSegmentRegex = try! NSRegularExpression(
        pattern: "^(v|app-)?\\d+\\.\\d+(\\.\\d+)?([._-].*)?$",
        options: [.caseInsensitive]
    )

    private static let hexHashOrUuidRegex = try! NSRegularExpression(
        pattern: "^[0-9a-fA-F]{8,}$|^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$",
        options: []
    )

    private static let filenameVersionSuffixRegex = try! NSRegularExpression(
        pattern: "^(.+?)[-_]v?\\d+\\.\\d+(?:\\.\\d+)?(?:[-._][a-zA-Z0-9]+)*$",
        options: [.caseInsensitive]
    )

    private struct BundledScanCacheEntry: Sendable {
        let cachedAt: Date
        let dirSignature: String
        let exeNames: [String]
    }

    private struct SignerCacheEntry: Sendable {
        let mtimeInterval: TimeInterval
        let identity: String
    }

    private static let bundledCache = LockedDictCache<String, BundledScanCacheEntry>(maxEntries: 256)
    private static let signerCache = LockedDictCache<String, SignerCacheEntry>(maxEntries: 2048)

    // MARK: - Snapshot Builders

    static func buildOwnershipList(allApps: [AppEntry]) -> [OtherAppOwnership] {
        allApps.compactMap { app -> OtherAppOwnership? in
            let std = URL(fileURLWithPath: app.path).standardizedFileURL.path
            guard !std.isEmpty else { return nil }
            let prefix = std.hasSuffix("/") ? std : (std + "/")
            return OtherAppOwnership(appPath: std, bundlePrefix: prefix)
        }
    }

    static func collectConfiguredProxyPorts(config: ProxyConfig) -> Set<Int> {
        var ports = Set<Int>()
        if let parsed = ProxyURLParser.parseHostPort(config.proxyURL), parsed.port > 0 {
            ports.insert(parsed.port)
        }
        for (_, perApp) in config.perAppConfigs {
            let raw = perApp.customProxyURL.trimmingCharacters(in: .whitespacesAndNewlines)
            if !raw.isEmpty, let parsed = ProxyURLParser.parseHostPort(raw), parsed.port > 0 {
                ports.insert(parsed.port)
            }
        }
        return ports
    }

    @MainActor
    static func buildDiscoverySnapshot(
        config: ProxyConfig,
        allApps: [AppEntry],
        selectedApps: [AppEntry]
    ) -> DiscoverySnapshot {
        let ownership = buildOwnershipList(allApps: allApps)
        let proxyPorts = collectConfiguredProxyPorts(config: config)
        var selectedSnapshots: [DiscoveryAppSnapshot] = []
        selectedSnapshots.reserveCapacity(selectedApps.count)

        for entry in selectedApps {
            let perApp = config.perAppConfigs[entry.path] ?? PerAppConfig()
            let joined = ProxyBridgeController.autoProcessPatterns(for: entry, perApp: perApp)
            let patterns = splitPatternList(joined)
            selectedSnapshots.append(
                DiscoveryAppSnapshot(entry: entry, perApp: perApp, currentPatterns: patterns)
            )
        }

        return DiscoverySnapshot(
            selectedApps: selectedSnapshots,
            allAppsOwnership: ownership,
            proxyPorts: proxyPorts
        )
    }

    // MARK: - Layer 1: Static Bundled Companion Extraction (.app Mach-O Executables)

    static func scanBundledCompanionExeNames(for entry: AppEntry) -> [String] {
        guard entry.path.hasSuffix(".app") else { return [] }
        let stdApp = URL(fileURLWithPath: entry.path).standardizedFileURL.path
        let fm = FileManager.default
        guard fm.fileExists(atPath: stdApp) else { return [] }

        let cacheKey = "\(stdApp)|\(entry.executableName.lowercased())"
        let sig = computeBundleSignature(appPath: stdApp)
        let now = Date()

        if let cached = bundledCache.get(cacheKey),
           now.timeIntervalSince(cached.cachedAt) < 360.0,
           cached.dirSignature == sig {
            return cached.exeNames
        }

        let scanSubdirs = ["Contents/MacOS", "Contents/Helpers", "Contents/Resources"]
        let brandTokens = extractBrandTokens(for: entry)
        let mainPrefix = extractPrimaryPrefix(entry.executableName)
        var results: [String] = []
        var seen = Set<String>()

        for rel in scanSubdirs {
            if results.count >= maxBundledCompanionsPerApp { break }
            let dir = (stdApp as NSString).appendingPathComponent(rel)
            var isDir: ObjCBool = false
            guard fm.fileExists(atPath: dir, isDirectory: &isDir), isDir.boolValue else { continue }
            scanBundledDirRecursive(
                dir: dir,
                depth: 0,
                mainExe: entry.executableName,
                brandTokens: brandTokens,
                mainPrefix: mainPrefix,
                isAntigravity: entry.isAntigravity,
                seen: &seen,
                results: &results
            )
        }

        bundledCache.set(
            cacheKey,
            value: BundledScanCacheEntry(cachedAt: now, dirSignature: sig, exeNames: results)
        )
        return results
    }

    private static func computeBundleSignature(appPath: String) -> String {
        let fm = FileManager.default
        let probes = [
            appPath,
            (appPath as NSString).appendingPathComponent("Contents"),
            (appPath as NSString).appendingPathComponent("Contents/MacOS"),
            (appPath as NSString).appendingPathComponent("Contents/Helpers"),
            (appPath as NSString).appendingPathComponent("Contents/Resources")
        ]
        var parts: [String] = []
        for p in probes {
            if let attrs = try? fm.attributesOfItem(atPath: p),
               let mtime = attrs[.modificationDate] as? Date {
                parts.append(String(Int64(mtime.timeIntervalSince1970)))
            } else {
                parts.append("0")
            }
        }
        return parts.joined(separator: "|")
    }

    private static func scanBundledDirRecursive(
        dir: String,
        depth: Int,
        mainExe: String,
        brandTokens: [String],
        mainPrefix: String,
        isAntigravity: Bool,
        seen: inout Set<String>,
        results: inout [String]
    ) {
        if depth > maxBundledScanDepth || results.count >= maxBundledCompanionsPerApp { return }
        let fm = FileManager.default
        guard let items = try? fm.contentsOfDirectory(atPath: dir) else { return }

        for item in items {
            if results.count >= maxBundledCompanionsPerApp { break }
            if item.hasPrefix(".") { continue }

            let full = (dir as NSString).appendingPathComponent(item)
            var isDir: ObjCBool = false
            guard fm.fileExists(atPath: full, isDirectory: &isDir) else { continue }

            if isDir.boolValue {
                let lowerDir = item.lowercased()
                if lowerDir == "node_modules" || lowerDir == ".git" || lowerDir.hasSuffix(".lproj")
                    || lowerDir.hasSuffix(".framework") || lowerDir.hasSuffix(".xcassets") {
                    continue
                }
                if depth < maxBundledScanDepth {
                    scanBundledDirRecursive(
                        dir: full,
                        depth: depth + 1,
                        mainExe: mainExe,
                        brandTokens: brandTokens,
                        mainPrefix: mainPrefix,
                        isAntigravity: isAntigravity,
                        seen: &seen,
                        results: &results
                    )
                }
                continue
            }

            if item.caseInsensitiveCompare(mainExe) == .orderedSame { continue }
            let ext = (item as NSString).pathExtension.lowercased()
            if !ext.isEmpty && skippedBundledExtensions.contains(ext) { continue }
            if isProxyInfraName(item) || isInstallerOrUpdaterName(item) || isCommonToolName(item) { continue }

            let normStem = normalizeCompanionStem(item)
            if normStem.count < 5 || genericCompanionNames.contains(normStem) { continue }

            let hasAffinity = matchesAnyBrandToken(item, brandTokens: brandTokens)
                || (!mainPrefix.isEmpty && item.lowercased().hasPrefix(mainPrefix))
                || (isAntigravity && normStem.hasPrefix("agy-"))
            guard hasAffinity else { continue }

            guard isMachOExecutable(atPath: full) else { continue }

            let key = item.lowercased()
            if seen.insert(key).inserted {
                results.append(item)
            }
        }
    }

    static func isMachOExecutable(atPath path: String) -> Bool {
        let fm = FileManager.default
        guard fm.isExecutableFile(atPath: path) else { return false }
        guard let fh = FileHandle(forReadingAtPath: path) else { return false }
        defer { try? fh.close() }

        guard let header = try? fh.read(upToCount: 40), header.count >= 16 else { return false }
        let bytes = [UInt8](header)

        func readU32LE(_ arr: [UInt8], _ offset: Int) -> UInt32 {
            UInt32(arr[offset])
                | (UInt32(arr[offset + 1]) << 8)
                | (UInt32(arr[offset + 2]) << 16)
                | (UInt32(arr[offset + 3]) << 24)
        }
        func readU32BE(_ arr: [UInt8], _ offset: Int) -> UInt32 {
            (UInt32(arr[offset]) << 24)
                | (UInt32(arr[offset + 1]) << 16)
                | (UInt32(arr[offset + 2]) << 8)
                | UInt32(arr[offset + 3])
        }

        let magicLE = readU32LE(bytes, 0)
        // Thin Mach-O little-endian (MH_MAGIC=0xFEEDFACE, MH_MAGIC_64=0xFEEDFACF)
        if magicLE == 0xFEEDFACE || magicLE == 0xFEEDFACF {
            return readU32LE(bytes, 12) == 2 // MH_EXECUTE == 2
        }
        // Thin Mach-O big-endian
        let magicBE = readU32BE(bytes, 0)
        if magicBE == 0xFEEDFACE || magicBE == 0xFEEDFACF {
            return readU32BE(bytes, 12) == 2
        }
        // Universal / Fat Mach-O (FAT_MAGIC=0xCAFEBABE, FAT_MAGIC_64=0xCAFEBABF)
        if magicBE == 0xCAFEBABE && bytes.count >= 28 {
            let nfat = readU32BE(bytes, 4)
            guard nfat > 0 && nfat < 32 else { return false }
            let sliceOffset = UInt64(readU32BE(bytes, 16))
            return checkThinMachOExecute(fileHandle: fh, atOffset: sliceOffset)
        }
        if magicBE == 0xCAFEBABF && bytes.count >= 32 {
            let nfat = readU32BE(bytes, 4)
            guard nfat > 0 && nfat < 32 else { return false }
            let hi = UInt64(readU32BE(bytes, 16))
            let lo = UInt64(readU32BE(bytes, 20))
            let sliceOffset = (hi << 32) | lo
            return checkThinMachOExecute(fileHandle: fh, atOffset: sliceOffset)
        }
        return false
    }

    private static func checkThinMachOExecute(fileHandle: FileHandle, atOffset offset: UInt64) -> Bool {
        do {
            try fileHandle.seek(toOffset: offset)
            guard let slice = try fileHandle.read(upToCount: 16), slice.count >= 16 else { return false }
            let b = [UInt8](slice)
            let mLE = UInt32(b[0]) | (UInt32(b[1]) << 8) | (UInt32(b[2]) << 16) | (UInt32(b[3]) << 24)
            if mLE == 0xFEEDFACE || mLE == 0xFEEDFACF {
                let ft = UInt32(b[12]) | (UInt32(b[13]) << 8) | (UInt32(b[14]) << 16) | (UInt32(b[15]) << 24)
                return ft == 2
            }
            let mBE = (UInt32(b[0]) << 24) | (UInt32(b[1]) << 16) | (UInt32(b[2]) << 8) | UInt32(b[3])
            if mBE == 0xFEEDFACE || mBE == 0xFEEDFACF {
                let ft = (UInt32(b[12]) << 24) | (UInt32(b[13]) << 16) | (UInt32(b[14]) << 8) | UInt32(b[15])
                return ft == 2
            }
        } catch {
            return false
        }
        return false
    }

    // MARK: - Darwin OS Snapshots (Process Tree + Loopback TCP + Code Signing)

    private struct ProcMeta {
        let pid: pid_t
        let ppid: pid_t
        let startTimeUs: UInt64
    }

    private struct LoopbackTcpPair {
        let pidA: pid_t
        let portA: Int
        let pidB: pid_t
        let portB: Int
    }

    private struct LoopbackEstabRow {
        let localAddr: String
        let localPort: Int
        let remoteAddr: String
        let remotePort: Int
        let pid: pid_t
    }

    private final class PollContext {
        var pidToMeta: [pid_t: ProcMeta] = [:]
        var parentToChildren: [pid_t: [pid_t]] = [:]
        var listenersByPort: [Int: Set<pid_t>] = [:]
        var pidToLoopbackPairs: [pid_t: [LoopbackTcpPair]] = [:]
        var proxyListenerPids = Set<pid_t>()
        var imagePathCache: [pid_t: String] = [:]

        func imagePath(for pid: pid_t) -> String {
            if let cached = imagePathCache[pid] { return cached }
            let resolved = CompanionDiscovery.processPath(for: pid)
            imagePathCache[pid] = resolved
            return resolved
        }

        func startTimeUs(for pid: pid_t) -> UInt64 {
            pidToMeta[pid]?.startTimeUs ?? 0
        }
    }

    static func processPath(for pid: pid_t) -> String {
        guard pid > 0 else { return "" }
        var buf = [CChar](repeating: 0, count: 4096)
        let ret = proc_pidpath(pid, &buf, UInt32(buf.count))
        guard ret > 0 else { return "" }
        return URL(fileURLWithPath: String(cString: buf)).standardizedFileURL.path
    }

    static func processStartTimeUs(for pid: pid_t) -> UInt64 {
        guard pid > 0 else { return 0 }
        var info = proc_taskallinfo()
        let size = Int32(MemoryLayout<proc_taskallinfo>.size)
        let ret = proc_pidinfo(pid, PROC_PIDTASKALLINFO, 0, &info, size)
        guard ret == size else { return 0 }
        return info.pbsd.pbi_start_tvsec &* 1_000_000 &+ info.pbsd.pbi_start_tvusec
    }

    private static func listAllPids() -> [pid_t] {
        let bytesNeeded = proc_listpids(UInt32(PROC_ALL_PIDS), 0, nil, 0)
        guard bytesNeeded > 0 else { return [] }
        let capacity = Int(bytesNeeded) / MemoryLayout<pid_t>.stride + 128
        var pids = [pid_t](repeating: 0, count: capacity)
        let actualBytes = pids.withUnsafeMutableBytes { buf -> Int32 in
            proc_listpids(UInt32(PROC_ALL_PIDS), 0, buf.baseAddress, Int32(buf.count))
        }
        guard actualBytes > 0 else { return [] }
        let count = min(capacity, Int(actualBytes) / MemoryLayout<pid_t>.stride)
        return Array(pids[0..<count]).filter { $0 > 0 }
    }

    private static func canonicalLoopbackIpv4(_ addrNetworkOrder: UInt32) -> String? {
        let host = UInt32(bigEndian: addrNetworkOrder)
        let b0 = (host >> 24) & 0xFF
        guard b0 == 127 else { return nil }
        let b1 = (host >> 16) & 0xFF
        let b2 = (host >> 8) & 0xFF
        let b3 = host & 0xFF
        return "v4:\(b0).\(b1).\(b2).\(b3)"
    }

    private static func canonicalLoopbackIpv6(_ addr: in6_addr) -> String? {
        var copy = addr
        let bytes = withUnsafeBytes(of: &copy) { Array($0) }
        guard bytes.count >= 16 else { return nil }

        var isPureLoopback = true
        for i in 0..<15 {
            if bytes[i] != 0 {
                isPureLoopback = false
                break
            }
        }
        if isPureLoopback && bytes[15] == 1 {
            return "v6:::1"
        }

        var isV4Mapped = true
        for i in 0..<10 {
            if bytes[i] != 0 {
                isV4Mapped = false
                break
            }
        }
        if isV4Mapped && bytes[10] == 0xFF && bytes[11] == 0xFF && bytes[12] == 127 {
            return "v4:\(bytes[12]).\(bytes[13]).\(bytes[14]).\(bytes[15])"
        }
        return nil
    }

    private static func buildPollContext(proxyPorts: Set<Int>) -> PollContext {
        let ctx = PollContext()
        let myUid = getuid()
        let allPids = listAllPids()
        var userPids: [pid_t] = []
        userPids.reserveCapacity(allPids.count)

        let taskInfoSize = Int32(MemoryLayout<proc_taskallinfo>.size)
        for pid in allPids {
            var info = proc_taskallinfo()
            let ret = proc_pidinfo(pid, PROC_PIDTASKALLINFO, 0, &info, taskInfoSize)
            guard ret == taskInfoSize else { continue }

            let ppid = pid_t(info.pbsd.pbi_ppid)
            let startUs = info.pbsd.pbi_start_tvsec &* 1_000_000 &+ info.pbsd.pbi_start_tvusec
            ctx.pidToMeta[pid] = ProcMeta(pid: pid, ppid: ppid, startTimeUs: startUs)
            if ppid > 0 && ppid != pid {
                ctx.parentToChildren[ppid, default: []].append(pid)
            }
            if info.pbsd.pbi_uid == myUid {
                userPids.append(pid)
            }
        }

        // Scan user processes' TCP sockets natively via proc_pidfdinfo (zero external subprocesses)
        var estabRows: [LoopbackEstabRow] = []
        let fdStride = MemoryLayout<proc_fdinfo>.stride
        let sockInfoSize = Int32(MemoryLayout<socket_fdinfo>.size)

        for pid in userPids {
            let needed = proc_pidinfo(pid, PROC_PIDLISTFDS, 0, nil, 0)
            guard needed > 0 else { continue }
            let fdCap = Int(needed) / fdStride + 16
            var fds = [proc_fdinfo](repeating: proc_fdinfo(), count: fdCap)
            let actual = fds.withUnsafeMutableBytes { buf -> Int32 in
                proc_pidinfo(pid, PROC_PIDLISTFDS, 0, buf.baseAddress, Int32(buf.count))
            }
            guard actual > 0 else { continue }
            let fdCount = min(fdCap, Int(actual) / fdStride)

            for idx in 0..<fdCount {
                let fd = fds[idx]
                guard fd.proc_fdtype == UInt32(PROX_FDTYPE_SOCKET) else { continue }

                var sinfo = socket_fdinfo()
                let sret = proc_pidfdinfo(pid, fd.proc_fd, PROC_PIDFDSOCKETINFO, &sinfo, sockInfoSize)
                guard sret == sockInfoSize else { continue }
                guard sinfo.psi.soi_kind == Int32(SOCKINFO_TCP) else { continue }

                let tcp = sinfo.psi.soi_proto.pri_tcp
                let state = tcp.tcpsi_state
                let ini = tcp.tcpsi_ini
                let localPort = Int(UInt16(bigEndian: UInt16(truncatingIfNeeded: ini.insi_lport)))

                if state == Int32(TSI_S_LISTEN) {
                    if localPort > 0 {
                        ctx.listenersByPort[localPort, default: []].insert(pid)
                    }
                    continue
                }

                guard state == Int32(TSI_S_ESTABLISHED) else { continue }
                let remotePort = Int(UInt16(bigEndian: UInt16(truncatingIfNeeded: ini.insi_fport)))
                guard localPort > 0, remotePort > 0 else { continue }

                let vflag = ini.insi_vflag
                var localCanon: String? = nil
                var remoteCanon: String? = nil

                // Check INI_IPV6 (0x2) first so dual-stack (0x3) reads the full 16-byte in6_addr (incl. ::ffff:127.x.y.z)
                if (vflag & 0x2) != 0 {
                    localCanon = canonicalLoopbackIpv6(ini.insi_laddr.ina_6)
                    remoteCanon = canonicalLoopbackIpv6(ini.insi_faddr.ina_6)
                } else if (vflag & 0x1) != 0 { // INI_IPV4
                    localCanon = canonicalLoopbackIpv4(ini.insi_laddr.ina_46.i46a_addr4.s_addr)
                    remoteCanon = canonicalLoopbackIpv4(ini.insi_faddr.ina_46.i46a_addr4.s_addr)
                }

                if let lAddr = localCanon, let rAddr = remoteCanon {
                    estabRows.append(
                        LoopbackEstabRow(
                            localAddr: lAddr,
                            localPort: localPort,
                            remoteAddr: rAddr,
                            remotePort: remotePort,
                            pid: pid
                        )
                    )
                }
            }
        }

        // Fallback listener check via lsof only when a configured proxy port wasn't seen in user FDs
        for port in proxyPorts {
            if let pids = ctx.listenersByPort[port] {
                ctx.proxyListenerPids.formUnion(pids)
            }
        }
        if !proxyPorts.isEmpty && ctx.proxyListenerPids.isEmpty {
            let lsofListeners = queryListeningPortsViaLsof()
            for (port, pids) in lsofListeners {
                ctx.listenersByPort[port, default: []].formUnion(pids)
                if proxyPorts.contains(port) {
                    ctx.proxyListenerPids.formUnion(pids)
                }
            }
        }

        // Bidirectional ESTABLISHED 4-tuple pairing
        var tupleToPid: [String: pid_t] = [:]
        tupleToPid.reserveCapacity(estabRows.count)
        for row in estabRows {
            let key = "\(row.localAddr):\(row.localPort)->\(row.remoteAddr):\(row.remotePort)"
            if tupleToPid[key] == nil {
                tupleToPid[key] = row.pid
            }
        }

        var emittedPairs = Set<String>()
        for row in estabRows {
            let revKey = "\(row.remoteAddr):\(row.remotePort)->\(row.localAddr):\(row.localPort)"
            guard let peerPid = tupleToPid[revKey], peerPid != row.pid, peerPid > 0 else { continue }

            var pidA = row.pid
            var portA = row.localPort
            var pidB = peerPid
            var portB = row.remotePort
            if pidA > pidB || (pidA == pidB && portA > portB) {
                swap(&pidA, &pidB)
                swap(&portA, &portB)
            }

            let pairKey = "\(pidA):\(portA)|\(pidB):\(portB)"
            if emittedPairs.insert(pairKey).inserted {
                let pair = LoopbackTcpPair(pidA: pidA, portA: portA, pidB: pidB, portB: portB)
                ctx.pidToLoopbackPairs[pidA, default: []].append(pair)
                ctx.pidToLoopbackPairs[pidB, default: []].append(pair)
            }
        }

        return ctx
    }

    private static func queryListeningPortsViaLsof() -> [Int: Set<pid_t>] {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/sbin/lsof")
        // Intentionally omit @127.0.0.1 so *:port (0.0.0.0 / [::]) and [::1] listeners are included
        proc.arguments = ["-nP", "-iTCP", "-sTCP:LISTEN", "-F", "pn"]
        let pipe = Pipe()
        proc.standardOutput = pipe
        proc.standardError = Pipe()

        do {
            try proc.run()
        } catch {
            return [:]
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        proc.waitUntilExit()
        guard let output = String(data: data, encoding: .utf8) else { return [:] }

        var result: [Int: Set<pid_t>] = [:]
        var currentPid: pid_t = 0
        for line in output.split(whereSeparator: \.isNewline) {
            if line.hasPrefix("p"), let pid = pid_t(line.dropFirst()) {
                currentPid = pid
            } else if line.hasPrefix("n"), currentPid > 0 {
                let addrStr = String(line.dropFirst())
                if let colonIdx = addrStr.lastIndex(of: ":") {
                    let portPart = addrStr[addrStr.index(after: colonIdx)...]
                    if let port = Int(portPart), port > 0 {
                        result[port, default: []].insert(currentPid)
                    }
                }
            }
        }
        return result
    }

    static func codeSigningIdentity(for path: String) -> String {
        guard !path.isEmpty else { return "" }
        let std = URL(fileURLWithPath: path).standardizedFileURL.path
        let fm = FileManager.default
        guard let attrs = try? fm.attributesOfItem(atPath: std),
              let mtime = attrs[.modificationDate] as? Date else {
            return ""
        }
        let mtimeSec = mtime.timeIntervalSince1970

        if let cached = signerCache.get(std), cached.mtimeInterval == mtimeSec {
            return cached.identity
        }

        let identity = readCodeSigningIdentityUncached(path: std)
        signerCache.set(std, value: SignerCacheEntry(mtimeInterval: mtimeSec, identity: identity))
        return identity
    }

    private static func readCodeSigningIdentityUncached(path: String) -> String {
        let url = URL(fileURLWithPath: path) as CFURL
        var staticCode: SecStaticCode?
        guard SecStaticCodeCreateWithPath(url, [], &staticCode) == errSecSuccess,
              let code = staticCode else {
            return ""
        }

        var infoCF: CFDictionary?
        let status = SecCodeCopySigningInformation(
            code,
            SecCSFlags(rawValue: UInt32(kSecCSSigningInformation)),
            &infoCF
        )
        guard status == errSecSuccess, let dict = infoCF as? [String: Any] else {
            return ""
        }

        // Treat Apple Silicon ad-hoc signatures as unsigned so Gate 4c works for open-source apps
        let flagsRaw = (dict[kSecCodeInfoFlags as String] as? NSNumber)?.uint32Value ?? 0
        if (flagsRaw & SecCodeSignatureFlags.adhoc.rawValue) != 0 {
            return ""
        }

        // Exclude Apple platform binaries
        if let platformId = dict["platform-identifier"] as? NSNumber, platformId.intValue != 0 {
            return ""
        }

        if let teamId = dict[kSecCodeInfoTeamIdentifier as String] as? String {
            let trimmed = teamId.trimmingCharacters(in: .whitespacesAndNewlines)
            if !trimmed.isEmpty {
                return "team:\(trimmed)"
            }
        }

        if let certs = dict[kSecCodeInfoCertificates as String] as? [SecCertificate],
           let leaf = certs.first,
           let summary = SecCertificateCopySubjectSummary(leaf) as String? {
            let trimmed = summary.trimmingCharacters(in: .whitespacesAndNewlines)
            let lower = trimmed.lowercased()
            if !trimmed.isEmpty
                && !lower.contains("apple")
                && !lower.contains("software signing") {
                return "cert:\(trimmed)"
            }
        }
        return ""
    }

    // MARK: - Layer 2: Runtime Companion Discovery Engine

    static func discoverNewPatterns(snapshot: DiscoverySnapshot) -> [String: [String]] {
        var discovered: [String: [String]] = [:]
        guard !snapshot.selectedApps.isEmpty else { return discovered }

        let poll = buildPollContext(proxyPorts: snapshot.proxyPorts)

        for appSnap in snapshot.selectedApps {
            let existingAutoCount = appSnap.perApp.pbAutoPatterns.count
            if existingAutoCount >= maxAutoPatternsPerApp { continue }

            let seedPids = findSeedPids(for: appSnap, allOwnership: snapshot.allAppsOwnership, poll: poll)
            if seedPids.isEmpty { continue }

            var appSignerId = codeSigningIdentity(for: appSnap.entry.path)
            if appSignerId.isEmpty {
                for spid in seedPids {
                    let spath = poll.imagePath(for: spid)
                    if !spath.isEmpty {
                        appSignerId = codeSigningIdentity(for: spath)
                        if !appSignerId.isEmpty { break }
                    }
                }
            }
            let brandTokens = extractBrandTokens(for: appSnap.entry)

            var newPatterns: [String] = []
            var newPatternSet = Set<String>()
            var evaluatedPids = Set<pid_t>()

            // Signal A: Process tree BFS from seeds (max depth 4, prune at shells/runtimes)
            exploreProcessTreeCandidates(
                startPids: seedPids,
                maxDepth: 4,
                appSnap: appSnap,
                allOwnership: snapshot.allAppsOwnership,
                poll: poll,
                appSignerId: appSignerId,
                brandTokens: brandTokens,
                evaluatedPids: &evaluatedPids,
                existingAutoCount: existingAutoCount,
                newPatterns: &newPatterns,
                newPatternSet: &newPatternSet
            )

            // Signal B: Bidirectional loopback TCP peers of seeds (strictly 4a or 4b)
            var verifiedPeers = Set<pid_t>()
            for seedPid in seedPids {
                guard let pairs = poll.pidToLoopbackPairs[seedPid] else { continue }
                for pair in pairs {
                    if snapshot.proxyPorts.contains(pair.portA) || snapshot.proxyPorts.contains(pair.portB) {
                        continue
                    }
                    let peerPid = (pair.pidA == seedPid) ? pair.pidB : pair.pidA
                    if peerPid <= 0 || seedPids.contains(peerPid) { continue }

                    let peerPath = poll.imagePath(for: peerPid)
                    guard !peerPath.isEmpty else { continue }
                    let peerExe = (peerPath as NSString).lastPathComponent

                    guard passesSafetyGates123(
                        pid: peerPid,
                        fullPath: peerPath,
                        exeName: peerExe,
                        currentAppPathStd: URL(fileURLWithPath: appSnap.entry.path).standardizedFileURL.path,
                        ignoredPatterns: appSnap.perApp.pbIgnoredPatterns,
                        allOwnership: snapshot.allAppsOwnership,
                        poll: poll
                    ) else { continue }

                    guard passesAffinityGate(
                        candPath: peerPath,
                        candExe: peerExe,
                        isSignalA: false,
                        signalADepth: 0,
                        appSignerId: appSignerId,
                        brandTokens: brandTokens
                    ) else { continue }

                    verifiedPeers.insert(peerPid)

                    if !evaluatedPids.insert(peerPid).inserted { continue }
                    if matchesAnyPattern(appSnap.currentPatterns, fullPath: peerPath, exeName: peerExe) { continue }

                    tryAddGeneralizedPattern(
                        candPath: peerPath,
                        candExe: peerExe,
                        appSnap: appSnap,
                        existingAutoCount: existingAutoCount,
                        newPatterns: &newPatterns,
                        newPatternSet: &newPatternSet
                    )
                }
            }

            // Secondary Signal A (depth <= 2) from verified loopback peers
            if !verifiedPeers.isEmpty && existingAutoCount + newPatterns.count < maxAutoPatternsPerApp {
                exploreProcessTreeCandidates(
                    startPids: verifiedPeers,
                    maxDepth: 2,
                    appSnap: appSnap,
                    allOwnership: snapshot.allAppsOwnership,
                    poll: poll,
                    appSignerId: appSignerId,
                    brandTokens: brandTokens,
                    evaluatedPids: &evaluatedPids,
                    existingAutoCount: existingAutoCount,
                    newPatterns: &newPatterns,
                    newPatternSet: &newPatternSet
                )
            }

            if !newPatterns.isEmpty {
                discovered[appSnap.entry.path] = newPatterns
            }
        }

        return discovered
    }

    private static func exploreProcessTreeCandidates(
        startPids: Set<pid_t>,
        maxDepth: Int,
        appSnap: DiscoveryAppSnapshot,
        allOwnership: [OtherAppOwnership],
        poll: PollContext,
        appSignerId: String,
        brandTokens: [String],
        evaluatedPids: inout Set<pid_t>,
        existingAutoCount: Int,
        newPatterns: inout [String],
        newPatternSet: inout Set<String>
    ) {
        var queue: [(pid: pid_t, depth: Int)] = []
        var visited = Set<pid_t>()
        for pid in startPids {
            if visited.insert(pid).inserted {
                queue.append((pid, 0))
            }
        }

        let currentAppStd = URL(fileURLWithPath: appSnap.entry.path).standardizedFileURL.path
        var qIdx = 0
        while qIdx < queue.count {
            if existingAutoCount + newPatterns.count >= maxAutoPatternsPerApp { break }
            let node = queue[qIdx]
            qIdx += 1
            if node.depth >= maxDepth { continue }

            guard let children = poll.parentToChildren[node.pid] else { continue }
            let parentStart = poll.startTimeUs(for: node.pid)

            for childPid in children {
                guard visited.insert(childPid).inserted else { continue }

                let childStart = poll.startTimeUs(for: childPid)
                if parentStart > 0 && childStart > 0 && parentStart > childStart {
                    continue
                }

                let childPath = poll.imagePath(for: childPid)
                guard !childPath.isEmpty else { continue }
                let childExe = (childPath as NSString).lastPathComponent
                if isShellOrRuntimePruneNode(childExe) { continue }

                let nextDepth = node.depth + 1
                if nextDepth < maxDepth {
                    queue.append((childPid, nextDepth))
                }

                if startPids.contains(childPid) { continue }
                if !evaluatedPids.insert(childPid).inserted { continue }
                if matchesAnyPattern(appSnap.currentPatterns, fullPath: childPath, exeName: childExe) { continue }

                guard passesSafetyGates123(
                    pid: childPid,
                    fullPath: childPath,
                    exeName: childExe,
                    currentAppPathStd: currentAppStd,
                    ignoredPatterns: appSnap.perApp.pbIgnoredPatterns,
                    allOwnership: allOwnership,
                    poll: poll
                ) else { continue }

                guard passesAffinityGate(
                    candPath: childPath,
                    candExe: childExe,
                    isSignalA: true,
                    signalADepth: nextDepth,
                    appSignerId: appSignerId,
                    brandTokens: brandTokens
                ) else { continue }

                tryAddGeneralizedPattern(
                    candPath: childPath,
                    candExe: childExe,
                    appSnap: appSnap,
                    existingAutoCount: existingAutoCount,
                    newPatterns: &newPatterns,
                    newPatternSet: &newPatternSet
                )
            }
        }
    }

    private static func tryAddGeneralizedPattern(
        candPath: String,
        candExe: String,
        appSnap: DiscoveryAppSnapshot,
        existingAutoCount: Int,
        newPatterns: inout [String],
        newPatternSet: inout Set<String>
    ) {
        guard existingAutoCount + newPatterns.count < maxAutoPatternsPerApp else { return }
        guard let pattern = generalizeCompanionPattern(candPath: candPath, candExe: candExe) else { return }
        guard !matchesAnyPattern(appSnap.perApp.pbIgnoredPatterns, fullPath: candPath, exeName: candExe) else { return }
        guard !containsExactIgnoreCase(appSnap.perApp.pbIgnoredPatterns, pattern) else { return }
        guard !containsExactIgnoreCase(appSnap.currentPatterns, pattern) else { return }
        guard !containsExactIgnoreCase(appSnap.perApp.pbAutoPatterns, pattern) else { return }

        let key = pattern.lowercased()
        if newPatternSet.insert(key).inserted {
            newPatterns.append(pattern)
        }
    }

    private static func findSeedPids(
        for appSnap: DiscoveryAppSnapshot,
        allOwnership: [OtherAppOwnership],
        poll: PollContext
    ) -> Set<pid_t> {
        var seeds = Set<pid_t>()
        let appStd = URL(fileURLWithPath: appSnap.entry.path).standardizedFileURL.path
        let appPrefix = appStd.hasSuffix("/") ? appStd : (appStd + "/")
        let hasAuto = !appSnap.perApp.pbAutoPatterns.isEmpty

        for (pid, _) in poll.pidToMeta {
            let img = poll.imagePath(for: pid)
            guard !img.isEmpty else { continue }
            let exe = (img as NSString).lastPathComponent

            if img == appStd || img.hasPrefix(appPrefix) {
                if !isShellOrRuntimePruneNode(exe) && !isCommonToolName(exe) {
                    seeds.insert(pid)
                }
                continue
            }

            if hasAuto
                && matchesAnyPattern(appSnap.perApp.pbAutoPatterns, fullPath: img, exeName: exe)
                && passesSafetyGates123(
                    pid: pid,
                    fullPath: img,
                    exeName: exe,
                    currentAppPathStd: appStd,
                    ignoredPatterns: appSnap.perApp.pbIgnoredPatterns,
                    allOwnership: allOwnership,
                    poll: poll
                ) {
                seeds.insert(pid)
            }
        }
        return seeds
    }

    // MARK: - Quit / Restart Two-Phase Companion Snapshot

    static func snapshotCompanionTargetsForQuit(
        entry: AppEntry,
        mainPids: [pid_t],
        cleanupCtx: CompanionCleanupContext
    ) -> [CompanionQuitTarget] {
        guard !mainPids.isEmpty else { return [] }
        let mainPidSet = Set(mainPids)
        let poll = buildPollContext(proxyPorts: cleanupCtx.proxyPorts)
        let appStd = URL(fileURLWithPath: entry.path).standardizedFileURL.path

        var appSignerId = codeSigningIdentity(for: appStd)
        if appSignerId.isEmpty {
            for pid in mainPids {
                let p = poll.imagePath(for: pid)
                if !p.isEmpty {
                    appSignerId = codeSigningIdentity(for: p)
                    if !appSignerId.isEmpty { break }
                }
            }
        }

        let brandTokens = extractBrandTokens(for: entry)
        let autoPatterns = cleanupCtx.perApp.pbAutoPatterns
        let ignoredPatterns = cleanupCtx.perApp.pbIgnoredPatterns
        let bundledExes = scanBundledCompanionExeNames(for: entry)

        var collectedPids = Set<pid_t>()
        var targets: [CompanionQuitTarget] = []

        // 1. Tree descendants of closing main PIDs
        collectTreeTargetsForQuit(
            startPids: mainPidSet,
            maxDepth: 4,
            mainPidSet: mainPidSet,
            appStd: appStd,
            appSignerId: appSignerId,
            brandTokens: brandTokens,
            autoPatterns: autoPatterns,
            bundledExes: bundledExes,
            ignoredPatterns: ignoredPatterns,
            allOwnership: cleanupCtx.allAppsOwnership,
            poll: poll,
            collectedPids: &collectedPids,
            targets: &targets
        )

        // 2. Active loopback TCP peers of closing main PIDs
        var peerRoots = Set<pid_t>()
        for mpid in mainPidSet {
            guard let pairs = poll.pidToLoopbackPairs[mpid] else { continue }
            for pair in pairs {
                if cleanupCtx.proxyPorts.contains(pair.portA) || cleanupCtx.proxyPorts.contains(pair.portB) {
                    continue
                }
                let peerPid = (pair.pidA == mpid) ? pair.pidB : pair.pidA
                if peerPid <= 0 || mainPidSet.contains(peerPid) { continue }

                let peerPath = poll.imagePath(for: peerPid)
                guard !peerPath.isEmpty else { continue }
                let peerExe = (peerPath as NSString).lastPathComponent

                guard passesSafetyGates123(
                    pid: peerPid,
                    fullPath: peerPath,
                    exeName: peerExe,
                    currentAppPathStd: appStd,
                    ignoredPatterns: ignoredPatterns,
                    allOwnership: cleanupCtx.allAppsOwnership,
                    poll: poll
                ) else { continue }

                let isHighConfidence = passesAffinityGate(
                    candPath: peerPath,
                    candExe: peerExe,
                    isSignalA: false,
                    signalADepth: 0,
                    appSignerId: appSignerId,
                    brandTokens: brandTokens
                )
                    || matchesAnyPattern(autoPatterns, fullPath: peerPath, exeName: peerExe)
                    || containsExactIgnoreCase(bundledExes, peerExe)
                guard isHighConfidence else { continue }

                peerRoots.insert(peerPid)
                if collectedPids.insert(peerPid).inserted {
                    targets.append(
                        CompanionQuitTarget(
                            pid: peerPid,
                            startTimeUs: poll.startTimeUs(for: peerPid),
                            imagePath: peerPath,
                            exeName: peerExe
                        )
                    )
                }
            }
        }

        // 3. Tree descendants of verified loopback peers (depth <= 2)
        if !peerRoots.isEmpty {
            collectTreeTargetsForQuit(
                startPids: peerRoots,
                maxDepth: 2,
                mainPidSet: mainPidSet,
                appStd: appStd,
                appSignerId: appSignerId,
                brandTokens: brandTokens,
                autoPatterns: autoPatterns,
                bundledExes: bundledExes,
                ignoredPatterns: ignoredPatterns,
                allOwnership: cleanupCtx.allAppsOwnership,
                poll: poll,
                collectedPids: &collectedPids,
                targets: &targets
            )
        }

        return targets
    }

    private static func collectTreeTargetsForQuit(
        startPids: Set<pid_t>,
        maxDepth: Int,
        mainPidSet: Set<pid_t>,
        appStd: String,
        appSignerId: String,
        brandTokens: [String],
        autoPatterns: [String],
        bundledExes: [String],
        ignoredPatterns: [String],
        allOwnership: [OtherAppOwnership],
        poll: PollContext,
        collectedPids: inout Set<pid_t>,
        targets: inout [CompanionQuitTarget]
    ) {
        var queue: [(pid: pid_t, depth: Int)] = []
        var visited = Set<pid_t>()
        for pid in startPids {
            if visited.insert(pid).inserted {
                queue.append((pid, 0))
            }
        }

        var qIdx = 0
        while qIdx < queue.count {
            let node = queue[qIdx]
            qIdx += 1
            if node.depth >= maxDepth { continue }

            guard let children = poll.parentToChildren[node.pid] else { continue }
            let parentStart = poll.startTimeUs(for: node.pid)

            for childPid in children {
                guard visited.insert(childPid).inserted else { continue }
                let childStart = poll.startTimeUs(for: childPid)
                if parentStart > 0 && childStart > 0 && parentStart > childStart { continue }

                let childPath = poll.imagePath(for: childPid)
                guard !childPath.isEmpty else { continue }
                let childExe = (childPath as NSString).lastPathComponent
                if isShellOrRuntimePruneNode(childExe) { continue }

                let nextDepth = node.depth + 1
                if nextDepth < maxDepth {
                    queue.append((childPid, nextDepth))
                }

                if mainPidSet.contains(childPid) { continue }
                guard passesSafetyGates123(
                    pid: childPid,
                    fullPath: childPath,
                    exeName: childExe,
                    currentAppPathStd: appStd,
                    ignoredPatterns: ignoredPatterns,
                    allOwnership: allOwnership,
                    poll: poll
                ) else { continue }

                let isHighConfidence = passesAffinityGate(
                    candPath: childPath,
                    candExe: childExe,
                    isSignalA: true,
                    signalADepth: nextDepth,
                    appSignerId: appSignerId,
                    brandTokens: brandTokens
                )
                    || matchesAnyPattern(autoPatterns, fullPath: childPath, exeName: childExe)
                    || containsExactIgnoreCase(bundledExes, childExe)
                guard isHighConfidence else { continue }

                if collectedPids.insert(childPid).inserted {
                    targets.append(
                        CompanionQuitTarget(
                            pid: childPid,
                            startTimeUs: childStart,
                            imagePath: childPath,
                            exeName: childExe
                        )
                    )
                }
            }
        }
    }

    // MARK: - Safety Gates (1 - 4)

    private static func passesSafetyGates123(
        pid: pid_t,
        fullPath: String,
        exeName: String,
        currentAppPathStd: String,
        ignoredPatterns: [String],
        allOwnership: [OtherAppOwnership],
        poll: PollContext
    ) -> Bool {
        guard !fullPath.isEmpty, !exeName.isEmpty else { return false }

        // Gate 1: System paths, proxy infra, proxy listening PID, ignored patterns
        let systemPrefixes = [
            "/System/", "/usr/bin/", "/usr/sbin/", "/usr/libexec/",
            "/bin/", "/sbin/", "/Library/Apple/"
        ]
        for prefix in systemPrefixes {
            if fullPath.hasPrefix(prefix) { return false }
        }
        if isProxyInfraName(exeName) { return false }
        if poll.proxyListenerPids.contains(pid) { return false }
        if matchesAnyPattern(ignoredPatterns, fullPath: fullPath, exeName: exeName) { return false }

        // Gate 2: Common tools / runtimes / Chromium boilerplate / installers
        if isCommonToolName(exeName) { return false }
        if isInstallerOrUpdaterName(exeName) { return false }

        // Gate 3: Independent desktop app mutual exclusion (full .app bundle ownership)
        for other in allOwnership {
            if other.appPath == currentAppPathStd { continue }
            if fullPath == other.appPath || fullPath.hasPrefix(other.bundlePrefix) {
                return false
            }
        }

        return true
    }

    private static func passesAffinityGate(
        candPath: String,
        candExe: String,
        isSignalA: Bool,
        signalADepth: Int,
        appSignerId: String,
        brandTokens: [String]
    ) -> Bool {
        // Condition 4a: Code signing identity match (TeamID or non-Apple leaf cert)
        if !appSignerId.isEmpty {
            let candSignerId = codeSigningIdentity(for: candPath)
            if !candSignerId.isEmpty && candSignerId == appSignerId {
                return true
            }
        }

        // Condition 4b: Brand token match in filename or relative parent dir
        if matchesAnyBrandTokenInPathOrName(candPath: candPath, candExe: candExe, brandTokens: brandTokens) {
            return true
        }

        // Condition 4c: Unsigned / ad-hoc open-source fallback (ONLY Signal A direct child in user app-data dir)
        if isSignalA && signalADepth == 1 && appSignerId.isEmpty {
            if isInsideUserAppDataOrCacheDir(candPath) {
                let normStem = normalizeCompanionStem(candExe)
                if normStem.count >= 5 && !genericCompanionNames.contains(normStem) {
                    return true
                }
            }
        }

        return false
    }

    // MARK: - Pattern Generalization

    static func generalizeCompanionPattern(candPath: String, candExe: String) -> String? {
        guard !candPath.isEmpty, !candExe.isEmpty else { return nil }
        let normStem = normalizeCompanionStem(candExe)

        // Branch A: Specific binary name -> filename rule (generalizing version suffix if present)
        if normStem.count >= 5 && !genericCompanionNames.contains(normStem) {
            let ns = candExe as NSString
            let candidateExt = ns.pathExtension
            let hasRealExt = !candidateExt.isEmpty && candidateExt.contains(where: { $0.isLetter })
            let rawStem = hasRealExt ? ns.deletingPathExtension : candExe
            let ext = hasRealExt ? candidateExt : ""
            let range = NSRange(location: 0, length: (rawStem as NSString).length)
            if let match = filenameVersionSuffixRegex.firstMatch(in: rawStem, options: [], range: range),
               match.numberOfRanges >= 2 {
                let prefix = (rawStem as NSString).substring(with: match.range(at: 1))
                let normPrefix = prefix.lowercased().replacingOccurrences(of: "_", with: "-")
                if normPrefix.count >= 4
                    && !genericCompanionNames.contains(normPrefix)
                    && !commonToolNames.contains(prefix.lowercased()) {
                    return ext.isEmpty ? "\(prefix)-*" : "\(prefix)-*.\(ext)"
                }
            }
            return candExe
        }

        // Branch B: Generic filename -> version/hash-wildcarded path rule with mandatory dedicated anchor
        let std = URL(fileURLWithPath: candPath).standardizedFileURL.path
        let tmpDir = URL(fileURLWithPath: NSTemporaryDirectory()).standardizedFileURL.path
        let tmpPrefix = tmpDir.hasSuffix("/") ? tmpDir : (tmpDir + "/")
        if std.hasPrefix("/tmp/") || std.hasPrefix("/private/tmp/") || std.hasPrefix(tmpPrefix) {
            return nil
        }

        let segments = std.split(separator: "/").map(String.init)
        guard segments.count >= 4 else { return nil }

        let userRootSegCount = countUserDataRootSegments(stdPath: std)
        var outSegs: [String] = []
        outSegs.reserveCapacity(segments.count)
        var hasDedicatedAnchor = false

        for i in 0..<segments.count {
            let seg = segments[i]
            let isLast = (i == segments.count - 1)
            if !isLast && i >= userRootSegCount && isVersionOrHashSegment(seg) {
                if outSegs.last != "*" {
                    outSegs.append("*")
                }
            } else {
                outSegs.append(seg)
                if !isLast && i >= userRootSegCount && !nonAnchorDirNames.contains(seg.lowercased()) {
                    hasDedicatedAnchor = true
                }
            }
        }

        guard hasDedicatedAnchor else { return nil }
        return "/" + outSegs.joined(separator: "/")
    }

    private static func isVersionOrHashSegment(_ segment: String) -> Bool {
        guard !segment.isEmpty else { return false }
        let range = NSRange(location: 0, length: (segment as NSString).length)
        if versionSegmentRegex.firstMatch(in: segment, options: [], range: range) != nil {
            return true
        }
        if hexHashOrUuidRegex.firstMatch(in: segment, options: [], range: range) != nil {
            return segment.contains(where: { $0 >= "0" && $0 <= "9" })
        }
        return false
    }

    private static func countUserDataRootSegments(stdPath: String) -> Int {
        let home = URL(fileURLWithPath: NSHomeDirectory()).standardizedFileURL.path
        let roots = [
            (home as NSString).appendingPathComponent("Library/Application Support"),
            (home as NSString).appendingPathComponent("Library/Caches"),
            home
        ]
        var best = 2
        for root in roots {
            let stdRoot = URL(fileURLWithPath: root).standardizedFileURL.path
            let prefix = stdRoot.hasSuffix("/") ? stdRoot : (stdRoot + "/")
            if stdPath.hasPrefix(prefix) {
                let count = stdRoot.split(separator: "/").count
                if count > best { best = count }
            }
        }
        return best
    }

    private static func isInsideUserAppDataOrCacheDir(_ stdPath: String) -> Bool {
        let home = URL(fileURLWithPath: NSHomeDirectory()).standardizedFileURL.path
        let appSupport = (home as NSString).appendingPathComponent("Library/Application Support/")
        let caches = (home as NSString).appendingPathComponent("Library/Caches/")
        if stdPath.hasPrefix(appSupport) || stdPath.hasPrefix(caches) {
            return true
        }
        let homePrefix = home.hasSuffix("/") ? home : (home + "/")
        if stdPath.hasPrefix(homePrefix) {
            let rest = stdPath.dropFirst(homePrefix.count)
            if rest.first == "." { return true }
        }
        return false
    }

    // MARK: - Brand Token Extraction & Matching

    static func extractBrandTokens(for entry: AppEntry) -> [String] {
        var tokens: [String] = []
        var seen = Set<String>()

        func collect(_ raw: String) {
            let parts = raw.components(separatedBy: CharacterSet(charactersIn: " .-_ /\\()[]"))
            for part in parts {
                let t = part.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
                guard t.count >= 4, !brandStopWords.contains(t) else { continue }
                if seen.insert(t).inserted {
                    tokens.append(t)
                }
            }
        }

        collect(entry.name)
        collect((entry.executableName as NSString).deletingPathExtension)
        collect(entry.bundleId)
        let bundleBase = URL(fileURLWithPath: entry.path).deletingPathExtension().lastPathComponent
        collect(bundleBase)
        return tokens
    }

    private static func extractPrimaryPrefix(_ mainExe: String) -> String {
        let stem = (mainExe as NSString).deletingPathExtension
        let parts = stem.components(separatedBy: CharacterSet(charactersIn: "-_. "))
        guard let firstRaw = parts.first else { return "" }
        let first = firstRaw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        guard first.count >= 4, !brandStopWords.contains(first), !genericCompanionNames.contains(first) else {
            return ""
        }
        return first
    }

    private static func matchesAnyBrandToken(_ text: String, brandTokens: [String]) -> Bool {
        guard !text.isEmpty, !brandTokens.isEmpty else { return false }
        let lower = text.lowercased()
        let segs = lower.components(separatedBy: CharacterSet(charactersIn: " .-_ /\\()"))

        for token in brandTokens {
            if token.count >= 5 {
                if lower.contains(token) { return true }
            } else if token.count == 4 {
                if segs.contains(token) { return true }
            }
        }
        return false
    }

    private static func matchesAnyBrandTokenInPathOrName(
        candPath: String,
        candExe: String,
        brandTokens: [String]
    ) -> Bool {
        guard !brandTokens.isEmpty else { return false }
        if matchesAnyBrandToken(candExe, brandTokens: brandTokens) { return true }

        var relDir = (candPath as NSString).deletingLastPathComponent
        let home = URL(fileURLWithPath: NSHomeDirectory()).standardizedFileURL.path
        let homePrefix = home.hasSuffix("/") ? home : (home + "/")
        if relDir.hasPrefix(homePrefix) {
            relDir = String(relDir.dropFirst(homePrefix.count))
        }
        guard !relDir.isEmpty else { return false }
        return matchesAnyBrandToken(relDir, brandTokens: brandTokens)
    }

    // MARK: - Glob Matcher (Iterative Two-Pointer, Matches ProxyBridge AppProxyProvider.swift)

    static func matchesRulePattern(_ pattern: String, fullPath: String, exeName: String) -> Bool {
        let p = pattern.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !p.isEmpty else { return false }
        if p.contains("/") || p.contains("\\") {
            guard !fullPath.isEmpty else { return false }
            let normP = p.replacingOccurrences(of: "\\", with: "/")
            let normPath = fullPath.replacingOccurrences(of: "\\", with: "/")
            return wildcardMatchIgnoreCase(pattern: normP, text: normPath)
        }
        guard !exeName.isEmpty else { return false }
        return wildcardMatchIgnoreCase(pattern: p, text: exeName)
    }

    static func matchesAnyPattern(_ patterns: [String], fullPath: String, exeName: String) -> Bool {
        for pat in patterns {
            if matchesRulePattern(pat, fullPath: fullPath, exeName: exeName) {
                return true
            }
        }
        return false
    }

    static func wildcardMatchIgnoreCase(pattern: String, text: String) -> Bool {
        let pChars = Array(pattern.lowercased())
        let tChars = Array(text.lowercased())
        var pi = 0
        var ti = 0
        var starIdx = -1
        var matchIdx = 0

        while ti < tChars.count {
            if pi < pChars.count && pChars[pi] == tChars[ti] {
                pi += 1
                ti += 1
            } else if pi < pChars.count && pChars[pi] == "*" {
                starIdx = pi
                matchIdx = ti
                pi += 1
            } else if starIdx != -1 {
                pi = starIdx + 1
                matchIdx += 1
                ti = matchIdx
            } else {
                return false
            }
        }

        while pi < pChars.count && pChars[pi] == "*" {
            pi += 1
        }
        return pi == pChars.count
    }

    // MARK: - Helper Classifiers

    private static func normalizeCompanionStem(_ exeName: String) -> String {
        let stem = (exeName as NSString).deletingPathExtension
        return stem.trimmingCharacters(in: .whitespacesAndNewlines)
            .lowercased()
            .replacingOccurrences(of: "_", with: "-")
    }

    private static func isProxyInfraName(_ exeName: String) -> Bool {
        let stem = (exeName as NSString).deletingPathExtension
        for w in proxyInfraWildcards {
            if wildcardMatchIgnoreCase(pattern: w, text: stem)
                || wildcardMatchIgnoreCase(pattern: w, text: exeName) {
                return true
            }
        }
        return false
    }

    private static func isInstallerOrUpdaterName(_ exeName: String) -> Bool {
        let stem = (exeName as NSString).deletingPathExtension
        for w in installerUpdaterWildcards {
            if wildcardMatchIgnoreCase(pattern: w, text: stem)
                || wildcardMatchIgnoreCase(pattern: w, text: exeName) {
                return true
            }
        }
        return false
    }

    private static func isCommonToolName(_ exeName: String) -> Bool {
        let stem = (exeName as NSString).deletingPathExtension.lowercased()
        return commonToolNames.contains(stem)
    }

    private static func isShellOrRuntimePruneNode(_ exeName: String) -> Bool {
        let stem = (exeName as NSString).deletingPathExtension.lowercased()
        return shellOrRuntimePruneNames.contains(stem)
    }

    private static func containsExactIgnoreCase(_ list: [String], _ target: String) -> Bool {
        for item in list {
            if item.caseInsensitiveCompare(target) == .orderedSame {
                return true
            }
        }
        return false
    }

    private static func splitPatternList(_ joined: String) -> [String] {
        joined
            .split(whereSeparator: { $0 == ";" || $0 == "," || $0.isNewline })
            .map { String($0).trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
    }
}
