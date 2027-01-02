import AppKit
import SwiftUI

struct PopoverRootView: View {
    @ObservedObject var vm: AppViewModel

    var body: some View {
        let size = vm.preferredPopoverSize
        VStack(spacing: 0) {
            switch vm.activeScreen {
            case .apps:
                MinimalHomeView(vm: vm)
            case .addApps:
                AddAppsView(vm: vm)
            case .settings:
                GlobalSettingsView(vm: vm)
            case .logs:
                LogsView(vm: vm)
            case let .appDetail(path):
                if let entry = vm.apps.first(where: { $0.path == path }) {
                    AppDetailView(vm: vm, entry: entry)
                } else {
                    MinimalHomeView(vm: vm)
                }
            }
        }
        .frame(width: size.width, height: size.height)
        .background(Color(nsColor: .windowBackgroundColor))
        .onChange(of: vm.activeScreen) { _ in vm.notifyPreferredSize() }
        .onChange(of: vm.managedApps.count) { _ in vm.notifyPreferredSize() }
        .onChange(of: vm.pbState) { _ in vm.notifyPreferredSize() }
        .onChange(of: vm.activeTunAdapterName) { _ in vm.notifyPreferredSize() }
        .onChange(of: vm.isProxyBridgeBannerDismissed) { _ in vm.notifyPreferredSize() }
        .onChange(of: vm.showProxyBridgeOutdatedBanner) { _ in vm.notifyPreferredSize() }
        .onChange(of: vm.showUpdateBanner) { _ in vm.notifyPreferredSize() }
        .onChange(of: vm.pendingAlert?.id) { _ in vm.notifyPreferredSize() }
        .onAppear { vm.notifyPreferredSize() }
    }
}

// MARK: - 极简图标网格主视图（类 macOS 聚焦搜索启动台）

private struct MinimalHomeView: View {
    @ObservedObject var vm: AppViewModel

    private let columns = Array(repeating: GridItem(.flexible(), spacing: 6), count: 4)

