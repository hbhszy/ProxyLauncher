import AppKit
import CommonCrypto
import Darwin
import Foundation
import SystemConfiguration

final class IconCache {
    static let shared = IconCache()
    private var cache: [String: NSImage] = [:]
    private let lock = NSLock()

    func icon(forPath path: String) -> NSImage {
        lock.lock()
        if let existing = cache[path] {
            lock.unlock()
            return existing
        }
        lock.unlock()

        let img = NSWorkspace.shared.icon(forFile: path)
        img.size = NSSize(width: 64, height: 64)

        lock.lock()
        cache[path] = img
        lock.unlock()
        return img
    }
}

enum TunDetector {
    /// 检测当前是否存在活跃的代理 TUN 虚拟网卡（如 Clash / Mihomo / FlClash / Surge / Sing-box 等）。
    /// 返回接口名（如 "utun5"），若无活跃代理 TUN 则返回 nil。
    /// 自动排除 macOS 系统自带的无 IPv4 utun 接口以及 Tailscale (100.64.0.0/10)。
    static func detectActiveTunAdapter() -> String? {
        var ifaddrPtr: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&ifaddrPtr) == 0, let firstAddr = ifaddrPtr else {
            return nil
        }
        defer { freeifaddrs(firstAddr) }

        var candidates: [String] = []
        var seenCandidates = Set<String>()

        var ptr: UnsafeMutablePointer<ifaddrs>? = firstAddr
        while let current = ptr {
            let iface = current.pointee
            ptr = iface.ifa_next

            guard let cName = iface.ifa_name, let sa = iface.ifa_addr else { continue }
            guard sa.pointee.sa_family == UInt8(AF_INET) else { continue }

            let flags = Int32(iface.ifa_flags)
            guard (flags & IFF_UP) != 0,
                  (flags & IFF_RUNNING) != 0,
                  (flags & IFF_LOOPBACK) == 0 else {
                continue
            }

            let name = String(cString: cName)
            let lowerName = name.lowercased()
            guard lowerName.hasPrefix("utun") || lowerName.hasPrefix("tun") else {
                continue
            }

            let sin = sa.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { $0.pointee }
            let ip = UInt32(bigEndian: sin.sin_addr.s_addr)
            if ip == 0 { continue }

            let b0 = (ip >> 24) & 0xFF
            let b1 = (ip >> 16) & 0xFF
            let b2 = (ip >> 8) & 0xFF
            let b3 = ip & 0xFF

            // 排除回环、链路本地、Tailscale / CGNAT (100.64.0.0/10)
            if b0 == 127 { continue }
            if b0 == 169 && b1 == 254 { continue }
            if b0 == 100 && b1 >= 64 && b1 <= 127 { continue }

            // 高置信度命中：Clash / Mihomo / FlClash / Surge / Stash 常用 TUN 网段 198.18.0.0/15
            if b0 == 198 && (b1 == 18 || b1 == 19) {
                return name
            }

            // 高置信度命中：sing-box / Hiddify / NekoBox 常用 TUN 网关 172.18.0.1 / 172.19.0.1
            if b0 == 172 && (b1 == 18 || b1 == 19) && b2 == 0 && b3 <= 2 {
                return name
            }

            if seenCandidates.insert(name).inserted {
                candidates.append(name)
            }
        }

        // 若存在其他自定义网段的活跃 utun/tun 接口，检查路由表是否接管了全局流量
        if !candidates.isEmpty {
            return detectTunByRoutingTable(candidates: Set(candidates))
        }

        return nil
    }

    private static func detectTunByRoutingTable(candidates: Set<String>) -> String? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/sbin/netstat")
        process.arguments = ["-rn", "-f", "inet"]

        let outPipe = Pipe()
        process.standardOutput = outPipe
        process.standardError = Pipe()

        do {
            try process.run()
        } catch {
            return nil
        }

        let data = outPipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0,
              let output = String(data: data, encoding: .utf8) else {
            return nil
        }

        var splitLowMatches = Set<String>()
        var splitHighMatches = Set<String>()

        for rawLine in output.split(separator: "\n") {
            let cols = rawLine.split(whereSeparator: { $0 == " " || $0 == "\t" })
            guard cols.count >= 4 else { continue }
            let dest = String(cols[0])
            let flags = String(cols[2])
            let netif = String(cols[3])

            guard candidates.contains(netif) else { continue }

            // 排除仅针对单网卡作用域的 IFSCOPE 路由（标志位含 "I"）
            if flags.contains("I") { continue }

            if dest == "default" {
                return netif
            }
            if dest == "0/1" || dest == "0.0.0.0/1" {
                splitLowMatches.insert(netif)
            } else if dest == "128.0/1" || dest == "128.0.0.0/1" {
                splitHighMatches.insert(netif)
            }
        }

        if let matched = splitLowMatches.intersection(splitHighMatches).sorted().first {
            return matched
        }
        return nil
    }
}

final class NetworkChangeMonitor {
    private var store: SCDynamicStore?
    private let queue = DispatchQueue(label: "com.proxylauncher.app.networkMonitor", qos: .utility)
    private let onChange: () -> Void

    init(onChange: @escaping () -> Void) {
        self.onChange = onChange
    }

    func start() {
        guard store == nil else { return }

        var context = SCDynamicStoreContext(
            version: 0,
            info: Unmanaged.passUnretained(self).toOpaque(),
            retain: nil,
            release: nil,
            copyDescription: nil
        )

        let callback: SCDynamicStoreCallBack = { _, _, info in
            guard let info else { return }
            let monitor = Unmanaged<NetworkChangeMonitor>.fromOpaque(info).takeUnretainedValue()
            monitor.onChange()
        }

        guard let dynamicStore = SCDynamicStoreCreate(
            nil,
            "com.proxylauncher.app.NetworkMonitor" as CFString,
            callback,
            &context
        ) else {
            return
        }

        let patterns: [CFString] = [
            "State:/Network/Interface/.*/IPv4" as CFString,
            "State:/Network/Global/IPv4" as CFString
        ]
        SCDynamicStoreSetNotificationKeys(dynamicStore, nil, patterns as CFArray)
        SCDynamicStoreSetDispatchQueue(dynamicStore, queue)
        self.store = dynamicStore
    }

    func stop() {
        guard let dynamicStore = store else { return }
        SCDynamicStoreSetDispatchQueue(dynamicStore, nil)
        store = nil
    }

    deinit {
        stop()
    }
}

enum ProxyProbe {
    /// 非阻塞 TCP 连通性检测，超时 700ms，不拉起任何外部子进程
    static func check(rawURL: String) async -> ProxyStatus {
        guard let parsed = ProxyURLParser.parseHostPort(rawURL) else {
            return .invalid("代理地址格式无效")
        }

        let reachable = await withCheckedContinuation { continuation in
            DispatchQueue.global(qos: .userInitiated).async {
                let ok = tcpCanConnect(host: parsed.host, port: parsed.port, timeoutMs: 700)
                continuation.resume(returning: ok)
            }
        }

        return reachable
            ? .online(host: parsed.host, port: parsed.port)
            : .offline(host: parsed.host, port: parsed.port)
    }

    private static func tcpCanConnect(host: String, port: Int, timeoutMs: Int32) -> Bool {
        var hints = addrinfo(
            ai_flags: 0,
            ai_family: AF_UNSPEC,
            ai_socktype: SOCK_STREAM,
            ai_protocol: IPPROTO_TCP,
            ai_addrlen: 0,
            ai_canonname: nil,
            ai_addr: nil,
            ai_next: nil
        )
        var res: UnsafeMutablePointer<addrinfo>?
        let status = getaddrinfo(host, String(port), &hints, &res)
        guard status == 0, let firstAddr = res else {
            return false
        }
        defer { freeaddrinfo(firstAddr) }

        var ptr: UnsafeMutablePointer<addrinfo>? = firstAddr
        while let current = ptr {
            let sock = socket(current.pointee.ai_family, current.pointee.ai_socktype, current.pointee.ai_protocol)
            if sock >= 0 {
                let flags = fcntl(sock, F_GETFL, 0)
                _ = fcntl(sock, F_SETFL, flags | O_NONBLOCK)

                let connectResult = connect(sock, current.pointee.ai_addr, current.pointee.ai_addrlen)
                if connectResult == 0 {
                    close(sock)
                    return true
                }

                if errno == EINPROGRESS {
                    var pfd = pollfd(fd: sock, events: Int16(POLLOUT), revents: 0)
                    let pollResult = poll(&pfd, 1, timeoutMs)
                    if pollResult > 0 && (pfd.revents & Int16(POLLOUT)) != 0 {
                        var soError: Int32 = 0
                        var len = socklen_t(MemoryLayout<Int32>.size)
                        if getsockopt(sock, SOL_SOCKET, SO_ERROR, &soError, &len) == 0 && soError == 0 {
                            close(sock)
                            return true
                        }
                    }
                }
                close(sock)
            }
            ptr = current.pointee.ai_next
        }
        return false
    }
}

