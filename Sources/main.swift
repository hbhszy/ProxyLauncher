import AppKit
import SwiftUI
@preconcurrency import UserNotifications

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSPopoverDelegate, UNUserNotificationCenterDelegate {
    private var statusItem: NSStatusItem!
    private var popover: NSPopover!
    private var viewModel: AppViewModel!
    private var eventMonitor: Any?
    private var keyMonitor: Any?
    private var sigtermSource: DispatchSourceSignal?

    func applicationDidFinishLaunching(_ notification: Notification) {
        let startMinimized = CommandLine.arguments.contains("--minimized")
            || CommandLine.arguments.contains("--silent")
        var updatedFromVersion: String? = nil
        if let idx = CommandLine.arguments.firstIndex(of: "--updated-from"),
           idx + 1 < CommandLine.arguments.count {
            updatedFromVersion = CommandLine.arguments[idx + 1]
        }

        // 单实例保护：防止菜单栏出现重复图标
        let knownIds = Set([
            Bundle.main.bundleIdentifier,
            "com.proxylauncher.app"
        ].compactMap { $0 })
        let myPid = ProcessInfo.processInfo.processIdentifier
        for bid in knownIds {
            let others = NSRunningApplication.runningApplications(withBundleIdentifier: bid)
                .filter { $0.processIdentifier != myPid }
            if !others.isEmpty {
                NSApp.terminate(nil)
                return
            }
        }

        NSApp.setActivationPolicy(.accessory)

        // 捕获 SIGTERM/SIGINT，确保通过 kill/pkill 退出时同样走 applicationWillTerminate 清理隧道
        signal(SIGTERM, SIG_IGN)
        let src = DispatchSource.makeSignalSource(signal: SIGTERM, queue: .main)
        src.setEventHandler {
            NSApp.terminate(nil)
        }
        src.resume()
        self.sigtermSource = src

        let vm = AppViewModel()
        self.viewModel = vm

        setupNotifications()

        vm.onSystemNotificationRequested = { [weak self] title, message, isWarning in
            self?.sendSystemNotification(title: title, message: message, isWarning: isWarning)
        }

        let pop = NSPopover()
        pop.contentSize = vm.preferredPopoverSize
        pop.behavior = .transient
        pop.animates = true
        pop.delegate = self
        pop.contentViewController = NSHostingController(rootView: PopoverRootView(vm: vm))
        self.popover = pop

        vm.onPreferredSizeChanged = { [weak self] size in
            self?.popover?.contentSize = size
        }

        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        self.statusItem = item

        if let button = item.button {
            updateStatusIcon(for: .checking)
            button.target = self
            button.action = #selector(handleStatusBarClick(_:))
            button.sendAction(on: [.leftMouseUp, .rightMouseUp])
            button.toolTip = "ProxyLauncher - 选择软件走代理启动"
        }

        vm.onProxyStatusChanged = { [weak self] status in
            self?.updateStatusIcon(for: status)
        }

        vm.onRunModalPanel = { [weak self] action in
            guard let self else {
                action()
                return
            }
            let prevBehavior = self.popover.behavior
            self.popover.behavior = .applicationDefined
            action()
            self.popover.behavior = prevBehavior
            if !self.popover.isShown {
                self.showPopover()
            }
        }

        // 正常手动启动后短暂延迟自动弹出一次弹窗；开机自启（--minimized）时静默驻留菜单栏
        if !startMinimized {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
                self?.showPopover()
            }
        }

        if let prevVer = updatedFromVersion, !prevVer.isEmpty {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.65) { [weak self] in
                self?.viewModel?.showToast(.success, "已更新至 v\(AppUpdater.currentVersion)")
            }
        }
    }

    private func updateStatusIcon(for status: ProxyStatus) {
        guard let button = statusItem?.button else { return }
        let symbolName: String
        let tooltip: String
        switch status {
        case .online:
            symbolName = "network"
            tooltip = "ProxyLauncher · \(status.label)"
        case .offline:
            symbolName = "network.slash"
            tooltip = "ProxyLauncher · \(status.label)"
        case .checking:
            symbolName = "network"
            tooltip = "ProxyLauncher · 正在检测代理..."
        case .invalid:
            symbolName = "exclamationmark.triangle"
            tooltip = "ProxyLauncher · \(status.label)"
        }

        let config = NSImage.SymbolConfiguration(pointSize: 14, weight: .medium)
        if let image = NSImage(systemSymbolName: symbolName, accessibilityDescription: "ProxyLauncher")?
            .withSymbolConfiguration(config) {
            image.isTemplate = true
            button.image = image
        }
        button.toolTip = tooltip
    }

    @objc private func handleStatusBarClick(_ sender: AnyObject?) {
        guard let event = NSApp.currentEvent else {
            togglePopover()
            return
        }
        if event.type == .rightMouseUp {
            showContextMenu()
        } else {
            togglePopover()
        }
    }

    private func togglePopover() {
        if popover.isShown {
            closePopover()
        } else {
            showPopover()
        }
    }

    private func showPopover() {
        guard let button = statusItem?.button else { return }
        viewModel.onPopoverOpened()
        popover.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
        NSApp.activate(ignoringOtherApps: true)
        popover.contentViewController?.view.window?.makeKey()

        if eventMonitor == nil {
            eventMonitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in
                Task { @MainActor in
                    guard let self, self.popover.isShown, self.popover.behavior == .transient else { return }
                    self.closePopover()
                }
            }
        }

        if keyMonitor == nil {
            keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
                guard let self, self.popover.isShown, event.keyCode == 53 else {
                    return event
                }
                switch self.viewModel.activeScreen {
                case .apps:
                    return event
                case .logs:
                    self.viewModel.activeScreen = .settings
                    return nil
                default:
                    self.viewModel.activeScreen = .apps
                    return nil
                }
            }
        }
    }

    private func closePopover() {
        popover.performClose(nil)
        removeEventMonitor()
    }

    private func removeEventMonitor() {
        if let monitor = eventMonitor {
            NSEvent.removeMonitor(monitor)
            eventMonitor = nil
        }
        if let monitor = keyMonitor {
            NSEvent.removeMonitor(monitor)
            keyMonitor = nil
        }
    }

    func popoverDidClose(_ notification: Notification) {
        removeEventMonitor()
        viewModel.pendingAlert = nil
    }

    func applicationWillTerminate(_ notification: Notification) {
        viewModel?.stopProxyBridgeForTermination()
    }

    private func showContextMenu() {
        closePopover()
        let menu = NSMenu()

        let statusLine = NSMenuItem(title: viewModel.proxyStatus.label, action: nil, keyEquivalent: "")
        statusLine.isEnabled = false
        menu.addItem(statusLine)

        menu.addItem(.separator())

        let openItem = NSMenuItem(title: "打开 ProxyLauncher", action: #selector(menuOpenPopover), keyEquivalent: "")
        openItem.target = self
        menu.addItem(openItem)

        if viewModel.isProxyBridgeInstalled {
            let toggleTitle = viewModel.config.proxyBridgeEnabled ? "暂停系统级分流" : "开启系统级分流"
            let pbItem = NSMenuItem(title: toggleTitle, action: #selector(menuToggleProxyBridge), keyEquivalent: "")
            pbItem.target = self
            menu.addItem(pbItem)
        }

        menu.addItem(.separator())

        let quitItem = NSMenuItem(title: "退出 ProxyLauncher", action: #selector(menuQuit), keyEquivalent: "q")
        quitItem.target = self
        menu.addItem(quitItem)

        statusItem.menu = menu
        statusItem.button?.performClick(nil)
        statusItem.menu = nil
    }

    @objc private func menuOpenPopover() {
        showPopover()
    }

    @objc private func menuToggleProxyBridge() {
        viewModel.setProxyBridgeMasterEnabled(!viewModel.config.proxyBridgeEnabled)
    }

    @objc private func menuQuit() {
        NSApp.terminate(nil)
    }

    // MARK: - 原生系统通知 (UNUserNotificationCenter)

    private var supportsUserNotifications: Bool {
        Bundle.main.bundleURL.pathExtension == "app" && Bundle.main.bundleIdentifier != nil
    }

    private func setupNotifications() {
        guard supportsUserNotifications else { return }
        let center = UNUserNotificationCenter.current()
        center.delegate = self
        center.requestAuthorization(options: [.alert, .sound]) { _, _ in }
    }

    private func sendSystemNotification(title: String, message: String, isWarning: Bool) {
        guard supportsUserNotifications else { return }
        UNUserNotificationCenter.current().getNotificationSettings { settings in
            let deliver: @Sendable () -> Void = {
                let content = UNMutableNotificationContent()
                content.title = title.isEmpty ? "ProxyLauncher" : title
                content.body = message
                if isWarning {
                    content.sound = .default
                }
                let request = UNNotificationRequest(
                    identifier: "ProxyLauncher.tun.\(UUID().uuidString)",
                    content: content,
                    trigger: nil
                )
                UNUserNotificationCenter.current().add(request, withCompletionHandler: nil)
            }

            switch settings.authorizationStatus {
            case .authorized, .provisional:
                deliver()
            case .notDetermined:
                UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { granted, _ in
                    if granted {
                        deliver()
                    }
                }
            default:
                break
            }
        }
    }

    nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        willPresent notification: UNNotification,
        withCompletionHandler completionHandler: @escaping (UNNotificationPresentationOptions) -> Void
    ) {
        completionHandler([.banner, .list, .sound])
    }

    nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter,
        didReceive response: UNNotificationResponse,
        withCompletionHandler completionHandler: @escaping () -> Void
    ) {
        Task { @MainActor in
            self.showPopover()
        }
        completionHandler()
    }
}

// 启动时先清除可能从 Electron 终端继承的环境变量，避免影响后续被代理启动的 Electron 应用
unsetenv("ELECTRON_RUN_AS_NODE")
unsetenv("ELECTRON_NO_ASAR")
unsetenv("NODE_OPTIONS")

MainActor.assumeIsolated {
    let app = NSApplication.shared
    let delegate = AppDelegate()
    app.delegate = delegate
    app.run()
}
