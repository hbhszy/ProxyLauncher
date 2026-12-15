#!/usr/bin/env bash
set -euo pipefail

APP_NAME="ProxyLauncher"
CONFIG_DIR="${HOME}/Library/Application Support/${APP_NAME}"
LAUNCH_AGENTS_DIR="${HOME}/Library/LaunchAgents"
LABELS=("com.proxylauncher.app" "com.proxylauncher.app")
APP_PATHS=("/Applications/${APP_NAME}.app" "${HOME}/Applications/${APP_NAME}.app")

AUTO_YES=false
PURGE_CONFIG=false

while [[ $# -gt 0 ]]; do
  case "$1" in
    -y|--yes)
      AUTO_YES=true
      shift
      ;;
    --purge-config)
      PURGE_CONFIG=true
      shift
      ;;
    -h|--help)
      cat <<'HELP'
用法: ./uninstall.sh [选项]

选项:
  -y, --yes         跳过确认提示直接卸载
  --purge-config    同时删除用户配置与连接日志 (~/Library/Application Support/ProxyLauncher)
  -h, --help        显示帮助
HELP
      exit 0
      ;;
    *)
      echo "❌ 未知参数：$1" >&2
      exit 1
      ;;
  esac
done

if [[ "${AUTO_YES}" != "true" ]]; then
  read -r -p "确定要卸载 ${APP_NAME} 并清理开机自启动项吗？[y/N] " confirm
  if [[ ! "${confirm}" =~ ^[Yy]([Ee][Ss])?$ ]]; then
    echo "已取消卸载。"
    exit 0
  fi

  if [[ "${PURGE_CONFIG}" != "true" && -d "${CONFIG_DIR}" ]]; then
    read -r -p "是否同时删除个人配置与连接日志 (${CONFIG_DIR})？[y/N] " purge_ans
    if [[ "${purge_ans}" =~ ^[Yy]([Ee][Ss])?$ ]]; then
      PURGE_CONFIG=true
    fi
  fi
fi

echo "==> 正在退出运行中的 ${APP_NAME}..."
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

echo "==> 清理开机自启动配置 (LaunchAgents)..."
for lbl in "${LABELS[@]}"; do
  plist="${LAUNCH_AGENTS_DIR}/${lbl}.plist"
  if [[ -f "${plist}" ]]; then
    launchctl bootout "gui/$(id -u)" "${plist}" >/dev/null 2>&1 || true
    rm -f "${plist}"
    echo "   已移除：${plist}"
  fi
done

echo "==> 移除应用程序包..."
for app_path in "${APP_PATHS[@]}"; do
  if [[ -e "${app_path}" ]]; then
    if rm -rf "${app_path}" 2>/dev/null; then
      echo "   已移除：${app_path}"
    else
      echo "⚠️  无权限直接删除 ${app_path}，尝试使用 sudo 移除..."
      sudo rm -rf "${app_path}"
      echo "   已移除：${app_path}"
    fi
  fi
done

if [[ "${PURGE_CONFIG}" == "true" && -d "${CONFIG_DIR}" ]]; then
  rm -rf "${CONFIG_DIR}"
  echo "   已删除配置目录：${CONFIG_DIR}"
fi

echo "✅ ${APP_NAME} 卸载完成。"