enum AppScanner {
    private static let selfBundleId = Bundle.main.bundleIdentifier ?? "com.proxylauncher.app"

    static func scan(
        pinnedPaths: Set<String>,
        customAppPaths: [String],
        runningPaths: Set<String>,
        runningBundleIds: Set<String>,
        proxiedPaths: Set<String>,
        proxyBridgeSelectedPaths: Set<String>
    ) -> [AppEntry] {
        let fm = FileManager.default
        var discovered: [String: Bool] = [:] // path -> isCustomAdded

        let scanRoots = [
            "/Applications",
            (NSHomeDirectory() as NSString).appendingPathComponent("Applications")
        ]

        for root in scanRoots {
            guard fm.fileExists(atPath: root),
                  let items = try? fm.contentsOfDirectory(atPath: root) else {
                continue
            }
            for item in items {
                if item.hasPrefix(".") { continue }
                let fullPath = (root as NSString).appendingPathComponent(item)
                if item.hasSuffix(".app") {
                    let std = URL(fileURLWithPath: fullPath).standardizedFileURL.path
                    discovered[std] = false
                } else {
                    // 向下多扫一层子目录（如 Setapp、JetBrains 等），跳过 Utilities
                    if item == "Utilities" { continue }
                    var isDir: ObjCBool = false
                    if fm.fileExists(atPath: fullPath, isDirectory: &isDir), isDir.boolValue,
                       let subItems = try? fm.contentsOfDirectory(atPath: fullPath) {
                        for sub in subItems where sub.hasSuffix(".app") {
                            let subPath = (fullPath as NSString).appendingPathComponent(sub)
                            let std = URL(fileURLWithPath: subPath).standardizedFileURL.path
                            discovered[std] = false
                        }
                    }
                }
            }
        }

        for rawCustom in customAppPaths {
            let std = URL(fileURLWithPath: rawCustom).standardizedFileURL.path
            if fm.fileExists(atPath: std), std.hasSuffix(".app") {
                if discovered[std] == nil {
                    discovered[std] = true
                }
            }
        }

        var entries: [AppEntry] = []
        entries.reserveCapacity(discovered.count)

        for (path, isCustom) in discovered {
            guard let bundle = Bundle(path: path) else { continue }
            let bundleId = bundle.bundleIdentifier ?? ""
            if bundleId == selfBundleId || bundleId == "com.interceptsuite.ProxyBridge" { continue }

            let fileBaseName = URL(fileURLWithPath: path).deletingPathExtension().lastPathComponent
            let executableName = (bundle.object(forInfoDictionaryKey: "CFBundleExecutable") as? String)
                ?? fileBaseName
            var displayName = fm.displayName(atPath: path).trimmingCharacters(in: .whitespacesAndNewlines)
            if displayName.hasSuffix(".app") {
                displayName = String(displayName.dropLast(4))
            }
            if displayName.isEmpty {
                displayName = fileBaseName
            }

            let isChromium = detectChromiumOrElectron(at: path, bundleId: bundleId)
            let isAntigravity = bundleId.lowercased().contains("antigravity")
                || fileBaseName.lowercased().contains("antigravity")

            let isRunning = runningPaths.contains(path) || (!bundleId.isEmpty && runningBundleIds.contains(bundleId))
            let isProxied = isRunning && proxiedPaths.contains(path)

            entries.append(
                AppEntry(
                    id: path,
                    path: path,
                    name: displayName,
                    bundleId: bundleId,
                    executableName: executableName,
                    isChromiumBased: isChromium,
                    isAntigravity: isAntigravity,
                    isCustomAdded: isCustom,
                    isPinned: pinnedPaths.contains(path),
                    isRunning: isRunning,
                    isProxiedByUs: isProxied,
                    isProxyBridgeSelected: proxyBridgeSelectedPaths.contains(path)
                )
            )
        }

        return entries.sorted { lhs, rhs in
            if lhs.isPinned != rhs.isPinned { return lhs.isPinned }
            return lhs.name.localizedCaseInsensitiveCompare(rhs.name) == .orderedAscending
        }
    }

    private static func detectChromiumOrElectron(at appPath: String, bundleId: String) -> Bool {
        let fm = FileManager.default
        let frameworksDir = (appPath as NSString).appendingPathComponent("Contents/Frameworks")
        if let frameworks = try? fm.contentsOfDirectory(atPath: frameworksDir) {
            for item in frameworks {
                let lower = item.lowercased()
                if lower.contains("electron framework")
                    || lower.contains("chromium embedded framework")
                    || lower.contains("google chrome framework")
                    || lower.contains("microsoft edge framework")
                    || lower.contains("brave browser framework")
                    || lower.contains("arc framework")
                    || lower.contains("vivaldi framework") {
                    return true
                }
            }
        }
        let lowerId = bundleId.lowercased()
        let knownChromiumIds = [
            "com.google.chrome",
            "com.microsoft.edgemac",
            "com.brave.browser",
            "company.thebrowser.browser",
            "com.vivaldi.vivaldi",
            "com.operasoftware.opera"
        ]
        return knownChromiumIds.contains(where: { lowerId.hasPrefix($0) })
    }
}

enum LaunchResult {
    case launched
    case failed(String)
    case timeoutWaitingForQuit
}

enum AppLauncher {
    static func runningApps(matching entry: AppEntry) -> [NSRunningApplication] {
        let stdPath = URL(fileURLWithPath: entry.path).standardizedFileURL.path
        return NSWorkspace.shared.runningApplications.filter { app in
            if app.isTerminated { return false }
            if let appPath = app.bundleURL?.standardizedFileURL.path, appPath == stdPath {
                return true
            }
            if !entry.bundleId.isEmpty, app.bundleIdentifier == entry.bundleId {
                return true
            }
            return false
        }
    }

    static func snapshotRunningApps() -> (paths: Set<String>, bundleIds: Set<String>) {
        var paths = Set<String>()
        var bundleIds = Set<String>()
        for app in NSWorkspace.shared.runningApplications where !app.isTerminated {
            if let url = app.bundleURL {
                paths.insert(url.standardizedFileURL.path)
            }
            if let bid = app.bundleIdentifier, !bid.isEmpty {
                bundleIds.insert(bid)
            }
        }
        return (paths, bundleIds)
    }

    static func quitApp(
        _ entry: AppEntry,
        force: Bool = false,
        cleanupContext: CompanionCleanupContext? = nil
    ) async -> Bool {
        let targets = runningApps(matching: entry)
        if targets.isEmpty { return true }

        var companionTargets: [CompanionQuitTarget] = []
        if let ctx = cleanupContext {
            let mainPids = targets.map { $0.processIdentifier }.filter { $0 > 0 }
            companionTargets = await Task.detached(priority: .utility) {
                CompanionDiscovery.snapshotCompanionTargetsForQuit(
                    entry: entry,
                    mainPids: mainPids,
                    cleanupCtx: ctx
                )
            }.value
        }

        for app in targets {
            if force {
                app.forceTerminate()
            } else {
                app.terminate()
            }
        }

        // Electron / 大型桌面应用清理后台进程常需 4-6 秒，放宽到 8 秒避免误报
        let maxAttempts = force ? 30 : 80 // 3.0s / 8.0s
        for attempt in 0..<maxAttempts {
            try? await Task.sleep(nanoseconds: 100_000_000)
            let remaining = runningApps(matching: entry)
            if remaining.isEmpty {
                // 给 Electron 单实例锁和子进程（如 language_server）一点清理时间
                try? await Task.sleep(nanoseconds: 350_000_000)
                if !companionTargets.isEmpty {
                    await cleanupResidualCompanions(companionTargets, force: force)
                }
                return true
            }
            // 第 3 秒时若仍在运行，再补发一次 terminate
            if !force && attempt == 30 {
                for app in remaining {
                    app.terminate()
                }
            }
        }
        let exited = runningApps(matching: entry).isEmpty
        if exited && !companionTargets.isEmpty {
            await cleanupResidualCompanions(companionTargets, force: force)
        }
        return exited
    }

