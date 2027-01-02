import AppKit
import Foundation

enum ChromiumFlagMode: String, Codable, CaseIterable, Identifiable {
    case auto = "auto"
    case forceOn = "on"
    case forceOff = "off"

    var id: String { rawValue }

    var displayName: String {
        switch self {
        case .auto: return "自动识别"
        case .forceOn: return "强制注入"
        case .forceOff: return "不注入"
        }
    }
}

enum ProxyBridgeProtocol: String, Codable, CaseIterable, Identifiable {
    case tcp = "TCP"
    case udp = "UDP"
    case both = "BOTH"

    var id: String { rawValue }

    var displayName: String {
        switch self {
        case .tcp: return "仅 TCP（推荐）"
        case .both: return "TCP + UDP"
        case .udp: return "仅 UDP"
        }
    }
}

enum ProxyBridgeProxyType: String, Codable, CaseIterable, Identifiable {
    case socks5 = "socks5"
    case http = "http"

    var id: String { rawValue }

    var displayName: String {
        switch self {
        case .socks5: return "SOCKS5（推荐）"
        case .http: return "HTTP"
        }
    }
}

struct PerAppConfig: Codable, Equatable {
    var customProxyURL: String = ""
    var chromiumFlagMode: ChromiumFlagMode = .auto
    var extraEnvText: String = ""
    var extraArgsText: String = ""
    var pbProtocol: ProxyBridgeProtocol = .tcp
    var pbExtraPatterns: String = ""
    var pbAutoPatterns: [String] = []
    var pbIgnoredPatterns: [String] = []

    init(
        customProxyURL: String = "",
        chromiumFlagMode: ChromiumFlagMode = .auto,
        extraEnvText: String = "",
        extraArgsText: String = "",
        pbProtocol: ProxyBridgeProtocol = .tcp,
        pbExtraPatterns: String = "",
        pbAutoPatterns: [String] = [],
        pbIgnoredPatterns: [String] = []
    ) {
        self.customProxyURL = customProxyURL
        self.chromiumFlagMode = chromiumFlagMode
        self.extraEnvText = extraEnvText
        self.extraArgsText = extraArgsText
        self.pbProtocol = pbProtocol
        self.pbExtraPatterns = pbExtraPatterns
        self.pbAutoPatterns = Self.deduplicatePatterns(pbAutoPatterns)
        self.pbIgnoredPatterns = Self.deduplicatePatterns(pbIgnoredPatterns)
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        customProxyURL = try c.decodeIfPresent(String.self, forKey: .customProxyURL) ?? ""
        chromiumFlagMode = try c.decodeIfPresent(ChromiumFlagMode.self, forKey: .chromiumFlagMode) ?? .auto
        extraEnvText = try c.decodeIfPresent(String.self, forKey: .extraEnvText) ?? ""
        extraArgsText = try c.decodeIfPresent(String.self, forKey: .extraArgsText) ?? ""
        pbProtocol = try c.decodeIfPresent(ProxyBridgeProtocol.self, forKey: .pbProtocol) ?? .tcp
        pbExtraPatterns = try c.decodeIfPresent(String.self, forKey: .pbExtraPatterns) ?? ""
        pbAutoPatterns = Self.deduplicatePatterns(try c.decodeIfPresent([String].self, forKey: .pbAutoPatterns) ?? [])
        pbIgnoredPatterns = Self.deduplicatePatterns(try c.decodeIfPresent([String].self, forKey: .pbIgnoredPatterns) ?? [])
    }

    var isCustomized: Bool {
        !customProxyURL.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            || chromiumFlagMode != .auto
            || !extraEnvText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            || !extraArgsText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            || pbProtocol != .tcp
            || !pbExtraPatterns.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            || !pbAutoPatterns.isEmpty
            || !pbIgnoredPatterns.isEmpty
    }

