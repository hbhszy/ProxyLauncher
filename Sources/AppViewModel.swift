import AppKit
import Combine
import Foundation
import SwiftUI
import UniformTypeIdentifiers

enum ActiveScreen: Equatable {
    case apps
    case addApps
    case settings
    case logs
    case appDetail(String) // app path
}

struct PendingActionAlert: Identifiable {
    enum Reason {
        case proxyOffline(AppEntry, restartIfRunning: Bool)
        case quitTimedOut(AppEntry, useProxy: Bool)
        case quitOnlyTimedOut(AppEntry)
    }

    let id = UUID()
    let reason: Reason
}

@MainActor
final class AppViewModel: ObservableObject {
    @Published var config: ProxyConfig
    @Published var apps: [AppEntry] = []
    @Published var searchText: String = ""
    @Published var proxyStatus: ProxyStatus = .checking
    @Published var activeScreen: ActiveScreen = .apps
    @Published var busyAppPath: String? = nil
    @Published var toast: ToastMessage? = nil
    @Published var pendingAlert: PendingActionAlert? = nil
    @Published var launchAtLogin: Bool = LaunchAtLoginManager.isEnabled

    // ProxyBridge 引擎状态与实时日志
    @Published var pbState: ProxyBridgeEngineState = .notInstalled
    @Published var pbLogs: [ProxyBridgeLogLine] = []
    @Published var isProxyBridgeBannerDismissed: Bool = false
    @Published var isProxyBridgeOutdatedBannerDismissed: Bool = false
    @Published var proxyBridgeVersion: String? = nil
    // Clash / 代理 TUN 冲突监控状态
    @Published var activeTunAdapterName: String? = nil
    private(set) var pausedByTunConflict: Bool = false

    // 自动更新状态
    @Published var updateState: UpdateState = .idle
    @Published var proxyBridgeUpdateState: ProxyBridgeUpdateState = .idle

    /// 供 AppDelegate 订阅，用于更新菜单栏状态图标
    var onProxyStatusChanged: ((ProxyStatus) -> Void)?
    /// 供 AppDelegate 控制弹出 NSOpenPanel / NSSavePanel 时防止 Popover 关闭
    var onRunModalPanel: ((() -> Void) -> Void)?
    /// 供 AppDelegate 根据内容动态调整 Popover 尺寸
    var onPreferredSizeChanged: ((NSSize) -> Void)?
    /// 供 AppDelegate 发送系统通知（title, message, isWarning）
    var onSystemNotificationRequested: ((String, String, Bool) -> Void)?

    private let store: ConfigStore
    private let pbController: ProxyBridgeController
    private var proxiedPaths = Set<String>()
    private var observers: [NSObjectProtocol] = []
    private var toastTask: Task<Void, Never>?
    private var pbReloadTask: Task<Void, Never>?
    private var pbReloadDueDate: Date?
    private var tunDebounceTask: Task<Void, Never>?
    private var tunAutoResumeTask: Task<Void, Never>?
    private var tunPollTimer: Timer?
    private var networkMonitor: NetworkChangeMonitor?
    private var companionPollTimer: Timer?
    private var companionScanTask: Task<Void, Never>?
    private var companionLaunchTriggerTask: Task<Void, Never>?
    private var companionScanInFlight: Bool = false
    private var initialUpdateDelayTask: Task<Void, Never>?
    private var updateCheckTask: Task<Void, Never>?
    private var pbUpdateCheckTask: Task<Void, Never>?
    private var updateDownloadTask: Task<Void, Never>?
    private var updatePollTimer: Timer?

    private static let proxyBridgeUpdateIntervalSeconds: TimeInterval = 259_200 // 3 days

    var currentVersion: String {
        AppUpdater.currentVersion
    }

    var isProxyBridgeInstalled: Bool {
        ProxyBridgeController.isInstalled(customDir: config.proxyBridgeCustomDir)
    }

    var showProxyBridgeInstallBanner: Bool {
        !isProxyBridgeInstalled && !isProxyBridgeBannerDismissed
    }

    var isProxyBridgeVersionTooOld: Bool {
        isProxyBridgeInstalled && ProxyBridgeUpdater.isVersionTooOld(proxyBridgeVersion)
    }

    var showProxyBridgeOutdatedBanner: Bool {
        isProxyBridgeVersionTooOld && !isProxyBridgeOutdatedBannerDismissed
    }

    var showUpdateBanner: Bool {
        switch updateState {
        case .downloading, .verifying, .installing:
            return true
        case let .available(rel):
            return rel.version.caseInsensitiveCompare(config.skippedUpdateVersion) != .orderedSame
        case let .error(_, prev):
            guard let prev else { return false }
            return prev.version.caseInsensitiveCompare(config.skippedUpdateVersion) != .orderedSame
        case .idle, .checking, .upToDate:
            return false
        }
    }

    var preferredPopoverSize: NSSize {
        switch activeScreen {
        case .apps:
            // 网格每行 4 个（包含末尾的「+ 添加」瓷砖）
            let totalTiles = managedApps.count + 1
            let rows = max(1, (totalTiles + 3) / 4)
            let visibleRows = min(rows, 3)
            let headerHeight: CGFloat = 50
            let updateExtra: CGFloat = showUpdateBanner ? 42 : 0
            let tunExtra: CGFloat = activeTunAdapterName != nil ? 38 : 0
            let pbInstallExtra: CGFloat = showProxyBridgeInstallBanner ? 38 : 0
            let pbOutdatedExtra: CGFloat = showProxyBridgeOutdatedBanner ? 38 : 0
            let approvalExtra: CGFloat = {
                if case .waitingApproval = pbState, isProxyBridgeInstalled && config.proxyBridgeEnabled { return 40 }
                return 0
            }()
            let errorExtra: CGFloat = {
                if case .error = pbState, isProxyBridgeInstalled && config.proxyBridgeEnabled { return 42 }
                return 0
            }()
            let alertExtra: CGFloat = pendingAlert != nil ? 62 : 0
            let gridHeight: CGFloat = CGFloat(visibleRows) * 82 + 20
            return NSSize(width: 320, height: headerHeight + updateExtra + tunExtra + pbInstallExtra + pbOutdatedExtra + approvalExtra + errorExtra + alertExtra + gridHeight)
        case .addApps:
            return NSSize(width: 348, height: 420)
        case .logs:
            return NSSize(width: 320, height: 380)
        case .settings:
            return NSSize(width: 316, height: isProxyBridgeInstalled ? 515 : 470)
        case let .appDetail(appPath):
            var detailHeight: CGFloat = isProxyBridgeInstalled ? 356 : 230
            if isProxyBridgeInstalled {
                let pa = perAppConfig(for: appPath)
                if !pa.pbAutoPatterns.isEmpty || !pa.pbIgnoredPatterns.isEmpty {
                    detailHeight += 68
                }
            }
            return NSSize(width: 316, height: detailHeight)
        }
    }

    func notifyPreferredSize() {
        onPreferredSizeChanged?(preferredPopoverSize)
    }