    private static func cleanupResidualCompanions(_ targets: [CompanionQuitTarget], force: Bool) async {
        let alive = targets.filter { isSameProcessStillAlive($0) }
        guard !alive.isEmpty else { return }

        for target in alive {
            kill(target.pid, SIGTERM)
        }

        // Best-effort bounded wait (~1.2s); escalate to SIGKILL only when force == true
        for attempt in 0..<12 {
            try? await Task.sleep(nanoseconds: 100_000_000)
            var anyAlive = false
            for target in alive {
                if isSameProcessStillAlive(target) {
                    anyAlive = true
                    if force && attempt == 6 {
                        kill(target.pid, SIGKILL)
                    }
                }
            }
            if !anyAlive { break }
        }
    }

    private static func isSameProcessStillAlive(_ target: CompanionQuitTarget) -> Bool {
        guard target.pid > 0 else { return false }
        let currentPath = CompanionDiscovery.processPath(for: target.pid)
        guard !currentPath.isEmpty, currentPath == target.imagePath else { return false }
        if target.startTimeUs > 0 {
            let currentStart = CompanionDiscovery.processStartTimeUs(for: target.pid)
            if currentStart > 0 && currentStart != target.startTimeUs {
                return false
            }
        }
        return true
    }

    static func launch(
        entry: AppEntry,
        useProxy: Bool,
        globalConfig: ProxyConfig,
        perApp: PerAppConfig,
        restartIfRunning: Bool,
        forceQuit: Bool = false,
        cleanupContext: CompanionCleanupContext? = nil
    ) async -> LaunchResult {
        if restartIfRunning && !runningApps(matching: entry).isEmpty {
            let exited = await quitApp(entry, force: forceQuit, cleanupContext: cleanupContext)
            if !exited {
                return .timeoutWaitingForQuit
            }
        }

        var args: [String] = ["-na", entry.path]

        if useProxy {
            let rawProxy = perApp.customProxyURL.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                ? globalConfig.proxyURL
                : perApp.customProxyURL
            guard let parsed = ProxyURLParser.parseHostPort(rawProxy) else {
                return .failed("代理地址格式无效：\(rawProxy)")
            }
            let proxyURL = parsed.normalized
            let noProxy = globalConfig.noProxy.trimmingCharacters(in: .whitespacesAndNewlines)

            var envPairs: [(String, String)] = [
                ("HTTP_PROXY", proxyURL),
                ("HTTPS_PROXY", proxyURL),
                ("ALL_PROXY", proxyURL),
                ("http_proxy", proxyURL),
                ("https_proxy", proxyURL),
                ("all_proxy", proxyURL)
            ]

            if !noProxy.isEmpty {
                envPairs.append(("NO_PROXY", noProxy))
                envPairs.append(("no_proxy", noProxy))
            }

            if globalConfig.injectAgyGatewayProxy || entry.isAntigravity {
                envPairs.append(("AGY_LLM_GATEWAY_PROXY_URL", proxyURL))
            }

            envPairs.append(contentsOf: ProxyURLParser.parseExtraEnv(perApp.extraEnvText))

            for (key, value) in envPairs {
                args.append("--env")
                args.append("\(key)=\(value)")
            }

            var appArgs: [String] = []
            let shouldAddChromiumFlags: Bool
            switch perApp.chromiumFlagMode {
            case .auto:
                shouldAddChromiumFlags = globalConfig.autoChromiumFlags && entry.isChromiumBased
            case .forceOn:
                shouldAddChromiumFlags = true
            case .forceOff:
                shouldAddChromiumFlags = false
            }

            if shouldAddChromiumFlags {
                appArgs.append("--proxy-server=\(proxyURL)")
                let bypass = ProxyURLParser.chromiumBypassList(from: noProxy)
                if !bypass.isEmpty {
                    appArgs.append("--proxy-bypass-list=\(bypass)")
                }
            }

            appArgs.append(contentsOf: ProxyURLParser.parseExtraArgs(perApp.extraArgsText))

            if !appArgs.isEmpty {
                args.append("--args")
                args.append(contentsOf: appArgs)
            }
        } else {
            // 直连启动：显式清空代理环境变量，避免继承外部遗留设置
            let clearKeys = [
                "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY",
                "http_proxy", "https_proxy", "all_proxy",
                "AGY_LLM_GATEWAY_PROXY_URL"
            ]
            for key in clearKeys {
                args.append("--env")
                args.append("\(key)=")
            }
            let extraArgs = ProxyURLParser.parseExtraArgs(perApp.extraArgsText)
            if !extraArgs.isEmpty {
                args.append("--args")
                args.append(contentsOf: extraArgs)
            }
        }

        return await runOpenProcess(arguments: args)
    }

    private static func runOpenProcess(arguments: [String]) async -> LaunchResult {
        await withCheckedContinuation { continuation in
            DispatchQueue.global(qos: .userInitiated).async {
                let process = Process()
                process.executableURL = URL(fileURLWithPath: "/usr/bin/open")
                process.arguments = arguments

                // 清理可能从 Electron/Node 宿主终端继承来的污染变量，防止目标 Electron 应用被当成 Node 进程启动失败
                var cleanEnv = ProcessInfo.processInfo.environment
                let stripExactKeys = [
                    "ELECTRON_RUN_AS_NODE",
                    "ELECTRON_NO_ASAR",
                    "NODE_OPTIONS",
                    "__CFBundleIdentifier"
                ]
                for key in stripExactKeys {
                    cleanEnv.removeValue(forKey: key)
                }
                for key in cleanEnv.keys where key.hasPrefix("DSH_") {
                    cleanEnv.removeValue(forKey: key)
                }
                process.environment = cleanEnv

                let errPipe = Pipe()
                process.standardError = errPipe
                process.standardOutput = Pipe()

                do {
                    try process.run()
                    process.waitUntilExit()
                    if process.terminationStatus == 0 {
                        continuation.resume(returning: .launched)
                    } else {
                        let data = errPipe.fileHandleForReading.readDataToEndOfFile()
                        let errMsg = String(data: data, encoding: .utf8)?
                            .trimmingCharacters(in: .whitespacesAndNewlines) ?? "启动失败（退出码 \(process.terminationStatus)）"
                        continuation.resume(returning: .failed(errMsg))
                    }
                } catch {
                    continuation.resume(returning: .failed(error.localizedDescription))
                }
            }
        }
    }
}

enum LaunchAtLoginManager {
    private static var label: String {
        Bundle.main.bundleIdentifier ?? "com.proxylauncher.app"
    }

    private static var allKnownLabels: [String] {
        let list = [label, "com.proxylauncher.app"]
        var seen = Set<String>()
        return list.filter { seen.insert($0).inserted }
    }

    private static func plistURL(for agentLabel: String) -> URL {
        URL(fileURLWithPath: NSHomeDirectory())
            .appendingPathComponent("Library/LaunchAgents/\(agentLabel).plist")
    }

    static var isEnabled: Bool {
        let fm = FileManager.default
        return allKnownLabels.contains { fm.fileExists(atPath: plistURL(for: $0).path) }
    }

