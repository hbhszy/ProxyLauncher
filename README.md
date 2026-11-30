# ProxyLauncher

极简 macOS 菜单栏应用代理控制面板：免 Clash TUN，可视化管理哪些桌面软件走本机代理（默认适配 Clash Verge `127.0.0.1:7897`）。

底层通过 **ProxyBridge** 的官方签名 Network Extension 实现系统级按进程透明分流（支持无视系统代理与环境变量的原生应用，如 Gemini 桌面版），同时保留环境变量启动作为兜底模式。

## 特性

- **极简图标网格**：采用类 macOS 聚焦搜索 / 启动台的 4 列高清图标网格，只展示你主动加入管理的软件，弹窗高度自动贴合内容。
- **双状态无干扰融合**：
  - **运行状态**：正在运行的应用自带微弱圆角卡片底色 + 名称加粗；
  - **代理状态**：右下角小地球角标颜色区分（绿 = 运行且代理中，蓝 = 已配置代理未启动，灰 = 总引擎已暂停；图标灰暗无角标 = 该应用直连）。
- **直觉操作**：
  - **左键单击图标**：启动应用或切换至前台；
  - **右键单击图标**：开启/暂停代理、重启应用、退出应用、单应用规则配置、移出列表；
  - **顶部总开关**：一键启停 ProxyBridge 系统级分流（需要临时开启 Clash TUN 时先关闭此开关即可防冲突）。
- **零手写规则**：添加任意 `.app` 后自动生成匹配规则（`/Applications/xxx.app/*`、`CFBundleIdentifier`、主可执行文件名及常见 Helper），自动兜底放行 `127.0.0.1 / ::1` 与常见内网网段。
- **内置连接日志 & 备份**：设置页支持查看实时连接日志（默认仅看代理流量、绿色高亮）、切换 `SOCKS5 / HTTP`、`Enable DNS`、开机自启及导出 `.pbprofile`。

## 环境要求

- macOS 13.0+（Apple Silicon / Intel）
- Xcode Command Line Tools（`swiftc`）
- 推荐安装 [ProxyBridge](https://github.com/InterceptSuite/ProxyBridge)（macOS v4.1.3+）并启用其系统网络扩展

## 构建与安装

```bash
chmod +x build.sh
./build.sh
```

脚本会自动编译原生 Swift/SwiftUI 二进制、生成 `AppIcon.icns`、执行 ad-hoc 签名并安装到 `/Applications/ProxyLauncher.app`。

如需仅编译不安装到 `/Applications`：

```bash
./build.sh --no-install
```

## 配置文件

持久化配置路径：`~/Library/Application Support/ProxyLauncher/config.json`
