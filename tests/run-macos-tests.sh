#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
OUT_DIR="${ROOT_DIR}/build/tests"
OUT_BIN="${OUT_DIR}/MacOSTests"

if ! command -v swiftc >/dev/null 2>&1; then
  echo "❌ 未找到 swiftc，请先安装 Xcode Command Line Tools" >&2
  exit 1
fi

mkdir -p "${OUT_DIR}"
ARCH="$(uname -m)"

swiftc \
  -target "${ARCH}-apple-macosx13.0" \
  -framework AppKit \
  -framework Foundation \
  -framework Security \
  -framework SystemConfiguration \
  "${ROOT_DIR}/Sources/Models.swift" \
  "${ROOT_DIR}/Sources/CompanionDiscovery.swift" \
  "${ROOT_DIR}/Sources/Services.swift" \
  "${ROOT_DIR}/Sources/ProxyBridgeController.swift" \
  "${ROOT_DIR}/tests/MacOSTests.swift" \
  -o "${OUT_BIN}"

trap 'rm -f "${OUT_BIN}"' EXIT
"${OUT_BIN}"