    var body: some View {
        VStack(spacing: 0) {
            headerBar
            Divider()

            if let alert = vm.pendingAlert {
                PendingAlertBanner(vm: vm, alert: alert)
                Divider()
            }

            if vm.showUpdateBanner {
                UpdateBannerView(vm: vm)
                Divider()
            }

            if let tunName = vm.activeTunAdapterName {
                HStack(spacing: 6) {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .font(.system(size: 11))
                        .foregroundColor(.orange)
                    Text(
                        vm.config.proxyBridgeEnabled
                            ? "检测到 TUN（\(tunName)）运行中，可能与分流冲突"
                            : "检测到 TUN（\(tunName)），已自动暂停分流"
                    )
                    .font(.system(size: 11))
                    .foregroundColor(.primary)
                    .lineLimit(1)
                    .truncationMode(.tail)
                    Spacer(minLength: 0)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(Color.orange.opacity(0.08))
                Divider()
            }

            if vm.showProxyBridgeInstallBanner {
                HStack(spacing: 6) {
                    Circle()
                        .fill(Color.accentColor)
                        .frame(width: 6, height: 6)
                    Text("未装 ProxyBridge（仅环境变量模式）")
                        .font(.system(size: 11))
                        .foregroundColor(.primary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                    Spacer(minLength: 0)
                    Button("去安装") {
                        vm.activeScreen = .settings
                    }
                    .controlSize(.mini)
                    .buttonStyle(.borderedProminent)
                    Button {
                        vm.dismissProxyBridgeBanner()
                    } label: {
                        Image(systemName: "xmark")
                            .font(.system(size: 9.5, weight: .semibold))
                            .foregroundColor(.secondary)
                    }
                    .buttonStyle(.plain)
                    .help("本次隐藏提示")
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(Color.primary.opacity(0.04))
                Divider()
            }

            if vm.showProxyBridgeOutdatedBanner {
                HStack(spacing: 6) {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .font(.system(size: 11))
                        .foregroundColor(.orange)
                    Text("ProxyBridge v\(vm.proxyBridgeVersion ?? "") 过旧（需 v\(ProxyBridgeUpdater.minSupportedVersion)+）")
                        .font(.system(size: 11))
                        .foregroundColor(.primary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                    Spacer(minLength: 0)
                    Button("前往下载") {
                        vm.openProxyBridgeDownloadPage()
                    }
                    .controlSize(.mini)
                    .buttonStyle(.borderedProminent)
                    Button {
                        vm.dismissProxyBridgeOutdatedBanner()
                    } label: {
                        Image(systemName: "xmark")
                            .font(.system(size: 9.5, weight: .semibold))
                            .foregroundColor(.secondary)
                    }
                    .buttonStyle(.plain)
                    .help("本次隐藏提示")
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(Color.orange.opacity(0.08))
                Divider()
            }

            if case .waitingApproval = vm.pbState, vm.isProxyBridgeInstalled && vm.config.proxyBridgeEnabled {
                HStack(spacing: 6) {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .font(.system(size: 11))
                        .foregroundColor(.orange)
                    Text("需在系统设置允许 ProxyBridge 网络扩展")
                        .font(.system(size: 11))
                        .foregroundColor(.primary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                    Spacer(minLength: 0)
                    Button("系统设置") {
                        vm.openNetworkExtensionSettings()
                    }
                    .controlSize(.mini)
                    .buttonStyle(.borderedProminent)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(Color.orange.opacity(0.08))
                Divider()
            }

            if case let .error(msg) = vm.pbState, vm.isProxyBridgeInstalled && vm.config.proxyBridgeEnabled {
                HStack(spacing: 6) {
                    Image(systemName: "exclamationmark.triangle.fill")
                        .font(.system(size: 11))
                        .foregroundColor(.orange)
                    Text(msg)
                        .font(.system(size: 11))
                        .foregroundColor(.secondary)
                        .lineLimit(2)
                    Spacer()
                    Button("重试") {
                        Task { await vm.applyProxyBridgeNow() }
                    }
                    .controlSize(.mini)
                    .buttonStyle(.bordered)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 6)
                .background(Color.orange.opacity(0.08))
                Divider()
            }

            ScrollView {
                LazyVGrid(columns: columns, spacing: 8) {
                    ForEach(vm.managedApps) { entry in
                        AppGridTile(vm: vm, entry: entry)
                    }
                    AddAppGridTile {
                        vm.activeScreen = .addApps
                    }
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 10)
            }
            .overlay(alignment: .bottom) {
                if let toast = vm.toast {
                    Text(toast.text)
                        .font(.system(size: 11))
                        .foregroundColor(toast.kind == .error ? .white : .primary)
                        .lineLimit(1)
                        .truncationMode(.tail)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 5)
                        .background(
                            Capsule()
                                .fill(toast.kind == .error ? Color.red.opacity(0.9) : Color(nsColor: .controlBackgroundColor).opacity(0.96))
                                .shadow(color: .black.opacity(0.15), radius: 4, y: 1)
                        )
                        .padding(.bottom, 8)
                        .transition(.opacity)
                }
            }
        }
    }

    private var headerBar: some View {
        HStack(spacing: 6) {
            VStack(alignment: .leading, spacing: 2) {
                Text("ProxyLauncher")
                    .font(.system(size: 13, weight: .semibold))
                statusLine
            }

            Spacer()

            if vm.isProxyBridgeInstalled {
                Toggle(
                    "",
                    isOn: Binding(
                        get: { vm.config.proxyBridgeEnabled },
                        set: { vm.setProxyBridgeMasterEnabled($0) }
                    )
                )
                .toggleStyle(.switch)
                .controlSize(.mini)
                .labelsHidden()
                .help(vm.config.proxyBridgeEnabled ? "点击暂停系统级分流（开 Clash TUN 前请先关闭）" : "点击开启系统级分流")
            }

            Button {
                vm.activeScreen = .settings
            } label: {
                Image(systemName: "gearshape")
                    .font(.system(size: 12.5))
                    .frame(width: 22, height: 22)
            }
            .buttonStyle(.borderless)
            .help("设置")
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    private var statusLine: some View {
        Button {
            Task { await vm.checkProxy() }
        } label: {
            HStack(spacing: 5) {
                Circle()
                    .fill(dotColor)
                    .frame(width: 6, height: 6)
                Text(statusText)
                    .font(.system(size: 11))
                    .foregroundColor(.secondary)
                    .lineLimit(1)
            }
        }
        .buttonStyle(.plain)
        .help("点击重新检测代理端口")
    }

    private var dotColor: Color {
        if !vm.proxyStatus.isOnline {
            return vm.proxyStatus == .checking ? .gray : .orange
        }
        if vm.isProxyBridgeInstalled {
            if !vm.config.proxyBridgeEnabled { return .gray }
            switch vm.pbState {
            case .running: return .green
            case .starting: return .blue
            case .waitingApproval, .error: return .orange
            default: return .gray
            }
        }
        return .green
    }

    private var statusText: String {
        if case let .offline(host, port) = vm.proxyStatus {
            return "代理未连接 \(host):\(port)"
        }
        if case let .invalid(msg) = vm.proxyStatus {
            return msg
        }
        if vm.isProxyBridgeInstalled {
            if !vm.config.proxyBridgeEnabled {
                return "已暂停"
            }
            switch vm.pbState {
            case .starting:
                return "正在应用规则..."
            case .waitingApproval:
                return "等待系统扩展授权"
            case .running:
                if case let .online(host, port) = vm.proxyStatus {
                    return "\(host):\(port)"
                }
                return "运行中"
            case .error:
                return "引擎异常"
            default:
                return "已暂停"
            }
        }
        return vm.proxyStatus.label
    }
}

// MARK: - 图标网格瓷砖（点击启动，右键开关/配置/移出）

private struct AppGridTile: View {
    @ObservedObject var vm: AppViewModel
    let entry: AppEntry
    @State private var isHovered = false

    private var isProxyOn: Bool {
        vm.isProxyBridgeInstalled && entry.isProxyBridgeSelected
    }

    private var isProxyActive: Bool {
        isProxyOn && vm.config.proxyBridgeEnabled
    }

    var body: some View {
        Button {
            vm.activateOrOpenApp(entry)
        } label: {
            VStack(spacing: 4) {
                ZStack(alignment: .bottomTrailing) {
                    Image(nsImage: IconCache.shared.icon(forPath: entry.path))
                        .resizable()
                        .interpolation(.high)
                        .frame(width: 46, height: 46)
                        .saturation(isProxyOn || !vm.isProxyBridgeInstalled ? 1.0 : 0.0)
                        .opacity(isProxyOn || !vm.isProxyBridgeInstalled ? 1.0 : 0.45)

                    if isProxyOn {
                        ZStack {
                            Circle()
                                .fill(badgeFillColor)
                                .frame(width: 15, height: 15)
                            Image(systemName: "network")
                                .font(.system(size: 8.5, weight: .bold))
                                .foregroundColor(.white)
                        }
                        .overlay(
                            Circle()
                                .stroke(Color(nsColor: .windowBackgroundColor), lineWidth: 1.5)
                        )
                        .offset(x: 1, y: 1)
                    }
                }
                .frame(width: 48, height: 48)

                Text(entry.name)
                    .font(.system(size: 11, weight: entry.isRunning ? .medium : .regular))
                    .foregroundColor(isProxyOn || !vm.isProxyBridgeInstalled ? .primary : .secondary)
                    .lineLimit(1)
                    .truncationMode(.tail)
            }
            .frame(maxWidth: .infinity)
            .frame(height: 74)
            .padding(.horizontal, 2)
            .background(
                RoundedRectangle(cornerRadius: 10)
                    .fill(tileBackgroundColor)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
        .help(tooltipText)
        .overlay(
            AppTileContextMenuOverlay {
                buildContextMenu()
            }
        )
    }

    private func buildContextMenu() -> NSMenu {
        let menu = NSMenu()

        if vm.isProxyBridgeInstalled {
            menu.addItem(
                ActionMenuItem(
                    title: entry.isProxyBridgeSelected ? "暂停代理" : "开启代理",
                    systemImage: entry.isProxyBridgeSelected ? "pause.circle" : "checkmark.shield"
                ) {
                    vm.setProxyBridgeSelected(!entry.isProxyBridgeSelected, for: entry)
                }
            )
        }

        if !vm.isProxyBridgeInstalled || !vm.config.proxyBridgeEnabled {
            menu.addItem(
                ActionMenuItem(title: "环境变量代理启动", systemImage: "network") {
                    vm.requestProxyLaunch(entry, restartIfRunning: entry.isRunning)
                }
            )
        }

        menu.addItem(.separator())

        if entry.isRunning {
            menu.addItem(
                ActionMenuItem(title: "重启应用", systemImage: "arrow.clockwise") {
                    vm.openOrRestartApp(entry)
                }
            )
            menu.addItem(
                ActionMenuItem(title: "退出应用", systemImage: "xmark.circle") {
                    vm.quitOnly(entry)
                }
            )
        } else {
            menu.addItem(
                ActionMenuItem(title: "打开应用", systemImage: "play") {
                    vm.activateOrOpenApp(entry)
                }
            )
        }

        menu.addItem(
            ActionMenuItem(title: "在访达中显示", systemImage: "folder") {
                vm.revealInFinder(entry)
            }
        )

        menu.addItem(
            ActionMenuItem(title: "配置规则...", systemImage: "slider.horizontal.3") {
                vm.activeScreen = .appDetail(entry.path)
            }
        )

        menu.addItem(.separator())

        menu.addItem(
            ActionMenuItem(title: "移出列表", systemImage: "trash", isDestructive: true) {
                vm.removeManagedApp(entry)
            }
        )

        return menu
    }

    private var badgeFillColor: Color {
        guard isProxyActive else { return .secondary }
        return entry.isRunning ? .green : .accentColor
    }

    private var tileBackgroundColor: Color {
        if isHovered { return Color.primary.opacity(0.09) }
        if entry.isRunning { return Color.primary.opacity(0.045) }
        return Color.clear
    }

    private var tooltipText: String {
        let runningText = entry.isRunning ? "运行中" : "未运行"
        let state = isProxyActive ? "已走代理" : (isProxyOn ? "引擎已暂停" : "当前直连")
        return "\(entry.name)（\(runningText) · \(state)）\n左键启动/切换，右键管理代理"
    }
}

private struct AddAppGridTile: View {
    let action: () -> Void
    @State private var isHovered = false

    var body: some View {
        Button(action: action) {
            VStack(spacing: 4) {
                ZStack {
                    RoundedRectangle(cornerRadius: 11)
                        .strokeBorder(
                            Color.secondary.opacity(isHovered ? 0.55 : 0.30),
                            style: StrokeStyle(lineWidth: 1.2, dash: [4, 3])
                        )
                        .background(
                            RoundedRectangle(cornerRadius: 11)
                                .fill(Color.primary.opacity(isHovered ? 0.06 : 0.02))
                        )
                        .frame(width: 42, height: 42)

                    Image(systemName: "plus")
                        .font(.system(size: 18, weight: .light))
                        .foregroundColor(.secondary)
                }
                .frame(width: 48, height: 48)

                Text("添加")
                    .font(.system(size: 11))
                    .foregroundColor(.secondary)
            }
            .frame(maxWidth: .infinity)
            .frame(height: 74)
            .background(
                RoundedRectangle(cornerRadius: 10)
                    .fill(isHovered ? Color.primary.opacity(0.05) : Color.clear)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
        .help("添加需要走代理的应用")
    }
}

// MARK: - 添加应用页（聚焦搜索风格 4 列图标网格）

private struct AddAppsView: View {
    @ObservedObject var vm: AppViewModel
    @State private var query = ""

    private let columns = Array(repeating: GridItem(.flexible(), spacing: 6), count: 4)

    private var candidates: [AppEntry] {
        vm.allUnmanagedApps(matching: query)
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Button {
                    vm.activeScreen = .apps
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "chevron.left")
                        Text("返回")
                    }
                    .font(.system(size: 12.5))
                }
                .buttonStyle(.plain)

                Spacer()
                Text("添加应用")
                    .font(.system(size: 13.5, weight: .semibold))
                Spacer()

                Button {
                    vm.pickCustomApp()
                } label: {
                    Text("浏览...")
                        .font(.system(size: 12))
                }
                .buttonStyle(.borderless)
                .help("从其他文件夹选择 .app")
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)

            Divider()

            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 12))
                    .foregroundColor(.secondary)
                TextField("搜索本机应用，点击图标即添加...", text: $query)
                    .textFieldStyle(.plain)
                    .font(.system(size: 12.5))
                if !query.isEmpty {
                    Button {
                        query = ""
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.system(size: 12))
                            .foregroundColor(.secondary)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 6)
            .background(
                RoundedRectangle(cornerRadius: 7)
                    .fill(Color(nsColor: .controlBackgroundColor))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 7)
                    .stroke(Color.primary.opacity(0.08), lineWidth: 1)
            )
            .padding(.horizontal, 12)
            .padding(.vertical, 8)

            Divider()

            ScrollView {
                if candidates.isEmpty {
                    Text("未找到可添加的应用，可点右上角「浏览...」手动选择 .app")
                        .font(.system(size: 12))
                        .foregroundColor(.secondary)
                        .multilineTextAlignment(.center)
                        .frame(maxWidth: .infinity)
                        .padding(.horizontal, 24)
                        .padding(.vertical, 60)
                } else {
                    LazyVGrid(columns: columns, spacing: 8) {
                        ForEach(candidates) { entry in
                            AddCandidateTile(entry: entry) {
                                vm.addManagedApp(entry, enableProxy: true)
                            }
                        }
                    }
                    .padding(.horizontal, 10)
                    .padding(.vertical, 10)
                }
            }
        }
    }
}

private struct AddCandidateTile: View {
    let entry: AppEntry
    let onAdd: () -> Void
    @State private var isHovered = false

    var body: some View {
        Button(action: onAdd) {
            VStack(spacing: 4) {
                ZStack(alignment: .topTrailing) {
                    Image(nsImage: IconCache.shared.icon(forPath: entry.path))
                        .resizable()
                        .interpolation(.high)
                        .frame(width: 42, height: 42)

                    if isHovered {
                        Image(systemName: "plus.circle.fill")
                            .font(.system(size: 14))
                            .foregroundColor(.accentColor)
                            .background(Circle().fill(Color(nsColor: .windowBackgroundColor)))
                            .offset(x: 3, y: -3)
                    }
                }
                .frame(width: 46, height: 46)

                Text(entry.name)
                    .font(.system(size: 10.5))
                    .foregroundColor(.primary)
                    .lineLimit(1)
                    .truncationMode(.tail)
            }
            .frame(maxWidth: .infinity)
            .frame(height: 70)
            .padding(.horizontal, 2)
            .background(
                RoundedRectangle(cornerRadius: 9)
                    .fill(isHovered ? Color.primary.opacity(0.07) : Color.clear)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
        .help("点击添加「\(entry.name)」\n\(entry.path)")
    }
}

// MARK: - 异常提示横幅

private struct PendingAlertBanner: View {
    @ObservedObject var vm: AppViewModel
    let alert: PendingActionAlert

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            switch alert.reason {
            case let .proxyOffline(entry, restartIfRunning):
                Text("代理端口未连接，仍要启动「\(entry.name)」吗？")
                    .font(.system(size: 12))
                HStack(spacing: 8) {
                    Button("仍走代理") {
                        vm.pendingAlert = nil
                        Task { await vm.executeLaunch(entry, useProxy: true, restartIfRunning: restartIfRunning) }
                    }
                    .controlSize(.small)
                    Button("直连") {
                        vm.pendingAlert = nil
                        Task { await vm.executeLaunch(entry, useProxy: false, restartIfRunning: restartIfRunning) }
                    }
                    .controlSize(.small)
                    Spacer()
                    Button("取消") { vm.pendingAlert = nil }
                        .controlSize(.small)
                        .buttonStyle(.borderless)
                }

            case let .quitTimedOut(entry, useProxy):
                Text("「\(entry.name)」窗口未关闭，可能有未保存内容。")
                    .font(.system(size: 12))
                HStack(spacing: 8) {
                    Button("强制重启", role: .destructive) {
                        vm.pendingAlert = nil
                        Task { await vm.executeLaunch(entry, useProxy: useProxy, restartIfRunning: true, forceQuit: true) }
                    }
                    .controlSize(.small)
                    Spacer()
                    Button("取消") { vm.pendingAlert = nil }
                        .controlSize(.small)
                        .buttonStyle(.borderless)
                }

            case let .quitOnlyTimedOut(entry):
                Text("「\(entry.name)」窗口未关闭，可能有未保存内容。")
                    .font(.system(size: 12))
                HStack(spacing: 8) {
                    Button("强制退出", role: .destructive) {
                        vm.pendingAlert = nil
                        vm.quitOnly(entry, force: true)
                    }
                    .controlSize(.small)
                    Spacer()
                    Button("取消") { vm.pendingAlert = nil }
                        .controlSize(.small)
                        .buttonStyle(.borderless)
                }
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 9)
        .background(Color.orange.opacity(0.09))
    }
}

// MARK: - 实时日志视图（从设置页进入，平时不干扰主界面）

private struct LogsView: View {
    @ObservedObject var vm: AppViewModel
    @State private var onlyProxied = true

    private var displayedLogs: [ProxyBridgeLogLine] {
        let base = onlyProxied
            ? vm.pbLogs.filter { !$0.text.localizedCaseInsensitiveContains("via direct") }
            : vm.pbLogs
        return Array(base.reversed())
    }

    private func cleanText(_ raw: String) -> String {
        if raw.hasPrefix("["), raw.count > 11 {
            let idx = raw.index(raw.startIndex, offsetBy: 10)
            if raw[raw.index(raw.startIndex, offsetBy: 9)] == "]" && raw[idx] == " " {
                return String(raw[raw.index(after: idx)...])
            }
        }
        return raw
    }

    private func lineColor(_ item: ProxyBridgeLogLine) -> Color {
        if item.isError { return .red }
        if item.text.localizedCaseInsensitiveContains("via direct") { return .secondary }
        if item.text.contains(" via ") { return .green }
        return .primary
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Button {
                    vm.activeScreen = .settings
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "chevron.left")
                        Text("设置")
                    }
                    .font(.system(size: 12.5))
                }
                .buttonStyle(.plain)

                Spacer()
                Text("连接日志")
                    .font(.system(size: 13.5, weight: .semibold))
                Spacer()

                Button("清空") {
                    vm.clearPBLogs()
                }
                .controlSize(.small)
                .buttonStyle(.borderless)
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)

            Divider()

            HStack {
                Toggle("仅看代理", isOn: $onlyProxied)
                    .toggleStyle(.checkbox)
                    .font(.system(size: 11))
                Spacer()
                Text("最新在顶 · \(displayedLogs.count) 条")
                    .font(.system(size: 10.5))
                    .foregroundColor(.secondary)
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 6)

            Divider()

            if displayedLogs.isEmpty {
                Text("暂无代理连接记录")
                    .font(.system(size: 12))
                    .foregroundColor(.secondary)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 4) {
                        ForEach(displayedLogs) { item in
                            VStack(alignment: .leading, spacing: 1) {
                                Text(item.timestamp)
                                    .font(.system(size: 9.5, design: .monospaced))
                                    .foregroundColor(.secondary)
                                Text(cleanText(item.text))
                                    .font(.system(size: 10.5, design: .monospaced))
                                    .foregroundColor(lineColor(item))
                                    .textSelection(.enabled)
                                    .fixedSize(horizontal: false, vertical: true)
                            }
                            .padding(.vertical, 2)
                            Divider().opacity(0.35)
                        }
                    }
                    .padding(.horizontal, 12)
                    .padding(.vertical, 8)
                }
            }
        }
    }
}

