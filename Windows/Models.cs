using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ProxyLauncher
{
    public enum ChromiumFlagMode
    {
        Auto,
        ForceOn,
        ForceOff
    }

    public enum ProxyBridgeProtocol
    {
        Tcp,
        Udp,
        Both
    }

    public enum ProxyBridgeProxyType
    {
        Socks5,
        Http
    }

    public enum ProxyStatusKind
    {
        Checking,
        Online,
        Offline,
        Invalid
    }

    public enum ToastKind
    {
        Success,
        Warning,
        Error,
        Info
    }

    public enum ProxyBridgeEngineStateKind
    {
        NotInstalled,
        NeedAdmin,
        Stopped,
        Starting,
        Running,
        Error
    }

    public enum ActiveScreenKind
    {
        Apps,
        AddApps,
        Settings,
        Logs,
        AppDetail
    }

    public enum PendingAlertReasonKind
    {
        ProxyOffline,
        QuitTimedOut,
        QuitOnlyTimedOut
    }

    public enum UpdateStateKind
    {
        Idle,
        Checking,
        UpToDate,
        Available,
        Downloading,
        Verifying,
        Installing,
        Error
    }

    public enum ProxyBridgeUpdateStateKind
    {
        Idle,
        Checking,
        UpToDate,
        Available,
        MajorVersionNotice,
        Error
    }

    public static class EnumHelpers
    {
        public static string ToConfigString(ChromiumFlagMode mode)
        {
            switch (mode)
            {
                case ChromiumFlagMode.ForceOn: return "on";
                case ChromiumFlagMode.ForceOff: return "off";
                default: return "auto";
            }
        }

        public static ChromiumFlagMode ParseChromiumFlagMode(string raw)
        {
            if (string.Equals(raw, "on", StringComparison.OrdinalIgnoreCase)) return ChromiumFlagMode.ForceOn;
            if (string.Equals(raw, "off", StringComparison.OrdinalIgnoreCase)) return ChromiumFlagMode.ForceOff;
            return ChromiumFlagMode.Auto;
        }

        public static string DisplayName(ChromiumFlagMode mode)
        {
            switch (mode)
            {
                case ChromiumFlagMode.ForceOn: return "强制注入";
                case ChromiumFlagMode.ForceOff: return "不注入";
                default: return "自动识别";
            }
        }

        public static string ToConfigString(ProxyBridgeProtocol proto)
        {
            switch (proto)
            {
                case ProxyBridgeProtocol.Udp: return "UDP";
                case ProxyBridgeProtocol.Both: return "BOTH";
                default: return "TCP";
            }
        }

        public static ProxyBridgeProtocol ParseProtocol(string raw)
        {
            if (string.Equals(raw, "UDP", StringComparison.OrdinalIgnoreCase)) return ProxyBridgeProtocol.Udp;
            if (string.Equals(raw, "BOTH", StringComparison.OrdinalIgnoreCase)) return ProxyBridgeProtocol.Both;
            return ProxyBridgeProtocol.Tcp;
        }

        public static string DisplayName(ProxyBridgeProtocol proto)
        {
            switch (proto)
            {
                case ProxyBridgeProtocol.Both: return "TCP + UDP";
                case ProxyBridgeProtocol.Udp: return "仅 UDP";
                default: return "仅 TCP（推荐）";
            }
        }

        public static string ToConfigString(ProxyBridgeProxyType type)
        {
            return type == ProxyBridgeProxyType.Http ? "http" : "socks5";
        }

        public static ProxyBridgeProxyType ParseProxyType(string raw)
        {
            if (string.Equals(raw, "http", StringComparison.OrdinalIgnoreCase)) return ProxyBridgeProxyType.Http;
            return ProxyBridgeProxyType.Socks5;
        }
    }

    public sealed class PerAppConfig
    {
        public string CustomProxyURL { get; set; }
        public ChromiumFlagMode ChromiumFlagMode { get; set; }
        public string ExtraEnvText { get; set; }
        public string ExtraArgsText { get; set; }
        public ProxyBridgeProtocol PbProtocol { get; set; }
        public string PbExtraPatterns { get; set; }
        public List<string> PbAutoPatterns { get; set; }
        public List<string> PbIgnoredPatterns { get; set; }

        public PerAppConfig()
        {
            CustomProxyURL = "";
            ChromiumFlagMode = ChromiumFlagMode.Auto;
            ExtraEnvText = "";
            ExtraArgsText = "";
            PbProtocol = ProxyBridgeProtocol.Tcp;
            PbExtraPatterns = "";
            PbAutoPatterns = new List<string>();
            PbIgnoredPatterns = new List<string>();
        }

        public PerAppConfig Clone()
        {
            PerAppConfig copy = new PerAppConfig();
            copy.CustomProxyURL = CustomProxyURL ?? "";
            copy.ChromiumFlagMode = ChromiumFlagMode;
            copy.ExtraEnvText = ExtraEnvText ?? "";
            copy.ExtraArgsText = ExtraArgsText ?? "";
            copy.PbProtocol = PbProtocol;
            copy.PbExtraPatterns = PbExtraPatterns ?? "";
            copy.PbAutoPatterns = PbAutoPatterns != null ? new List<string>(PbAutoPatterns) : new List<string>();
            copy.PbIgnoredPatterns = PbIgnoredPatterns != null ? new List<string>(PbIgnoredPatterns) : new List<string>();
            return copy;
        }

        public bool IsCustomized
        {
            get
            {
                return !string.IsNullOrWhiteSpace(CustomProxyURL)
                    || ChromiumFlagMode != ChromiumFlagMode.Auto
                    || !string.IsNullOrWhiteSpace(ExtraEnvText)
                    || !string.IsNullOrWhiteSpace(ExtraArgsText)
                    || PbProtocol != ProxyBridgeProtocol.Tcp
                    || !string.IsNullOrWhiteSpace(PbExtraPatterns)
                    || (PbAutoPatterns != null && PbAutoPatterns.Count > 0)
                    || (PbIgnoredPatterns != null && PbIgnoredPatterns.Count > 0);
            }
        }
    }

    public sealed class AppUsageRecord
    {
        public int LaunchCount { get; set; }
        public double LastLaunchedAt { get; set; }

        public AppUsageRecord()
        {
            LaunchCount = 0;
            LastLaunchedAt = 0;
        }

        public AppUsageRecord Clone()
        {
            AppUsageRecord copy = new AppUsageRecord();
            copy.LaunchCount = LaunchCount;
            copy.LastLaunchedAt = LastLaunchedAt;
            return copy;
        }
    }

    public sealed class ProxyConfig
    {
        public string ProxyURL { get; set; }
        public string NoProxy { get; set; }
        public bool AutoChromiumFlags { get; set; }
        public bool InjectAgyGatewayProxy { get; set; }
        public bool WarnWhenProxyOffline { get; set; }
        public List<string> PinnedPaths { get; set; }
        public List<string> CustomAppPaths { get; set; }
        public Dictionary<string, PerAppConfig> PerAppConfigs { get; set; }
        public Dictionary<string, AppUsageRecord> UsageHistory { get; set; }

        // ProxyBridge 系统级分流配置
        public bool ProxyBridgeEnabled { get; set; }
        public ProxyBridgeProxyType ProxyBridgeProxyType { get; set; }
        public bool ProxyBridgeEnableDNS { get; set; }
        public bool AutoResumeAfterTun { get; set; }
        public List<string> ProxyBridgeAppPaths { get; set; }
        public bool ProxyBridgeInitialized { get; set; }
        public string ProxyBridgeCustomDir { get; set; }
        public bool AutoDiscoverCompanions { get; set; }

        // 极简白名单：只展示用户主动管理的应用
        public List<string> ManagedAppPaths { get; set; }
        public bool ManagedAppsInitialized { get; set; }

        // 自动更新配置
        public bool AutoCheckUpdates { get; set; }
        public string SkippedUpdateVersion { get; set; }
        public double LastUpdateCheckAt { get; set; }
        public double LastProxyBridgeUpdateCheckAt { get; set; }

        public ProxyConfig()
        {
            ProxyURL = "http://127.0.0.1:7897";
            NoProxy = "localhost,127.0.0.1,::1,*.local";
            AutoChromiumFlags = true;
            InjectAgyGatewayProxy = true;
            WarnWhenProxyOffline = true;
            PinnedPaths = new List<string>();
            CustomAppPaths = new List<string>();
            PerAppConfigs = new Dictionary<string, PerAppConfig>(StringComparer.OrdinalIgnoreCase);
            UsageHistory = new Dictionary<string, AppUsageRecord>(StringComparer.OrdinalIgnoreCase);

            ProxyBridgeEnabled = true;
            ProxyBridgeProxyType = ProxyBridgeProxyType.Socks5;
            ProxyBridgeEnableDNS = true;
            AutoResumeAfterTun = true;
            ProxyBridgeAppPaths = new List<string>();
            ProxyBridgeInitialized = false;
            ProxyBridgeCustomDir = "";
            AutoDiscoverCompanions = true;

            ManagedAppPaths = new List<string>();
            ManagedAppsInitialized = false;

            AutoCheckUpdates = true;
            SkippedUpdateVersion = "";
            LastUpdateCheckAt = 0;
            LastProxyBridgeUpdateCheckAt = 0;
        }

        public ProxyConfig Clone()
        {
            ProxyConfig copy = new ProxyConfig();
            copy.ProxyURL = ProxyURL ?? "";
            copy.NoProxy = NoProxy ?? "";
            copy.AutoChromiumFlags = AutoChromiumFlags;
            copy.InjectAgyGatewayProxy = InjectAgyGatewayProxy;
            copy.WarnWhenProxyOffline = WarnWhenProxyOffline;
            copy.PinnedPaths = PinnedPaths != null ? new List<string>(PinnedPaths) : new List<string>();
            copy.CustomAppPaths = CustomAppPaths != null ? new List<string>(CustomAppPaths) : new List<string>();
            if (PerAppConfigs != null)
            {
                foreach (KeyValuePair<string, PerAppConfig> kv in PerAppConfigs)
                {
                    copy.PerAppConfigs[kv.Key] = kv.Value != null ? kv.Value.Clone() : new PerAppConfig();
                }
            }
            if (UsageHistory != null)
            {
                foreach (KeyValuePair<string, AppUsageRecord> kv in UsageHistory)
                {
                    copy.UsageHistory[kv.Key] = kv.Value != null ? kv.Value.Clone() : new AppUsageRecord();
                }
            }

            copy.ProxyBridgeEnabled = ProxyBridgeEnabled;
            copy.ProxyBridgeProxyType = ProxyBridgeProxyType;
            copy.ProxyBridgeEnableDNS = ProxyBridgeEnableDNS;
            copy.AutoResumeAfterTun = AutoResumeAfterTun;
            copy.ProxyBridgeAppPaths = ProxyBridgeAppPaths != null ? new List<string>(ProxyBridgeAppPaths) : new List<string>();
            copy.ProxyBridgeInitialized = ProxyBridgeInitialized;
            copy.ProxyBridgeCustomDir = ProxyBridgeCustomDir ?? "";
            copy.AutoDiscoverCompanions = AutoDiscoverCompanions;

            copy.ManagedAppPaths = ManagedAppPaths != null ? new List<string>(ManagedAppPaths) : new List<string>();
            copy.ManagedAppsInitialized = ManagedAppsInitialized;

            copy.AutoCheckUpdates = AutoCheckUpdates;
            copy.SkippedUpdateVersion = SkippedUpdateVersion ?? "";
            copy.LastUpdateCheckAt = LastUpdateCheckAt;
            copy.LastProxyBridgeUpdateCheckAt = LastProxyBridgeUpdateCheckAt;
            return copy;
        }
    }

    public sealed class AppEntry
    {
        public string Id { get; set; } // standardized full path
        public string Path { get; set; }
        public string Name { get; set; }
        public string ExecutableName { get; set; }
        public string ShortcutPath { get; set; }
        public string IconSourcePath { get; set; }
        public string IconSourcePathLight { get; set; }
        public string Aumid { get; set; }
        public string PackageName { get; set; }
        public bool IsChromiumBased { get; set; }
        public bool IsAntigravity { get; set; }
        public bool IsCustomAdded { get; set; }
        public bool IsPinned { get; set; }
        public bool IsRunning { get; set; }
        public bool IsProxiedByUs { get; set; }
        public bool IsProxyBridgeSelected { get; set; }

        public string GetIconSourcePath(bool isDarkTheme)
        {
            if (!isDarkTheme && !string.IsNullOrEmpty(IconSourcePathLight))
            {
                return IconSourcePathLight;
            }
            return IconSourcePath;
        }

        public AppEntry Clone()
        {
            AppEntry copy = new AppEntry();
            copy.Id = Id;
            copy.Path = Path;
            copy.Name = Name;
            copy.ExecutableName = ExecutableName;
            copy.ShortcutPath = ShortcutPath;
            copy.IconSourcePath = IconSourcePath;
            copy.IconSourcePathLight = IconSourcePathLight;
            copy.Aumid = Aumid;
            copy.PackageName = PackageName;
            copy.IsChromiumBased = IsChromiumBased;
            copy.IsAntigravity = IsAntigravity;
            copy.IsCustomAdded = IsCustomAdded;
            copy.IsPinned = IsPinned;
            copy.IsRunning = IsRunning;
            copy.IsProxiedByUs = IsProxiedByUs;
            copy.IsProxyBridgeSelected = IsProxyBridgeSelected;
            return copy;
        }
    }

    public sealed class ProxyStatus
    {
        public ProxyStatusKind Kind { get; private set; }
        public string Host { get; private set; }
        public int Port { get; private set; }
        public string ErrorMessage { get; private set; }

        private ProxyStatus(ProxyStatusKind kind, string host, int port, string errorMessage)
        {
            Kind = kind;
            Host = host ?? "";
            Port = port;
            ErrorMessage = errorMessage ?? "";
        }

        public static ProxyStatus Checking() { return new ProxyStatus(ProxyStatusKind.Checking, "", 0, ""); }
        public static ProxyStatus Online(string host, int port) { return new ProxyStatus(ProxyStatusKind.Online, host, port, ""); }
        public static ProxyStatus Offline(string host, int port) { return new ProxyStatus(ProxyStatusKind.Offline, host, port, ""); }
        public static ProxyStatus Invalid(string message) { return new ProxyStatus(ProxyStatusKind.Invalid, "", 0, message); }

        public bool IsOnline { get { return Kind == ProxyStatusKind.Online; } }

        public string Label
        {
            get
            {
                switch (Kind)
                {
                    case ProxyStatusKind.Checking:
                        return "检测中...";
                    case ProxyStatusKind.Online:
                        return string.Format("代理在线 {0}:{1}", Host, Port);
                    case ProxyStatusKind.Offline:
                        return string.Format("代理未连接 {0}:{1}", Host, Port);
                    default:
                        return string.IsNullOrEmpty(ErrorMessage) ? "代理地址格式无效" : ErrorMessage;
                }
            }
        }
    }

    public sealed class ToastMessage
    {
        public Guid Id { get; private set; }
        public ToastKind Kind { get; private set; }
        public string Text { get; private set; }

        public ToastMessage(ToastKind kind, string text)
        {
            Id = Guid.NewGuid();
            Kind = kind;
            Text = text ?? "";
        }
    }

    public sealed class ProxyBridgeEngineState
    {
        public ProxyBridgeEngineStateKind Kind { get; private set; }
        public int AppCount { get; private set; }
        public string ErrorMessage { get; private set; }

        private ProxyBridgeEngineState(ProxyBridgeEngineStateKind kind, int appCount, string errorMessage)
        {
            Kind = kind;
            AppCount = appCount;
            ErrorMessage = errorMessage ?? "";
        }

        public static ProxyBridgeEngineState NotInstalled() { return new ProxyBridgeEngineState(ProxyBridgeEngineStateKind.NotInstalled, 0, ""); }
        public static ProxyBridgeEngineState NeedAdmin() { return new ProxyBridgeEngineState(ProxyBridgeEngineStateKind.NeedAdmin, 0, ""); }
        public static ProxyBridgeEngineState Stopped() { return new ProxyBridgeEngineState(ProxyBridgeEngineStateKind.Stopped, 0, ""); }
        public static ProxyBridgeEngineState Starting() { return new ProxyBridgeEngineState(ProxyBridgeEngineStateKind.Starting, 0, ""); }
        public static ProxyBridgeEngineState Running(int appCount) { return new ProxyBridgeEngineState(ProxyBridgeEngineStateKind.Running, appCount, ""); }
        public static ProxyBridgeEngineState Error(string msg) { return new ProxyBridgeEngineState(ProxyBridgeEngineStateKind.Error, 0, msg); }

        public bool IsActive
        {
            get { return Kind == ProxyBridgeEngineStateKind.Starting || Kind == ProxyBridgeEngineStateKind.Running; }
        }

        public string ShortLabel
        {
            get
            {
                switch (Kind)
                {
                    case ProxyBridgeEngineStateKind.NotInstalled: return "未安装 ProxyBridge";
                    case ProxyBridgeEngineStateKind.NeedAdmin: return "需要管理员权限";
                    case ProxyBridgeEngineStateKind.Stopped: return "分流引擎已关闭";
                    case ProxyBridgeEngineStateKind.Starting: return "正在应用分流规则...";
                    case ProxyBridgeEngineStateKind.Running:
                        return AppCount == 0
                            ? "分流引擎运行中（未勾选应用）"
                            : string.Format("系统级分流运行中 · {0} 个应用", AppCount);
                    default:
                        return string.Format("分流异常：{0}", ErrorMessage);
                }
            }
        }
    }

    public sealed class ProxyBridgeLogLine
    {
        public Guid Id { get; private set; }
        public string Timestamp { get; private set; }
        public string Text { get; private set; }
        public bool IsError { get; private set; }

        public ProxyBridgeLogLine(string timestamp, string text, bool isError)
        {
            Id = Guid.NewGuid();
            Timestamp = timestamp ?? "";
            Text = text ?? "";
            IsError = isError;
        }
    }

    public sealed class ActiveScreen
    {
        public ActiveScreenKind Kind { get; private set; }
        public string AppPath { get; private set; }

        private ActiveScreen(ActiveScreenKind kind, string appPath)
        {
            Kind = kind;
            AppPath = appPath ?? "";
        }

        public static ActiveScreen Apps() { return new ActiveScreen(ActiveScreenKind.Apps, ""); }
        public static ActiveScreen AddApps() { return new ActiveScreen(ActiveScreenKind.AddApps, ""); }
        public static ActiveScreen Settings() { return new ActiveScreen(ActiveScreenKind.Settings, ""); }
        public static ActiveScreen Logs() { return new ActiveScreen(ActiveScreenKind.Logs, ""); }
        public static ActiveScreen AppDetail(string path) { return new ActiveScreen(ActiveScreenKind.AppDetail, path); }
    }

    public sealed class PendingActionAlert
    {
        public Guid Id { get; private set; }
        public PendingAlertReasonKind Reason { get; private set; }
        public AppEntry Entry { get; private set; }
        public bool RestartIfRunning { get; private set; }
        public bool UseProxy { get; private set; }

        private PendingActionAlert(PendingAlertReasonKind reason, AppEntry entry, bool restartIfRunning, bool useProxy)
        {
            Id = Guid.NewGuid();
            Reason = reason;
            Entry = entry;
            RestartIfRunning = restartIfRunning;
            UseProxy = useProxy;
        }

        public static PendingActionAlert ProxyOffline(AppEntry entry, bool restartIfRunning)
        {
            return new PendingActionAlert(PendingAlertReasonKind.ProxyOffline, entry, restartIfRunning, true);
        }

        public static PendingActionAlert QuitTimedOut(AppEntry entry, bool useProxy)
        {
            return new PendingActionAlert(PendingAlertReasonKind.QuitTimedOut, entry, true, useProxy);
        }

        public static PendingActionAlert QuitOnlyTimedOut(AppEntry entry)
        {
            return new PendingActionAlert(PendingAlertReasonKind.QuitOnlyTimedOut, entry, false, false);
        }
    }

    public sealed class UpdateReleaseInfo
    {
        public string Version { get; set; }
        public string TagName { get; set; }
        public string HtmlUrl { get; set; }
        public string AssetName { get; set; }
        public string AssetDownloadUrl { get; set; }
        public long AssetSize { get; set; }
        public string ChecksumsDownloadUrl { get; set; }
    }

    public sealed class UpdateState
    {
        public UpdateStateKind Kind { get; private set; }
        public UpdateReleaseInfo Release { get; private set; }
        public double Progress { get; private set; }
        public long DownloadedBytes { get; private set; }
        public long TotalBytes { get; private set; }
        public string Message { get; private set; }

        private UpdateState(
            UpdateStateKind kind,
            UpdateReleaseInfo release,
            double progress,
            long downloadedBytes,
            long totalBytes,
            string message)
        {
            Kind = kind;
            Release = release;
            Progress = progress;
            DownloadedBytes = downloadedBytes;
            TotalBytes = totalBytes;
            Message = message ?? "";
        }

        public static UpdateState Idle()
        {
            return new UpdateState(UpdateStateKind.Idle, null, 0, 0, 0, "");
        }

        public static UpdateState Checking(UpdateReleaseInfo prevRelease)
        {
            return new UpdateState(UpdateStateKind.Checking, prevRelease, 0, 0, 0, "正在检查更新...");
        }

        public static UpdateState UpToDate()
        {
            return new UpdateState(UpdateStateKind.UpToDate, null, 0, 0, 0, "已是最新版本");
        }

        public static UpdateState Available(UpdateReleaseInfo release)
        {
            return new UpdateState(UpdateStateKind.Available, release, 0, 0, 0, "");
        }

        public static UpdateState Downloading(UpdateReleaseInfo release, double progress, long downloaded, long total)
        {
            return new UpdateState(UpdateStateKind.Downloading, release, progress, downloaded, total, "正在下载更新...");
        }

        public static UpdateState Verifying(UpdateReleaseInfo release)
        {
            return new UpdateState(UpdateStateKind.Verifying, release, 1.0, 0, 0, "正在校验 SHA-256...");
        }

        public static UpdateState Installing(UpdateReleaseInfo release)
        {
            return new UpdateState(UpdateStateKind.Installing, release, 1.0, 0, 0, "正在安装并重启...");
        }

        public static UpdateState Error(string message, UpdateReleaseInfo prevRelease)
        {
            return new UpdateState(UpdateStateKind.Error, prevRelease, 0, 0, 0, message ?? "更新失败");
        }

        public bool IsBusy
        {
            get
            {
                return Kind == UpdateStateKind.Checking
                    || Kind == UpdateStateKind.Downloading
                    || Kind == UpdateStateKind.Verifying
                    || Kind == UpdateStateKind.Installing;
            }
        }
    }

    public sealed class ProxyBridgeReleaseInfo
    {
        public string Version { get; set; }
        public string TagName { get; set; }
        public string HtmlUrl { get; set; }
        public string ReleaseDate { get; set; }
        public string Note { get; set; }
    }

    public sealed class ProxyBridgeUpdateState
    {
        public ProxyBridgeUpdateStateKind Kind { get; private set; }
        public ProxyBridgeReleaseInfo Release { get; private set; }
        public string Message { get; private set; }

        private ProxyBridgeUpdateState(
            ProxyBridgeUpdateStateKind kind,
            ProxyBridgeReleaseInfo release,
            string message)
        {
            Kind = kind;
            Release = release;
            Message = message ?? "";
        }

        public static ProxyBridgeUpdateState Idle()
        {
            return new ProxyBridgeUpdateState(ProxyBridgeUpdateStateKind.Idle, null, "");
        }

        public static ProxyBridgeUpdateState Checking(ProxyBridgeReleaseInfo prevRelease)
        {
            return new ProxyBridgeUpdateState(ProxyBridgeUpdateStateKind.Checking, prevRelease, "正在检查 ProxyBridge 最新版本...");
        }

        public static ProxyBridgeUpdateState UpToDate()
        {
            return new ProxyBridgeUpdateState(ProxyBridgeUpdateStateKind.UpToDate, null, "当前已是最新版本");
        }

        public static ProxyBridgeUpdateState Available(ProxyBridgeReleaseInfo release)
        {
            return new ProxyBridgeUpdateState(ProxyBridgeUpdateStateKind.Available, release, "");
        }

        public static ProxyBridgeUpdateState MajorVersionNotice(ProxyBridgeReleaseInfo release)
        {
            return new ProxyBridgeUpdateState(ProxyBridgeUpdateStateKind.MajorVersionNotice, release, "");
        }

        public static ProxyBridgeUpdateState Error(string message, ProxyBridgeReleaseInfo prevRelease)
        {
            return new ProxyBridgeUpdateState(ProxyBridgeUpdateStateKind.Error, prevRelease, message ?? "检查更新失败");
        }

        public bool IsBusy
        {
            get { return Kind == ProxyBridgeUpdateStateKind.Checking; }
        }
    }

    public static class JsonWriter
    {
        public static string SerializePretty(object value)
        {
            StringBuilder sb = new StringBuilder(1024);
            WriteValue(sb, value, 0);
            sb.Append("\n");
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value, int indent)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }
            if (value is int || value is long || value is uint || value is ulong || value is short || value is byte)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            if (value is double || value is float || value is decimal)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            string s = value as string;
            if (s != null)
            {
                WriteString(sb, s);
                return;
            }

            IDictionary dict = value as IDictionary;
            if (dict != null)
            {
                WriteObject(sb, dict, indent);
                return;
            }

            IEnumerable list = value as IEnumerable;
            if (list != null)
            {
                WriteArray(sb, list, indent);
                return;
            }

            WriteString(sb, value.ToString());
        }

        private static void WriteObject(StringBuilder sb, IDictionary dict, int indent)
        {
            List<string> keys = new List<string>();
            foreach (object k in dict.Keys)
            {
                if (k != null) keys.Add(k.ToString());
            }
            if (keys.Count == 0)
            {
                sb.Append("{}");
                return;
            }

            sb.Append("{\n");
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                AppendIndent(sb, indent + 2);
                WriteString(sb, key);
                sb.Append(": ");
                WriteValue(sb, dict[key], indent + 2);
                if (i < keys.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            AppendIndent(sb, indent);
            sb.Append("}");
        }

        private static void WriteArray(StringBuilder sb, IEnumerable list, int indent)
        {
            List<object> items = new List<object>();
            foreach (object item in list) items.Add(item);

            if (items.Count == 0)
            {
                sb.Append("[]");
                return;
            }

            sb.Append("[\n");
            for (int i = 0; i < items.Count; i++)
            {
                AppendIndent(sb, indent + 2);
                WriteValue(sb, items[i], indent + 2);
                if (i < items.Count - 1) sb.Append(",");
                sb.Append("\n");
            }
            AppendIndent(sb, indent);
            sb.Append("]");
        }

        private static void AppendIndent(StringBuilder sb, int count)
        {
            for (int i = 0; i < count; i++) sb.Append(' ');
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }
    }

    public sealed class ConfigStore
    {
        private const long MaxErrorLogBytes = 128 * 1024;
        private readonly string _configDir;
        private readonly string _configFile;
        private readonly string _errorLogFile;

        public string LastError { get; private set; }

        public ConfigStore()
            : this(ResolveDefaultConfigDir())
        {
        }

        public ConfigStore(string configDir)
        {
            _configDir = string.IsNullOrWhiteSpace(configDir) ? ResolveDefaultConfigDir() : configDir;
            _configFile = Path.Combine(_configDir, "config.json");
            _errorLogFile = Path.Combine(_configDir, "error.log");
            LastError = "";
        }

        private static string ResolveDefaultConfigDir()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(appData))
            {
                appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Roaming");
            }
            return Path.Combine(appData, "ProxyLauncher");
        }

        public string ConfigDir { get { return _configDir; } }
        public string ConfigPath { get { return _configFile; } }
        public string ErrorLogPath { get { return _errorLogFile; } }

        public ProxyConfig Load()
        {
            if (!File.Exists(_configFile))
            {
                ProxyConfig cfg = new ProxyConfig();
                Save(cfg);
                return cfg;
            }

            try
            {
                string json = File.ReadAllText(_configFile, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 8 * 1024 * 1024;
                Dictionary<string, object> root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return new ProxyConfig();
                LastError = "";
                return ParseConfig(root);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                LogStoreError("Load", ex);
                return new ProxyConfig();
            }
        }

        public bool Save(ProxyConfig config)
        {
            string tempFile = _configFile + ".tmp";
            try
            {
                if (!Directory.Exists(_configDir))
                {
                    Directory.CreateDirectory(_configDir);
                }

                Dictionary<string, object> root = SerializeConfig(config);
                string json = JsonWriter.SerializePretty(root);
                File.WriteAllText(tempFile, json, new UTF8Encoding(false));
                if (File.Exists(_configFile))
                {
                    File.Replace(tempFile, _configFile, null);
                }
                else
                {
                    File.Move(tempFile, _configFile);
                }
                LastError = "";
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                LogStoreError("Save", ex);
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                return false;
            }
        }

        private void LogStoreError(string op, Exception ex)
        {
            string msg = string.Format(
                CultureInfo.InvariantCulture,
                "[{0:yyyy-MM-dd HH:mm:ss}] ConfigStore.{1} failed ({2}): {3}{4}",
                DateTime.Now,
                op,
                _configFile,
                ex != null ? ex.Message : "unknown error",
                Environment.NewLine);
            try { System.Diagnostics.Trace.WriteLine(msg.TrimEnd()); } catch { }
            try
            {
                if (!Directory.Exists(_configDir))
                {
                    Directory.CreateDirectory(_configDir);
                }
                if (File.Exists(_errorLogFile) && new FileInfo(_errorLogFile).Length > MaxErrorLogBytes)
                {
                    File.WriteAllText(_errorLogFile, msg, new UTF8Encoding(false));
                }
                else
                {
                    File.AppendAllText(_errorLogFile, msg, new UTF8Encoding(false));
                }
            }
            catch { }
        }

        private static Dictionary<string, object> SerializeConfig(ProxyConfig cfg)
        {
            SortedDictionary<string, object> perAppMap = new SortedDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, PerAppConfig> kv in cfg.PerAppConfigs)
            {
                Dictionary<string, object> item = new Dictionary<string, object>();
                item["customProxyURL"] = kv.Value.CustomProxyURL ?? "";
                item["chromiumFlagMode"] = EnumHelpers.ToConfigString(kv.Value.ChromiumFlagMode);
                item["extraEnvText"] = kv.Value.ExtraEnvText ?? "";
                item["extraArgsText"] = kv.Value.ExtraArgsText ?? "";
                item["pbProtocol"] = EnumHelpers.ToConfigString(kv.Value.PbProtocol);
                item["pbExtraPatterns"] = kv.Value.PbExtraPatterns ?? "";
                item["pbAutoPatterns"] = kv.Value.PbAutoPatterns ?? new List<string>();
                item["pbIgnoredPatterns"] = kv.Value.PbIgnoredPatterns ?? new List<string>();
                perAppMap[kv.Key] = item;
            }

            SortedDictionary<string, object> usageMap = new SortedDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, AppUsageRecord> kv in cfg.UsageHistory)
            {
                Dictionary<string, object> rec = new Dictionary<string, object>();
                rec["launchCount"] = kv.Value.LaunchCount;
                rec["lastLaunchedAt"] = kv.Value.LastLaunchedAt;
                usageMap[kv.Key] = rec;
            }

            Dictionary<string, object> root = new Dictionary<string, object>();
            root["autoCheckUpdates"] = cfg.AutoCheckUpdates;
            root["autoChromiumFlags"] = cfg.AutoChromiumFlags;
            root["autoDiscoverCompanions"] = cfg.AutoDiscoverCompanions;
            root["customAppPaths"] = cfg.CustomAppPaths;
            root["injectAgyGatewayProxy"] = cfg.InjectAgyGatewayProxy;
            root["autoResumeAfterTun"] = cfg.AutoResumeAfterTun;
            root["lastProxyBridgeUpdateCheckAt"] = cfg.LastProxyBridgeUpdateCheckAt;
            root["lastUpdateCheckAt"] = cfg.LastUpdateCheckAt;
            root["managedAppPaths"] = cfg.ManagedAppPaths;
            root["managedAppsInitialized"] = cfg.ManagedAppsInitialized;
            root["noProxy"] = cfg.NoProxy ?? "";
            root["perAppConfigs"] = perAppMap;
            root["pinnedPaths"] = cfg.PinnedPaths;
            root["proxyBridgeAppPaths"] = cfg.ProxyBridgeAppPaths;
            root["proxyBridgeCustomDir"] = cfg.ProxyBridgeCustomDir ?? "";
            root["proxyBridgeEnableDNS"] = cfg.ProxyBridgeEnableDNS;
            root["proxyBridgeEnabled"] = cfg.ProxyBridgeEnabled;
            root["proxyBridgeInitialized"] = cfg.ProxyBridgeInitialized;
            root["proxyBridgeProxyType"] = EnumHelpers.ToConfigString(cfg.ProxyBridgeProxyType);
            root["proxyURL"] = cfg.ProxyURL ?? "http://127.0.0.1:7897";
            root["skippedUpdateVersion"] = cfg.SkippedUpdateVersion ?? "";
            root["usageHistory"] = usageMap;
            root["warnWhenProxyOffline"] = cfg.WarnWhenProxyOffline;
            return root;
        }

        private static ProxyConfig ParseConfig(Dictionary<string, object> root)
        {
            ProxyConfig cfg = new ProxyConfig();
            cfg.ProxyURL = ReadString(root, "proxyURL", "http://127.0.0.1:7897");
            cfg.NoProxy = ReadString(root, "noProxy", "localhost,127.0.0.1,::1,*.local");
            cfg.AutoCheckUpdates = ReadBool(root, "autoCheckUpdates", true);
            cfg.AutoChromiumFlags = ReadBool(root, "autoChromiumFlags", true);
            cfg.InjectAgyGatewayProxy = ReadBool(root, "injectAgyGatewayProxy", true);
            cfg.WarnWhenProxyOffline = ReadBool(root, "warnWhenProxyOffline", true);
            cfg.PinnedPaths = ReadPathList(root, "pinnedPaths");
            cfg.CustomAppPaths = ReadPathList(root, "customAppPaths");
            cfg.ProxyBridgeEnabled = ReadBool(root, "proxyBridgeEnabled", true);
            cfg.ProxyBridgeProxyType = EnumHelpers.ParseProxyType(ReadString(root, "proxyBridgeProxyType", "socks5"));
            cfg.ProxyBridgeEnableDNS = ReadBool(root, "proxyBridgeEnableDNS", true);
            cfg.AutoResumeAfterTun = ReadBool(root, "autoResumeAfterTun", true);
            cfg.ProxyBridgeAppPaths = ReadPathList(root, "proxyBridgeAppPaths");
            cfg.ProxyBridgeInitialized = ReadBool(root, "proxyBridgeInitialized", false);
            cfg.ProxyBridgeCustomDir = ReadString(root, "proxyBridgeCustomDir", "");
            cfg.AutoDiscoverCompanions = ReadBool(root, "autoDiscoverCompanions", true);
            cfg.ManagedAppPaths = ReadPathList(root, "managedAppPaths");
            cfg.ManagedAppsInitialized = ReadBool(root, "managedAppsInitialized", false);
            cfg.SkippedUpdateVersion = ReadString(root, "skippedUpdateVersion", "");
            cfg.LastUpdateCheckAt = ReadDouble(root, "lastUpdateCheckAt", 0);
            cfg.LastProxyBridgeUpdateCheckAt = ReadDouble(root, "lastProxyBridgeUpdateCheckAt", 0);

            object perAppObj;
            if (root.TryGetValue("perAppConfigs", out perAppObj))
            {
                Dictionary<string, object> dict = perAppObj as Dictionary<string, object>;
                if (dict != null)
                {
                    foreach (KeyValuePair<string, object> kv in dict)
                    {
                        Dictionary<string, object> item = kv.Value as Dictionary<string, object>;
                        if (item == null) continue;
                        PerAppConfig p = new PerAppConfig();
                        p.CustomProxyURL = ReadString(item, "customProxyURL", "");
                        p.ChromiumFlagMode = EnumHelpers.ParseChromiumFlagMode(ReadString(item, "chromiumFlagMode", "auto"));
                        p.ExtraEnvText = ReadString(item, "extraEnvText", "");
                        p.ExtraArgsText = ReadString(item, "extraArgsText", "");
                        p.PbProtocol = EnumHelpers.ParseProtocol(ReadString(item, "pbProtocol", "TCP"));
                        p.PbExtraPatterns = ReadString(item, "pbExtraPatterns", "");
                        p.PbAutoPatterns = ReadPatternList(item, "pbAutoPatterns");
                        p.PbIgnoredPatterns = ReadPatternList(item, "pbIgnoredPatterns");
                        cfg.PerAppConfigs[ProxyURLParser.StandardizePath(kv.Key)] = p;
                    }
                }
            }

            object usageObj;
            if (root.TryGetValue("usageHistory", out usageObj))
            {
                Dictionary<string, object> dict = usageObj as Dictionary<string, object>;
                if (dict != null)
                {
                    foreach (KeyValuePair<string, object> kv in dict)
                    {
                        Dictionary<string, object> item = kv.Value as Dictionary<string, object>;
                        if (item == null) continue;
                        AppUsageRecord rec = new AppUsageRecord();
                        rec.LaunchCount = ReadInt(item, "launchCount", 0);
                        rec.LastLaunchedAt = ReadDouble(item, "lastLaunchedAt", 0);
                        cfg.UsageHistory[ProxyURLParser.StandardizePath(kv.Key)] = rec;
                    }
                }
            }

            return cfg;
        }

        private static string ReadString(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) return v.ToString();
            return def;
        }

        private static bool ReadBool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d.TryGetValue(key, out v) && v is bool) return (bool)v;
            return def;
        }

        private static int ReadInt(Dictionary<string, object> d, string key, int def)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { }
            }
            return def;
        }

        private static double ReadDouble(Dictionary<string, object> d, string key, double def)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { }
            }
            return def;
        }

        private static List<string> ReadPatternList(Dictionary<string, object> d, string key)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object v;
            if (d.TryGetValue(key, out v))
            {
                object[] arr = v as object[];
                if (arr != null)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr[i] == null) continue;
                        string trimmed = arr[i].ToString().Trim();
                        if (trimmed.Length > 0 && seen.Add(trimmed))
                        {
                            result.Add(trimmed);
                        }
                    }
                }
            }
            return result;
        }

        private static List<string> ReadPathList(Dictionary<string, object> d, string key)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object v;
            if (d.TryGetValue(key, out v))
            {
                object[] arr = v as object[];
                if (arr != null)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr[i] == null) continue;
                        string std = ProxyURLParser.StandardizePath(arr[i].ToString());
                        if (!string.IsNullOrEmpty(std) && seen.Add(std))
                        {
                            result.Add(std);
                        }
                    }
                }
            }
            return result;
        }
    }

    public static class ProxyURLParser
    {
        public static string StandardizePath(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string trimmed = raw.Trim().Trim('"');
            try
            {
                string full = Path.GetFullPath(trimmed);
                if (full.Length > 3)
                {
                    full = full.TrimEnd('\\', '/');
                }
                return full;
            }
            catch
            {
                return trimmed;
            }
        }

        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string trimmed = raw.Trim();
            if (trimmed.Contains("://")) return trimmed;
            return "http://" + trimmed;
        }

        public static bool TryParseHostPort(string raw, out string host, out int port, out string normalized)
        {
            host = "";
            port = 0;
            normalized = Normalize(raw);
            if (string.IsNullOrEmpty(normalized)) return false;

            Uri uri;
            if (!Uri.TryCreate(normalized, UriKind.Absolute, out uri)) return false;
            if (string.IsNullOrEmpty(uri.Host)) return false;

            int p = uri.Port;
            if (p <= 0)
            {
                if (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) p = 443;
                else if (string.Equals(uri.Scheme, "socks5", StringComparison.OrdinalIgnoreCase) || string.Equals(uri.Scheme, "socks5h", StringComparison.OrdinalIgnoreCase)) p = 1080;
                else p = 80;
            }
            if (p <= 0 || p > 65535) return false;

            host = uri.Host;
            port = p;
            return true;
        }

        public static string ChromiumBypassList(string noProxy)
        {
            if (string.IsNullOrWhiteSpace(noProxy)) return "";
            string[] parts = noProxy.Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> items = new List<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim();
                if (item.Length == 0) continue;
                if (item == "::1") items.Add("[::1]");
                else items.Add(item);
            }
            return string.Join(";", items.ToArray());
        }

        public static List<KeyValuePair<string, string>> ParseExtraEnv(string text)
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(text)) return list;

            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                if (key.Length > 0)
                {
                    list.Add(new KeyValuePair<string, string>(key, val));
                }
            }
            return list;
        }

        public static List<string> ParseExtraArgs(string text)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return result;

            StringBuilder current = new StringBuilder();
            bool inSingle = false;
            bool inDouble = false;
            bool escaping = false;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (escaping)
                {
                    current.Append(ch);
                    escaping = false;
                    continue;
                }
                if (ch == '\\' && !inSingle && i + 1 < text.Length && (text[i + 1] == '"' || text[i + 1] == '\''))
                {
                    escaping = true;
                    continue;
                }
                if (ch == '\'' && !inDouble)
                {
                    inSingle = !inSingle;
                    continue;
                }
                if (ch == '"' && !inSingle)
                {
                    inDouble = !inDouble;
                    continue;
                }
                if (char.IsWhiteSpace(ch) && !inSingle && !inDouble)
                {
                    if (current.Length > 0)
                    {
                        result.Add(current.ToString());
                        current.Length = 0;
                    }
                }
                else
                {
                    current.Append(ch);
                }
            }
            if (current.Length > 0) result.Add(current.ToString());
            return result;
        }

        public static string QuoteWindowsArg(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return "\"\"";
            bool needsQuotes = false;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (char.IsWhiteSpace(c) || c == '"')
                {
                    needsQuotes = true;
                    break;
                }
            }
            if (!needsQuotes) return arg;

            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(c);
                }
            }
            if (backslashes > 0) sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }
    }
}