    static var isRunningFromInstalledLocation: Bool {
        let bundlePath = Bundle.main.bundleURL.standardizedFileURL.path
        let userApps = URL(fileURLWithPath: NSHomeDirectory())
            .appendingPathComponent("Applications/ProxyLauncher.app").standardizedFileURL.path
        return bundlePath == "/Applications/ProxyLauncher.app" || bundlePath == userApps
    }

    /// 如果已开启开机自启且当前运行于标准安装路径，自动校准旧路径/旧 label 并补充 --minimized
    static func syncPathIfInstalled() {
        guard isEnabled, isRunningFromInstalledLocation else { return }
        let fm = FileManager.default
        let currentURL = plistURL(for: label)
        let currentExec = Bundle.main.executablePath ?? "/Applications/ProxyLauncher.app/Contents/MacOS/ProxyLauncher"

        let hasLegacyOnly = allKnownLabels.contains { $0 != label && fm.fileExists(atPath: plistURL(for: $0).path) }
        var needsRewrite = hasLegacyOnly || !fm.fileExists(atPath: currentURL.path)

        if !needsRewrite,
           let data = try? Data(contentsOf: currentURL),
           let dict = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil) as? [String: Any],
           let args = dict["ProgramArguments"] as? [String] {
            if args.first != currentExec || !args.contains("--minimized") {
                needsRewrite = true
            }
        }

        if needsRewrite {
            _ = setEnabled(true)
        }
    }

    static func setEnabled(_ enabled: Bool) -> Result<Void, Error> {
        let fm = FileManager.default
        let targetURL = plistURL(for: label)
        if enabled {
            let dir = targetURL.deletingLastPathComponent()
            do {
                if !fm.fileExists(atPath: dir.path) {
                    try fm.createDirectory(at: dir, withIntermediateDirectories: true)
                }
                let execPath = Bundle.main.executablePath ?? "/Applications/ProxyLauncher.app/Contents/MacOS/ProxyLauncher"
                let plist: [String: Any] = [
                    "Label": label,
                    "ProgramArguments": [execPath, "--minimized"],
                    "RunAtLoad": true,
                    "KeepAlive": false
                ]
                let data = try PropertyListSerialization.data(fromPropertyList: plist, format: .xml, options: 0)
                try data.write(to: targetURL, options: .atomic)

                // 清理旧版本不同 Bundle ID 留下的重复 LaunchAgent
                for oldLabel in allKnownLabels where oldLabel != label {
                    let oldURL = plistURL(for: oldLabel)
                    if fm.fileExists(atPath: oldURL.path) {
                        try? fm.removeItem(at: oldURL)
                    }
                }
                return .success(())
            } catch {
                return .failure(error)
            }
        } else {
            do {
                for known in allKnownLabels {
                    let url = plistURL(for: known)
                    if fm.fileExists(atPath: url.path) {
                        try fm.removeItem(at: url)
                    }
                }
                return .success(())
            } catch {
                return .failure(error)
            }
        }
    }
}

// MARK: - 自动更新检查与原地热替换

enum UpdateCheckResult: Sendable {
    case upToDate
    case available(UpdateReleaseInfo)
    case failed(String)
}

struct UpdateError: LocalizedError, Sendable {
    let message: String
    var errorDescription: String? { message }
}

private final class TrustedRedirectSessionDelegate: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    private let lock = NSLock()
    private let urlValidator: @Sendable (String) -> Bool
    private var rejectedError: UpdateError?

    init(urlValidator: @escaping @Sendable (String) -> Bool = { AppUpdater.isTrustedGitHubURL($0) }) {
        self.urlValidator = urlValidator
    }

    func currentError() -> UpdateError? {
        lock.lock()
        defer { lock.unlock() }
        return rejectedError
    }

    func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest,
        completionHandler: @escaping (URLRequest?) -> Void
    ) {
        if let target = request.url?.absoluteString, urlValidator(target) {
            completionHandler(request)
        } else {
            let host = request.url?.host ?? "unknown"
            lock.lock()
            rejectedError = UpdateError(message: "更新请求被重定向到不受信任的地址（\(host)）")
            lock.unlock()
            completionHandler(nil)
            task.cancel()
        }
    }
}

private final class UpdateDownloadSessionDelegate: NSObject, URLSessionDownloadDelegate, @unchecked Sendable {
    private let destinationURL: URL
    private let fallbackTotalBytes: Int64
    private let onProgress: @Sendable (Double, Int64, Int64) -> Void
    private let lock = NSLock()
    private var continuation: CheckedContinuation<URL, Error>?
    private var lastReportTime: Date = .distantPast
    private var moveError: Error?
    private var redirectError: UpdateError?

    init(
        destinationURL: URL,
        fallbackTotalBytes: Int64,
        onProgress: @escaping @Sendable (Double, Int64, Int64) -> Void
    ) {
        self.destinationURL = destinationURL
        self.fallbackTotalBytes = fallbackTotalBytes
        self.onProgress = onProgress
    }

    func attachContinuation(_ cont: CheckedContinuation<URL, Error>) {
        lock.lock()
        continuation = cont
        lock.unlock()
    }

    func finishOnce(_ result: Result<URL, Error>) {
        lock.lock()
        let cont = continuation
        continuation = nil
        lock.unlock()
        guard let cont else { return }
        switch result {
        case let .success(url):
            cont.resume(returning: url)
        case let .failure(err):
            cont.resume(throwing: err)
        }
    }

    func urlSession(
        _ session: URLSession,
        downloadTask: URLSessionDownloadTask,
        didWriteData bytesWritten: Int64,
        totalBytesWritten: Int64,
        totalBytesExpectedToWrite: Int64
    ) {
        let now = Date()
        lock.lock()
        let shouldReport = now.timeIntervalSince(lastReportTime) >= 0.12
        if shouldReport {
            lastReportTime = now
        }
        lock.unlock()
        guard shouldReport else { return }

        let total = totalBytesExpectedToWrite > 0 ? totalBytesExpectedToWrite : fallbackTotalBytes
        let progress = total > 0 ? min(1.0, max(0.0, Double(totalBytesWritten) / Double(total))) : 0.0
        onProgress(progress, totalBytesWritten, total)
    }

    func urlSession(
        _ session: URLSession,
        downloadTask: URLSessionDownloadTask,
        didFinishDownloadingTo location: URL
    ) {
        let fm = FileManager.default
        do {
            if fm.fileExists(atPath: destinationURL.path) {
                try fm.removeItem(at: destinationURL)
            }
            try fm.moveItem(at: location, to: destinationURL)
            let attrs = try? fm.attributesOfItem(atPath: destinationURL.path)
            let finalSize = (attrs?[.size] as? NSNumber)?.int64Value ?? fallbackTotalBytes
            onProgress(1.0, finalSize, max(finalSize, fallbackTotalBytes))
        } catch {
            lock.lock()
            moveError = error
            lock.unlock()
        }
    }

    func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest,
        completionHandler: @escaping (URLRequest?) -> Void
    ) {
        if let target = request.url?.absoluteString, AppUpdater.isTrustedGitHubURL(target) {
            completionHandler(request)
        } else {
            let host = request.url?.host ?? "unknown"
            lock.lock()
            redirectError = UpdateError(message: "更新下载被重定向到不受信任的地址（\(host)）")
            lock.unlock()
            completionHandler(nil)
            task.cancel()
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        lock.lock()
        let redirErr = redirectError
        lock.unlock()
        if let redirErr {
            finishOnce(.failure(redirErr))
            return
        }

        if let error {
            let nsErr = error as NSError
            if nsErr.domain == NSURLErrorDomain && nsErr.code == NSURLErrorCancelled {
                finishOnce(.failure(CancellationError()))
            } else {
                finishOnce(.failure(UpdateError(message: "下载失败：\(error.localizedDescription)")))
            }
            return
        }

        if let finalURL = task.response?.url?.absoluteString, !AppUpdater.isTrustedGitHubURL(finalURL) {
            finishOnce(.failure(UpdateError(message: "更新下载最终地址不受信任")))
            return
        }

        if let httpResp = task.response as? HTTPURLResponse, !(200...299).contains(httpResp.statusCode) {
            finishOnce(.failure(UpdateError(message: "下载返回异常（HTTP \(httpResp.statusCode)）")))
            return
        }

        lock.lock()
        let err = moveError
        lock.unlock()
        if let err {
            finishOnce(.failure(UpdateError(message: "保存下载文件失败：\(err.localizedDescription)")))
        } else {
            finishOnce(.success(destinationURL))
        }
    }
}

