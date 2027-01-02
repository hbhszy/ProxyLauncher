import AppKit
import Foundation

enum ProxyBridgeEngineState: Equatable {
    case notInstalled
    case stopped
    case starting
    case waitingApproval
    case running(appCount: Int)
    case error(String)

    var isActive: Bool {
        switch self {
        case .starting, .waitingApproval, .running:
            return true
        default:
            return false
        }
    }

    var shortLabel: String {
        switch self {
        case .notInstalled:
            return "未安装 ProxyBridge"
        case .stopped:
            return "分流引擎已关闭"
        case .starting:
            return "正在应用分流规则..."
        case .waitingApproval:
            return "等待系统扩展授权"
        case let .running(count):
            return count == 0 ? "分流引擎运行中（未勾选应用）" : "系统级分流运行中 · \(count) 个应用"
        case let .error(msg):
            return "分流异常：\(msg)"
        }
    }
}

struct ProxyBridgeLogLine: Identifiable, Equatable {
    let id = UUID()
    let timestamp: String
    let text: String
    let isError: Bool
}

private final class LockedLineBuffer: @unchecked Sendable {
    private let lock = NSLock()
    private var buffer = ""

    func appendAndExtractLines(_ chunk: String) -> [String] {
        lock.lock()
        defer { lock.unlock() }
        buffer.append(chunk)
        var completed: [String] = []
        while let range = buffer.range(of: "\n") {
            let line = String(buffer[..<range.lowerBound])
                .trimmingCharacters(in: .whitespacesAndNewlines)
            buffer.removeSubrange(..<range.upperBound)
            if !line.isEmpty {
                completed.append(line)
            }
        }
        return completed
    }
}

private final class ProxyBridgeFileLogger: @unchecked Sendable {
    private let queue = DispatchQueue(label: "com.proxylauncher.pblog", qos: .utility)
    private let dirURL: URL
    private let fileURL: URL
    private let maxLogBytes = 512 * 1024
    private let keepLogBytes = 256 * 1024
    private var approxBytes: Int = -1
    private let formatter: DateFormatter = {
        let f = DateFormatter()
        f.dateFormat = "yyyy-MM-dd HH:mm:ss"
        return f
    }()

    init(directory: URL) {
        self.dirURL = directory
        self.fileURL = directory.appendingPathComponent("proxybridge.log")
    }

    var path: String { fileURL.path }

    func append(date: Date, text: String, isError: Bool) {
        queue.async { [self] in
            let ts = self.formatter.string(from: date)
            let line = isError ? "[\(ts)] [ERR] \(text)\n" : "[\(ts)] \(text)\n"
            guard let data = line.data(using: .utf8) else { return }

            let fm = FileManager.default
            do {
                if !fm.fileExists(atPath: self.dirURL.path) {
                    try fm.createDirectory(at: self.dirURL, withIntermediateDirectories: true)
                }
                if self.approxBytes < 0 {
                    if let attrs = try? fm.attributesOfItem(atPath: self.fileURL.path),
                       let size = attrs[.size] as? NSNumber {
                        self.approxBytes = size.intValue
                    } else {
                        self.approxBytes = 0
                    }
                }

                if !fm.fileExists(atPath: self.fileURL.path) {
                    fm.createFile(atPath: self.fileURL.path, contents: nil)
                }
                let handle = try FileHandle(forWritingTo: self.fileURL)
                defer { try? handle.close() }
                try handle.seekToEnd()
                try handle.write(contentsOf: data)
                self.approxBytes += data.count

                if self.approxBytes > self.maxLogBytes {
                    self.trimLocked()
                }
            } catch {
                // 磁盘写入失败不影响引擎运行
            }
        }
    }

    func clear() {
        queue.async { [self] in
            do {
                if FileManager.default.fileExists(atPath: self.fileURL.path) {
                    try Data().write(to: self.fileURL, options: .atomic)
                }
                self.approxBytes = 0
            } catch {
                // 忽略清空异常
            }
        }
    }