    static func deduplicatePatterns(_ raw: [String]) -> [String] {
        var result: [String] = []
        var seen = Set<String>()
        for item in raw {
            let trimmed = item.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmed.isEmpty else { continue }
            let key = trimmed.lowercased()
            if seen.insert(key).inserted {
                result.append(trimmed)
            }
        }
        return result
    }
}

struct AppUsageRecord: Codable, Equatable {
    var launchCount: Int = 0
    var lastLaunchedAt: TimeInterval = 0
}

struct ProxyConfig: Codable, Equatable {
    var proxyURL: String = "http://127.0.0.1:7897"
    var noProxy: String = "localhost,127.0.0.1,::1,*.local"
    var autoChromiumFlags: Bool = true
    var injectAgyGatewayProxy: Bool = true
    var warnWhenProxyOffline: Bool = true
    var pinnedPaths: [String] = []
    var customAppPaths: [String] = []
    var perAppConfigs: [String: PerAppConfig] = [:]
    var usageHistory: [String: AppUsageRecord] = [:]

    // ProxyBridge 系统级分流配置
    var proxyBridgeEnabled: Bool = true
    var proxyBridgeProxyType: ProxyBridgeProxyType = .socks5
    var proxyBridgeEnableDNS: Bool = true
    var autoResumeAfterTun: Bool = true
    var proxyBridgeAppPaths: [String] = []
    var proxyBridgeInitialized: Bool = false
    var proxyBridgeCustomDir: String = ""
    var autoDiscoverCompanions: Bool = true

    // 极简白名单：只展示用户主动管理的应用
    var managedAppPaths: [String] = []
    var managedAppsInitialized: Bool = false

    // 自动更新配置
    var autoCheckUpdates: Bool = true
    var skippedUpdateVersion: String = ""
    var lastUpdateCheckAt: TimeInterval = 0
    var lastProxyBridgeUpdateCheckAt: TimeInterval = 0

    static let defaultConfig = ProxyConfig()

