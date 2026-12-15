import AppKit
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

    static func quitApp(_ entry: AppEntry, force: Bool = false) async -> Bool {
        let targets = runningApps(matching: entry)
        if targets.isEmpty { return true }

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
                return true
            }
            // 第 3 秒时若仍在运行，再补发一次 terminate
            if !force && attempt == 30 {
                for app in remaining {
                    app.terminate()
                }
            }
        }
        return runningApps(matching: entry).isEmpty
    }

    static func launch(
        entry: AppEntry,
        useProxy: Bool,
        globalConfig: ProxyConfig,
        perApp: PerAppConfig,
        restartIfRunning: Bool,
        forceQuit: Bool = false
    ) async -> LaunchResult {
        if restartIfRunning && !runningApps(matching: entry).isEmpty {
            let exited = await quitApp(entry, force: forceQuit)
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
        let list = [label, "com.proxylauncher.app", "com.proxylauncher.app"]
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