    private func trimLocked() {
        do {
            let all = try Data(contentsOf: fileURL)
            if all.count <= keepLogBytes {
                approxBytes = all.count
                return
            }
            var start = all.count - keepLogBytes
            while start < all.count && all[start] != 0x0A {
                start += 1
            }
            if start < all.count && all[start] == 0x0A {
                start += 1
            }
            if start >= all.count {
                start = all.count - keepLogBytes
            }
            let trimmed = Data(all[start...])
            try trimmed.write(to: fileURL, options: .atomic)
            approxBytes = trimmed.count
        } catch {
            // 忽略裁剪异常
        }
    }
}

@MainActor
final class ProxyBridgeController {
    static let appBundlePath = "/Applications/ProxyBridge.app"
    static let executablePath = "/Applications/ProxyBridge.app/Contents/MacOS/ProxyBridge"
    static let bundleIdentifier = "com.interceptsuite.ProxyBridge"

    var onStateChanged: ((ProxyBridgeEngineState) -> Void)?
    var onLogAppended: ((ProxyBridgeLogLine) -> Void)?

    private let fileLogger: ProxyBridgeFileLogger
    private let timeFormatter: DateFormatter = {
        let f = DateFormatter()
        f.dateFormat = "HH:mm:ss"
        return f
    }()

    private var currentProcess: Process?
    private var activeAppCount: Int = 0
    private var expectedStop = false
    private var generation: Int = 0
    private var lastErrorLine: String = ""

    var logFilePath: String { fileLogger.path }

    init(logDirectory: URL? = nil) {
        let dir = logDirectory ?? {
            let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
                ?? URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("Library/Application Support")
            return appSupport.appendingPathComponent("ProxyLauncher", isDirectory: true)
        }()
        self.fileLogger = ProxyBridgeFileLogger(directory: dir)
    }

    func clearLogFile() {
        fileLogger.clear()
    }

    static func findExecutablePath(customDir: String = "") -> String? {
        let fm = FileManager.default
        var candidates: [String] = []

        let trimmed = customDir.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty {
            let expanded = (trimmed as NSString).expandingTildeInPath
            let url = URL(fileURLWithPath: expanded).standardizedFileURL
            if url.pathExtension.lowercased() == "app" {
                candidates.append(url.appendingPathComponent("Contents/MacOS/ProxyBridge").path)
            } else {
                candidates.append(url.path)
                candidates.append(url.appendingPathComponent("ProxyBridge.app/Contents/MacOS/ProxyBridge").path)
                candidates.append(url.appendingPathComponent("Contents/MacOS/ProxyBridge").path)
                candidates.append(url.appendingPathComponent("ProxyBridge").path)
            }
        }

        candidates.append(executablePath)
        let userAppsExec = URL(fileURLWithPath: NSHomeDirectory())
            .appendingPathComponent("Applications/ProxyBridge.app/Contents/MacOS/ProxyBridge").path
        candidates.append(userAppsExec)

        if let appURL = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleIdentifier) {
            candidates.append(appURL.appendingPathComponent("Contents/MacOS/ProxyBridge").path)
        }