// MARK: - 极简设置视图

private struct GlobalSettingsView: View {
    @ObservedObject var vm: AppViewModel

    @State private var proxyURL: String = ""
    @State private var pbProxyType: ProxyBridgeProxyType = .socks5
    @State private var pbEnableDNS: Bool = true
    @State private var autoResumeAfterTun: Bool = true
    @State private var isLoaded: Bool = false

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Button {
                    saveAndClose()
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "chevron.left")
                        Text("返回")
                    }
                    .font(.system(size: 12.5))
                }
                .buttonStyle(.plain)

                Spacer()
                Text("设置")
                    .font(.system(size: 13.5, weight: .semibold))
                Spacer()

                Color.clear
                    .frame(width: 44, height: 1)
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)

            Divider()

            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("代理地址")
                            .font(.system(size: 12, weight: .semibold))
                        TextField("http://127.0.0.1:7897", text: $proxyURL)
                            .textFieldStyle(.roundedBorder)
                            .font(.system(size: 12.5, design: .monospaced))
                            .onSubmit {
                                saveAndClose()
                            }

                        HStack(spacing: 6) {
                            presetButton("Clash Verge :7897", value: "http://127.0.0.1:7897")
                            presetButton("Clash :7890", value: "http://127.0.0.1:7890")
                        }
                    }

                    if vm.isProxyBridgeInstalled {
                        VStack(alignment: .leading, spacing: 10) {
                            HStack {
                                Text("转发协议")
                                    .font(.system(size: 12, weight: .medium))
                                Spacer()
                                Picker("", selection: $pbProxyType) {
                                    ForEach(ProxyBridgeProxyType.allCases) { t in
                                        Text(t.rawValue.uppercased()).tag(t)
                                    }
                                }
                                .pickerStyle(.segmented)
                                .labelsHidden()
                                .frame(width: 140)
                            }

                            Toggle("远程 DNS 解析（遇公司 VPN 冲突可关）", isOn: $pbEnableDNS)
                                .font(.system(size: 12))

                            Toggle("TUN 关闭后自动恢复分流", isOn: $autoResumeAfterTun)
                                .font(.system(size: 12))
                        }
                    } else {
                        VStack(alignment: .leading, spacing: 6) {
                            Text("未检测到 ProxyBridge（当前使用环境变量模式）")
                                .font(.system(size: 11.5, weight: .semibold))
                            Text("推荐安装 macOS 版 ProxyBridge v4.1.3+，首次安装后需打开一次并在「系统设置 → 隐私与安全性」启用网络扩展。")
                                .font(.system(size: 11))
                                .foregroundColor(.secondary)
                                .fixedSize(horizontal: false, vertical: true)
                            HStack(spacing: 6) {
                                Button("下载 ProxyBridge") {
                                    vm.openProxyBridgeDownloadPage()
                                }
                                .controlSize(.small)
                                .buttonStyle(.borderedProminent)

                                Button("指定路径...") {
                                    vm.pickProxyBridgeApp()
                                }
                                .controlSize(.small)
                                .buttonStyle(.bordered)

                                Button("重新检测") {
                                    vm.recheckProxyBridgeInstallation()
                                }
                                .controlSize(.small)
                                .buttonStyle(.bordered)
                            }
                            .padding(.top, 2)
                        }
                        .padding(10)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(
                            RoundedRectangle(cornerRadius: 8)
                                .fill(Color.primary.opacity(0.04))
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 8)
                                .stroke(Color.primary.opacity(0.08), lineWidth: 1)
                        )
                    }

                    Toggle(
                        "开机自动启动",
                        isOn: Binding(
                            get: { vm.launchAtLogin },
                            set: { vm.updateLaunchAtLogin($0) }
                        )
                    )
                    .font(.system(size: 12))

                    if vm.isProxyBridgeInstalled {
                        Divider()

                        HStack(spacing: 8) {
                            Button("查看连接日志") {
                                saveOnly()
                                vm.activeScreen = .logs
                            }
                            .controlSize(.small)

                            Button("导出 .pbprofile") {
                                saveOnly()
                                vm.exportPBProfile()
                            }
                            .controlSize(.small)

                            Spacer()
                        }
                    }

                    Divider()

                    SoftwareUpdateSectionView(vm: vm)

                    Divider()

                    HStack {
                        Spacer()
                        Button(role: .destructive) {
                            NSApplication.shared.terminate(nil)
                        } label: {
                            Text("退出 ProxyLauncher")
                                .font(.system(size: 11.5))
                        }
                        .buttonStyle(.borderless)
                        Spacer()
                    }
                }
                .padding(14)
            }
        }
        .onAppear {
            proxyURL = vm.config.proxyURL
            pbProxyType = vm.config.proxyBridgeProxyType
            pbEnableDNS = vm.config.proxyBridgeEnableDNS
            autoResumeAfterTun = vm.config.autoResumeAfterTun
            isLoaded = true
        }
        .onChange(of: pbProxyType) { _ in
            if isLoaded { saveOnly() }
        }
        .onChange(of: pbEnableDNS) { _ in
            if isLoaded { saveOnly() }
        }
        .onChange(of: autoResumeAfterTun) { _ in
            if isLoaded { saveOnly() }
        }
        .onDisappear {
            if isLoaded { saveOnly() }
        }
    }

    private func presetButton(_ title: String, value: String) -> some View {
        Button(title) {
            proxyURL = value
            saveOnly()
        }
        .controlSize(.mini)
        .buttonStyle(.bordered)
    }

    private func saveOnly() {
        let oldURL = vm.config.proxyURL
        let oldType = vm.config.proxyBridgeProxyType
        let oldDNS = vm.config.proxyBridgeEnableDNS
        let oldAutoResume = vm.config.autoResumeAfterTun

        let nextURL = ProxyURLParser.normalize(proxyURL).isEmpty
            ? "http://127.0.0.1:7897"
            : ProxyURLParser.normalize(proxyURL)
        guard oldURL != nextURL || oldType != pbProxyType || oldDNS != pbEnableDNS || oldAutoResume != autoResumeAfterTun else {
            return
        }

        let needPBReload = (oldURL != nextURL || oldType != pbProxyType || oldDNS != pbEnableDNS)

        vm.config.proxyURL = nextURL
        vm.config.proxyBridgeProxyType = pbProxyType
        vm.config.proxyBridgeEnableDNS = pbEnableDNS
        vm.config.autoResumeAfterTun = autoResumeAfterTun
        vm.saveConfig()

        if needPBReload && vm.config.proxyBridgeEnabled {
            vm.scheduleProxyBridgeReload()
        }
    }

    private func saveAndClose() {
        let prevURL = vm.config.proxyURL
        saveOnly()
        vm.activeScreen = .apps
        if prevURL != vm.config.proxyURL {
            vm.showToast(.success, "代理地址已更新")
        }
        Task { await vm.checkProxy() }
    }
}