private final class ActiveDownloadTaskBox: @unchecked Sendable {
    private let lock = NSLock()
    private var task: URLSessionDownloadTask?
    private var cancelled = false

    func set(_ task: URLSessionDownloadTask) {
        lock.lock()
        let alreadyCancelled = cancelled
        self.task = task
        lock.unlock()
        if alreadyCancelled {
            task.cancel()
        }
    }

    func cancel() {
        lock.lock()
        cancelled = true
        let current = task
        lock.unlock()
        current?.cancel()
    }
}

enum AppUpdater {
    static let latestReleaseAPIURL = "https://api.github.com/repos/hbhszy/ProxyLauncher/releases/latest"
    static let releasesPageURL = "https://github.com/hbhszy/ProxyLauncher/releases/latest"

    static var currentVersion: String {
        if let raw = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String, !raw.isEmpty {
            return normalizeVersion(raw)
        }
        return "1.2.1"
    }

    static func parseValidVersion(_ raw: String) -> String? {
        var s = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !s.isEmpty else { return nil }
        if s.hasPrefix("v") || s.hasPrefix("V") {
            s.removeFirst()
        }
        if let idx = s.firstIndex(where: { $0 == "-" || $0 == "+" || $0 == "_" }) {
            s = String(s[..<idx])
        }
        s = s.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !s.isEmpty else { return nil }

        let segments = s.split(separator: ".", omittingEmptySubsequences: false)
        guard !segments.isEmpty else { return nil }

        guard let major = Int(segments[0]), major >= 0 else { return nil }
        let minor: Int
        if segments.count > 1 {
            guard let m = Int(segments[1]), m >= 0 else { return nil }
            minor = m
        } else {
            minor = 0
        }
        let patch: Int
        if segments.count > 2 {
            guard let p = Int(segments[2]), p >= 0 else { return nil }
            patch = p
        } else {
            patch = 0
        }
        guard !(major == 0 && minor == 0 && patch == 0) else { return nil }
        return "\(major).\(minor).\(patch)"
    }

    static func normalizeVersion(_ raw: String) -> String {
        parseValidVersion(raw) ?? "0.0.0"
    }

    static func majorVersion(_ raw: String) -> Int {
        let parts = normalizeVersion(raw).split(separator: ".").map { Int($0) ?? 0 }
        return parts.first ?? 0
    }

    static func compareVersions(_ lhs: String, _ rhs: String) -> Int {
        let a = normalizeVersion(lhs).split(separator: ".").map { Int($0) ?? 0 }
        let b = normalizeVersion(rhs).split(separator: ".").map { Int($0) ?? 0 }
        for i in 0..<3 {
            let av = i < a.count ? a[i] : 0
            let bv = i < b.count ? b[i] : 0
            if av != bv {
                return av < bv ? -1 : 1
            }
        }
        return 0
    }

    static func isTrustedGitHubURL(_ raw: String) -> Bool {
        guard let url = URL(string: raw),
              url.scheme?.lowercased() == "https",
              let host = url.host?.lowercased() else {
            return false
        }
        return host == "github.com"
            || host == "api.github.com"
            || host.hasSuffix(".github.com")
            || host.hasSuffix(".githubusercontent.com")
    }

    static func makeProxyDictionary(rawProxyURL: String) -> [AnyHashable: Any]? {
        let normalized = ProxyURLParser.normalize(rawProxyURL)
        guard !normalized.isEmpty,
              let components = URLComponents(string: normalized),
              let host = components.host, !host.isEmpty else {
            return nil
        }
        let scheme = (components.scheme ?? "http").lowercased()
        let port = components.port ?? (scheme == "https" ? 443 : (scheme.hasPrefix("socks") ? 1080 : 80))
        guard port > 0 && port <= 65535 else { return nil }

        if scheme.hasPrefix("socks") {
            return [
                "SOCKSEnable": 1,
                "SOCKSProxy": host,
                "SOCKSPort": port
            ]
        }
        return [
            "HTTPEnable": 1,
            "HTTPProxy": host,
            "HTTPPort": port,
            "HTTPSEnable": 1,
            "HTTPSProxy": host,
            "HTTPSPort": port
        ]
    }

    private static func makeSessionConfig(proxyURL: String?, useProxy: Bool, timeout: TimeInterval) -> URLSessionConfiguration {
        let cfg = URLSessionConfiguration.ephemeral
        cfg.timeoutIntervalForRequest = timeout
        cfg.timeoutIntervalForResource = max(timeout, 300)
        cfg.requestCachePolicy = .reloadIgnoringLocalCacheData
        if useProxy, let raw = proxyURL, let dict = makeProxyDictionary(rawProxyURL: raw) {
            cfg.connectionProxyDictionary = dict
        }
        return cfg
    }

    private static func executeWithProxyFallback<T>(
        proxyURL: String,
        proxyOnline: Bool,
        timeout: TimeInterval,
        operation: (URLSessionConfiguration) async throws -> T
    ) async throws -> T {
        if proxyOnline, makeProxyDictionary(rawProxyURL: proxyURL) != nil {
            let proxyCfg = makeSessionConfig(proxyURL: proxyURL, useProxy: true, timeout: timeout)
            do {
                return try await operation(proxyCfg)
            } catch is CancellationError {
                throw CancellationError()
            } catch {
                try Task.checkCancellation()
            }
        }
        let directCfg = makeSessionConfig(proxyURL: nil, useProxy: false, timeout: timeout)
        return try await operation(directCfg)
    }

