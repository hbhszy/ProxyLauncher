#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")" && pwd)"
APP_NAME="ProxyLauncher"
BUNDLE_ID="com.proxylauncher.app"
VERSION="1.0.0"

BUILD_DIR="${ROOT_DIR}/build"
APP_BUNDLE="${BUILD_DIR}/${APP_NAME}.app"
INSTALL_PATH="/Applications/${APP_NAME}.app"

echo "==> 清理构建目录..."
rm -rf "${BUILD_DIR}"
mkdir -p "${APP_BUNDLE}/Contents/MacOS" "${APP_BUNDLE}/Contents/Resources"

echo "==> 编译 Swift 源码..."
ARCH="$(uname -m)"
swiftc \
  -O \
  -target "${ARCH}-apple-macosx13.0" \
  -framework AppKit \
  -framework SwiftUI \
  -framework Combine \
  -framework SystemConfiguration \
  -framework UniformTypeIdentifiers \
  -framework UserNotifications \
  "${ROOT_DIR}/Sources/Models.swift" \
  "${ROOT_DIR}/Sources/Services.swift" \
  "${ROOT_DIR}/Sources/ProxyBridgeController.swift" \
  "${ROOT_DIR}/Sources/AppViewModel.swift" \
  "${ROOT_DIR}/Sources/Views.swift" \
  "${ROOT_DIR}/Sources/main.swift" \
  -o "${APP_BUNDLE}/Contents/MacOS/${APP_NAME}"

echo "==> 生成应用图标 (AppIcon.icns)..."
ICONSET_DIR="${BUILD_DIR}/AppIcon.iconset"
mkdir -p "${ICONSET_DIR}"

swift - "${ICONSET_DIR}" <<'SWIFT'
import AppKit

let outDir = CommandLine.arguments[1]
let sizes: [(String, CGFloat)] = [
    ("icon_16x16.png", 16),
    ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32),
    ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128),
    ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256),
    ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512),
    ("icon_512x512@2x.png", 1024),
]

for (filename, size) in sizes {
    let rep = NSBitmapImageRep(
        bitmapDataPlanes: nil,
        pixelsWide: Int(size),
        pixelsHigh: Int(size),
        bitsPerSample: 8,
        samplesPerPixel: 4,
        hasAlpha: true,
        isPlanar: false,
        colorSpaceName: .deviceRGB,
        bytesPerRow: 0,
        bitsPerPixel: 0
    )!
    rep.size = NSSize(width: size, height: size)

    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)

    let rect = NSRect(x: 0, y: 0, width: size, height: size)
    let inset = size * 0.08
    let cardRect = rect.insetBy(dx: inset, dy: inset)
    let radius = size * 0.22

    let path = NSBezierPath(roundedRect: cardRect, xRadius: radius, yRadius: radius)
    let gradient = NSGradient(
        starting: NSColor(calibratedRed: 0.10, green: 0.52, blue: 0.96, alpha: 1.0),
        ending: NSColor(calibratedRed: 0.16, green: 0.27, blue: 0.78, alpha: 1.0)
    )!
    gradient.draw(in: path, angle: -55)

    // 细微高光描边
    NSColor.white.withAlphaComponent(0.22).setStroke()
    path.lineWidth = max(1, size * 0.015)
    path.stroke()

    // 居中绘制 SF Symbol (network)
    let symConfig = NSImage.SymbolConfiguration(pointSize: size * 0.44, weight: .semibold)
    if let sym = NSImage(systemSymbolName: "network", accessibilityDescription: nil)?
        .withSymbolConfiguration(symConfig) {
        let tinted = NSImage(size: sym.size)
        tinted.lockFocus()
        NSColor.white.set()
        let symBounds = NSRect(origin: .zero, size: sym.size)
        sym.draw(in: symBounds)
        symBounds.fill(using: .sourceAtop)
        tinted.unlockFocus()

        let drawRect = NSRect(
            x: (size - sym.size.width) / 2,
            y: (size - sym.size.height) / 2,
            width: sym.size.width,
            height: sym.size.height
        )
        tinted.draw(in: drawRect)
    }

    NSGraphicsContext.restoreGraphicsState()

    let pngData = rep.representation(using: .png, properties: [:])!
    try! pngData.write(to: URL(fileURLWithPath: "\(outDir)/\(filename)"))
}
SWIFT

iconutil -c icns "${ICONSET_DIR}" -o "${APP_BUNDLE}/Contents/Resources/AppIcon.icns"

echo "==> 写入 Info.plist..."
cat > "${APP_BUNDLE}/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key>
    <string>zh_CN</string>
    <key>CFBundleExecutable</key>
    <string>${APP_NAME}</string>
    <key>CFBundleIconFile</key>
    <string>AppIcon</string>
    <key>CFBundleIdentifier</key>
    <string>${BUNDLE_ID}</string>
    <key>CFBundleInfoDictionaryVersion</key>
    <string>6.0</string>
    <key>CFBundleName</key>
    <string>${APP_NAME}</string>
    <key>CFBundleDisplayName</key>
    <string>${APP_NAME}</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>${VERSION}</string>
    <key>CFBundleVersion</key>
    <string>1</string>
    <key>LSMinimumSystemVersion</key>
    <string>13.0</string>
    <key>LSUIElement</key>
    <true/>
    <key>NSHighResolutionCapable</key>
    <true/>
    <key>NSUserNotificationAlertStyle</key>
    <string>banner</string>
</dict>
</plist>
EOF

echo "==> Ad-hoc 签名..."
codesign --force --deep --sign - "${APP_BUNDLE}"

if [[ "${1:-}" != "--no-install" ]]; then
  echo "==> 安装到 ${INSTALL_PATH}..."
  # 先退出旧实例（LSUIElement 应用需用 pkill 彻底退出）
  pkill -x "${APP_NAME}" >/dev/null 2>&1 || true
  sleep 0.5
  rm -rf "${INSTALL_PATH}"
  cp -R "${APP_BUNDLE}" "${INSTALL_PATH}"
  echo "✅ 已构建并安装到：${INSTALL_PATH}"
else
  echo "✅ 已构建到：${APP_BUNDLE}"
fi