// MARK: - 精简单应用配置视图

private struct CompanionChipFlowLayout: Layout {
    var spacing: CGFloat = 5
    var lineSpacing: CGFloat = 5

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let maxWidth = proposal.width ?? .infinity
        var curX: CGFloat = 0
        var curY: CGFloat = 0
        var lineHeight: CGFloat = 0
        var totalWidth: CGFloat = 0

        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if curX > 0 && curX + size.width > maxWidth {
                curX = 0
                curY += lineHeight + lineSpacing
                lineHeight = 0
            }
            curX += size.width + spacing
            totalWidth = max(totalWidth, curX - spacing)
            lineHeight = max(lineHeight, size.height)
        }
        return CGSize(width: min(totalWidth, maxWidth), height: curY + lineHeight)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var curX = bounds.minX
        var curY = bounds.minY
        var lineHeight: CGFloat = 0

        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if curX > bounds.minX && curX + size.width > bounds.maxX {
                curX = bounds.minX
                curY += lineHeight + lineSpacing
                lineHeight = 0
            }
            subview.place(at: CGPoint(x: curX, y: curY), proposal: ProposedViewSize(size))
            curX += size.width + spacing
            lineHeight = max(lineHeight, size.height)
        }
    }
}

private struct AppDetailView: View {
    @ObservedObject var vm: AppViewModel
    let entry: AppEntry