    private static func fetchData(
        urlString: String,
        config: URLSessionConfiguration,
        acceptHeader: String = "application/vnd.github+json",
        urlValidator: @escaping @Sendable (String) -> Bool = { AppUpdater.isTrustedGitHubURL($0) }
    ) async throws -> Data {
        guard urlValidator(urlString), let url = URL(string: urlString) else {
            throw UpdateError(message: "无效或不受信任的请求地址")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "GET"
        request.setValue("ProxyLauncher/\(currentVersion)", forHTTPHeaderField: "User-Agent")
        if !acceptHeader.isEmpty {
            request.setValue(acceptHeader, forHTTPHeaderField: "Accept")
        }

        let redirectDelegate = TrustedRedirectSessionDelegate(urlValidator: urlValidator)
        let session = URLSession(configuration: config, delegate: redirectDelegate, delegateQueue: nil)
        defer { session.finishTasksAndInvalidate() }

        let data: Data
        let response: URLResponse
        do {
            (data, response) = try await session.data(for: request)
        } catch {
            if let redirErr = redirectDelegate.currentError() {
                throw redirErr
            }
            throw error
        }

        if let redirErr = redirectDelegate.currentError() {
            throw redirErr
        }
        if let finalURL = response.url?.absoluteString, !urlValidator(finalURL) {
            throw UpdateError(message: "更新请求最终地址不受信任")
        }
        if let httpResp = response as? HTTPURLResponse, !(200...299).contains(httpResp.statusCode) {
            if httpResp.statusCode == 403 {
                throw UpdateError(message: "GitHub API 访问受限（HTTP 403），请稍后再试")
            }
            if httpResp.statusCode == 404 {
                throw UpdateError(message: "未找到可用的正式发行版（HTTP 404，若仓库为私有请先设为公开）")
            }
            throw UpdateError(message: "服务器返回异常（HTTP \(httpResp.statusCode)）")
        }
        return data
    }

    static func fetchDataWithProxyFallback(
        urlString: String,
        acceptHeader: String,
        urlValidator: @escaping @Sendable (String) -> Bool,
        proxyURL: String,
        proxyOnline: Bool,
        timeout: TimeInterval
    ) async throws -> Data {
        try await executeWithProxyFallback(proxyURL: proxyURL, proxyOnline: proxyOnline, timeout: timeout) { cfg in
            try await fetchData(
                urlString: urlString,
                config: cfg,
                acceptHeader: acceptHeader,
                urlValidator: urlValidator
            )
        }
    }

    static func checkForUpdates(
        currentVersion: String,
        proxyURL: String,
        proxyOnline: Bool
    ) async -> UpdateCheckResult {
        do {
            let data = try await executeWithProxyFallback(proxyURL: proxyURL, proxyOnline: proxyOnline, timeout: 15) { cfg in
                try await fetchData(urlString: latestReleaseAPIURL, config: cfg)
            }

            guard let root = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
                return .failed("无法解析 GitHub Release 响应")
            }

            if (root["draft"] as? Bool) == true || (root["prerelease"] as? Bool) == true {
                return .upToDate
            }

            let tagName = (root["tag_name"] as? String) ?? ""
            let remoteVersion = normalizeVersion(tagName)
            if compareVersions(remoteVersion, currentVersion) <= 0 {
                return .upToDate
            }

            let rawHtml = (root["html_url"] as? String) ?? ""
            let htmlURL = isTrustedGitHubURL(rawHtml) ? rawHtml : releasesPageURL

            let expectedExactZip = "ProxyLauncher-\(remoteVersion)-macos-universal.zip"
            var assetName = ""
            var assetURL = ""
            var assetSize: Int64 = 0
            var checksumsURL = ""

            if let assets = root["assets"] as? [[String: Any]] {
                for item in assets {
                    let name = (item["name"] as? String) ?? ""
                    let dl = (item["browser_download_url"] as? String) ?? ""
                    let size = (item["size"] as? NSNumber)?.int64Value ?? 0

                    if name.caseInsensitiveCompare("checksums-sha256.txt") == .orderedSame {
                        checksumsURL = dl
                    } else if name.caseInsensitiveCompare(expectedExactZip) == .orderedSame {
                        assetName = name
                        assetURL = dl
                        assetSize = size
                    } else if assetURL.isEmpty
                        && name.lowercased().hasSuffix(".zip")
                        && name.lowercased().contains("macos") {
                        assetName = name
                        assetURL = dl
                        assetSize = size
                    }
                }
            }

            guard !assetURL.isEmpty, isTrustedGitHubURL(assetURL) else {
                return .failed("新版本 v\(remoteVersion) 尚未发布 macOS 更新包")
            }
            guard !checksumsURL.isEmpty, isTrustedGitHubURL(checksumsURL) else {
                return .failed("新版本 v\(remoteVersion) 缺少 SHA-256 校验文件，已阻止自动更新")
            }

            let info = UpdateReleaseInfo(
                version: remoteVersion,
                tagName: tagName.isEmpty ? "v\(remoteVersion)" : tagName,
                htmlURL: htmlURL,
                assetName: assetName,
                assetDownloadURL: assetURL,
                assetSize: assetSize,
                checksumsDownloadURL: checksumsURL
            )
            return .available(info)
        } catch is CancellationError {
            return .failed("已取消检查更新")
        } catch {
            return .failed(error.localizedDescription)
        }
    }

    static func parseExpectedSHA256(checksumsText: String, targetAssetName: String) -> String? {
        for rawLine in checksumsText.split(whereSeparator: \.isNewline) {
            let line = rawLine.trimmingCharacters(in: .whitespacesAndNewlines)
            guard line.count >= 66 else { continue }
            guard let wsIdx = line.firstIndex(where: { $0.isWhitespace }) else { continue }
            let hash = String(line[..<wsIdx])
            guard hash.count == 64, hash.allSatisfy({ $0.isHexDigit }) else { continue }
            var filePart = String(line[wsIdx...]).trimmingCharacters(in: .whitespacesAndNewlines)
            if filePart.hasPrefix("*") {
                filePart.removeFirst()
                filePart = filePart.trimmingCharacters(in: .whitespacesAndNewlines)
            }
            let fileName = URL(fileURLWithPath: filePart).lastPathComponent
            if fileName.caseInsensitiveCompare(targetAssetName) == .orderedSame {
                return hash.lowercased()
            }
        }
        return nil
    }

    static func sha256Hex(ofFileAt url: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: url)
        defer { try? handle.close() }

        var ctx = CC_SHA256_CTX()
        CC_SHA256_Init(&ctx)

        while true {
            let chunk = try handle.read(upToCount: 65536) ?? Data()
            if chunk.isEmpty { break }
            chunk.withUnsafeBytes { rawBuf in
                if let base = rawBuf.baseAddress {
                    CC_SHA256_Update(&ctx, base, CC_LONG(rawBuf.count))
                }
            }
        }