    init(
        proxyURL: String = "http://127.0.0.1:7897",
        noProxy: String = "localhost,127.0.0.1,::1,*.local",
        autoChromiumFlags: Bool = true,
        injectAgyGatewayProxy: Bool = true,
        warnWhenProxyOffline: Bool = true,
        pinnedPaths: [String] = [],
        customAppPaths: [String] = [],
        perAppConfigs: [String: PerAppConfig] = [:],
        usageHistory: [String: AppUsageRecord] = [:],
        proxyBridgeEnabled: Bool = true,
        proxyBridgeProxyType: ProxyBridgeProxyType = .socks5,
        proxyBridgeEnableDNS: Bool = true,
        autoResumeAfterTun: Bool = true,
        proxyBridgeAppPaths: [String] = [],
        proxyBridgeInitialized: Bool = false,
        proxyBridgeCustomDir: String = "",
        autoDiscoverCompanions: Bool = true,
        managedAppPaths: [String] = [],
        managedAppsInitialized: Bool = false,
        autoCheckUpdates: Bool = true,
        skippedUpdateVersion: String = "",
        lastUpdateCheckAt: TimeInterval = 0,
        lastProxyBridgeUpdateCheckAt: TimeInterval = 0
    ) {
        self.proxyURL = proxyURL
        self.noProxy = noProxy
        self.autoChromiumFlags = autoChromiumFlags
        self.injectAgyGatewayProxy = injectAgyGatewayProxy
        self.warnWhenProxyOffline = warnWhenProxyOffline
        self.pinnedPaths = pinnedPaths
        self.customAppPaths = customAppPaths
        self.perAppConfigs = perAppConfigs
        self.usageHistory = usageHistory
        self.proxyBridgeEnabled = proxyBridgeEnabled
        self.proxyBridgeProxyType = proxyBridgeProxyType
        self.proxyBridgeEnableDNS = proxyBridgeEnableDNS
        self.autoResumeAfterTun = autoResumeAfterTun
        self.proxyBridgeAppPaths = proxyBridgeAppPaths
        self.proxyBridgeInitialized = proxyBridgeInitialized
        self.proxyBridgeCustomDir = proxyBridgeCustomDir
        self.autoDiscoverCompanions = autoDiscoverCompanions
        self.managedAppPaths = managedAppPaths
        self.managedAppsInitialized = managedAppsInitialized
        self.autoCheckUpdates = autoCheckUpdates
        self.skippedUpdateVersion = skippedUpdateVersion
        self.lastUpdateCheckAt = lastUpdateCheckAt
        self.lastProxyBridgeUpdateCheckAt = lastProxyBridgeUpdateCheckAt
    }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        proxyURL = try c.decodeIfPresent(String.self, forKey: .proxyURL) ?? "http://127.0.0.1:7897"
        noProxy = try c.decodeIfPresent(String.self, forKey: .noProxy) ?? "localhost,127.0.0.1,::1,*.local"
        autoChromiumFlags = try c.decodeIfPresent(Bool.self, forKey: .autoChromiumFlags) ?? true
        injectAgyGatewayProxy = try c.decodeIfPresent(Bool.self, forKey: .injectAgyGatewayProxy) ?? true
        warnWhenProxyOffline = try c.decodeIfPresent(Bool.self, forKey: .warnWhenProxyOffline) ?? true
        pinnedPaths = try c.decodeIfPresent([String].self, forKey: .pinnedPaths) ?? []
        customAppPaths = try c.decodeIfPresent([String].self, forKey: .customAppPaths) ?? []
        perAppConfigs = try c.decodeIfPresent([String: PerAppConfig].self, forKey: .perAppConfigs) ?? [:]
        usageHistory = try c.decodeIfPresent([String: AppUsageRecord].self, forKey: .usageHistory) ?? [:]
        proxyBridgeEnabled = try c.decodeIfPresent(Bool.self, forKey: .proxyBridgeEnabled) ?? true
        proxyBridgeProxyType = try c.decodeIfPresent(ProxyBridgeProxyType.self, forKey: .proxyBridgeProxyType) ?? .socks5
        proxyBridgeEnableDNS = try c.decodeIfPresent(Bool.self, forKey: .proxyBridgeEnableDNS) ?? true
        autoResumeAfterTun = try c.decodeIfPresent(Bool.self, forKey: .autoResumeAfterTun) ?? true
        proxyBridgeAppPaths = try c.decodeIfPresent([String].self, forKey: .proxyBridgeAppPaths) ?? []
        proxyBridgeInitialized = try c.decodeIfPresent(Bool.self, forKey: .proxyBridgeInitialized) ?? false
        proxyBridgeCustomDir = try c.decodeIfPresent(String.self, forKey: .proxyBridgeCustomDir) ?? ""
        autoDiscoverCompanions = try c.decodeIfPresent(Bool.self, forKey: .autoDiscoverCompanions) ?? true
        managedAppPaths = try c.decodeIfPresent([String].self, forKey: .managedAppPaths) ?? []
        managedAppsInitialized = try c.decodeIfPresent(Bool.self, forKey: .managedAppsInitialized) ?? false
        autoCheckUpdates = try c.decodeIfPresent(Bool.self, forKey: .autoCheckUpdates) ?? true
        skippedUpdateVersion = try c.decodeIfPresent(String.self, forKey: .skippedUpdateVersion) ?? ""
        lastUpdateCheckAt = try c.decodeIfPresent(TimeInterval.self, forKey: .lastUpdateCheckAt) ?? 0
        lastProxyBridgeUpdateCheckAt = try c.decodeIfPresent(TimeInterval.self, forKey: .lastProxyBridgeUpdateCheckAt) ?? 0
    }
}

struct AppEntry: Identifiable, Equatable {
    let id: String // standardized path
    let path: String
    let name: String
    let bundleId: String
    let executableName: String
    let isChromiumBased: Bool
    let isAntigravity: Bool
    let isCustomAdded: Bool
    var isPinned: Bool
    var isRunning: Bool
    var isProxiedByUs: Bool
    var isProxyBridgeSelected: Bool