    @State private var perApp: PerAppConfig = PerAppConfig()
    @State private var isLoaded: Bool = false

    private var livePerApp: PerAppConfig {
        let latest = vm.perAppConfig(for: entry.path)
        var merged = perApp
        merged.pbAutoPatterns = latest.pbAutoPatterns
        merged.pbIgnoredPatterns = latest.pbIgnoredPatterns
        return merged
    }

    private var previewPatterns: String {
        ProxyBridgeController.autoProcessPatterns(for: entry, perApp: livePerApp)
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Button {
                    save()
                    vm.activeScreen = .apps
                } label: {
                    HStack(spacing: 4) {
                        Image(systemName: "chevron.left")
                        Text("返回")
                    }
                    .font(.system(size: 12.5))
                }
                .buttonStyle(.plain)

                Spacer()
                Text(entry.name)
                    .font(.system(size: 13.5, weight: .semibold))
                    .lineLimit(1)
                Spacer()

                Color.clear
                    .frame(width: 44, height: 1)
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 10)

            Divider()

            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    if vm.isProxyBridgeInstalled {
                        VStack(alignment: .leading, spacing: 5) {
                            Text("协议")
                                .font(.system(size: 11.5, weight: .semibold))
                            Picker("", selection: $perApp.pbProtocol) {
                                ForEach(ProxyBridgeProtocol.allCases) { p in
                                    Text(p.displayName).tag(p)
                                }
                            }
                            .pickerStyle(.segmented)
                            .labelsHidden()
                        }

                        VStack(alignment: .leading, spacing: 5) {
                            Text("补充进程名（可选，分号分隔）")
                                .font(.system(size: 11.5, weight: .semibold))
                            TextField("例如：helper_bin", text: $perApp.pbExtraPatterns)
                                .textFieldStyle(.roundedBorder)
                                .font(.system(size: 11.5, design: .monospaced))
                                .onSubmit {
                                    save()
                                    vm.activeScreen = .apps
                                }
                        }

                        if !livePerApp.pbAutoPatterns.isEmpty || !livePerApp.pbIgnoredPatterns.isEmpty {
                            VStack(alignment: .leading, spacing: 6) {
                                HStack {
                                    Text("自动发现的关联进程")
                                        .font(.system(size: 11, weight: .semibold))
                                    Spacer()
                                    if !livePerApp.pbIgnoredPatterns.isEmpty {
                                        Button("重置忽略") {
                                            vm.resetIgnoredPatterns(for: entry.path)
                                        }
                                        .buttonStyle(.borderless)
                                        .font(.system(size: 10.5))
                                        .foregroundColor(.accentColor)
                                        .help("恢复已被屏蔽的自动发现规则")
                                    }
                                }

                                if livePerApp.pbAutoPatterns.isEmpty {
                                    Text("部分自动发现规则已屏蔽，可点击右侧「重置忽略」恢复")
                                        .font(.system(size: 10.5))
                                        .foregroundColor(.secondary)
                                } else {
                                    CompanionChipFlowLayout(spacing: 5, lineSpacing: 5) {
                                        ForEach(livePerApp.pbAutoPatterns, id: \.self) { pat in
                                            HStack(spacing: 4) {
                                                Text(shortChipLabel(pat))
                                                    .font(.system(size: 10.5, design: .monospaced))
                                                    .lineLimit(1)
                                                Button {
                                                    vm.ignoreAutoLearnedPattern(pat, for: entry.path)
                                                } label: {
                                                    Image(systemName: "xmark")
                                                        .font(.system(size: 8.5, weight: .semibold))
                                                        .foregroundColor(.secondary)
                                                }
                                                .buttonStyle(.plain)
                                                .help("移除并屏蔽该自动关联规则")
                                            }
                                            .padding(.horizontal, 7)
                                            .padding(.vertical, 3)
                                            .background(
                                                Capsule()
                                                    .fill(Color.primary.opacity(0.06))
                                            )
                                            .overlay(
                                                Capsule()
                                                    .stroke(Color.primary.opacity(0.12), lineWidth: 0.75)
                                            )
                                            .help(pat)
                                        }
                                    }
                                }
                            }
                        }

                        VStack(alignment: .leading, spacing: 4) {
                            Text("当前匹配规则")
                                .font(.system(size: 10.5))
                                .foregroundColor(.secondary)
                            Text(previewPatterns)
                                .font(.system(size: 10.5, design: .monospaced))
                                .foregroundColor(.secondary)
                                .textSelection(.enabled)
                                .padding(6)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .background(
                                    RoundedRectangle(cornerRadius: 6)
                                        .fill(Color.primary.opacity(0.04))
                                )
                        }
                    }