        var digest = [UInt8](repeating: 0, count: Int(CC_SHA256_DIGEST_LENGTH))
        CC_SHA256_Final(&digest, &ctx)
        return digest.map { String(format: "%02x", $0) }.joined()
    }

    private static func downloadFile(
        urlString: String,
        destinationURL: URL,
        fallbackTotalBytes: Int64,
        config: URLSessionConfiguration,
        onProgress: @escaping @Sendable (Double, Int64, Int64) -> Void
    ) async throws -> URL {
        guard let url = URL(string: urlString) else {
            throw UpdateError(message: "无效的下载地址")
        }
        var request = URLRequest(url: url)
        request.httpMethod = "GET"
        request.setValue("ProxyLauncher/\(currentVersion)", forHTTPHeaderField: "User-Agent")

        let delegate = UpdateDownloadSessionDelegate(
            destinationURL: destinationURL,
            fallbackTotalBytes: fallbackTotalBytes,
            onProgress: onProgress
        )
        let session = URLSession(configuration: config, delegate: delegate, delegateQueue: nil)
        let taskBox = ActiveDownloadTaskBox()

        defer { session.finishTasksAndInvalidate() }

        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { cont in
                delegate.attachContinuation(cont)
                let task = session.downloadTask(with: request)
                taskBox.set(task)
                task.resume()
            }
        } onCancel: {
            taskBox.cancel()
        }
    }

    static func downloadAndVerify(
        release: UpdateReleaseInfo,
        proxyURL: String,
        proxyOnline: Bool,
        onProgress: @escaping @Sendable (Double, Int64, Int64) -> Void,
        onVerifying: @escaping @Sendable () -> Void
    ) async throws -> (stageDir: URL, zipURL: URL) {
        guard isTrustedGitHubURL(release.assetDownloadURL), isTrustedGitHubURL(release.checksumsDownloadURL) else {
            throw UpdateError(message: "更新下载地址无效或不安全")
        }

        let checksumsData = try await executeWithProxyFallback(proxyURL: proxyURL, proxyOnline: proxyOnline, timeout: 15) { cfg in
            try await fetchData(urlString: release.checksumsDownloadURL, config: cfg)
        }
        let checksumsText = String(data: checksumsData, encoding: .utf8) ?? ""
        guard let expectedSHA = parseExpectedSHA256(checksumsText: checksumsText, targetAssetName: release.assetName) else {
            throw UpdateError(message: "checksums-sha256.txt 中缺少 \(release.assetName) 的哈希记录")
        }

        let fm = FileManager.default
        let stageDir = URL(fileURLWithPath: NSTemporaryDirectory(), isDirectory: true)
            .appendingPathComponent("ProxyLauncher-update-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: stageDir, withIntermediateDirectories: true)
        let zipURL = stageDir.appendingPathComponent(release.assetName)

        do {
            _ = try await executeWithProxyFallback(proxyURL: proxyURL, proxyOnline: proxyOnline, timeout: 25) { cfg in
                try await downloadFile(
                    urlString: release.assetDownloadURL,
                    destinationURL: zipURL,
                    fallbackTotalBytes: release.assetSize,
                    config: cfg,
                    onProgress: onProgress
                )
            }

            try Task.checkCancellation()
            onVerifying()

            let actualSHA = try sha256Hex(ofFileAt: zipURL)
            guard actualSHA.caseInsensitiveCompare(expectedSHA) == .orderedSame else {
                throw UpdateError(message: "安装包 SHA-256 校验失败，已中止更新")
            }

            return (stageDir, zipURL)
        } catch {
            try? fm.removeItem(at: stageDir)
            throw error
        }
    }

    static func validateInstallTarget() -> Result<URL, UpdateError> {
        let bundleURL = Bundle.main.bundleURL.standardizedFileURL
        guard bundleURL.pathExtension.lowercased() == "app" else {
            return .failure(UpdateError(message: "当前并非从 .app 应用包运行，请前往 Releases 下载更新"))
        }

        let isReadOnlyVolume = (try? bundleURL.resourceValues(forKeys: [.volumeIsReadOnlyKey]).volumeIsReadOnly) ?? false
        if isReadOnlyVolume || bundleURL.path.hasPrefix("/Volumes/") {
            return .failure(UpdateError(message: "当前正从只读镜像运行，请先将 ProxyLauncher 拖入「应用程序」文件夹后再更新"))
        }

        return .success(bundleURL)
    }

    static func installFromVerifiedZip(
        stageDir: URL,
        zipURL: URL,
        previousVersion: String
    ) async -> Result<Void, UpdateError> {
        switch validateInstallTarget() {
        case let .failure(err):
            try? FileManager.default.removeItem(at: stageDir)
            return .failure(err)
        case let .success(targetAppURL):
            return await Task.detached(priority: .userInitiated) {
                let fm = FileManager.default
                let extractDir = stageDir.appendingPathComponent("extracted", isDirectory: true)
                do {
                    try fm.createDirectory(at: extractDir, withIntermediateDirectories: true)

                    let ditto = Process()
                    ditto.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
                    ditto.arguments = ["-x", "-k", zipURL.path, extractDir.path]
                    let errPipe = Pipe()
                    ditto.standardError = errPipe
                    ditto.standardOutput = Pipe()
                    try ditto.run()
                    ditto.waitUntilExit()
                    guard ditto.terminationStatus == 0 else {
                        let msg = String(data: errPipe.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8)?
                            .trimmingCharacters(in: .whitespacesAndNewlines) ?? "解压失败"
                        try? fm.removeItem(at: stageDir)
                        return .failure(UpdateError(message: "解压更新包失败：\(msg)"))
                    }

                    let newAppURL = extractDir.appendingPathComponent("ProxyLauncher.app")
                    let newBinURL = newAppURL.appendingPathComponent("Contents/MacOS/ProxyLauncher")
                    guard fm.fileExists(atPath: newBinURL.path) else {
                        try? fm.removeItem(at: stageDir)
                        return .failure(UpdateError(message: "更新包结构异常，缺少 ProxyLauncher.app"))
                    }

                    let scriptURL = stageDir.appendingPathComponent("apply_update.sh")
                    let scriptContent = """
                    #!/bin/sh
                    set -u
                    OLD_PID="$1"
                    TARGET_APP="$2"
                    NEW_APP="$3"
                    STAGE_DIR="$4"
                    OLD_VER="$5"
                    TARGET_USER="$6"
                    BACKUP_APP="${TARGET_APP}.backup-$$"

                    i=0
                    while [ "$i" -lt 100 ]; do
                      if ! kill -0 "$OLD_PID" 2>/dev/null; then
                        break
                      fi
                      sleep 0.15
                      i=$((i + 1))
                    done
                    sleep 0.25

                    if [ -e "$TARGET_APP" ]; then
                      if ! mv "$TARGET_APP" "$BACKUP_APP"; then
                        rm -rf "$STAGE_DIR"
                        exit 1
                      fi
                    fi

                    if mv "$NEW_APP" "$TARGET_APP"; then
                      /usr/bin/xattr -cr "$TARGET_APP" 2>/dev/null || true
                      rm -rf "$BACKUP_APP" "$STAGE_DIR"
                      if [ "$(id -u)" -eq 0 ] && [ -n "$TARGET_USER" ] && [ "$TARGET_USER" != "root" ]; then
                        /usr/bin/sudo -u "$TARGET_USER" /usr/bin/open -n "$TARGET_APP" --args --updated-from "$OLD_VER" >/dev/null 2>&1 || true
                      else
                        /usr/bin/open -n "$TARGET_APP" --args --updated-from "$OLD_VER" >/dev/null 2>&1 || true
                      fi
                      exit 0
                    else
                      if [ -e "$BACKUP_APP" ]; then
                        mv "$BACKUP_APP" "$TARGET_APP" 2>/dev/null || true
                      fi
                      rm -rf "$STAGE_DIR"
                      if [ "$(id -u)" -eq 0 ] && [ -n "$TARGET_USER" ] && [ "$TARGET_USER" != "root" ]; then
                        /usr/bin/sudo -u "$TARGET_USER" /usr/bin/open -n "$TARGET_APP" >/dev/null 2>&1 || true
                      else
                        /usr/bin/open -n "$TARGET_APP" >/dev/null 2>&1 || true
                      fi
                      exit 1
                    fi
                    """
                    try scriptContent.write(to: scriptURL, atomically: true, encoding: .utf8)
                    try fm.setAttributes([.posixPermissions: 0o700], ofItemAtPath: scriptURL.path)

                    let oldPid = String(ProcessInfo.processInfo.processIdentifier)
                    let userName = NSUserName()
                    let parentDir = targetAppURL.deletingLastPathComponent().path
                    let isWritable = fm.isWritableFile(atPath: parentDir) && fm.isWritableFile(atPath: targetAppURL.path)

                    if isWritable {
                        let helper = Process()
                        helper.executableURL = URL(fileURLWithPath: "/bin/sh")
                        helper.arguments = [
                            scriptURL.path,
                            oldPid,
                            targetAppURL.path,
                            newAppURL.path,
                            stageDir.path,
                            previousVersion,
                            userName
                        ]
                        helper.standardInput = FileHandle.nullDevice
                        helper.standardOutput = FileHandle.nullDevice
                        helper.standardError = FileHandle.nullDevice
                        try helper.run()
                        return .success(())
                    } else {
                        let shellCmd = [
                            "nohup", "/bin/sh",
                            shellSingleQuote(scriptURL.path),
                            shellSingleQuote(oldPid),
                            shellSingleQuote(targetAppURL.path),
                            shellSingleQuote(newAppURL.path),
                            shellSingleQuote(stageDir.path),
                            shellSingleQuote(previousVersion),
                            shellSingleQuote(userName),
                            ">/dev/null 2>&1 &"
                        ].joined(separator: " ")

                        let appleScript = "do shell script \"\(escapeForAppleScript(shellCmd))\" with administrator privileges"
                        let osascript = Process()
                        osascript.executableURL = URL(fileURLWithPath: "/usr/bin/osascript")
                        osascript.arguments = ["-e", appleScript]
                        let osaErr = Pipe()
                        osascript.standardError = osaErr
                        osascript.standardOutput = Pipe()
                        try osascript.run()
                        osascript.waitUntilExit()

                        if osascript.terminationStatus == 0 {
                            return .success(())
                        } else {
                            try? fm.removeItem(at: stageDir)
                            let errText = String(data: osaErr.fileHandleForReading.readDataToEndOfFile(), encoding: .utf8)?
                                .trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                            if errText.contains("-128") || errText.lowercased().contains("canceled") || errText.lowercased().contains("cancelled") {
                                return .failure(UpdateError(message: "已取消管理员授权，可前往 Releases 手动下载更新"))
                            }
                            return .failure(UpdateError(message: errText.isEmpty ? "管理员授权替换失败" : errText))
                        }
                    }
                } catch {
                    try? fm.removeItem(at: stageDir)
                    return .failure(UpdateError(message: error.localizedDescription))
                }
            }.value
        }
    }

    private static func shellSingleQuote(_ value: String) -> String {
        "'" + value.replacingOccurrences(of: "'", with: "'\\''") + "'"
    }

    private static func escapeForAppleScript(_ value: String) -> String {
        value
            .replacingOccurrences(of: "\\", with: "\\\\")
            .replacingOccurrences(of: "\"", with: "\\\"")
    }
}

// MARK: - ProxyBridge 引擎版本与升级检查

