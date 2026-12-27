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
  - **顶部总开关**：一键启停 ProxyBridge 系统级分流（开启 Clash TUN 时自动暂停防冲突，TUN 关闭后可自动恢复）。
- **零手写规则**：
  - **macOS**：添加任意 `.app` 后自动生成 `/Applications/xxx.app/*`、`CFBundleIdentifier`、主可执行文件名及常见 Helper 规则；
  - **Windows**：自动扫描开始菜单、桌面、用户程序目录以及 **MSIX / Microsoft Store 打包应用**（如 Claude、ChatGPT 等），智能识别 Squirrel（如 Discord）及多进程应用，自动生成独立安装目录通配符（如 `<AppDir>\*`）与跨盘符跨版本 MSIX 通配符（如 `*\WindowsApps\Claude_*\*`），并自动兜底放行 `127.0.0.1 / ::1` 与内网网段。
- **Windows 权限与安装体验设计**：
  - 单文件原生 `.exe`（约 250 KB），下载即可便携运行，也可在设置页一键「安装到本机」或接入系统「设置 → 应用」原生卸载；
  - 检测到已安装并启用 ProxyBridge（WinDivert 内核驱动）时，启动自动弹出 UAC 授权确认，取消则平滑降级为普通权限环境变量模式；
  - 以管理员运行时，从面板启动目标桌面软件会**自动降权**回普通桌面用户（通过 Explorer Shell Token），避免目标软件继承管理员权限导致拖放失效等问题；
  - 开启「开机自动启动」时，管理员模式下自动注册最高权限登录计划任务，开机静默驻留托盘且**免 UAC 弹窗**；
  - 通过 Win32 Job Object 托管 `ProxyBridge_CLI.exe`，即使异常退出也会自动释放 WinDivert 驱动，防止断网残留。
- **内置连接日志 & 备份**：设置页支持查看实时连接日志（默认仅看代理流量、绿色高亮）、切换 `SOCKS5 / HTTP`、远程 DNS 解析、开机自启及导出 `.pbprofile`。
- **内置更新检查与一键热更新**：支持定时与手动检查 GitHub Releases（本地代理在线时优先经由本地代理请求，失败自动回退直连），强制校验 `checksums-sha256.txt` 后原地原子替换并重启。

---

## 快速安装（推荐）

前往本仓库 **Releases** 页面直接下载预编译安装包（推送 `v*` Tag 自动构建发布）：

- **Windows (64 位)**：下载 `ProxyLauncher-*-windows-x64.exe` **双击即用**。如需固定到开始菜单与系统应用列表，打开设置页点击 **「安装到本机」** 即可。
- **macOS (Apple Silicon & Intel 通用版)**：下载 `ProxyLauncher-*-macos-universal.dmg`，拖入 **Applications**。因采用 ad-hoc 签名未公证，首次打开如遇安全拦截，执行一次：
  ```bash
  xattr -cr /Applications/ProxyLauncher.app
  ```

### 可选核心依赖：ProxyBridge（强烈推荐）

ProxyLauncher 开箱即支持环境变量兜底模式；安装 **ProxyBridge** 后可解锁系统级按进程透明分流（应用主界面与设置页均提供一键跳转和检测）：