                    VStack(alignment: .leading, spacing: 5) {
                        Text("专属代理地址（留空沿用全局）")
                            .font(.system(size: 11.5, weight: .semibold))
                        TextField(vm.config.proxyURL, text: $perApp.customProxyURL)
                            .textFieldStyle(.roundedBorder)
                            .font(.system(size: 12, design: .monospaced))
                            .onSubmit {
                                save()
                                vm.activeScreen = .apps
                            }
                    }

                    Divider()

                    HStack {
                        Button(entry.isRunning ? "重启应用" : "打开应用") {
                            save()
                            vm.activeScreen = .apps
                            vm.openOrRestartApp(entry)
                        }
                        .controlSize(.small)

                        Spacer()

                        Button(role: .destructive) {
                            isLoaded = false
                            vm.removeManagedApp(entry)
                        } label: {
                            Text("移出列表")
                        }
                        .controlSize(.small)
                        .buttonStyle(.borderless)
                    }
                }
                .padding(14)
            }
        }
        .onAppear {
            perApp = vm.perAppConfig(for: entry.path)
            isLoaded = true
        }
        .onChange(of: perApp.pbProtocol) { _ in
            if isLoaded { save() }
        }
        .onDisappear {
            if isLoaded { save() }
        }
    }

    private func shortChipLabel(_ pattern: String) -> String {
        guard pattern.count > 34 else { return pattern }
        return "..." + String(pattern.suffix(31))
    }

    private func save() {
        vm.updatePerAppConfig(perApp, for: entry.path)
    }
}

// MARK: - AppKit NSMenu 右键菜单支持（显示 SF Symbols 图标）

private final class ActionMenuItem: NSMenuItem {
    private let handler: () -> Void

