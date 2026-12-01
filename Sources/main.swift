import AppKit
import SwiftUI

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate, NSPopoverDelegate {
    private var statusItem: NSStatusItem!
    private var popover: NSPopover!
    private var viewModel: AppViewModel!
    private var eventMonitor: Any?
    private var keyMonitor: Any?
    private var sigtermSource: DispatchSourceSignal?
    private lazy var notificationBanner = FloatingNotificationController { [weak self] in
        self?.showPopover()
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        // 单实例保护：防止菜单栏出现重复图标
        if let bundleId = Bundle.main.bundleIdentifier {
            let others = NSRunningApplication.runningApplications(withBundleIdentifier: bundleId)
                .filter { $0.processIdentifier != ProcessInfo.processInfo.processIdentifier }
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

        // 启动后短暂延迟自动弹出一次弹窗，方便用户直接看到并开始使用
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
            self?.showPopover()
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

    // MARK: - 悬浮横幅通知（不依赖系统通知权限与签名状态，100% 必达）

    private func sendSystemNotification(title: String, message: String, isWarning: Bool) {
        notificationBanner.show(
            title: title.isEmpty ? "ProxyLauncher" : title,
            message: message,
            isWarning: isWarning
        )
    }
}

// MARK: - 原生毛玻璃右上角悬浮通知横幅

private struct FloatingNotificationVisualEffect: NSViewRepresentable {
    func makeNSView(context: Context) -> NSVisualEffectView {
        let view = NSVisualEffectView()
        view.material = .popover
        view.blendingMode = .behindWindow
        view.state = .active
        return view
    }

    func updateNSView(_ nsView: NSVisualEffectView, context: Context) {}
}

private struct FloatingNotificationView: View {
    let title: String
    let message: String
    let isWarning: Bool
    let onHoverChanged: (Bool) -> Void
    let onTap: () -> Void
    let onDismiss: () -> Void

    var body: some View {
        HStack(alignment: .top, spacing: 10) {
            ZStack {
                Circle()
                    .fill((isWarning ? Color.orange : Color.accentColor).opacity(0.16))
                    .frame(width: 30, height: 30)
                Image(systemName: isWarning ? "exclamationmark.triangle.fill" : "network")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundColor(isWarning ? .orange : .accentColor)
            }
            .padding(.top, 1)

            VStack(alignment: .leading, spacing: 3) {
                Text(title)
                    .font(.system(size: 12.5, weight: .semibold))
                    .foregroundColor(.primary)
                    .lineLimit(1)
                Text(message)
                    .font(.system(size: 11.5))
                    .foregroundColor(.secondary)
                    .lineLimit(3)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .frame(maxWidth: .infinity, alignment: .leading)

            Button {
                onDismiss()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundColor(.secondary)
                    .frame(width: 18, height: 18)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help("关闭通知")
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 11)
        .frame(width: 336)
        .background(
            ZStack {
                FloatingNotificationVisualEffect()
                Color(nsColor: .windowBackgroundColor).opacity(0.28)
            }
        )
        .clipShape(RoundedRectangle(cornerRadius: 13, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 13, style: .continuous)
                .stroke(
                    (isWarning ? Color.orange.opacity(0.45) : Color.primary.opacity(0.14)),
                    lineWidth: 1
                )
        )
        .contentShape(RoundedRectangle(cornerRadius: 13, style: .continuous))
        .onTapGesture {
            onTap()
        }
        .onHover { hovering in
            onHoverChanged(hovering)
        }
    }
}

@MainActor
private final class FloatingNotificationController {
    private var panel: NSPanel?
    private var dismissWorkItem: DispatchWorkItem?
    private var isHovering = false
    private let onActivate: () -> Void

    init(onActivate: @escaping () -> Void) {
        self.onActivate = onActivate
    }

    func show(title: String, message: String, isWarning: Bool) {
        dismissWorkItem?.cancel()
        dismissWorkItem = nil
        isHovering = false

        let view = FloatingNotificationView(
            title: title,
            message: message,
            isWarning: isWarning,
            onHoverChanged: { [weak self] hovering in
                guard let self else { return }
                self.isHovering = hovering
                if hovering {
                    self.dismissWorkItem?.cancel()
                } else {
                    self.scheduleAutoDismiss(delay: 2.5)
                }
            },
            onTap: { [weak self] in
                self?.dismiss()
                self?.onActivate()
            },
            onDismiss: { [weak self] in
                self?.dismiss()
            }
        )

        let hostingView = NSHostingView(rootView: view)
        hostingView.layoutSubtreeIfNeeded()
        let fitting = hostingView.fittingSize
        let width: CGFloat = 336
        let height: CGFloat = max(66, ceil(fitting.height))

        let screen = NSScreen.screens.first(where: {
            NSMouseInRect(NSEvent.mouseLocation, $0.frame, false)
        }) ?? NSScreen.main
        let visible = screen?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1280, height: 800)
        let frame = NSRect(
            x: visible.maxX - width - 14,
            y: visible.maxY - height - 12,
            width: width,
            height: height
        )

        let targetPanel: NSPanel
        if let existing = panel {
            targetPanel = existing
        } else {
            let p = NSPanel(
                contentRect: frame,
                styleMask: [.borderless, .nonactivatingPanel],
                backing: .buffered,
                defer: false
            )
            p.isOpaque = false
            p.backgroundColor = .clear
            p.hasShadow = true
            p.level = .statusBar
            p.ignoresMouseEvents = false
            p.isMovable = false
            p.hidesOnDeactivate = false
            p.isReleasedWhenClosed = false
            p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
            panel = p
            targetPanel = p
        }

        targetPanel.contentView = hostingView
        targetPanel.setFrame(frame, display: true)

        if !targetPanel.isVisible {
            targetPanel.alphaValue = 0
            targetPanel.orderFrontRegardless()
            NSAnimationContext.runAnimationGroup { ctx in
                ctx.duration = 0.22
                targetPanel.animator().alphaValue = 1
            }
        } else {
            targetPanel.alphaValue = 1
            targetPanel.orderFrontRegardless()
        }

        scheduleAutoDismiss(delay: 5.5)
    }

    private func scheduleAutoDismiss(delay: TimeInterval) {
        dismissWorkItem?.cancel()
        let item = DispatchWorkItem { [weak self] in
            guard let self, !self.isHovering else { return }
            self.dismiss()
        }
        dismissWorkItem = item
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: item)
    }

    func dismiss() {
        dismissWorkItem?.cancel()
        dismissWorkItem = nil
        guard let panel, panel.isVisible else { return }
        NSAnimationContext.runAnimationGroup({ ctx in
            ctx.duration = 0.22
            panel.animator().alphaValue = 0
        }, completionHandler: { [weak panel] in
            Task { @MainActor in
                panel?.orderOut(nil)
            }
        })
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