- **Windows**：安装 [ProxyBridge](https://github.com/InterceptSuite/ProxyBridge/releases)（`ProxyBridge-Setup-X.X.X.exe` **v4.0+**），自动从默认路径 / `PATH` / 注册表检测，也可在设置页手动指定目录。
- **macOS**：安装 [ProxyBridge](https://github.com/InterceptSuite/ProxyBridge/releases)（**v4.1.3+**），首次安装后需打开 `ProxyBridge.app` 一次并在「系统设置 → 隐私与安全性」中允许其网络扩展。支持 `/Applications`、`~/Applications` 及自定义路径。

---

## Windows 源码构建与卸载

### 环境要求

- Windows 10 / Windows 11（64 位）
- **无需安装任何额外 SDK / 运行时**（直接调用系统内置 `.NET Framework 4.x csc.exe` 编译原生 WPF 独立 `.exe`）

### 一键构建与安装

方式一（推荐，自动绕过 PowerShell 执行策略限制）：直接**双击 `install.cmd`**，或在命令行运行：

```cmd
install.cmd
```

方式二（PowerShell）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

脚本会自动生成多分辨率 `AppIcon.ico`、编译原生 x64 WPF 二进制、优雅关闭正在运行的旧实例（即便处于管理员提权态）、安装到 `%LOCALAPPDATA%\Programs\ProxyLauncher\ProxyLauncher.exe`、创建开始菜单快捷方式、注册系统「已安装的应用」卸载入口，并自动启动新版本。

常用参数：

```powershell
.\build.ps1 -NoInstall      # 仅编译到 build\ProxyLauncher.exe 不安装
.\build.ps1 -NoLaunch       # 安装但不自动启动
```

### 卸载（Windows）

支持以下任一方式，均会优雅退出进程、清理开始菜单快捷方式、注册表与管理员开机计划任务，并询问是否保留配置：

1. Windows **「设置 → 应用 → 已安装的应用」** 中找到 **ProxyLauncher** 点击卸载；
2. 打开 ProxyLauncher **设置页** → 点击底部 **「卸载...」**；
3. 双击仓库中的 `uninstall.cmd`（或命令行运行 `powershell -ExecutionPolicy Bypass -File .\uninstall.ps1 [-Quiet] [-PurgeConfig]`）。

### 配置文件（Windows）

- 持久化配置：`%APPDATA%\ProxyLauncher\config.json`
- 动态生成的引擎配置：`%APPDATA%\ProxyLauncher\active.pbprofile`
- 连接日志（自动滚动，上限 512 KB）：`%APPDATA%\ProxyLauncher\proxybridge.log`

---

## macOS 源码构建与卸载

### 环境要求

- macOS 13.0+（Apple Silicon / Intel）
- Xcode Command Line Tools（如未安装，运行 `xcode-select --install`）

### 一键构建与安装

```bash
chmod +x build.sh uninstall.sh
./build.sh
```

脚本会自动检查构建环境、编译原生 Swift/SwiftUI 二进制、生成 `AppIcon.icns`、执行 ad-hoc 签名、优雅退出旧实例、安装到 `/Applications/ProxyLauncher.app`（若无 `/Applications` 写权限则自动回退 `~/Applications/ProxyLauncher.app`）并自动启动新版本。

常用参数：

```bash
./build.sh --no-install             # 仅编译到 build/ProxyLauncher.app
./build.sh --no-launch              # 安装但不自动启动
./build.sh --universal --dmg        # 编译通用二进制并生成拖拽安装 .dmg
```

### 卸载（macOS）

```bash
./uninstall.sh                  # 交互式卸载（清理 .app 与 LaunchAgents 自启项，询问是否删配置）
./uninstall.sh -y --purge-config # 静默彻底卸载并删除所有配置与日志
```

### 配置文件（macOS）

- 持久化配置路径：`~/Library/Application Support/ProxyLauncher/config.json`
- 连接日志（自动滚动，上限 512 KB）：`~/Library/Application Support/ProxyLauncher/proxybridge.log`

---

## 项目结构

```text
ProxyLauncher/
├── .github/workflows/release.yml  # 双端自动构建与 GitHub Releases 发布
├── Sources/                       # macOS 原生 Swift / SwiftUI 源码
├── build.sh                       # macOS 一键构建、安装与 DMG 打包脚本
├── uninstall.sh                   # macOS 一键卸载脚本
├── Windows/                       # Windows 原生 C# / WPF 源码（零第三方依赖）
├── build.ps1                      # Windows 一键构建与安装脚本
├── install.cmd                    # Windows 双击安装入口（免执行策略配置）
├── uninstall.ps1 / uninstall.cmd  # Windows 一键卸载脚本
```