    init(title: String, systemImage: String, isDestructive: Bool = false, handler: @escaping () -> Void) {
        self.handler = handler
        super.init(title: title, action: #selector(invoke), keyEquivalent: "")
        self.target = self

        let sizeConfig = NSImage.SymbolConfiguration(pointSize: 13, weight: .regular)
        if isDestructive {
            let colorConfig = NSImage.SymbolConfiguration(paletteColors: [.systemRed])
            if let img = NSImage(systemSymbolName: systemImage, accessibilityDescription: title)?
                .withSymbolConfiguration(sizeConfig.applying(colorConfig)) {
                img.isTemplate = false
                self.image = img
            }
            self.attributedTitle = NSAttributedString(
                string: title,
                attributes: [
                    .foregroundColor: NSColor.systemRed,
                    .font: NSFont.menuFont(ofSize: 0)
                ]
            )
        } else if let img = NSImage(systemSymbolName: systemImage, accessibilityDescription: title)?
            .withSymbolConfiguration(sizeConfig) {
            img.isTemplate = true
            self.image = img
        }

        // macOS 27+ 默认将菜单图标可见性设为 automatic（会隐藏图标），显式设为 .visible (1)
        // 使用 responds(to:) 兼容旧版 macOS SDK 编译
        if self.responds(to: Selector(("setPreferredImageVisibility:"))) {
            self.setValue(1, forKey: "preferredImageVisibility")
        }
    }

    @available(*, unavailable)
    required init(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    @objc private func invoke() {
        handler()
    }
}

private struct AppTileContextMenuOverlay: NSViewRepresentable {
    let menuBuilder: () -> NSMenu

    func makeNSView(context: Context) -> ContextMenuNSView {
        let view = ContextMenuNSView()
        view.menuBuilder = menuBuilder
        return view
    }

    func updateNSView(_ nsView: ContextMenuNSView, context: Context) {
        nsView.menuBuilder = menuBuilder
    }
}

private final class ContextMenuNSView: NSView {
    var menuBuilder: (() -> NSMenu)?

    override func hitTest(_ point: NSPoint) -> NSView? {
        guard let event = NSApp.currentEvent else { return nil }
        let isContextClick = event.type == .rightMouseDown
            || (event.type == .leftMouseDown && event.modifierFlags.contains(.control))
        guard isContextClick else { return nil }
        return super.hitTest(point)
    }

    override func rightMouseDown(with event: NSEvent) {
        showMenu(with: event)
    }

    override func mouseDown(with event: NSEvent) {
        if event.modifierFlags.contains(.control) {
            showMenu(with: event)
        } else {
            super.mouseDown(with: event)
        }
    }

    private func showMenu(with event: NSEvent) {
        guard let menu = menuBuilder?() else { return }
        NSMenu.popUpContextMenu(menu, with: event, for: self)
    }
}

// MARK: - 软件更新横幅与设置区块

private struct UpdateBannerView: View {
    @ObservedObject var vm: AppViewModel

    var body: some View {
        switch vm.updateState {
        case let .downloading(rel, progress, _, _):
            HStack(spacing: 8) {
                VStack(alignment: .leading, spacing: 4) {
                    Text("正在下载 v\(rel.version) (\(Int((min(max(progress, 0), 1) * 100).rounded()))%)")
                        .font(.system(size: 11))
                        .foregroundColor(.primary)
                        .lineLimit(1)
                    ProgressView(value: min(max(progress, 0), 1))
                        .progressViewStyle(.linear)
                        .controlSize(.small)
                }
                Button("取消") {
                    vm.cancelUpdateDownload()
                }
                .controlSize(.mini)
                .buttonStyle(.bordered)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .background(Color.primary.opacity(0.04))

        case let .verifying(rel):
            HStack(spacing: 6) {
                Circle()
                    .fill(Color.accentColor)
                    .frame(width: 6, height: 6)
                Text("正在校验 v\(rel.version) (SHA-256)...")
                    .font(.system(size: 11))
                    .foregroundColor(.primary)
                    .lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .background(Color.primary.opacity(0.04))

        case let .installing(rel):
            HStack(spacing: 6) {
                Circle()
                    .fill(Color.green)
                    .frame(width: 6, height: 6)
                Text("正在安装 v\(rel.version) 并重启...")
                    .font(.system(size: 11))
                    .foregroundColor(.primary)
                    .lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 6)
            .background(Color.primary.opacity(0.04))

        case let .available(rel):
            actionBanner(version: rel.version, isError: false)

        case let .error(_, prev):
            if let rel = prev {
                actionBanner(version: rel.version, isError: true)
            }

        case .idle, .checking, .upToDate:
            EmptyView()
        }
    }

    private func actionBanner(version: String, isError: Bool) -> some View {
        HStack(spacing: 6) {
            Circle()
                .fill(isError ? Color.orange : Color.accentColor)
                .frame(width: 6, height: 6)
            Text(isError ? "v\(version) 更新失败" : "发现新版本 v\(version)")
                .font(.system(size: 11))
                .foregroundColor(.primary)
                .lineLimit(1)
                .truncationMode(.tail)
            Spacer(minLength: 0)
            Button(isError ? "重试" : "立即更新") {
                vm.startDownloadAndInstallUpdate()
            }
            .controlSize(.mini)
            .buttonStyle(.borderedProminent)
            Button("说明") {
                vm.openUpdateReleaseNotes()
            }
            .controlSize(.mini)
            .buttonStyle(.borderless)
            .help("在浏览器查看 GitHub Release 更新说明")
            Button {
                vm.skipAvailableUpdate()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 9.5, weight: .semibold))
                    .foregroundColor(.secondary)
            }
            .buttonStyle(.plain)
            .help("跳过此版本")
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 6)
        .background(isError ? Color.orange.opacity(0.08) : Color.primary.opacity(0.04))
    }
}

private struct SoftwareUpdateSectionView: View {
    @ObservedObject var vm: AppViewModel

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("软件更新")
                    .font(.system(size: 12, weight: .semibold))
                Spacer()
                Text("v\(vm.currentVersion)")
                    .font(.system(size: 11, design: .monospaced))
                    .foregroundColor(.secondary)
            }

            Toggle(
                "自动检查更新",
                isOn: Binding(
                    get: { vm.config.autoCheckUpdates },
                    set: { vm.setAutoCheckUpdates($0) }
                )
            )
            .font(.system(size: 11.5))

            statusView

            if case let .downloading(_, progress, _, _) = vm.updateState {
                ProgressView(value: min(max(progress, 0), 1))
                    .progressViewStyle(.linear)
                    .controlSize(.small)
            }

            actionButtons

            if vm.isProxyBridgeInstalled {
                Divider()
                    .padding(.top, 2)

                proxyBridgeUpdateSection
            }
        }
        .padding(10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(
            RoundedRectangle(cornerRadius: 8)
                .fill(Color.primary.opacity(0.04))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 8)
                .stroke(Color.primary.opacity(0.08), lineWidth: 1)
        )
    }

    @ViewBuilder
    private var statusView: some View {
        switch vm.updateState {
        case .idle:
            Text("点击「检查更新」获取最新正式版本")
                .font(.system(size: 11))
                .foregroundColor(.secondary)
        case .checking:
            Text("正在检查 GitHub Releases 最新版本...")
                .font(.system(size: 11))
                .foregroundColor(.secondary)
        case .upToDate:
            Text("当前已是最新版本")
                .font(.system(size: 11))
                .foregroundColor(.green)
        case let .available(rel):
            let skipped = rel.version.caseInsensitiveCompare(vm.config.skippedUpdateVersion) == .orderedSame
            Text("发现新版本 v\(rel.version)\(skipped ? "（已在主界面跳过）" : "")")
                .font(.system(size: 11))
                .foregroundColor(.accentColor)
        case let .downloading(rel, progress, _, _):
            Text("正在下载 v\(rel.version)（\(Int((min(max(progress, 0), 1) * 100).rounded()))%）...")
                .font(.system(size: 11))
                .foregroundColor(.primary)
        case .verifying:
            Text("正在校验安装包 SHA-256 完整性...")
                .font(.system(size: 11))
                .foregroundColor(.primary)
        case .installing:
            Text("校验通过，正在替换应用并重启...")
                .font(.system(size: 11))
                .foregroundColor(.green)
        case let .error(msg, _):
            Text(msg)
                .font(.system(size: 11))
                .foregroundColor(.orange)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    @ViewBuilder
    private var actionButtons: some View {
        switch vm.updateState {
        case .downloading:
            HStack(spacing: 6) {
                Button("取消下载") {
                    vm.cancelUpdateDownload()
                }
                .controlSize(.small)
                .buttonStyle(.bordered)
                Spacer()
            }
        case .checking, .verifying, .installing:
            EmptyView()
        default:
            HStack(spacing: 6) {
                if vm.updateState.release != nil {
                    let isErr: Bool = {
                        if case .error = vm.updateState { return true }
                        return false
                    }()
                    Button(isErr ? "重试更新" : "立即更新") {
                        vm.startDownloadAndInstallUpdate()
                    }
                    .controlSize(.small)
                    .buttonStyle(.borderedProminent)
                }

                Button("检查更新") {
                    vm.checkForUpdates(manual: true)
                }
                .controlSize(.small)
                .buttonStyle(.bordered)

                Button("更新说明") {
                    vm.openUpdateReleaseNotes()
                }
                .controlSize(.small)
                .buttonStyle(.borderless)

                Spacer()
            }
        }
    }

    @ViewBuilder
    private var proxyBridgeUpdateSection: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text("ProxyBridge 引擎")
                    .font(.system(size: 11.5, weight: .semibold))
                Spacer()
                Text(vm.proxyBridgeVersion.map { "v\($0)" } ?? "版本未知")
                    .font(.system(size: 11, design: .monospaced))
                    .foregroundColor(.secondary)
            }

            proxyBridgeStatusView

            if shouldShowProxyBridgeActionButtons {
                HStack(spacing: 6) {
                    if isMajorNoticeOnly {
                        Button("查看说明") {
                            vm.openProxyBridgeDownloadPage()
                        }
                        .controlSize(.small)
                        .buttonStyle(.bordered)
                    } else {
                        Button("前往下载") {
                            vm.openProxyBridgeDownloadPage()
                        }
                        .controlSize(.small)
                        .buttonStyle(.borderedProminent)
                    }

                    Button("重新检测") {
                        vm.recheckProxyBridgeInstallation()
                    }
                    .controlSize(.small)
                    .buttonStyle(.bordered)

                    Spacer()
                }
            }
        }
    }

    private var isMajorNoticeOnly: Bool {
        if vm.isProxyBridgeVersionTooOld { return false }
        if case .majorVersionNotice = vm.proxyBridgeUpdateState { return true }
        return false
    }

    private var shouldShowProxyBridgeActionButtons: Bool {
        if vm.isProxyBridgeVersionTooOld { return true }
        switch vm.proxyBridgeUpdateState {
        case .available, .majorVersionNotice:
            return true
        case .idle, .checking, .upToDate, .osUnsupported, .error:
            return false
        }
    }

    @ViewBuilder
    private var proxyBridgeStatusView: some View {
        if vm.isProxyBridgeVersionTooOld {
            if case let .available(rel) = vm.proxyBridgeUpdateState {
                let suffix = rel.note.isEmpty ? "" : "（\(rel.note)）"
                Text("当前版本过旧（需 v\(ProxyBridgeUpdater.minSupportedVersion)+），建议升级至 v\(rel.version)\(suffix)")
                    .font(.system(size: 11))
                    .foregroundColor(.orange)
                    .fixedSize(horizontal: false, vertical: true)
            } else {
                Text("当前版本过旧（需 v\(ProxyBridgeUpdater.minSupportedVersion)+），部分分流规则可能失效")
                    .font(.system(size: 11))
                    .foregroundColor(.orange)
                    .fixedSize(horizontal: false, vertical: true)
            }
        } else {
            switch vm.proxyBridgeUpdateState {
            case .idle:
                Text("将随软件更新自动检测新版本")
                    .font(.system(size: 11))
                    .foregroundColor(.secondary)
            case .checking:
                Text("正在检查 ProxyBridge 最新版本...")
                    .font(.system(size: 11))
                    .foregroundColor(.secondary)
            case .upToDate:
                Text("当前已是最新版本")
                    .font(.system(size: 11))
                    .foregroundColor(.green)
            case let .available(rel):
                let suffix = rel.note.isEmpty ? "" : "（\(rel.note)）"
                Text("发现新版本 v\(rel.version)\(suffix)")
                    .font(.system(size: 11))
                    .foregroundColor(.accentColor)
                    .fixedSize(horizontal: false, vertical: true)
            case let .majorVersionNotice(rel):
                Text("上游有大版本 v\(rel.version)（请先确认兼容性）")
                    .font(.system(size: 11))
                    .foregroundColor(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            case let .osUnsupported(latest, minOS):
                Text("已是当前系统最高支持版（v\(latest) 需 \(minOS)）")
                    .font(.system(size: 11))
                    .foregroundColor(.green)
                    .fixedSize(horizontal: false, vertical: true)
            case let .error(msg, _):
                Text(msg)
                    .font(.system(size: 11))
                    .foregroundColor(.orange)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}