    init() {
        let store = ConfigStore()
        self.store = store
        self.pbController = ProxyBridgeController(logDirectory: store.configDir)
        var loaded = store.load()

        // 首次升级适配 ProxyBridge 时，若本机已安装 Gemini / Antigravity 则自动默认勾选
        if ProxyBridgeController.isInstalled(customDir: loaded.proxyBridgeCustomDir) && !loaded.proxyBridgeInitialized {
            let fm = FileManager.default
            var defaults: [String] = []
            for candidate in ["/Applications/Gemini.app", "/Applications/Antigravity.app"] {
                if fm.fileExists(atPath: candidate) {
                    defaults.append(URL(fileURLWithPath: candidate).standardizedFileURL.path)
                }
            }
            if loaded.proxyBridgeAppPaths.isEmpty {
                loaded.proxyBridgeAppPaths = defaults
            }
            loaded.proxyBridgeInitialized = true
            store.save(loaded)
        }

        // 首次升级适配极简白名单模式：自动把已启用/置顶/用过的应用纳入主列表
        if !loaded.managedAppsInitialized {
            let fm = FileManager.default
            var ordered: [String] = []
            var seen = Set<String>()
            func appendIfExists(_ raw: String) {
                let std = URL(fileURLWithPath: raw).standardizedFileURL.path
                guard !seen.contains(std), fm.fileExists(atPath: std) else { return }
                seen.insert(std)
                ordered.append(std)
            }
            for p in loaded.proxyBridgeAppPaths { appendIfExists(p) }
            for p in loaded.pinnedPaths { appendIfExists(p) }
            for p in loaded.usageHistory.keys { appendIfExists(p) }
            if ordered.isEmpty {
                for candidate in ["/Applications/Gemini.app", "/Applications/Antigravity.app"] {
                    appendIfExists(candidate)
                }
            }
            loaded.managedAppPaths = ordered
            loaded.managedAppsInitialized = true
            store.save(loaded)
        }

        self.config = loaded
        self.proxyBridgeVersion = ProxyBridgeController.installedVersion(customDir: loaded.proxyBridgeCustomDir)
        self.pbState = ProxyBridgeController.isInstalled(customDir: loaded.proxyBridgeCustomDir) ? .stopped : .notInstalled
        LaunchAtLoginManager.syncPathIfInstalled()
        self.launchAtLogin = LaunchAtLoginManager.isEnabled

        pbController.onStateChanged = { [weak self] state in
            self?.pbState = state
        }
        pbController.onLogAppended = { [weak self] line in
            guard let self else { return }
            self.pbLogs.append(line)
            if self.pbLogs.count > 600 {
                // 优先淘汰旧的 DIRECT 日志，保留代理与系统状态日志
                if let idx = self.pbLogs.firstIndex(where: { $0.text.localizedCaseInsensitiveContains("via direct") }) {
                    self.pbLogs.remove(at: idx)
                } else {
                    self.pbLogs.removeFirst(self.pbLogs.count - 600)
                }
            }
        }

        setupWorkspaceObservers()
        setupTunMonitoring()
        setupCompanionDiscoveryTimer()
        setupUpdateScheduler()
        refreshApps()

        Task {
            await checkProxy()
            let initialTun = await Task.detached(priority: .utility) {
                TunDetector.detectActiveTunAdapter()
            }.value
            if let initialTun {
                self.handleTunDetectionResult(initialTun, isInitialCheck: true)
            } else if self.isProxyBridgeInstalled && self.config.proxyBridgeEnabled {
                await self.applyProxyBridgeNow()
            }
        }
    }

    deinit {
        tunPollTimer?.invalidate()
        tunDebounceTask?.cancel()
        tunAutoResumeTask?.cancel()
        networkMonitor?.stop()
        companionPollTimer?.invalidate()
        companionScanTask?.cancel()
        companionLaunchTriggerTask?.cancel()
        updatePollTimer?.invalidate()
        initialUpdateDelayTask?.cancel()
        updateCheckTask?.cancel()
        pbUpdateCheckTask?.cancel()
        updateDownloadTask?.cancel()
        let nc = NSWorkspace.shared.notificationCenter
        for obs in observers {
            nc.removeObserver(obs)
        }
    }

    func stopProxyBridgeForTermination() {
        tunPollTimer?.invalidate()
        tunPollTimer = nil
        tunDebounceTask?.cancel()
        tunDebounceTask = nil
        tunAutoResumeTask?.cancel()
        tunAutoResumeTask = nil
        networkMonitor?.stop()
        networkMonitor = nil
        companionPollTimer?.invalidate()
        companionPollTimer = nil
        companionScanTask?.cancel()
        companionScanTask = nil
        companionLaunchTriggerTask?.cancel()
        companionLaunchTriggerTask = nil
        updatePollTimer?.invalidate()
        updatePollTimer = nil
        initialUpdateDelayTask?.cancel()
        initialUpdateDelayTask = nil
        updateCheckTask?.cancel()
        updateCheckTask = nil
        pbUpdateCheckTask?.cancel()
        pbUpdateCheckTask = nil
        updateDownloadTask?.cancel()
        updateDownloadTask = nil
        pbReloadTask?.cancel()
        pbController.stopSyncForTermination()
    }

    private func setupWorkspaceObservers() {
        let nc = NSWorkspace.shared.notificationCenter
        let launchObs = nc.addObserver(
            forName: NSWorkspace.didLaunchApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] note in
            let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            let launchedPath = app?.bundleURL?.standardizedFileURL.path
            Task { @MainActor in
                self?.syncRunningStates()
                if let p = launchedPath, self?.config.proxyBridgeAppPaths.contains(p) == true {
                    self?.scheduleDelayedCompanionDiscovery(delayNanoseconds: 2_500_000_000)
                }
            }
        }