        var seen = Set<String>()
        for path in candidates {
            let std = URL(fileURLWithPath: path).standardizedFileURL.path
            guard seen.insert(std).inserted else { continue }
            var isDir: ObjCBool = false
            if fm.fileExists(atPath: std, isDirectory: &isDir), !isDir.boolValue, fm.isExecutableFile(atPath: std) {
                return std
            }
        }
        return nil
    }

    static func isInstalled(customDir: String) -> Bool {
        findExecutablePath(customDir: customDir) != nil
    }

    static var isInstalled: Bool {
        findExecutablePath(customDir: "") != nil
    }

    static func installedAppBundlePath(customDir: String = "") -> String? {
        guard let execPath = findExecutablePath(customDir: customDir) else { return nil }
        var url = URL(fileURLWithPath: execPath).standardizedFileURL
        for _ in 0..<5 {
            if url.pathExtension.lowercased() == "app" {
                return url.path
            }
            let parent = url.deletingLastPathComponent()
            if parent.path == url.path { break }
            url = parent
        }
        return nil
    }

    /// 读取本机 ProxyBridge.app 版本号（直接从磁盘解析 Info.plist，避免 Bundle 缓存导致原地升级后读到旧版本）
    static func installedVersion(customDir: String = "") -> String? {
        guard let appPath = installedAppBundlePath(customDir: customDir) else { return nil }
        let plistURL = URL(fileURLWithPath: appPath).appendingPathComponent("Contents/Info.plist")
        guard let data = try? Data(contentsOf: plistURL),
              let dict = try? PropertyListSerialization.propertyList(from: data, options: [], format: nil) as? [String: Any] else {
            return nil
        }
        if let shortVer = dict["CFBundleShortVersionString"] as? String,
           let parsed = AppUpdater.parseValidVersion(shortVer) {
            return parsed
        }
        if let buildVer = dict["CFBundleVersion"] as? String,
           let parsed = AppUpdater.parseValidVersion(buildVer) {
            return parsed
        }
        return nil
    }

    /// 为指定应用自动推导精准的 ProxyBridge 匹配模式（兼容旧签名重载）
    static func autoProcessPatterns(for entry: AppEntry, extra: String = "") -> String {
        autoProcessPatterns(for: entry, perApp: PerAppConfig(pbExtraPatterns: extra))
    }

    /// 为指定应用自动推导精准的 ProxyBridge 匹配模式：
    /// 1) .app/* 通配符；2) Bundle ID；3) 主可执行文件名；4) 用户手写高优规则；
    /// 5) 第 1 层静态伴生提取；6) 常见多进程生态补充；7) 第 2 层运行时自动发现规则。
    static func autoProcessPatterns(for entry: AppEntry, perApp: PerAppConfig) -> String {
        let ignoredSet = Set(
            perApp.pbIgnoredPatterns
                .map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }
                .filter { !$0.isEmpty }
        )

        var patterns: [String] = []
        var seen = Set<String>()

        func add(_ raw: String, respectIgnored: Bool) {
            let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmed.isEmpty else { return }
            let key = trimmed.lowercased()
            if respectIgnored && ignoredSet.contains(key) { return }
            if seen.insert(key).inserted {
                patterns.append(trimmed)
            }
        }

        // 1. v4.1.3+ 完整路径通配符：覆盖整个 .app 内部所有 Helper / Renderer / PlugIns / language_server
        add("\(entry.path)/*", respectIgnored: false)

        // 2. Bundle Identifier 及子服务前缀通配（带点号边界，避免误匹配同前缀兄弟应用）
        if !entry.bundleId.isEmpty {
            add(entry.bundleId, respectIgnored: false)
            add("\(entry.bundleId).*", respectIgnored: false)
        }

        // 3. 主可执行文件名
        if !entry.executableName.isEmpty {
            add(entry.executableName, respectIgnored: false)
        }

        // 4. 用户自定义的额外匹配项（最高用户优先级，不受忽略列表过滤）
        for token in perApp.pbExtraPatterns.split(whereSeparator: { $0 == ";" || $0 == "," || $0.isNewline }) {
            add(String(token), respectIgnored: false)
        }

        // 5. 第 1 层静态安装目录伴生提取（受忽略列表过滤）
        for companionExe in CompanionDiscovery.scanBundledCompanionExeNames(for: entry) {
            add(companionExe, respectIgnored: true)
        }

        // 6. 常见多进程应用补充（受忽略列表过滤）
        let lowerId = entry.bundleId.lowercased()
        let lowerName = entry.name.lowercased()
        let lowerExe = entry.executableName.lowercased()
        let bundleBase = URL(fileURLWithPath: entry.path).deletingPathExtension().lastPathComponent.lowercased()

        if entry.isAntigravity {
            add("*/antigravity/*language_server*", respectIgnored: true)
            add("agy", respectIgnored: true)
        } else if lowerId == "com.google.geminimacos" || lowerName == "gemini" {
            add("GeminiAppLauncher", respectIgnored: true)
        } else if lowerId == "com.apple.safari" {
            add("com.apple.WebKit.Networking", respectIgnored: true)
        } else if lowerId.contains("opencode") || lowerName.contains("opencode")
            || lowerExe.contains("opencode") || bundleBase.contains("opencode") {
            add("opencode-cli", respectIgnored: true)
            add("opencode-pty", respectIgnored: true)
            add("opencode-browser-engine", respectIgnored: true)
        } else if lowerId.contains("codex") || lowerName.contains("codex")
            || lowerExe.contains("codex") || bundleBase.contains("codex") {
            add("*/.codex/*", respectIgnored: true)
            add("codex", respectIgnored: true)
            add("codex-*", respectIgnored: true)
        }

        // 7. 第 2 层运行时自动发现并持久化的伴生规则（受忽略列表过滤）
        for autoPat in perApp.pbAutoPatterns {
            add(autoPat, respectIgnored: true)
        }

        return patterns.joined(separator: "; ")
    }

    /// 根据当前配置与勾选的应用生成标准 ProxyBridge macOS .pbprofile JSON 数据
    static func buildProfileData(
        config: ProxyConfig,
        selectedApps: [AppEntry]
    ) throws -> Data {
        guard let defaultParsed = ProxyURLParser.parseHostPort(config.proxyURL) else {
            throw NSError(
                domain: "ProxyBridgeController",
                code: 1,
                userInfo: [NSLocalizedDescriptionKey: "全局代理地址无效：\(config.proxyURL)"]
            )
        }

        let defaultProxyId = "A1000001-0000-4000-8000-000000007897"
        var proxyConfigs: [[String: Any]] = [
            [
                "id": defaultProxyId,
                "name": "Clash (\(config.proxyBridgeProxyType.rawValue.uppercased()))",
                "type": config.proxyBridgeProxyType.rawValue,
                "host": defaultParsed.host,
                "port": defaultParsed.port,
                "sendDomain": config.proxyBridgeEnableDNS
            ]
        ]

        // 收集自定义代理地址，去重生成独立代理节点
        var customProxyIdMap: [String: String] = [:]
        var customIdx = 1

        var proxyRules: [[String: Any]] = [
            [
                "localId": "B1000001-0000-4000-8000-000000000001",
                "name": "Localhost Direct",
                "processNames": "*",
                "targetHosts": "127.0.0.1; ::1",
                "targetPorts": "*",
                "protocol": "BOTH",
                "action": "DIRECT",
                "enabled": true
            ],
            [
                "localId": "B1000002-0000-4000-8000-000000000002",
                "name": "LAN Direct",
                "processNames": "*",
                "targetHosts": "10.*.*.*; 172.16.0.0-172.31.255.255; 192.168.*.*",
                "targetPorts": "*",
                "protocol": "BOTH",
                "action": "DIRECT",
                "enabled": true
            ]
        ]

        for (index, entry) in selectedApps.enumerated() {
            let perApp = config.perAppConfigs[entry.path] ?? PerAppConfig()
            var action = "DEFAULT"

            let customRaw = perApp.customProxyURL.trimmingCharacters(in: .whitespacesAndNewlines)
            if !customRaw.isEmpty, let parsed = ProxyURLParser.parseHostPort(customRaw) {
                let lowerNorm = parsed.normalized.lowercased()
                let schemeType = lowerNorm.hasPrefix("socks") ? "socks5" : (lowerNorm.hasPrefix("http") ? "http" : config.proxyBridgeProxyType.rawValue)
                let mapKey = "\(schemeType)://\(parsed.host):\(parsed.port)"
                if let existingId = customProxyIdMap[mapKey] {
                    action = existingId
                } else {
                    let pid = String(format: "A2000001-0000-4000-8000-%012d", customIdx)
                    customIdx += 1
                    customProxyIdMap[mapKey] = pid
                    proxyConfigs.append([
                        "id": pid,
                        "name": "\(entry.name) (\(parsed.host):\(parsed.port))",
                        "type": schemeType,
                        "host": parsed.host,
                        "port": parsed.port,
                        "sendDomain": config.proxyBridgeEnableDNS
                    ])
                    action = pid
                }
            }

            let ruleId = String(format: "B2000001-0000-4000-8000-%012d", index + 1)
            let patterns = autoProcessPatterns(for: entry, perApp: perApp)

            proxyRules.append([
                "localId": ruleId,
                "name": entry.name,
                "processNames": patterns,
                "targetHosts": "*",
                "targetPorts": "*",
                "protocol": perApp.pbProtocol.rawValue,
                "action": action,
                "enabled": true
            ])
        }

        let profile: [String: Any] = [
            "name": "ProxyLauncher Managed",
            "defaultProxyId": defaultProxyId,
            "dnsEnabled": config.proxyBridgeEnableDNS,
            "closeToMenuBar": true,
            "runAtStartup": false,
            "trafficLoggingEnabled": true,
            "proxyConfigs": proxyConfigs,
            "proxyRules": proxyRules
        ]

        return try JSONSerialization.data(withJSONObject: profile, options: [.prettyPrinted, .sortedKeys])
    }

    func apply(config: ProxyConfig, selectedApps: [AppEntry]) async {
        guard let execPath = Self.findExecutablePath(customDir: config.proxyBridgeCustomDir) else {
            onStateChanged?(.notInstalled)
            return
        }

        generation += 1
        let myGen = generation
        activeAppCount = selectedApps.count
        lastErrorLine = ""

        onStateChanged?(.starting)

        // 先停止旧 CLI 进程与可能冲突的 ProxyBridge GUI 窗口
        await stopInternal(updateState: false)
        if myGen != generation { return }

        await quitProxyBridgeGUIIfRunning()
        if myGen != generation { return }

        let jsonData: Data
        do {
            jsonData = try Self.buildProfileData(config: config, selectedApps: selectedApps)
        } catch {
            onStateChanged?(.error(error.localizedDescription))
            return
        }

        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: execPath)
        proc.arguments = ["--cli", "--profile", "-", "--verbose", "3"]

        var cleanEnv = ProcessInfo.processInfo.environment
        cleanEnv.removeValue(forKey: "ELECTRON_RUN_AS_NODE")
        cleanEnv.removeValue(forKey: "ELECTRON_NO_ASAR")
        proc.environment = cleanEnv

        let stdinPipe = Pipe()
        let stdoutPipe = Pipe()
        let stderrPipe = Pipe()
        proc.standardInput = stdinPipe
        proc.standardOutput = stdoutPipe
        proc.standardError = stderrPipe

        expectedStop = false
        currentProcess = proc

        attachReader(pipe: stdoutPipe, isError: false, gen: myGen)
        attachReader(pipe: stderrPipe, isError: true, gen: myGen)

        proc.terminationHandler = { [weak self] finishedProc in
            Task { @MainActor in
                guard let self else { return }
                stdoutPipe.fileHandleForReading.readabilityHandler = nil
                stderrPipe.fileHandleForReading.readabilityHandler = nil
                guard self.generation == myGen else { return }
                self.currentProcess = nil
                if self.expectedStop {
                    self.onStateChanged?(.stopped)
                } else {
                    let msg = self.lastErrorLine.isEmpty
                        ? "引擎意外退出（状态码 \(finishedProc.terminationStatus)）"
                        : self.lastErrorLine
                    self.onStateChanged?(.error(msg))
                }
            }
        }

        do {
            try proc.run()
            // 写入完整 .pbprofile 并立即关闭写端触发 EOF
            stdinPipe.fileHandleForWriting.write(jsonData)
            try? stdinPipe.fileHandleForWriting.close()
        } catch {
            currentProcess = nil
            onStateChanged?(.error("无法启动 ProxyBridge：\(error.localizedDescription)"))
        }
    }

    func stop() async {
        generation += 1
        await stopInternal(updateState: true)
    }

    /// 供 applicationWillTerminate 同步调用，确保退出 ProxyLauncher 时清理掉代理隧道
    func stopSyncForTermination() {
        expectedStop = true
        guard let proc = currentProcess, proc.isRunning else {
            currentProcess = nil
            return
        }
        proc.terminate()
        let deadline = Date().addingTimeInterval(2.5)
        while proc.isRunning && Date() < deadline {
            Thread.sleep(forTimeInterval: 0.05)
        }
        if proc.isRunning {
            kill(proc.processIdentifier, SIGKILL)
        }
        currentProcess = nil
    }

    private func stopInternal(updateState: Bool) async {
        expectedStop = true
        if let proc = currentProcess, proc.isRunning {
            proc.terminate() // SIGTERM -> CLIRunner 自动清空规则并停止隧道
            for _ in 0..<30 {
                if !proc.isRunning { break }
                try? await Task.sleep(nanoseconds: 100_000_000)
            }
            if proc.isRunning {
                kill(proc.processIdentifier, SIGKILL)
                try? await Task.sleep(nanoseconds: 150_000_000)
            }
        }
        currentProcess = nil
        if updateState {
            onStateChanged?(.stopped)
        }
    }

    private func quitProxyBridgeGUIIfRunning() async {
        // 1. 温和退出正在运行的 ProxyBridge GUI 窗口
        let running = NSRunningApplication.runningApplications(withBundleIdentifier: Self.bundleIdentifier)
            .filter { $0.processIdentifier != currentProcess?.processIdentifier }
        if !running.isEmpty {
            appendLog("检测到 ProxyBridge 窗口正在运行，正在接管控制权...", isError: false)
            for app in running {
                app.terminate()
            }
            for _ in 0..<25 {
                try? await Task.sleep(nanoseconds: 100_000_000)
                let still = NSRunningApplication.runningApplications(withBundleIdentifier: Self.bundleIdentifier)
                    .filter { $0.processIdentifier != currentProcess?.processIdentifier }
                if still.isEmpty { break }
            }
        }

        // 2. 清理可能残留的旧 ProxyBridge --cli 进程，避免锁冲突
        let stalePids = findStaleProxyBridgeCLIPids(excluding: currentProcess?.processIdentifier)
        if !stalePids.isEmpty {
            appendLog("清理残留的 ProxyBridge CLI 进程...", isError: false)
            for pid in stalePids {
                kill(pid, SIGTERM)
            }
            for _ in 0..<25 {
                try? await Task.sleep(nanoseconds: 100_000_000)
                if findStaleProxyBridgeCLIPids(excluding: currentProcess?.processIdentifier).isEmpty {
                    try? await Task.sleep(nanoseconds: 200_000_000)
                    break
                }
            }
        }
    }

    private func findStaleProxyBridgeCLIPids(excluding ownPid: Int32?) -> [pid_t] {
        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/usr/bin/pgrep")
        proc.arguments = ["-f", "ProxyBridge.app/Contents/MacOS/ProxyBridge --cli"]
        let pipe = Pipe()
        proc.standardOutput = pipe
        proc.standardError = Pipe()
        do {
            try proc.run()
            proc.waitUntilExit()
            let data = pipe.fileHandleForReading.readDataToEndOfFile()
            let out = String(data: data, encoding: .utf8) ?? ""
            return out.split(whereSeparator: \.isNewline).compactMap { line -> pid_t? in
                guard let pid = Int32(line.trimmingCharacters(in: .whitespaces)) else { return nil }
                if let own = ownPid, pid == own { return nil }
                return pid
            }
        } catch {
            return []
        }
    }

    private func attachReader(pipe: Pipe, isError: Bool, gen: Int) {
        let handle = pipe.fileHandleForReading
        let lineBuffer = LockedLineBuffer()

        handle.readabilityHandler = { [weak self] fh in
            let data = fh.availableData
            if data.isEmpty {
                fh.readabilityHandler = nil
                return
            }
            guard let chunk = String(data: data, encoding: .utf8) else { return }

            let completedLines = lineBuffer.appendAndExtractLines(chunk)

            if !completedLines.isEmpty {
                Task { @MainActor in
                    guard let self, self.generation == gen else { return }
                    for line in completedLines {
                        self.handleOutputLine(line, isError: isError)
                    }
                }
            }
        }
    }

    private func handleOutputLine(_ line: String, isError: Bool) {
        appendLog(line, isError: isError || line.hasPrefix("ERROR:"))

        if line.contains("waiting for your approval") {
            onStateChanged?(.waitingApproval)
        } else if line.contains("Redirecting traffic") {
            onStateChanged?(.running(appCount: activeAppCount))
        } else if line.hasPrefix("ERROR:") {
            let cleaned = line.replacingOccurrences(of: "ERROR:", with: "")
                .trimmingCharacters(in: .whitespacesAndNewlines)
            lastErrorLine = cleaned
        }
    }

    func appendExternalLog(_ text: String, isError: Bool = false) {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        appendLog(trimmed, isError: isError)
    }

    private func appendLog(_ text: String, isError: Bool) {
        let now = Date()
        fileLogger.append(date: now, text: text, isError: isError)
        let item = ProxyBridgeLogLine(
            timestamp: timeFormatter.string(from: now),
            text: text,
            isError: isError
        )
        onLogAppended?(item)
    }
}
