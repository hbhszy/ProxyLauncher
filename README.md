# ProxyLauncher

极简桌面托盘 / 菜单栏应用代理控制面板（支持 **macOS** 与 **Windows**）：免 Clash TUN，可视化管理哪些桌面软件走本机代理（默认适配 Clash Verge `127.0.0.1:7897`）。

底层通过 **ProxyBridge**（macOS Network Extension / Windows WinDivert）实现系统级按进程透明分流（支持无视系统代理与环境变量的原生应用，如 Gemini 桌面版、Antigravity 等），同时保留环境变量 + Chromium 参数启动作为兜底模式。

## 特性

- **极简图标网格**：4 列高清图标网格，只展示你主动加入管理的软件，弹窗高度自动贴合内容（Windows 11 自动跟随系统浅色/深色主题与圆角弹窗）。
- **双状态无干扰融合**：
  - **运行状态**：正在运行的应用自带微弱圆角卡片底色 + 名称加粗；
  - **代理状态**：右下角小地球角标颜色区分（绿 = 运行且代理中，蓝 = 已配置代理未启动，灰 = 总引擎已暂停 / 待提权；图标灰暗无角标 = 该应用直连）。
- **直觉操作**：
  - **左键单击图标**：启动应用或切换至前台；
  - **右键单击图标**：开启/暂停代理、重启应用、退出应用、单应用规则配置、移出列表；
  - **顶部总开关**：一键启停 ProxyBridge 系统级分流（需要临时开启 Clash TUN 时先关闭此开关即可防冲突）。
- **零手写规则**：
  - **macOS**：添加任意 `.app` 后自动生成 `/Applications/xxx.app/*`、`CFBundleIdentifier`、主可执行文件名及常见 Helper 规则；
  - **Windows**：自动扫描开始菜单、桌面、用户程序目录以及 **MSIX / Microsoft Store 打包应用**（如 Claude、ChatGPT 等），智能识别 Squirrel（如 Discord）及多进程应用，自动生成独立安装目录通配符（如 `<AppDir>\*`）与跨盘符跨版本 MSIX 通配符（如 `*\WindowsApps\Claude_*\*`），并自动兜底放行 `127.0.0.1 / ::1` 与内网网段。
- **Windows 权限安全设计**：
  - 检测到已安装并启用 ProxyBridge（WinDivert 内核驱动）时，启动自动弹出 UAC 授权确认，取消则平滑降级为普通权限环境变量模式；
  - 以管理员运行时，从面板启动目标桌面软件会**自动降权**回普通桌面用户（通过 Explorer Shell Token），避免目标软件继承管理员权限导致拖放失效等问题；
  - 开启「开机自动启动」时，管理员模式下自动注册最高权限登录计划任务，开机静默驻留托盘且**免 UAC 弹窗**；
  - 通过 Win32 Job Object 托管 `ProxyBridge_CLI.exe`，即使异常退出也会自动释放 WinDivert 驱动，防止断网残留。
- **内置连接日志 & 备份**：设置页支持查看实时连接日志（默认仅看代理流量、绿色高亮）、切换 `SOCKS5 / HTTP`、远程 DNS 解析、开机自启及导出 `.pbprofile`。

---

## Windows 使用指南

### 环境要求

- Windows 10 / Windows 11（64 位）
- **无需安装任何额外 SDK / 运行时**（直接调用系统内置 `.NET Framework 4.x csc.exe` 编译原生 WPF 独立 `.exe`，约 200 KB）
- 推荐安装 [ProxyBridge](https://github.com/InterceptSuite/ProxyBridge/releases)（Windows `ProxyBridge-Setup-X.X.X.exe` v4.0+），自动从默认路径 / `PATH` / 注册表检测，也可在设置页手动指定路径

### 构建与安装

在 PowerShell 中执行：

```powershell
.\build.ps1
```

脚本会自动生成多分辨率 `AppIcon.ico`、编译原生 x64 WPF 二进制，并安装到 `%LOCALAPPDATA%\Programs\ProxyLauncher\ProxyLauncher.exe` 同时创建开始菜单快捷方式。

如需仅编译到 `build\ProxyLauncher.exe` 不安装：

```powershell
.\build.ps1 -NoInstall
```

### 配置文件（Windows）

- 持久化配置：`%APPDATA%\ProxyLauncher\config.json`
- 动态生成的引擎配置：`%APPDATA%\ProxyLauncher\active.pbprofile`
- 连接日志（自动滚动，上限 512 KB）：`%APPDATA%\ProxyLauncher\proxybridge.log`

---

## macOS 使用指南

### 环境要求

- macOS 13.0+（Apple Silicon / Intel）
- Xcode Command Line Tools（`swiftc`）
- 推荐安装 [ProxyBridge](https://github.com/InterceptSuite/ProxyBridge)（macOS v4.1.3+）并启用其系统网络扩展

### 构建与安装

```bash
chmod +x build.sh
./build.sh
```

脚本会自动编译原生 Swift/SwiftUI 二进制、生成 `AppIcon.icns`、执行 ad-hoc 签名并安装到 `/Applications/ProxyLauncher.app`。

如需仅编译不安装到 `/Applications`：

```bash
./build.sh --no-install
```

### 配置文件（macOS）

- 持久化配置路径：`~/Library/Application Support/ProxyLauncher/config.json`
- 连接日志（自动滚动，上限 512 KB）：`~/Library/Application Support/ProxyLauncher/proxybridge.log`

---

## 项目结构

```text
ProxyLauncher/
├── Sources/      # macOS 原生 Swift / SwiftUI 源码
├── build.sh      # macOS 一键构建与安装脚本
├── Windows/      # Windows 原生 C# / WPF 源码（零第三方依赖）
└── build.ps1     # Windows 一键构建与安装脚本
```