        let termObs = nc.addObserver(
            forName: NSWorkspace.didTerminateApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] note in
            let app = note.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication
            let terminatedPath = app?.bundleURL?.standardizedFileURL.path
            Task { @MainActor in
                if let p = terminatedPath {
                    let stillRunning = NSWorkspace.shared.runningApplications.contains {
                        $0.bundleURL?.standardizedFileURL.path == p
                    }
                    if !stillRunning {
                        self?.proxiedPaths.remove(p)
                    }
                }
                self?.syncRunningStates()
            }
        }

        observers = [launchObs, termObs]
    }

    func onPopoverOpened() {
        syncRunningStates()
        if !isProxyBridgeInstalled {
            pbState = .notInstalled
        }
        checkTunConflict(isInitialCheck: false)
        Task {
            await checkProxy()
        }
    }

    func checkProxy() async {
        proxyStatus = .checking
        let status = await ProxyProbe.check(rawURL: config.proxyURL)
        proxyStatus = status
        onProxyStatusChanged?(status)
    }

    func refreshApps() {
        let running = AppLauncher.snapshotRunningApps()
        let pinned = Set(config.pinnedPaths)
        let pbSelected = Set(config.proxyBridgeAppPaths)
        apps = AppScanner.scan(
            pinnedPaths: pinned,
            customAppPaths: config.customAppPaths,
            runningPaths: running.paths,
            runningBundleIds: running.bundleIds,
            proxiedPaths: proxiedPaths,
            proxyBridgeSelectedPaths: pbSelected
        )
    }

    func syncRunningStates() {
        let running = AppLauncher.snapshotRunningApps()
        for idx in apps.indices {
            let entry = apps[idx]
            let isRunning = running.paths.contains(entry.path)
                || (!entry.bundleId.isEmpty && running.bundleIds.contains(entry.bundleId))
            apps[idx].isRunning = isRunning
            if !isRunning {
                proxiedPaths.remove(entry.path)
            }
            apps[idx].isProxiedByUs = isRunning && proxiedPaths.contains(entry.path)
        }
    }

    // MARK: - 极简主列表 & 搜索发现

    var filteredApps: [AppEntry] {
        let query = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !query.isEmpty else { return apps }
        return apps.filter {
            $0.name.localizedCaseInsensitiveContains(query)
                || $0.bundleId.localizedCaseInsensitiveContains(query)
                || $0.executableName.localizedCaseInsensitiveContains(query)
                || $0.path.localizedCaseInsensitiveContains(query)
        }
    }

    var managedAppSet: Set<String> {
        Set(config.managedAppPaths).union(config.proxyBridgeAppPaths)
    }

    /// 主界面展示的应用：只包含用户加入管理的软件（已开启代理优先，其次按最近使用/名称）
    var managedApps: [AppEntry] {
        let managed = managedAppSet
        return filteredApps
            .filter { managed.contains($0.path) }
            .sorted { lhs, rhs in
                if lhs.isProxyBridgeSelected != rhs.isProxyBridgeSelected {
                    return lhs.isProxyBridgeSelected
                }
                let lRec = usageRecord(for: lhs.path)
                let rRec = usageRecord(for: rhs.path)
                if lRec.lastLaunchedAt != rRec.lastLaunchedAt {
                    return lRec.lastLaunchedAt > rRec.lastLaunchedAt
                }
                return lhs.name.localizedCaseInsensitiveCompare(rhs.name) == .orderedAscending
            }
    }

    /// 未加入主列表的本机其他应用（用于添加应用页或搜索时快捷添加）
    var unmanagedApps: [AppEntry] {
        let managed = managedAppSet
        return filteredApps
            .filter { !managed.contains($0.path) }
            .sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
    }

    func allUnmanagedApps(matching query: String) -> [AppEntry] {
        let managed = managedAppSet
        let q = query.trimmingCharacters(in: .whitespacesAndNewlines)
        return apps
            .filter { !managed.contains($0.path) }
            .filter { entry in
                guard !q.isEmpty else { return true }
                return entry.name.localizedCaseInsensitiveContains(q)
                    || entry.bundleId.localizedCaseInsensitiveContains(q)
                    || entry.executableName.localizedCaseInsensitiveContains(q)
            }
            .sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
    }

    func addManagedApp(_ entry: AppEntry, enableProxy: Bool = true) {
        if !config.managedAppPaths.contains(entry.path) {
            config.managedAppPaths.append(entry.path)
        }
        recordUsage(for: entry.path)
        if enableProxy && isProxyBridgeInstalled {
            setProxyBridgeSelected(true, for: entry)
        } else {
            saveConfig()
            showToast(.success, "已添加「\(entry.name)」到列表")
        }
    }

    func removeManagedApp(_ entry: AppEntry) {
        let wasPBSelected = config.proxyBridgeAppPaths.contains(entry.path)
        config.managedAppPaths.removeAll { $0 == entry.path }
        config.proxyBridgeAppPaths.removeAll { $0 == entry.path }
        config.pinnedPaths.removeAll { $0 == entry.path }
        if entry.isCustomAdded {
            config.customAppPaths.removeAll { $0 == entry.path }
        }
        saveConfig()
        if let idx = apps.firstIndex(where: { $0.path == entry.path }) {
            apps[idx].isProxyBridgeSelected = false
        }
        if case let .appDetail(p) = activeScreen, p == entry.path {
            activeScreen = .apps
        }
        if entry.isCustomAdded {
            refreshApps()
        }
        if wasPBSelected && config.proxyBridgeEnabled {
            scheduleProxyBridgeReload()
        }
        showToast(.info, "已从列表移除「\(entry.name)」")
    }

    var proxiedRunningCount: Int {
        apps.filter(\.isProxiedByUs).count
    }

    var selectedProxyBridgeApps: [AppEntry] {
        apps.filter(\.isProxyBridgeSelected)
    }

    // MARK: - ProxyBridge 引擎控制

    func setProxyBridgeMasterEnabled(_ enabled: Bool) {
        guard isProxyBridgeInstalled else {
            showToast(.warning, "未检测到 /Applications/ProxyBridge.app")
            return
        }
        tunAutoResumeTask?.cancel()
        tunAutoResumeTask = nil
        pausedByTunConflict = false
        config.proxyBridgeEnabled = enabled
        saveConfig()

        pbReloadTask?.cancel()
        if enabled {
            Task {
                await applyProxyBridgeNow()
            }
            if let tun = activeTunAdapterName {
                showToast(.warning, "检测到 TUN（\(tun)）仍在运行，建议先关闭 Clash TUN 以防冲突")
            } else {
                showToast(.info, "正在启动 ProxyBridge 系统级分流...")
            }
        } else {
            Task {
                await pbController.stop()
            }
            showToast(.info, "已暂停 ProxyBridge 分流（可安全开启 Clash TUN）")
        }
        notifyPreferredSize()
    }

    // MARK: - TUN 冲突监控

    private func setupTunMonitoring() {
        let monitor = NetworkChangeMonitor { [weak self] in
            Task { @MainActor in
                self?.scheduleDebouncedTunCheck()
            }
        }
        monitor.start()
        networkMonitor = monitor

        tunPollTimer = Timer.scheduledTimer(withTimeInterval: 3.0, repeats: true) { [weak self] _ in
            Task { @MainActor in
                self?.checkTunConflict(isInitialCheck: false)
            }
        }
    }

    private func scheduleDebouncedTunCheck() {
        tunDebounceTask?.cancel()
        tunDebounceTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 500_000_000)
            guard !Task.isCancelled, let self else { return }
            self.checkTunConflict(isInitialCheck: false)
        }
    }

    private func checkTunConflict(isInitialCheck: Bool) {
        Task { [weak self] in
            let detected = await Task.detached(priority: .utility) {
                TunDetector.detectActiveTunAdapter()
            }.value
            guard let self else { return }
            self.handleTunDetectionResult(detected, isInitialCheck: isInitialCheck)
        }
    }

    private func handleTunDetectionResult(_ detectedAdapter: String?, isInitialCheck: Bool) {
        let wasActive = activeTunAdapterName != nil

        if let detectedAdapter {
            // 若正处于 TUN 闪断后的自动恢复等待期，立即取消恢复，保留 pausedByTunConflict 状态
            tunAutoResumeTask?.cancel()
            tunAutoResumeTask = nil

            let nameChanged = activeTunAdapterName?.caseInsensitiveCompare(detectedAdapter) != .orderedSame
            activeTunAdapterName = detectedAdapter

            if (!wasActive || isInitialCheck) && isProxyBridgeInstalled && config.proxyBridgeEnabled {
                config.proxyBridgeEnabled = false
                saveConfig()
                pbReloadTask?.cancel()
                pausedByTunConflict = true
                Task {
                    await pbController.stop()
                }

                showToast(.warning, "检测到 TUN（\(detectedAdapter)），已自动关闭分流引擎")
                notifySystem(
                    title: "检测到 Clash TUN 已开启",
                    message: "检测到虚拟网卡「\(detectedAdapter)」，已自动关闭 ProxyBridge 分流引擎以避免冲突。",
                    isWarning: true
                )
                notifyPreferredSize()
            } else if !wasActive || nameChanged {
                notifyPreferredSize()
            }
        } else if wasActive {
            let prevName = activeTunAdapterName ?? "TUN"
            let wasPausedByTun = pausedByTunConflict
            activeTunAdapterName = nil

            if wasPausedByTun && isProxyBridgeInstalled && !config.proxyBridgeEnabled {
                if config.autoResumeAfterTun {
                    scheduleTunAutoResume(prevName: prevName)
                } else {
                    pausedByTunConflict = false
                    notifySystem(
                        title: "Clash TUN 已关闭",
                        message: "虚拟网卡「\(prevName)」已停止，如需恢复按应用分流请在 ProxyLauncher 中重新开启总开关。",
                        isWarning: false
                    )
                }
            } else {
                pausedByTunConflict = false
            }

            notifyPreferredSize()
        }
    }

    private func scheduleTunAutoResume(prevName: String) {
        tunAutoResumeTask?.cancel()
        tunAutoResumeTask = Task { [weak self] in
            // 4 秒防抖，避开 Clash 切换配置/重载内核时的 TUN 短暂闪断
            try? await Task.sleep(nanoseconds: 4_000_000_000)
            guard !Task.isCancelled, let self else { return }

            let stillTun = await Task.detached(priority: .utility) {
                TunDetector.detectActiveTunAdapter()
            }.value
            guard !Task.isCancelled else { return }
            if let stillTun {
                self.handleTunDetectionResult(stillTun, isInitialCheck: false)
                return
            }

            guard self.activeTunAdapterName == nil,
                  self.pausedByTunConflict,
                  self.isProxyBridgeInstalled,
                  !self.config.proxyBridgeEnabled,
                  self.config.autoResumeAfterTun else {
                return
            }

            let probe = await ProxyProbe.check(rawURL: self.config.proxyURL)
            guard !Task.isCancelled else { return }
            self.proxyStatus = probe
            self.onProxyStatusChanged?(probe)

            guard self.activeTunAdapterName == nil,
                  self.pausedByTunConflict,
                  self.isProxyBridgeInstalled,
                  !self.config.proxyBridgeEnabled,
                  self.config.autoResumeAfterTun else {
                return
            }

            self.pausedByTunConflict = false
            self.tunAutoResumeTask = nil

            if probe.isOnline {
                self.config.proxyBridgeEnabled = true
                self.saveConfig()
                self.pbReloadTask?.cancel()
                Task {
                    await self.applyProxyBridgeNow()
                }
                self.showToast(.success, "Clash TUN 已关闭，已自动恢复分流")
                self.notifySystem(
                    title: "Clash TUN 已关闭",
                    message: "虚拟网卡「\(prevName)」已停止，已自动恢复 ProxyBridge 按应用分流。",
                    isWarning: false
                )
                self.notifyPreferredSize()
            } else {
                self.notifySystem(
                    title: "Clash TUN 已关闭",
                    message: "虚拟网卡「\(prevName)」已停止，但代理端口未在线，未自动恢复分流。",
                    isWarning: false
                )
            }
        }
    }

    private func notifySystem(title: String, message: String, isWarning: Bool) {
        onSystemNotificationRequested?(title, message, isWarning)
    }

    func setProxyBridgeSelected(_ selected: Bool, for entry: AppEntry) {
        if selected {
            if !config.managedAppPaths.contains(entry.path) {
                config.managedAppPaths.append(entry.path)
            }
            if !config.proxyBridgeAppPaths.contains(entry.path) {
                config.proxyBridgeAppPaths.append(entry.path)
            }
            recordUsage(for: entry.path)
        } else {
            config.proxyBridgeAppPaths.removeAll { $0 == entry.path }
        }

        // 若用户打开了某应用的系统级代理开关但总开关关着，自动打开总开关更直觉
        if selected && isProxyBridgeInstalled && !config.proxyBridgeEnabled {
            config.proxyBridgeEnabled = true
        }

        saveConfig()
        if let idx = apps.firstIndex(where: { $0.path == entry.path }) {
            apps[idx].isProxyBridgeSelected = selected
        }

        if isProxyBridgeInstalled && config.proxyBridgeEnabled {
            scheduleProxyBridgeReload()
            if selected && entry.isRunning {
                showToast(.success, "已启用「\(entry.name)」代理规则（如旧连接未切走可点重启）")
            } else if selected {
                showToast(.success, "已为「\(entry.name)」开启系统级代理")
            } else {
                showToast(.info, "已取消「\(entry.name)」系统级代理")
            }
        }
    }

    func scheduleProxyBridgeReload(delayMs: Int = 450) {
        guard isProxyBridgeInstalled && config.proxyBridgeEnabled else { return }
        let effectiveMs = max(50, delayMs)
        let candidateDue = Date().addingTimeInterval(Double(effectiveMs) / 1000.0)
        if pbReloadTask != nil, let existingDue = pbReloadDueDate, existingDue > Date(), candidateDue > existingDue {
            return
        }

        pbReloadTask?.cancel()
        pbReloadDueDate = candidateDue
        let delayNs = UInt64(effectiveMs) * 1_000_000
        pbReloadTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: delayNs)
            guard !Task.isCancelled, let self else { return }
            self.pbReloadDueDate = nil
            await self.applyProxyBridgeNow()
        }
    }

    // MARK: - 伴生进程自动发现引擎

    private func setupCompanionDiscoveryTimer() {
        companionPollTimer?.invalidate()
        companionPollTimer = Timer.scheduledTimer(withTimeInterval: 6.0, repeats: true) { [weak self] _ in
            Task { @MainActor in
                self?.triggerCompanionDiscovery()
            }
        }
    }

    private func scheduleDelayedCompanionDiscovery(delayNanoseconds: UInt64) {
        companionLaunchTriggerTask?.cancel()
        companionLaunchTriggerTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: delayNanoseconds)
            guard !Task.isCancelled, let self else { return }
            self.triggerCompanionDiscovery()
        }
    }

    func triggerCompanionDiscovery() {
        guard isProxyBridgeInstalled,
              config.proxyBridgeEnabled,
              config.autoDiscoverCompanions,
              !config.proxyBridgeAppPaths.isEmpty,
              !companionScanInFlight else {
            return
        }
        guard case .running = pbState else { return }

        let selected = apps.filter { config.proxyBridgeAppPaths.contains($0.path) }
        guard !selected.isEmpty else { return }

        let snapshot = CompanionDiscovery.buildDiscoverySnapshot(
            config: config,
            allApps: apps,
            selectedApps: selected
        )
        companionScanInFlight = true
        companionScanTask = Task { [weak self] in
            let found = await Task.detached(priority: .utility) {
                CompanionDiscovery.discoverNewPatterns(snapshot: snapshot)
            }.value
            guard let self else { return }
            self.companionScanInFlight = false
            guard !Task.isCancelled, !found.isEmpty, self.config.autoDiscoverCompanions else { return }
            self.mergeDiscoveredCompanions(found)
        }
    }

    private func mergeDiscoveredCompanions(_ found: [String: [String]]) {
        var anyAdded = false

        for (appPath, candidates) in found {
            guard !candidates.isEmpty, config.proxyBridgeAppPaths.contains(appPath) else { continue }
            var perApp = config.perAppConfigs[appPath] ?? PerAppConfig()
            var addedForApp: [String] = []

            for raw in candidates {
                if perApp.pbAutoPatterns.count >= CompanionDiscovery.maxAutoPatternsPerApp { break }
                let pat = raw.trimmingCharacters(in: .whitespacesAndNewlines)
                guard !pat.isEmpty else { continue }
                if perApp.pbIgnoredPatterns.contains(where: { $0.caseInsensitiveCompare(pat) == .orderedSame }) {
                    continue
                }
                if perApp.pbAutoPatterns.contains(where: { $0.caseInsensitiveCompare(pat) == .orderedSame }) {
                    continue
                }
                perApp.pbAutoPatterns.append(pat)
                addedForApp.append(pat)
            }

            if !addedForApp.isEmpty {
                config.perAppConfigs[appPath] = perApp
                anyAdded = true

                let appName = apps.first(where: { $0.path == appPath })?.name
                    ?? URL(fileURLWithPath: appPath).deletingPathExtension().lastPathComponent
                let patList = addedForApp.joined(separator: ", ")
                pbController.appendExternalLog("[AUTO] 为「\(appName)」自动关联进程规则：\(patList)")
            }
        }

        if anyAdded {
            saveConfig()
            scheduleProxyBridgeReload(delayMs: 2000)
            notifyPreferredSize()
        }
    }

    func ignoreAutoLearnedPattern(_ pattern: String, for appPath: String) {
        let trimmed = pattern.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !appPath.isEmpty, !trimmed.isEmpty else { return }

        var perApp = config.perAppConfigs[appPath] ?? PerAppConfig()
        perApp.pbAutoPatterns.removeAll { $0.caseInsensitiveCompare(trimmed) == .orderedSame }
        if !perApp.pbIgnoredPatterns.contains(where: { $0.caseInsensitiveCompare(trimmed) == .orderedSame }) {
            perApp.pbIgnoredPatterns.append(trimmed)
        }
        config.perAppConfigs[appPath] = perApp
        saveConfig()

        if config.proxyBridgeAppPaths.contains(appPath) && config.proxyBridgeEnabled {
            scheduleProxyBridgeReload(delayMs: 450)
        }
        notifyPreferredSize()
    }

    func resetIgnoredPatterns(for appPath: String) {
        guard !appPath.isEmpty, var perApp = config.perAppConfigs[appPath] else { return }
        guard !perApp.pbIgnoredPatterns.isEmpty else { return }

        perApp.pbIgnoredPatterns.removeAll()
        if perApp.isCustomized {
            config.perAppConfigs[appPath] = perApp
        } else {
            config.perAppConfigs.removeValue(forKey: appPath)
        }
        saveConfig()

        if config.proxyBridgeAppPaths.contains(appPath) && config.proxyBridgeEnabled {
            scheduleProxyBridgeReload(delayMs: 450)
        }
        notifyPreferredSize()
        triggerCompanionDiscovery()
    }

    private func makeCompanionCleanupContext(for appPath: String) -> CompanionCleanupContext {
        CompanionCleanupContext(
            perApp: perAppConfig(for: appPath),
            allAppsOwnership: CompanionDiscovery.buildOwnershipList(allApps: apps),
            proxyPorts: CompanionDiscovery.collectConfiguredProxyPorts(config: config)
        )
    }

    func applyProxyBridgeNow() async {
        guard isProxyBridgeInstalled else {
            pbState = .notInstalled
            return
        }
        guard config.proxyBridgeEnabled else {
            await pbController.stop()
            return
        }
        let selected = apps.filter { config.proxyBridgeAppPaths.contains($0.path) }
        await pbController.apply(config: config, selectedApps: selected)
    }

    func clearPBLogs() {
        pbLogs.removeAll()
        pbController.clearLogFile()
    }

    func dismissProxyBridgeBanner() {
        isProxyBridgeBannerDismissed = true
        notifyPreferredSize()
    }

    func openNetworkExtensionSettings() {
        let candidates = [
            "x-apple.systempreferences:com.apple.preference.security?General",
            "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension"
        ]
        for raw in candidates {
            if let url = URL(string: raw), NSWorkspace.shared.open(url) {
                return
            }
        }
    }

    func pickProxyBridgeApp() {
        let pickAction = { [weak self] in
            guard let self else { return }
            let panel = NSOpenPanel()
            panel.title = "选择 ProxyBridge.app 或所在目录"
            panel.canChooseFiles = true
            panel.canChooseDirectories = true
            panel.allowsMultipleSelection = false
            panel.treatsFilePackagesAsDirectories = false
            panel.allowedContentTypes = [.applicationBundle, .folder]
            panel.directoryURL = URL(fileURLWithPath: "/Applications")
            NSApp.activate(ignoringOtherApps: true)
            if panel.runModal() == .OK, let url = panel.url {
                let picked = url.standardizedFileURL.path
                if ProxyBridgeController.isInstalled(customDir: picked) {
                    self.config.proxyBridgeCustomDir = picked
                    self.saveConfig()
                    self.recheckProxyBridgeInstallation()
                } else {
                    self.showToast(.warning, "所选路径中未找到 ProxyBridge.app")
                }
            }
        }

        if let runner = onRunModalPanel {
            runner(pickAction)
        } else {
            pickAction()
        }
    }

    func openProxyBridgeDownloadPage(urlString: String? = nil) {
        let candidate = urlString ?? proxyBridgeUpdateState.release?.htmlURL
        let sanitized = ProxyBridgeUpdater.sanitizeReleaseURL(candidate)
        if let url = URL(string: sanitized) {
            NSWorkspace.shared.open(url)
        }
    }

    func dismissProxyBridgeOutdatedBanner() {
        isProxyBridgeOutdatedBannerDismissed = true
        notifyPreferredSize()
    }

    func recheckProxyBridgeInstallation() {
        proxyBridgeVersion = ProxyBridgeController.installedVersion(customDir: config.proxyBridgeCustomDir)
        if isProxyBridgeInstalled {
            if !isProxyBridgeVersionTooOld {
                isProxyBridgeOutdatedBannerDismissed = false
            }

            if let cachedRel = proxyBridgeUpdateState.release {
                switch ProxyBridgeUpdater.evaluateRelease(installedVersion: proxyBridgeVersion, remote: cachedRel) {
                case .upToDate:
                    proxyBridgeUpdateState = .upToDate
                case let .available(rel):
                    proxyBridgeUpdateState = .available(rel)
                case let .majorVersionNotice(rel):
                    proxyBridgeUpdateState = .majorVersionNotice(rel)
                case let .osUnsupported(latest, minOS):
                    proxyBridgeUpdateState = .osUnsupported(latestVersion: latest, minOSLabel: minOS)
                case .failed:
                    break
                }
            }

            pbState = .stopped
            notifyPreferredSize()
            if config.proxyBridgeEnabled {
                Task {
                    await applyProxyBridgeNow()
                }
            }

            let verSuffix = proxyBridgeVersion.map { " v\($0)" } ?? ""
            if isProxyBridgeVersionTooOld {
                showToast(.warning, "已检测到 ProxyBridge\(verSuffix)（版本过旧，建议升级至 v\(ProxyBridgeUpdater.minSupportedVersion)+）")
            } else if case .upToDate = proxyBridgeUpdateState {
                showToast(.success, "已检测到 ProxyBridge\(verSuffix)（已是最新）")
            } else {
                showToast(.success, "已检测到 ProxyBridge\(verSuffix)")
            }
        } else {
            proxyBridgeVersion = nil
            isProxyBridgeOutdatedBannerDismissed = false
            proxyBridgeUpdateState = .idle
            pbState = .notInstalled
            notifyPreferredSize()
            showToast(.warning, "仍未检测到 ProxyBridge.app，可点击「指定路径」手动选择")
        }
    }

    func exportPBProfile() {
        let saveAction = { [weak self] in
            guard let self else { return }
            let selected = self.apps.filter { self.config.proxyBridgeAppPaths.contains($0.path) }
            guard let data = try? ProxyBridgeController.buildProfileData(config: self.config, selectedApps: selected) else {
                self.showToast(.error, "生成 .pbprofile 失败，请检查代理地址格式")
                return
            }

            let panel = NSSavePanel()
            panel.title = "导出 ProxyBridge 配置文件"
            panel.nameFieldStringValue = "ProxyLauncher-Clash.pbprofile"
            panel.canCreateDirectories = true
            NSApp.activate(ignoringOtherApps: true)
            if panel.runModal() == .OK, let url = panel.url {
                do {
                    try data.write(to: url, options: .atomic)
                    self.showToast(.success, "已导出配置到 \(url.lastPathComponent)")
                } catch {
                    self.showToast(.error, "导出失败：\(error.localizedDescription)")
                }
            }
        }

        if let runner = onRunModalPanel {
            runner(saveAction)
        } else {
            saveAction()
        }
    }

    // MARK: - 常用记忆 & 单应用配置

    func usageRecord(for path: String) -> AppUsageRecord {
        config.usageHistory[path] ?? AppUsageRecord()
    }

    func recordUsage(for path: String) {
        var rec = config.usageHistory[path] ?? AppUsageRecord()
        rec.launchCount += 1
        rec.lastLaunchedAt = Date().timeIntervalSince1970
        config.usageHistory[path] = rec
        saveConfig()
    }

    func clearUsage(for entry: AppEntry) {
        config.usageHistory.removeValue(forKey: entry.path)
        saveConfig()
        showToast(.info, "已移除「\(entry.name)」的常用记录")
    }

    func clearAllUsage() {
        config.usageHistory.removeAll()
        saveConfig()
        showToast(.info, "已清空全部常用记忆记录")
    }

    func perAppConfig(for path: String) -> PerAppConfig {
        config.perAppConfigs[path] ?? PerAppConfig()
    }

    func updatePerAppConfig(_ perApp: PerAppConfig, for path: String) {
        let current = config.perAppConfigs[path] ?? PerAppConfig()

        // Preserve latest auto-discovered / ignored patterns so detail view Save never clobbers background updates
        var merged = perApp
        merged.pbAutoPatterns = current.pbAutoPatterns
        merged.pbIgnoredPatterns = current.pbIgnoredPatterns

        let editableChanged = current.customProxyURL != merged.customProxyURL
            || current.chromiumFlagMode != merged.chromiumFlagMode
            || current.extraEnvText != merged.extraEnvText
            || current.extraArgsText != merged.extraArgsText
            || current.pbProtocol != merged.pbProtocol
            || current.pbExtraPatterns != merged.pbExtraPatterns

        guard editableChanged else { return }

        if merged.isCustomized {
            config.perAppConfigs[path] = merged
        } else {
            config.perAppConfigs.removeValue(forKey: path)
        }
        saveConfig()
        if config.proxyBridgeAppPaths.contains(path) && config.proxyBridgeEnabled {
            scheduleProxyBridgeReload(delayMs: 450)
        }
    }

    func togglePin(for entry: AppEntry) {
        if let idx = config.pinnedPaths.firstIndex(of: entry.path) {
            config.pinnedPaths.remove(at: idx)
        } else {
            config.pinnedPaths.append(entry.path)
        }
        saveConfig()
        refreshApps()
    }

    func pickCustomApp() {
        let openPanelAction = { [weak self] in
            guard let self else { return }
            let panel = NSOpenPanel()
            panel.title = "选择要添加的应用程序 (.app)"
            panel.prompt = "添加"
            panel.allowedContentTypes = [.applicationBundle]
            panel.allowsMultipleSelection = true
            panel.canChooseDirectories = false
            panel.canChooseFiles = true
            panel.directoryURL = URL(fileURLWithPath: "/Applications")

            NSApp.activate(ignoringOtherApps: true)
            if panel.runModal() == .OK {
                var addedCount = 0
                for url in panel.urls {
                    let std = url.standardizedFileURL.path
                    guard std.hasSuffix(".app") else { continue }
                    if !self.config.customAppPaths.contains(std) {
                        self.config.customAppPaths.append(std)
                    }
                    if !self.config.managedAppPaths.contains(std) {
                        self.config.managedAppPaths.append(std)
                    }
                    if self.isProxyBridgeInstalled && !self.config.proxyBridgeAppPaths.contains(std) {
                        self.config.proxyBridgeAppPaths.append(std)
                    }
                    addedCount += 1
                }
                if addedCount > 0 {
                    self.saveConfig()
                    self.refreshApps()
                    if self.isProxyBridgeInstalled && self.config.proxyBridgeEnabled {
                        self.scheduleProxyBridgeReload()
                    }
                    self.activeScreen = .apps
                    self.showToast(.success, "已添加 \(addedCount) 个应用")
                }
            }
        }

        if let runner = onRunModalPanel {
            runner(openPanelAction)
        } else {
            openPanelAction()
        }
    }

    func saveConfig() {
        store.save(config)
    }

    // MARK: - 更新检查与原地热更新

    private func setupUpdateScheduler() {
        initialUpdateDelayTask?.cancel()
        initialUpdateDelayTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 15_000_000_000)
            guard !Task.isCancelled, let self else { return }
            if self.config.autoCheckUpdates {
                self.checkForUpdates(manual: false)
                self.maybeRunScheduledProxyBridgeUpdateCheck()
            }
        }

        updatePollTimer?.invalidate()
        updatePollTimer = Timer.scheduledTimer(withTimeInterval: 3600, repeats: true) { [weak self] _ in
            Task { @MainActor in
                self?.maybeRunScheduledUpdateCheck()
            }
        }
    }

    private func maybeRunScheduledUpdateCheck() {
        guard config.autoCheckUpdates else { return }
        let now = Date().timeIntervalSince1970
        if !updateState.isBusy && now - config.lastUpdateCheckAt >= 86400 {
            checkForUpdates(manual: false)
        }
        maybeRunScheduledProxyBridgeUpdateCheck()
    }

    private func maybeRunScheduledProxyBridgeUpdateCheck() {
        guard config.autoCheckUpdates, isProxyBridgeInstalled, !proxyBridgeUpdateState.isBusy else { return }
        let now = Date().timeIntervalSince1970
        if now - config.lastProxyBridgeUpdateCheckAt >= Self.proxyBridgeUpdateIntervalSeconds {
            checkProxyBridgeUpdate(manual: false)
        }
    }

    func setAutoCheckUpdates(_ enabled: Bool) {
        guard config.autoCheckUpdates != enabled else { return }
        config.autoCheckUpdates = enabled
        saveConfig()
    }

    func skipAvailableUpdate() {
        guard let rel = updateState.release else { return }
        config.skippedUpdateVersion = rel.version
        saveConfig()
        if case .error = updateState {
            updateState = .available(rel)
        }
        notifyPreferredSize()
    }

    func openUpdateReleaseNotes() {
        let raw = updateState.release?.htmlURL ?? AppUpdater.releasesPageURL
        if let url = URL(string: raw) {
            NSWorkspace.shared.open(url)
        }
    }

    func checkForUpdates(manual: Bool) {
        if manual && isProxyBridgeInstalled {
            checkProxyBridgeUpdate(manual: true)
        }
        guard !updateState.isBusy else { return }
        let prevRelease = updateState.release
        if manual {
            updateState = .checking(previousRelease: prevRelease)
        }

        let currentVer = currentVersion
        let proxyURL = config.proxyURL
        let proxyOnline = proxyStatus.isOnline

        updateCheckTask?.cancel()
        updateCheckTask = Task { [weak self] in
            let result = await AppUpdater.checkForUpdates(
                currentVersion: currentVer,
                proxyURL: proxyURL,
                proxyOnline: proxyOnline
            )
            guard !Task.isCancelled, let self else { return }

            switch self.updateState {
            case .downloading, .verifying, .installing:
                return
            default:
                break
            }

            switch result {
            case let .failed(msg):
                if manual {
                    self.updateState = .error(message: msg, previousRelease: prevRelease)
                    self.showToast(.error, "检查更新失败：\(msg)")
                }

            case let .available(rel):
                self.config.lastUpdateCheckAt = Date().timeIntervalSince1970
                if manual && self.config.skippedUpdateVersion.caseInsensitiveCompare(rel.version) == .orderedSame {
                    self.config.skippedUpdateVersion = ""
                }
                self.saveConfig()
                self.updateState = .available(rel)
                if manual {
                    self.showToast(.info, "发现新版本 v\(rel.version)")
                }

            case .upToDate:
                self.config.lastUpdateCheckAt = Date().timeIntervalSince1970
                self.saveConfig()
                self.updateState = .upToDate
                if manual {
                    self.showToast(.success, "当前已是最新版本 v\(self.currentVersion)")
                }
            }
        }
    }

    func checkProxyBridgeUpdate(manual: Bool) {
        guard isProxyBridgeInstalled, !proxyBridgeUpdateState.isBusy else { return }
        let prevRelease = proxyBridgeUpdateState.release

        if manual {
            proxyBridgeVersion = ProxyBridgeController.installedVersion(customDir: config.proxyBridgeCustomDir)
            proxyBridgeUpdateState = .checking(previousRelease: prevRelease)
        }

        let installedVer = proxyBridgeVersion
        let proxyURL = config.proxyURL
        let proxyOnline = proxyStatus.isOnline

        pbUpdateCheckTask?.cancel()
        pbUpdateCheckTask = Task { [weak self] in
            let result = await ProxyBridgeUpdater.checkForUpdates(
                installedVersion: installedVer,
                proxyURL: proxyURL,
                proxyOnline: proxyOnline
            )
            guard !Task.isCancelled, let self, self.isProxyBridgeInstalled else { return }

            switch result {
            case let .failed(msg):
                if manual {
                    self.proxyBridgeUpdateState = .error(message: msg, previousRelease: prevRelease)
                }

            case .upToDate:
                self.config.lastProxyBridgeUpdateCheckAt = Date().timeIntervalSince1970
                self.saveConfig()
                self.proxyBridgeUpdateState = .upToDate

            case let .available(rel):
                self.config.lastProxyBridgeUpdateCheckAt = Date().timeIntervalSince1970
                self.saveConfig()
                self.proxyBridgeUpdateState = .available(rel)

            case let .majorVersionNotice(rel):
                self.config.lastProxyBridgeUpdateCheckAt = Date().timeIntervalSince1970
                self.saveConfig()
                self.proxyBridgeUpdateState = .majorVersionNotice(rel)

            case let .osUnsupported(latest, minOS):
                self.config.lastProxyBridgeUpdateCheckAt = Date().timeIntervalSince1970
                self.saveConfig()
                self.proxyBridgeUpdateState = .osUnsupported(latestVersion: latest, minOSLabel: minOS)
            }
        }
    }

    func startDownloadAndInstallUpdate() {
        guard let rel = updateState.release, !updateState.isBusy else { return }

        if case let .failure(err) = AppUpdater.validateInstallTarget() {
            updateState = .error(message: err.message, previousRelease: rel)
            showToast(.warning, err.message)
            return
        }

        updateState = .downloading(release: rel, progress: 0, downloaded: 0, total: rel.assetSize)
        let proxyURL = config.proxyURL
        let proxyOnline = proxyStatus.isOnline
        let oldVersion = currentVersion

        updateDownloadTask?.cancel()
        updateDownloadTask = Task { [weak self] in
            guard let self else { return }
            do {
                let downloaded = try await AppUpdater.downloadAndVerify(
                    release: rel,
                    proxyURL: proxyURL,
                    proxyOnline: proxyOnline,
                    onProgress: { [weak self] progress, bytesDone, totalBytes in
                        Task { @MainActor in
                            guard let self else { return }
                            if case .downloading = self.updateState {
                                self.updateState = .downloading(
                                    release: rel,
                                    progress: progress,
                                    downloaded: bytesDone,
                                    total: totalBytes
                                )
                            }
                        }
                    },
                    onVerifying: { [weak self] in
                        Task { @MainActor in
                            self?.updateState = .verifying(rel)
                        }
                    }
                )

                guard !Task.isCancelled else {
                    try? FileManager.default.removeItem(at: downloaded.stageDir)
                    return
                }

                self.updateState = .installing(rel)
                let installRes = await AppUpdater.installFromVerifiedZip(
                    stageDir: downloaded.stageDir,
                    zipURL: downloaded.zipURL,
                    previousVersion: oldVersion
                )

                switch installRes {
                case .success:
                    NSApplication.shared.terminate(nil)
                case let .failure(err):
                    self.updateState = .error(message: err.message, previousRelease: rel)
                    self.showToast(.error, "更新失败：\(err.message)")
                }
            } catch is CancellationError {
                self.updateState = .available(rel)
                self.showToast(.info, "已取消下载更新")
            } catch {
                self.updateState = .error(message: error.localizedDescription, previousRelease: rel)
                self.showToast(.error, "更新失败：\(error.localizedDescription)")
            }
        }
    }

    func cancelUpdateDownload() {
        updateDownloadTask?.cancel()
    }

    func updateLaunchAtLogin(_ enabled: Bool) {
        switch LaunchAtLoginManager.setEnabled(enabled) {
        case .success:
            launchAtLogin = enabled
            showToast(.success, enabled ? "已开启开机自动启动" : "已关闭开机自动启动")
        case let .failure(err):
            launchAtLogin = LaunchAtLoginManager.isEnabled
            showToast(.error, "设置开机启动失败：\(err.localizedDescription)")
        }
    }

    // MARK: - 应用启动 / 重启

    /// 点击图标/名称时直接打开或切换到前台（已开启 ProxyBridge 时自动走系统级代理）
    func activateOrOpenApp(_ entry: AppEntry) {
        let running = AppLauncher.runningApps(matching: entry)
        if let app = running.first {
            app.activate(options: [.activateIgnoringOtherApps])
            return
        }

        // 未运行：若 ProxyBridge 总开关开启且该应用已勾选，直接正常打开即可由系统扩展接管；
        // 若 ProxyBridge 未启用，则走环境变量代理启动兜底
        if isProxyBridgeInstalled && config.proxyBridgeEnabled {
            let url = URL(fileURLWithPath: entry.path)
            let cfg = NSWorkspace.OpenConfiguration()
            cfg.activates = true
            NSWorkspace.shared.openApplication(at: url, configuration: cfg) { [weak self] _, error in
                Task { @MainActor in
                    guard let self else { return }
                    if let error {
                        self.showToast(.error, "打开失败：\(error.localizedDescription)")
                    } else {
                        self.recordUsage(for: entry.path)
                        self.syncRunningStates()
                    }
                }
            }
        } else {
            requestProxyLaunch(entry, restartIfRunning: false)
        }
    }

    /// 在 ProxyBridge 模式下重启/打开目标应用（让已开启的软件立刻使用新规则建立连接）
    func openOrRestartApp(_ entry: AppEntry) {
        Task {
            // 如果该应用没开 ProxyBridge 分流或者 ProxyBridge 引擎未启用，走环境变量代理启动
            let useEnvProxy = !(isProxyBridgeInstalled && config.proxyBridgeEnabled && entry.isProxyBridgeSelected)
            if useEnvProxy {
                requestProxyLaunch(entry, restartIfRunning: true)
            } else {
                await executeLaunch(entry, useProxy: false, restartIfRunning: entry.isRunning)
            }
        }
    }

    func requestProxyLaunch(_ entry: AppEntry, restartIfRunning: Bool = true) {
        Task {
            let perApp = perAppConfig(for: entry.path)
            let effectiveProxy = perApp.customProxyURL.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                ? config.proxyURL
                : perApp.customProxyURL

            if config.warnWhenProxyOffline {
                let probe = await ProxyProbe.check(rawURL: effectiveProxy)
                if effectiveProxy == config.proxyURL {
                    proxyStatus = probe
                    onProxyStatusChanged?(probe)
                }
                if !probe.isOnline {
                    pendingAlert = PendingActionAlert(
                        reason: .proxyOffline(entry, restartIfRunning: restartIfRunning)
                    )
                    return
                }
            }

            await executeLaunch(entry, useProxy: true, restartIfRunning: restartIfRunning, forceQuit: false)
        }
    }

    func executeLaunch(
        _ entry: AppEntry,
        useProxy: Bool,
        restartIfRunning: Bool,
        forceQuit: Bool = false
    ) async {
        busyAppPath = entry.path
        defer { busyAppPath = nil }

        let perApp = perAppConfig(for: entry.path)
        let cleanupCtx = restartIfRunning ? makeCompanionCleanupContext(for: entry.path) : nil
        let wasRunning = entry.isRunning
        let result = await AppLauncher.launch(
            entry: entry,
            useProxy: useProxy,
            globalConfig: config,
            perApp: perApp,
            restartIfRunning: restartIfRunning,
            forceQuit: forceQuit,
            cleanupContext: cleanupCtx
        )

        switch result {
        case .launched:
            recordUsage(for: entry.path)
            if useProxy {
                proxiedPaths.insert(entry.path)
                let verb = (restartIfRunning && wasRunning) ? "代理重启" : "代理启动"
                showToast(.success, "已\(verb) \(entry.name)")
            } else {
                proxiedPaths.remove(entry.path)
                let isPB = isProxyBridgeInstalled && config.proxyBridgeEnabled && entry.isProxyBridgeSelected
                let verb = (restartIfRunning && wasRunning) ? "重启" : "打开"
                showToast(
                    isPB ? .success : .info,
                    isPB ? "已\(verb) \(entry.name)（由 ProxyBridge 接管代理）" : "已直连\(verb) \(entry.name)"
                )
            }
            try? await Task.sleep(nanoseconds: 250_000_000)
            syncRunningStates()
            scheduleDelayedCompanionDiscovery(delayNanoseconds: 2_500_000_000)

        case .timeoutWaitingForQuit:
            pendingAlert = PendingActionAlert(reason: .quitTimedOut(entry, useProxy: useProxy))

        case let .failed(msg):
            showToast(.error, "启动 \(entry.name) 失败：\(msg)")
        }
    }

    func quitOnly(_ entry: AppEntry, force: Bool = false) {
        Task {
            busyAppPath = entry.path
            defer { busyAppPath = nil }
            let cleanupCtx = makeCompanionCleanupContext(for: entry.path)
            let exited = await AppLauncher.quitApp(entry, force: force, cleanupContext: cleanupCtx)
            if exited {
                proxiedPaths.remove(entry.path)
                syncRunningStates()
                showToast(.info, force ? "已强制退出 \(entry.name)" : "已退出 \(entry.name)")
            } else if !force {
                pendingAlert = PendingActionAlert(reason: .quitOnlyTimedOut(entry))
            } else {
                showToast(.error, "强制退出 \(entry.name) 失败")
            }
        }
    }

    func revealInFinder(_ entry: AppEntry) {
        NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: entry.path)])
    }

    func showToast(_ kind: ToastMessage.Kind, _ text: String) {
        toastTask?.cancel()
        let msg = ToastMessage(kind: kind, text: text)
        toast = msg
        toastTask = Task {
            try? await Task.sleep(nanoseconds: 3_800_000_000)
            if !Task.isCancelled && self.toast?.id == msg.id {
                self.toast = nil
            }
        }
    }
}