enum ProxyBridgeCheckResult: Equatable, Sendable {
    case upToDate
    case available(ProxyBridgeReleaseInfo)
    case majorVersionNotice(ProxyBridgeReleaseInfo)
    case osUnsupported(latestVersion: String, minOSLabel: String)
    case failed(String)
}

enum ProxyBridgeUpdater {
    static let manifestURL = "https://download.interceptsuite.com/proxybridge.json"
    static let githubReleasesAPIURL = "https://api.github.com/repos/InterceptSuite/ProxyBridge/releases?per_page=15"
    static let releasesPageURL = "https://github.com/InterceptSuite/ProxyBridge/releases"
    static let minSupportedVersion = "4.1.3"
    static let maxSupportedMajorVersion = 4
    static let macOS15RequiredVersion = "4.4.0"
    static let macOSLegacyMaxVersion = "4.3.0"
    static let macOSLegacyReleaseURL = "https://github.com/InterceptSuite/ProxyBridge/releases/tag/v4.3.0_Macos"

    static func isTrustedManifestURL(_ raw: String) -> Bool {
        guard let url = URL(string: raw),
              url.scheme?.lowercased() == "https",
              let host = url.host?.lowercased() else {
            return false
        }
        return host == "download.interceptsuite.com" || AppUpdater.isTrustedGitHubURL(raw)
    }

    static func isTrustedReleaseURL(_ raw: String) -> Bool {
        guard let url = URL(string: raw),
              url.scheme?.lowercased() == "https",
              url.host?.lowercased() == "github.com" else {
            return false
        }
        let lowerPath = url.path.lowercased()
        return lowerPath.hasPrefix("/interceptsuite/proxybridge/")
            || lowerPath == "/interceptsuite/proxybridge"
    }

    static func sanitizeReleaseURL(_ raw: String?) -> String {
        if let s = raw?.trimmingCharacters(in: .whitespacesAndNewlines),
           !s.isEmpty,
           isTrustedReleaseURL(s) {
            return s
        }
        return releasesPageURL
    }

    static func isVersionTooOld(_ installedVersion: String?) -> Bool {
        guard let raw = installedVersion,
              let norm = AppUpdater.parseValidVersion(raw) else {
            return false
        }
        return AppUpdater.compareVersions(norm, minSupportedVersion) < 0
    }

    static func parseManifest(data: Data) -> ProxyBridgeReleaseInfo? {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let mac = root["macos"] as? [String: Any],
              let rawVer = mac["version"] as? String,
              let normVer = AppUpdater.parseValidVersion(rawVer) else {
            return nil
        }
        let notesURL = sanitizeReleaseURL(mac["release_notes"] as? String)
        let releaseDate = (mac["release_date"] as? String) ?? ""
        return ProxyBridgeReleaseInfo(
            version: normVer,
            tagName: "v\(normVer)_Macos",
            htmlURL: notesURL,
            releaseDate: releaseDate,
            note: ""
        )
    }

    static func parseGitHubReleases(data: Data) -> ProxyBridgeReleaseInfo? {
        guard let list = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]] else {
            return nil
        }

        var best: ProxyBridgeReleaseInfo? = nil
        for item in list {
            if (item["draft"] as? Bool) == true || (item["prerelease"] as? Bool) == true {
                continue
            }
            let tagName = (item["tag_name"] as? String) ?? ""
            let lowerTag = tagName.lowercased()
            var isMac = lowerTag.hasSuffix("_macos")

            if !isMac {
                let otherOSTag = lowerTag.hasSuffix("_windows")
                    || lowerTag.hasSuffix("_linux")
                    || lowerTag.hasSuffix("_android")
                    || lowerTag.hasSuffix("_ios")
                if !otherOSTag, let assets = item["assets"] as? [[String: Any]] {
                    for asset in assets {
                        let name = ((asset["name"] as? String) ?? "").lowercased()
                        if name.hasSuffix(".pkg") || name.hasSuffix(".dmg") {
                            isMac = true
                            break
                        }
                    }
                }
            }

            guard isMac, let normVer = AppUpdater.parseValidVersion(tagName) else {
                continue
            }

            if best == nil || AppUpdater.compareVersions(normVer, best!.version) > 0 {
                best = ProxyBridgeReleaseInfo(
                    version: normVer,
                    tagName: tagName,
                    htmlURL: sanitizeReleaseURL(item["html_url"] as? String),
                    releaseDate: (item["published_at"] as? String) ?? "",
                    note: ""
                )
            }
        }
        return best
    }

    static func evaluateRelease(
        installedVersion: String?,
        remote: ProxyBridgeReleaseInfo,
        macOSMajorVersion: Int = ProcessInfo.processInfo.operatingSystemVersion.majorVersion
    ) -> ProxyBridgeCheckResult {
        guard let normRemote = AppUpdater.parseValidVersion(remote.version) else {
            return .failed("无法解析 ProxyBridge 远端版本号")
        }
        let sanitizedRemote = ProxyBridgeReleaseInfo(
            version: normRemote,
            tagName: remote.tagName,
            htmlURL: sanitizeReleaseURL(remote.htmlURL),
            releaseDate: remote.releaseDate,
            note: remote.note
        )
        let normInstalled = installedVersion.flatMap { AppUpdater.parseValidVersion($0) }

        // macOS 13/14 兼容护栏：ProxyBridge macOS v4.4.0+ 要求 macOS 15+，不再支持 Ventura/Sonoma
        if macOSMajorVersion < 15 && AppUpdater.compareVersions(normRemote, macOS15RequiredVersion) >= 0 {
            if let local = normInstalled, AppUpdater.compareVersions(local, macOSLegacyMaxVersion) < 0 {
                let capped = ProxyBridgeReleaseInfo(
                    version: macOSLegacyMaxVersion,
                    tagName: "v\(macOSLegacyMaxVersion)_Macos",
                    htmlURL: macOSLegacyReleaseURL,
                    releaseDate: "",
                    note: "当前系统最高支持 v\(macOSLegacyMaxVersion)，v\(normRemote) 需 macOS 15+"
                )
                return .available(capped)
            }
            return .osUnsupported(latestVersion: normRemote, minOSLabel: "macOS 15+")
        }

        if let local = normInstalled, AppUpdater.compareVersions(normRemote, local) <= 0 {
            return .upToDate
        }

        if AppUpdater.majorVersion(normRemote) > maxSupportedMajorVersion {
            return .majorVersionNotice(sanitizedRemote)
        }

        return .available(sanitizedRemote)
    }

    static func checkForUpdates(
        installedVersion: String?,
        proxyURL: String,
        proxyOnline: Bool
    ) async -> ProxyBridgeCheckResult {
        var primaryError = ""
        do {
            let data = try await AppUpdater.fetchDataWithProxyFallback(
                urlString: manifestURL,
                acceptHeader: "application/json",
                urlValidator: { ProxyBridgeUpdater.isTrustedManifestURL($0) },
                proxyURL: proxyURL,
                proxyOnline: proxyOnline,
                timeout: 12
            )
            if let parsed = parseManifest(data: data) {
                return evaluateRelease(installedVersion: installedVersion, remote: parsed)
            }
            primaryError = "无法解析 ProxyBridge 官方版本清单"
        } catch is CancellationError {
            return .failed("已取消检查更新")
        } catch {
            primaryError = error.localizedDescription
        }

        do {
            try Task.checkCancellation()
            let ghData = try await AppUpdater.fetchDataWithProxyFallback(
                urlString: githubReleasesAPIURL,
                acceptHeader: "application/vnd.github+json",
                urlValidator: { AppUpdater.isTrustedGitHubURL($0) },
                proxyURL: proxyURL,
                proxyOnline: proxyOnline,
                timeout: 15
            )
            if let parsed = parseGitHubReleases(data: ghData) {
                return evaluateRelease(installedVersion: installedVersion, remote: parsed)
            }
            return .failed("未找到 ProxyBridge macOS 正式版")
        } catch is CancellationError {
            return .failed("已取消检查更新")
        } catch {
            let msg = error.localizedDescription.isEmpty ? primaryError : error.localizedDescription
            return .failed(msg.isEmpty ? "检查 ProxyBridge 更新失败" : msg)
        }
    }
}