    static func == (lhs: AppEntry, rhs: AppEntry) -> Bool {
        lhs.id == rhs.id
            && lhs.name == rhs.name
            && lhs.bundleId == rhs.bundleId
            && lhs.executableName == rhs.executableName
            && lhs.isChromiumBased == rhs.isChromiumBased
            && lhs.isAntigravity == rhs.isAntigravity
            && lhs.isCustomAdded == rhs.isCustomAdded
            && lhs.isPinned == rhs.isPinned
            && lhs.isRunning == rhs.isRunning
            && lhs.isProxiedByUs == rhs.isProxiedByUs
            && lhs.isProxyBridgeSelected == rhs.isProxyBridgeSelected
    }
}

enum ProxyStatus: Equatable {
    case checking
    case online(host: String, port: Int)
    case offline(host: String, port: Int)
    case invalid(String)

    var isOnline: Bool {
        if case .online = self { return true }
        return false
    }

    var label: String {
        switch self {
        case .checking:
            return "检测中..."
        case let .online(host, port):
            return "代理在线 \(host):\(port)"
        case let .offline(host, port):
            return "代理未连接 \(host):\(port)"
        case let .invalid(msg):
            return msg
        }
    }
}

struct ToastMessage: Equatable {
    enum Kind {
        case success
        case warning
        case error
        case info
    }

    let id = UUID()
    let kind: Kind
    let text: String
}

struct UpdateReleaseInfo: Equatable, Sendable {
    let version: String
    let tagName: String
    let htmlURL: String
    let assetName: String
    let assetDownloadURL: String
    let assetSize: Int64
    let checksumsDownloadURL: String
}

enum UpdateState: Equatable {
    case idle
    case checking(previousRelease: UpdateReleaseInfo?)
    case upToDate
    case available(UpdateReleaseInfo)
    case downloading(release: UpdateReleaseInfo, progress: Double, downloaded: Int64, total: Int64)
    case verifying(UpdateReleaseInfo)
    case installing(UpdateReleaseInfo)
    case error(message: String, previousRelease: UpdateReleaseInfo?)

    var release: UpdateReleaseInfo? {
        switch self {
        case let .checking(prev): return prev
        case let .available(rel): return rel
        case let .downloading(rel, _, _, _): return rel
        case let .verifying(rel): return rel
        case let .installing(rel): return rel
        case let .error(_, prev): return prev
        case .idle, .upToDate: return nil
        }
    }

    var isBusy: Bool {
        switch self {
        case .checking, .downloading, .verifying, .installing:
            return true
        case .idle, .upToDate, .available, .error:
            return false
        }
    }
}

struct ProxyBridgeReleaseInfo: Equatable, Sendable {
    let version: String
    let tagName: String
    let htmlURL: String
    let releaseDate: String
    let note: String
}

enum ProxyBridgeUpdateState: Equatable {
    case idle
    case checking(previousRelease: ProxyBridgeReleaseInfo?)
    case upToDate
    case available(ProxyBridgeReleaseInfo)
    case majorVersionNotice(ProxyBridgeReleaseInfo)
    case osUnsupported(latestVersion: String, minOSLabel: String)
    case error(message: String, previousRelease: ProxyBridgeReleaseInfo?)

    var release: ProxyBridgeReleaseInfo? {
        switch self {
        case let .checking(prev): return prev
        case let .available(rel): return rel
        case let .majorVersionNotice(rel): return rel
        case let .error(_, prev): return prev
        case .idle, .upToDate, .osUnsupported: return nil
        }
    }

    var isBusy: Bool {
        if case .checking = self { return true }
        return false
    }
}

final class ConfigStore {
    private let configDirURL: URL
    private let configFileURL: URL

    init() {
        let appSupport = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("Library/Application Support")
        self.configDirURL = appSupport.appendingPathComponent("ProxyLauncher", isDirectory: true)
        self.configFileURL = configDirURL.appendingPathComponent("config.json")
    }

