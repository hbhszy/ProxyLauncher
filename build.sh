#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")" && pwd)"
APP_NAME="ProxyLauncher"
BUNDLE_ID="com.proxylauncher.app"
VERSION="1.2.1"

NO_INSTALL=false
NO_LAUNCH=false
UNIVERSAL=false
CREATE_DMG=false

while [[ $# -gt 0 ]]; do
  case "$1" in
    --no-install)
      NO_INSTALL=true
      shift
      ;;
    --no-launch)
      NO_LAUNCH=true
      shift
      ;;
    --universal)
      UNIVERSAL=true
      shift
      ;;
    --dmg)
      CREATE_DMG=true
      shift
      ;;
    --version)
      if [[ $# -lt 2 ]]; then
        echo "❌ --version 需要指定版本号，例如：--version 1.2.1" >&2
        exit 1
      fi
      VERSION="${2#v}"
      VERSION="${VERSION#V}"
      shift 2
      ;;
    -h|--help)
      cat <<'HELP'
用法: ./build.sh [选项]

选项:
  --no-install      仅构建到 build/ProxyLauncher.app，不安装到应用程序目录
  --no-launch       安装完成后不自动启动 ProxyLauncher
  --universal       编译 Apple Silicon + Intel 通用二进制（Universal Binary）
  --dmg             额外生成可拖拽安装的 .dmg 镜像
  --version <ver>   指定应用版本号（默认: 1.2.1）
  -h, --help        显示帮助
HELP
      exit 0
      ;;
    *)
      echo "❌ 未知参数：$1（使用 --help 查看帮助）" >&2
      exit 1
      ;;
  esac
done

echo "==> 检查构建环境..."
if ! command -v swiftc >/dev/null 2>&1; then
  echo "❌ 未找到 swiftc，请先安装 Xcode Command Line Tools：" >&2
  echo "   xcode-select --install" >&2
  exit 1
fi
for tool in swift iconutil codesign; do
  if ! command -v "${tool}" >/dev/null 2>&1; then
    echo "❌ 缺少必需系统工具：${tool}" >&2
    exit 1
  fi
done
if [[ "${UNIVERSAL}" == "true" ]] && ! command -v lipo >/dev/null 2>&1; then
  echo "❌ 构建通用二进制需要 lipo，请检查 Xcode Command Line Tools 安装。" >&2
  exit 1
fi
if [[ "${CREATE_DMG}" == "true" ]] && ! command -v hdiutil >/dev/null 2>&1; then
  echo "❌ 生成 .dmg 需要系统工具 hdiutil。" >&2
  exit 1
fi

BUILD_DIR="${ROOT_DIR}/build"
APP_BUNDLE="${BUILD_DIR}/${APP_NAME}.app"
BIN_PATH="${APP_BUNDLE}/Contents/MacOS/${APP_NAME}"

echo "==> 清理构建目录..."
rm -rf "${BUILD_DIR}"
mkdir -p "${APP_BUNDLE}/Contents/MacOS" "${APP_BUNDLE}/Contents/Resources"

SWIFT_SOURCES=(
  "${ROOT_DIR}/Sources/Models.swift"
  "${ROOT_DIR}/Sources/CompanionDiscovery.swift"
  "${ROOT_DIR}/Sources/Services.swift"
  "${ROOT_DIR}/Sources/ProxyBridgeController.swift"
  "${ROOT_DIR}/Sources/AppViewModel.swift"
  "${ROOT_DIR}/Sources/Views.swift"
  "${ROOT_DIR}/Sources/main.swift"
)

compile_arch() {
  local target_arch="$1"
  local out_path="$2"
  swiftc \
    -O \
    -target "${target_arch}-apple-macosx13.0" \
    -framework AppKit \
    -framework SwiftUI \
    -framework Combine \
    -framework Security \
    -framework SystemConfiguration \
    -framework UniformTypeIdentifiers \
    -framework UserNotifications \
    "${SWIFT_SOURCES[@]}" \
    -o "${out_path}"
}

if [[ "${UNIVERSAL}" == "true" ]]; then
  echo "==> 编译 Universal Binary (arm64 + x86_64)..."
  compile_arch "arm64" "${BUILD_DIR}/${APP_NAME}-arm64"
  compile_arch "x86_64" "${BUILD_DIR}/${APP_NAME}-x86_64"
  lipo -create "${BUILD_DIR}/${APP_NAME}-arm64" "${BUILD_DIR}/${APP_NAME}-x86_64" -output "${BIN_PATH}"
  rm -f "${BUILD_DIR}/${APP_NAME}-arm64" "${BUILD_DIR}/${APP_NAME}-x86_64"
  ARCH_TAG="universal"
else
  ARCH="$(uname -m)"
  echo "==> 编译 Swift 源码 (${ARCH})..."
  compile_arch "${ARCH}" "${BIN_PATH}"
  ARCH_TAG="${ARCH}"
fi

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

echo "==> 写入 Info.plist (v${VERSION})..."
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
    <string>${VERSION}</string>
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

if [[ "${CREATE_DMG}" == "true" ]]; then
  DMG_PATH="${BUILD_DIR}/${APP_NAME}-${VERSION}-macos-${ARCH_TAG}.dmg"
  DMG_STAGE="${BUILD_DIR}/dmg-stage"
  echo "==> 生成 DMG 安装镜像：${DMG_PATH}..."
  rm -rf "${DMG_STAGE}" "${DMG_PATH}"
  mkdir -p "${DMG_STAGE}"
  cp -R "${APP_BUNDLE}" "${DMG_STAGE}/"
  ln -s /Applications "${DMG_STAGE}/Applications"
  hdiutil create \
    -volname "${APP_NAME}" \
    -srcfolder "${DMG_STAGE}" \
    -ov \
    -format UDZO \
    "${DMG_PATH}" >/dev/null
  rm -rf "${DMG_STAGE}"
  echo "✅ 已生成 DMG：${DMG_PATH}"
fi

if [[ "${NO_INSTALL}" != "true" ]]; then
  if [[ -w "/Applications" ]]; then
    INSTALL_PATH="/Applications/${APP_NAME}.app"
  else
    mkdir -p "${HOME}/Applications"
    INSTALL_PATH="${HOME}/Applications/${APP_NAME}.app"
    echo "ℹ️  /Applications 无写权限，将自动安装到用户目录：${INSTALL_PATH}"
  fi

  echo "==> 优雅退出旧实例并安装到 ${INSTALL_PATH}..."
  if pgrep -x "${APP_NAME}" >/dev/null 2>&1; then
    pkill -TERM -x "${APP_NAME}" >/dev/null 2>&1 || true
    for _ in $(seq 1 40); do
      if ! pgrep -x "${APP_NAME}" >/dev/null 2>&1; then
        break
      fi
      sleep 0.1
    done
    if pgrep -x "${APP_NAME}" >/dev/null 2>&1; then
      pkill -KILL -x "${APP_NAME}" >/dev/null 2>&1 || true
      sleep 0.2
    fi
  fi

  rm -rf "${INSTALL_PATH}"
  cp -R "${APP_BUNDLE}" "${INSTALL_PATH}"
  echo "✅ 已构建并安装到：${INSTALL_PATH}"
  echo "   卸载方式：运行 ./uninstall.sh"

  if [[ "${NO_LAUNCH}" != "true" ]]; then
    echo "==> 启动 ${APP_NAME}..."
    open "${INSTALL_PATH}"
  fi
else
  echo "✅ 已构建到：${APP_BUNDLE}"
fi