    var configDir: URL { configDirURL }
    var configPath: String { configFileURL.path }

    func load() -> ProxyConfig {
        let fm = FileManager.default
        if !fm.fileExists(atPath: configFileURL.path) {
            var cfg = ProxyConfig.defaultConfig
            // 首次初始化时，若本机安装了 Antigravity，自动置顶方便直接点选
            let agyPath = "/Applications/Antigravity.app"
            if fm.fileExists(atPath: agyPath) {
                cfg.pinnedPaths = [URL(fileURLWithPath: agyPath).standardizedFileURL.path]
            }
            save(cfg)
            return cfg
        }

        do {
            let data = try Data(contentsOf: configFileURL)
            return try JSONDecoder().decode(ProxyConfig.self, from: data)
        } catch {
            return ProxyConfig.defaultConfig
        }
    }

    func save(_ config: ProxyConfig) {
        let fm = FileManager.default
        do {
            if !fm.fileExists(atPath: configDirURL.path) {
                try fm.createDirectory(at: configDirURL, withIntermediateDirectories: true)
            }
            let encoder = JSONEncoder()
            encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
            let data = try encoder.encode(config)
            try data.write(to: configFileURL, options: .atomic)
        } catch {
            NSLog("ProxyLauncher: failed to save config: \(error)")
        }
    }
}

enum ProxyURLParser {
    static func normalize(_ raw: String) -> String {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return "" }
        if trimmed.contains("://") {
            return trimmed
        }
        return "http://\(trimmed)"
    }

    static func parseHostPort(_ raw: String) -> (host: String, port: Int, normalized: String)? {
        let normalized = normalize(raw)
        guard !normalized.isEmpty,
              let components = URLComponents(string: normalized),
              let host = components.host, !host.isEmpty else {
            return nil
        }
        let scheme = (components.scheme ?? "http").lowercased()
        let port = components.port ?? (scheme == "https" ? 443 : (scheme.hasPrefix("socks") ? 1080 : 80))
        guard port > 0 && port <= 65535 else { return nil }
        return (host, port, normalized)
    }

    static func chromiumBypassList(from noProxy: String) -> String {
        let items = noProxy
            .split(separator: ",")
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
            .map { item -> String in
                if item == "::1" { return "[::1]" }
                return item
            }
        return items.joined(separator: ";")
    }

    static func parseExtraEnv(_ text: String) -> [(String, String)] {
        text.split(whereSeparator: \.isNewline)
            .compactMap { rawLine -> (String, String)? in
                let line = rawLine.trimmingCharacters(in: .whitespacesAndNewlines)
                guard !line.isEmpty, !line.hasPrefix("#"),
                      let eqIndex = line.firstIndex(of: "=") else {
                    return nil
                }
                let key = String(line[..<eqIndex]).trimmingCharacters(in: .whitespaces)
                let val = String(line[line.index(after: eqIndex)...]).trimmingCharacters(in: .whitespaces)
                guard !key.isEmpty else { return nil }
                return (key, val)
            }
    }

    static func parseExtraArgs(_ text: String) -> [String] {
        var result: [String] = []
        var current = ""
        var inSingleQuote = false
        var inDoubleQuote = false
        var escaping = false

        for ch in text {
            if escaping {
                current.append(ch)
                escaping = false
                continue
            }
            if ch == "\\" && !inSingleQuote {
                escaping = true
                continue
            }
            if ch == "'" && !inDoubleQuote {
                inSingleQuote.toggle()
                continue
            }
            if ch == "\"" && !inSingleQuote {
                inDoubleQuote.toggle()
                continue
            }
            if ch.isWhitespace && !inSingleQuote && !inDoubleQuote {
                if !current.isEmpty {
                    result.append(current)
                    current = ""
                }
            } else {
                current.append(ch)
            }
        }
        if !current.isEmpty {
            result.append(current)
        }
        return result
    }
}
