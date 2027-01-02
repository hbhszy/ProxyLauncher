using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ProxyLauncher
{
    public sealed class AppViewModel : IDisposable
    {
        public event Action StateChanged;
        public event Action<ProxyStatus> ProxyStatusChanged;
        public event Action<Size> PreferredSizeChanged;
        public event Action LogsUpdated;
        public event Action<string, string, bool> TrayNotificationRequested;
        public event Action<string> RequestRestartAsAdmin;
        public event Action RequestInstallToLocal;
        public event Action RequestUninstall;
        public event Action RequestQuit;

        private readonly Dispatcher _dispatcher;
        private readonly ConfigStore _store;
        private readonly ProxyBridgeController _pbController;
        private readonly HashSet<string> _proxiedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _runningPollTimer;
        private readonly DispatcherTimer _tunPollTimer;
        private readonly DispatcherTimer _updatePollTimer;
        private readonly DispatcherTimer _companionPollTimer;

        private CancellationTokenSource _toastCts;
        private CancellationTokenSource _pbReloadCts;
        private DateTime _pendingReloadDueUtc = DateTime.MinValue;
        private CancellationTokenSource _tunDebounceCts;
        private CancellationTokenSource _tunAutoResumeCts;
        private CancellationTokenSource _updateCheckCts;
        private CancellationTokenSource _pbUpdateCheckCts;
        private CancellationTokenSource _updateDownloadCts;
        private CancellationTokenSource _startupRescanCts;
        private DateTime _lastAppScanUtc = DateTime.MinValue;
        private bool _isScanningApps;
        private bool _pendingForcedRescan;
        private int _scanGeneration;
        private int _companionScanRunning;
        private bool _isPopoverOpen;
        private bool _isModalDialogOpen;
        private bool _disposed;
        private DateTime _lastSaveErrorWarnUtc = DateTime.MinValue;

        public ProxyConfig Config { get; private set; }
        public List<AppEntry> Apps { get; private set; }
        public ProxyStatus ProxyStatus { get; private set; }
        public ActiveScreen ActiveScreen { get; private set; }
        public string BusyAppPath { get; private set; }
        public ToastMessage Toast { get; private set; }
        public PendingActionAlert PendingAlert { get; private set; }
        public bool LaunchAtLogin { get; private set; }
        public bool IsLaunchAtLoginElevatedTask { get; private set; }
        public ProxyBridgeEngineState PbState { get; private set; }
        public List<ProxyBridgeLogLine> PbLogs { get; private set; }
        public bool IsModalDialogOpen { get { return _isModalDialogOpen; } }
        public string ActiveTunAdapterName { get; private set; }
        public bool PausedByTunConflict { get; private set; }
        public bool IsProxyBridgeBannerDismissed { get; private set; }
        public bool IsProxyBridgeOutdatedBannerDismissed { get; private set; }
        public string ProxyBridgeVersion { get; private set; }
        public UpdateState UpdateState { get; private set; }
        public ProxyBridgeUpdateState ProxyBridgeUpdateState { get; private set; }

        public string CurrentVersion { get { return AppInstaller.AppVersionString; } }
        public bool IsAdmin { get { return Win32Interop.IsRunningAsAdmin(); } }
        public bool IsRunningFromInstallDir { get { return AppInstaller.IsRunningFromInstallDir; } }
        public bool ShowProxyBridgeInstallBanner { get { return !IsProxyBridgeInstalled && !IsProxyBridgeBannerDismissed; } }
        public bool IsProxyBridgeVersionTooOld { get { return IsProxyBridgeInstalled && ProxyBridgeUpdater.IsVersionTooOld(ProxyBridgeVersion); } }
        public bool ShowProxyBridgeOutdatedBanner { get { return IsProxyBridgeVersionTooOld && !IsProxyBridgeOutdatedBannerDismissed; } }
        public bool ShowUpdateBanner
        {
            get
            {
                if (UpdateState == null || UpdateState.Release == null) return false;
                if (UpdateState.Kind == UpdateStateKind.Downloading
                    || UpdateState.Kind == UpdateStateKind.Verifying
                    || UpdateState.Kind == UpdateStateKind.Installing)
                {
                    return true;
                }
                if (UpdateState.Kind == UpdateStateKind.Available || UpdateState.Kind == UpdateStateKind.Error)
                {
                    return !string.Equals(
                        UpdateState.Release.Version,
                        Config.SkippedUpdateVersion,
                        StringComparison.OrdinalIgnoreCase);
                }
                return false;
            }
        }

        public string ProxyBridgeExePath
        {
            get { return ProxyBridgeController.FindExecutablePath(Config.ProxyBridgeCustomDir); }
        }

        public bool IsProxyBridgeInstalled
        {
            get { return !string.IsNullOrEmpty(ProxyBridgeExePath); }
        }

        public string ConfigPath { get { return _store.ConfigPath; } }

        public AppViewModel(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            _store = new ConfigStore();
            _pbController = new ProxyBridgeController(_store.ConfigDir);

            Apps = new List<AppEntry>();
            ProxyStatus = ProxyStatus.Checking();
            ActiveScreen = ActiveScreen.Apps();
            PbLogs = new List<ProxyBridgeLogLine>();
            UpdateState = UpdateState.Idle();
            ProxyBridgeUpdateState = ProxyBridgeUpdateState.Idle();
            ProxyBridgeVersion = "";

            Config = _store.Load();
            ProxyBridgeVersion = ProxyBridgeController.GetInstalledVersion(Config.ProxyBridgeCustomDir);
            if (IsAdmin)
            {
                LaunchAtLoginManager.UpgradeRegistryToElevatedTaskIfNeeded();
            }
            LaunchAtLoginManager.SyncAutostartPathIfInstalled();
            AppInstaller.EnsureUninstallEntryRegistered();
            RefreshLaunchAtLoginState();

            RefreshAppsInternal();
            InitializeDefaultsIfNeeded();
            ScheduleStartupMissingAppRetryIfNeeded();

            if (!IsProxyBridgeInstalled)
            {
                PbState = ProxyBridgeEngineState.NotInstalled();
            }
            else if (!IsAdmin)
            {
                PbState = ProxyBridgeEngineState.NeedAdmin();
            }
            else
            {
                PbState = ProxyBridgeEngineState.Stopped();
            }

            _pbController.StateChanged += delegate(ProxyBridgeEngineState state)
            {
                RunOnUI(delegate()
                {
                    PbState = state;
                    NotifyStateChanged();
                    NotifyPreferredSize();
                });
            };

            _pbController.WarningRaised += delegate(string warn)
            {
                RunOnUI(delegate()
                {
                    ShowToast(ToastKind.Warning, warn);
                });
            };

            _pbController.LogAppended += delegate(ProxyBridgeLogLine line)
            {
                RunOnUI(delegate()
                {
                    PbLogs.Add(line);
                    if (PbLogs.Count > 600)
                    {
                        int directIdx = PbLogs.FindIndex(delegate(ProxyBridgeLogLine item)
                        {
                            return item.Text.IndexOf("via direct", StringComparison.OrdinalIgnoreCase) >= 0;
                        });
                        if (directIdx >= 0) PbLogs.RemoveAt(directIdx);
                        else PbLogs.RemoveRange(0, PbLogs.Count - 600);
                    }
                    Action handler = LogsUpdated;
                    if (handler != null) handler();
                });
            };

            _runningPollTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
            _runningPollTimer.Interval = TimeSpan.FromSeconds(2.5);
            _runningPollTimer.Tick += delegate(object s, EventArgs e)
            {
                SyncRunningStatesAsync();
            };

            _tunPollTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
            _tunPollTimer.Interval = TimeSpan.FromSeconds(3.0);
            _tunPollTimer.Tick += delegate(object s, EventArgs e)
            {
                CheckTunConflictAsync(false);
            };
            _tunPollTimer.Start();

            _updatePollTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
            _updatePollTimer.Interval = TimeSpan.FromHours(1.0);
            _updatePollTimer.Tick += delegate(object s, EventArgs e)
            {
                MaybeRunScheduledUpdateCheck();
            };
            _updatePollTimer.Start();

            _companionPollTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
            _companionPollTimer.Interval = TimeSpan.FromSeconds(6.0);
            _companionPollTimer.Tick += delegate(object s, EventArgs e)
            {
                TriggerCompanionDiscoveryAsync();
            };
            _companionPollTimer.Start();

            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;

            Task.Run(async delegate()
            {
                await CheckProxyAsync();
                string initialTun = TunDetector.DetectActiveTunAdapter();
                if (!string.IsNullOrEmpty(initialTun))
                {
                    RunOnUI(delegate() { HandleTunDetectionResult(initialTun, true); });
                }
                else
                {
                    ProxyBridgeApplySnapshot snap = await CaptureProxyBridgeSnapshotAsync();
                    if (snap != null && snap.IsInstalled && snap.Config.ProxyBridgeEnabled && snap.IsAdmin)
                    {
                        await _pbController.ApplyAsync(snap.Config, snap.SelectedApps);
                    }
                }
            });

            // Delayed silent update check 15s after startup so it never slows launch or ProxyBridge setup
            Task.Run(async delegate()
            {
                try
                {
                    await Task.Delay(15000);
                    if (_disposed) return;
                    RunOnUI(delegate()
                    {
                        if (!_disposed && Config.AutoCheckUpdates)
                        {
                            CheckForUpdatesAsync(false);
                            MaybeRunScheduledProxyBridgeUpdateCheck();
                        }
                    });
                }
                catch { }
            });
        }

        private void InitializeDefaultsIfNeeded()
        {
            bool dirty = false;

            if (IsProxyBridgeInstalled && !Config.ProxyBridgeInitialized)
            {
                if (Config.ProxyBridgeAppPaths.Count == 0)
                {
                    for (int i = 0; i < Apps.Count; i++)
                    {
                        AppEntry app = Apps[i];
                        if (app.IsAntigravity || string.Equals(app.Name, "Gemini", StringComparison.OrdinalIgnoreCase))
                        {
                            Config.ProxyBridgeAppPaths.Add(app.Path);
                            app.IsProxyBridgeSelected = true;
                        }
                    }
                }
                Config.ProxyBridgeInitialized = true;
                dirty = true;
            }

            if (!Config.ManagedAppsInitialized)
            {
                List<string> ordered = new List<string>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Action<string> appendIfExists = delegate(string raw)
                {
                    string std = ProxyURLParser.StandardizePath(raw);
                    if (!string.IsNullOrEmpty(std) && File.Exists(std) && seen.Add(std))
                    {
                        ordered.Add(std);
                    }
                };

                for (int i = 0; i < Config.ProxyBridgeAppPaths.Count; i++) appendIfExists(Config.ProxyBridgeAppPaths[i]);
                for (int i = 0; i < Config.PinnedPaths.Count; i++) appendIfExists(Config.PinnedPaths[i]);
                foreach (string k in Config.UsageHistory.Keys) appendIfExists(k);

                if (ordered.Count == 0)
                {
                    for (int i = 0; i < Apps.Count; i++)
                    {
                        AppEntry app = Apps[i];
                        if (app.IsAntigravity || string.Equals(app.Name, "Gemini", StringComparison.OrdinalIgnoreCase))
                        {
                            appendIfExists(app.Path);
                        }
                    }
                }

                Config.ManagedAppPaths = ordered;
                Config.ManagedAppsInitialized = true;
                dirty = true;
            }

            if (dirty) SaveConfig();
        }

        public Size PreferredPopoverSize
        {
            get
            {
                switch (ActiveScreen.Kind)
                {
                    case ActiveScreenKind.Apps:
                        int totalTiles = ManagedApps.Count + 1;
                        int rows = Math.Max(1, (totalTiles + 3) / 4);
                        int visibleRows = Math.Min(rows, 3);
                        double headerHeight = 54;
                        double updateExtra = ShowUpdateBanner ? 42 : 0;
                        double tunExtra = !string.IsNullOrEmpty(ActiveTunAdapterName) ? 40 : 0;
                        double pbInstallExtra = ShowProxyBridgeInstallBanner ? 40 : 0;
                        double pbOutdatedExtra = ShowProxyBridgeOutdatedBanner ? 40 : 0;
                        double adminExtra = (IsProxyBridgeInstalled && Config.ProxyBridgeEnabled && !IsAdmin) ? 40 : 0;
                        double errorExtra = (PbState.Kind == ProxyBridgeEngineStateKind.Error && IsProxyBridgeInstalled && Config.ProxyBridgeEnabled) ? 44 : 0;
                        double alertExtra = PendingAlert != null ? 66 : 0;
                        double gridHeight = visibleRows * 86 + 22;
                        return new Size(336, headerHeight + updateExtra + tunExtra + pbInstallExtra + pbOutdatedExtra + adminExtra + errorExtra + alertExtra + gridHeight);
                    case ActiveScreenKind.AddApps:
                        return new Size(364, 440);
                    case ActiveScreenKind.Logs:
                        return new Size(364, 400);
                    case ActiveScreenKind.Settings:
                        double baseSettingsH = IsProxyBridgeInstalled ? (IsAdmin ? 550 : 575) : 495;
                        if (!IsRunningFromInstallDir) baseSettingsH += 68;
                        return new Size(336, Math.Min(baseSettingsH, 585));
                    case ActiveScreenKind.AppDetail:
                        double detailH = IsProxyBridgeInstalled ? 390 : 280;
                        if (IsProxyBridgeInstalled && !string.IsNullOrEmpty(ActiveScreen.AppPath))
                        {
                            PerAppConfig dCfg = GetPerAppConfig(ActiveScreen.AppPath);
                            if ((dCfg.PbAutoPatterns != null && dCfg.PbAutoPatterns.Count > 0)
                                || (dCfg.PbIgnoredPatterns != null && dCfg.PbIgnoredPatterns.Count > 0))
                            {
                                detailH += 68;
                            }
                        }
                        return new Size(336, detailH);
                    default:
                        return new Size(336, 260);
                }
            }
        }

        public void NotifyPreferredSize()
        {
            Action<Size> handler = PreferredSizeChanged;
            if (handler != null) handler(PreferredPopoverSize);
        }

        public void OnPopoverOpened()
        {
            _isPopoverOpen = true;
            _runningPollTimer.Start();
            SyncRunningStatesAsync();
            bool stateChanged = false;
            if (!IsProxyBridgeInstalled)
            {
                if (PbState.Kind != ProxyBridgeEngineStateKind.NotInstalled)
                {
                    PbState = ProxyBridgeEngineState.NotInstalled();
                    stateChanged = true;
                }
            }
            else if (!IsAdmin && PbState.Kind != ProxyBridgeEngineStateKind.NeedAdmin)
            {
                PbState = ProxyBridgeEngineState.NeedAdmin();
                stateChanged = true;
            }
            if (stateChanged)
            {
                NotifyStateChanged();
            }
            RefreshAppsAsync(false);
            Task.Run(async delegate() { await CheckProxyAsync(true); });
        }

        public void OnPopoverClosed()
        {
            _isPopoverOpen = false;
            _runningPollTimer.Stop();
            if (PendingAlert != null)
            {
                PendingAlert = null;
                NotifyStateChanged();
            }
        }

        public void NavigateTo(ActiveScreen screen)
        {
            ActiveScreen = screen;
            NotifyStateChanged();
            NotifyPreferredSize();
            if (screen != null && screen.Kind == ActiveScreenKind.AddApps)
            {
                RefreshAppsAsync(true);
            }
        }

        public Task CheckProxyAsync()
        {
            return CheckProxyAsync(false);
        }

        public async Task CheckProxyAsync(bool silent)
        {
            if (!silent || ProxyStatus.Kind == ProxyStatusKind.Checking)
            {
                RunOnUI(delegate()
                {
                    if (ProxyStatus.Kind != ProxyStatusKind.Checking)
                    {
                        ProxyStatus = ProxyStatus.Checking();
                        NotifyStateChanged();
                    }
                });
            }
            ProxyStatus status = await ProxyProbe.CheckAsync(Config.ProxyURL);
            RunOnUI(delegate()
            {
                bool changed = ProxyStatus == null
                    || ProxyStatus.Kind != status.Kind
                    || !string.Equals(ProxyStatus.Host, status.Host, StringComparison.OrdinalIgnoreCase)
                    || ProxyStatus.Port != status.Port
                    || !string.Equals(ProxyStatus.ErrorMessage, status.ErrorMessage, StringComparison.Ordinal);
                ProxyStatus = status;
                if (changed)
                {
                    Action<ProxyStatus> handler = ProxyStatusChanged;
                    if (handler != null) handler(status);
                    NotifyStateChanged();
                }
            });
        }

        public void RefreshApps()
        {
            RefreshAppsInternal(true);
            NotifyStateChanged();
            NotifyPreferredSize();
        }

        public void RefreshAppsAsync(bool force)
        {
            RefreshAppsAsync(force, null);
        }

        public void RefreshAppsAsync(bool force, Action onCompleted)
        {
            if (_disposed)
            {
                if (onCompleted != null) onCompleted();
                return;
            }

            if (!force)
            {
                double elapsedSec = (DateTime.UtcNow - _lastAppScanUtc).TotalSeconds;
                double minIntervalSec = HasMissingVersionedManagedApp() ? 15.0 : 60.0;
                if (elapsedSec < minIntervalSec)
                {
                    if (onCompleted != null) onCompleted();
                    return;
                }
            }

            if (_isScanningApps)
            {
                if (force) _pendingForcedRescan = true;
                if (onCompleted != null) onCompleted();
                return;
            }

            _isScanningApps = true;
            int myGen = ++_scanGeneration;
            List<string> customSnapshot = new List<string>(Config.CustomAppPaths);

            Task.Run(delegate()
            {
                List<AppEntry> scanned = null;
                HashSet<string> running = null;
                try
                {
                    running = AppLauncher.SnapshotRunningPaths();
                    HashSet<string> emptySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    scanned = AppScanner.Scan(emptySet, customSnapshot, running, emptySet, emptySet);
                }
                catch { }

                RunOnUI(delegate()
                {
                    _isScanningApps = false;
                    bool runAgain = _pendingForcedRescan;
                    _pendingForcedRescan = false;

                    if (!_disposed && scanned != null && myGen == _scanGeneration)
                    {
                        bool uiChanged = ApplyScannedApps(scanned, running, true);
                        if (uiChanged)
                        {
                            NotifyStateChanged();
                            NotifyPreferredSize();
                        }
                    }

                    if (onCompleted != null)
                    {
                        try { onCompleted(); } catch { }
                    }

                    if (runAgain && !_disposed)
                    {
                        RefreshAppsAsync(true);
                    }
                });
            });
        }

        private void RefreshAppsInternal()
        {
            RefreshAppsInternal(false);
        }

        private void RefreshAppsInternal(bool allowProxyBridgeReload)
        {
            _scanGeneration++;
            HashSet<string> running = AppLauncher.SnapshotRunningPaths();
            HashSet<string> emptySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<AppEntry> scanned = AppScanner.Scan(emptySet, Config.CustomAppPaths, running, emptySet, emptySet);
            ApplyScannedApps(scanned, running, allowProxyBridgeReload);
        }

        private bool ApplyScannedApps(List<AppEntry> scanned, HashSet<string> running, bool allowProxyBridgeReload)
        {
            HashSet<string> oldMatchedPb = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Apps.Count; i++)
            {
                if (Apps[i].IsProxyBridgeSelected) oldMatchedPb.Add(Apps[i].Path);
            }

            bool configChanged = ReconcileConfigWithScannedApps(scanned);

            HashSet<string> pinnedSet = new HashSet<string>(Config.PinnedPaths, StringComparer.OrdinalIgnoreCase);
            HashSet<string> pbSet = new HashSet<string>(Config.ProxyBridgeAppPaths, StringComparer.OrdinalIgnoreCase);
            HashSet<string> newMatchedPb = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < scanned.Count; i++)
            {
                AppEntry e = scanned[i];
                e.IsPinned = pinnedSet.Contains(e.Path);
                e.IsProxyBridgeSelected = pbSet.Contains(e.Path);
                if (e.IsProxyBridgeSelected) newMatchedPb.Add(e.Path);

                bool isRunning = AppScanner.IsPathRunning(e.Path, running);
                if (!isRunning) _proxiedPaths.Remove(e.Path);
                e.IsRunning = isRunning;
                e.IsProxiedByUs = isRunning && _proxiedPaths.Contains(e.Path);
            }

            scanned.Sort(delegate(AppEntry lhs, AppEntry rhs)
            {
                if (lhs.IsPinned != rhs.IsPinned) return lhs.IsPinned ? -1 : 1;
                return StringComparer.CurrentCultureIgnoreCase.Compare(lhs.Name, rhs.Name);
            });

            bool appsChanged = HasAppsSnapshotChanged(Apps, scanned);
            Apps = scanned;
            _lastAppScanUtc = DateTime.UtcNow;

            if (configChanged)
            {
                SaveConfig();
            }

            if (allowProxyBridgeReload
                && !oldMatchedPb.SetEquals(newMatchedPb)
                && IsProxyBridgeInstalled
                && Config.ProxyBridgeEnabled
                && IsAdmin)
            {
                ScheduleProxyBridgeReload();
            }

            return configChanged || appsChanged;
        }

        /// <summary>
        /// Automatically migrates stale versioned paths (MSIX/WindowsApps packages like ChatGPT/Claude
        /// and Squirrel app-* folders) in config.json to the currently installed version while keeping
        /// unmatched entries intact in case a package is temporarily mid-update.
        /// </summary>
        private bool ReconcileConfigWithScannedApps(List<AppEntry> scanned)
        {
            if (scanned == null || scanned.Count == 0) return false;

            HashSet<string> scannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, AppEntry> versionKeyToEntry = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < scanned.Count; i++)
            {
                AppEntry e = scanned[i];
                if (e == null || string.IsNullOrEmpty(e.Path)) continue;
                scannedPaths.Add(e.Path);
                string vKey = AppScanner.GetVersionAgnosticAppKey(e.Path);
                if (!string.IsNullOrEmpty(vKey) && !versionKeyToEntry.ContainsKey(vKey))
                {
                    versionKeyToEntry[vKey] = e;
                }
            }

            if (versionKeyToEntry.Count == 0) return false;

            Func<string, AppEntry> findReplacement = delegate(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return null;
                string std = ProxyURLParser.StandardizePath(raw);
                if (scannedPaths.Contains(std)) return null;
                string vKey = AppScanner.GetVersionAgnosticAppKey(std);
                if (string.IsNullOrEmpty(vKey)) return null;
                AppEntry replacement;
                if (versionKeyToEntry.TryGetValue(vKey, out replacement))
                {
                    return replacement;
                }
                return null;
            };

            Func<string, string> resolvePath = delegate(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return raw;
                string std = ProxyURLParser.StandardizePath(raw);
                AppEntry replacement = findReplacement(std);
                return replacement != null ? replacement.Path : std;
            };

            bool changed = false;

            // Snapshot original launch timestamps before migrating UsageHistory so PerAppConfigs
            // can prefer the most recently used version if multiple stale versions exist.
            Dictionary<string, double> origLastUsed = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, AppUsageRecord> kv in Config.UsageHistory)
            {
                if (kv.Value != null) origLastUsed[kv.Key] = kv.Value.LastLaunchedAt;
            }

            if (MigratePathList(Config.ManagedAppPaths, resolvePath)) changed = true;
            if (MigratePathList(Config.ProxyBridgeAppPaths, resolvePath)) changed = true;
            if (MigratePathList(Config.PinnedPaths, resolvePath)) changed = true;

            // For CustomAppPaths, drop stale entries that are now automatically discovered via MSIX/scanner
            if (Config.CustomAppPaths.Count > 0)
            {
                bool customChanged = false;
                List<string> updatedCustom = new List<string>(Config.CustomAppPaths.Count);
                HashSet<string> seenCustom = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < Config.CustomAppPaths.Count; i++)
                {
                    string orig = Config.CustomAppPaths[i];
                    AppEntry replacement = findReplacement(orig);
                    if (replacement != null)
                    {
                        customChanged = true;
                        if (replacement.IsCustomAdded && seenCustom.Add(replacement.Path))
                        {
                            updatedCustom.Add(replacement.Path);
                        }
                    }
                    else
                    {
                        string std = ProxyURLParser.StandardizePath(orig);
                        if (!string.Equals(orig, std, StringComparison.OrdinalIgnoreCase)) customChanged = true;
                        if (!string.IsNullOrEmpty(std) && seenCustom.Add(std))
                        {
                            updatedCustom.Add(std);
                        }
                        else
                        {
                            customChanged = true;
                        }
                    }
                }
                if (customChanged)
                {
                    Config.CustomAppPaths.Clear();
                    Config.CustomAppPaths.AddRange(updatedCustom);
                    changed = true;
                }
            }

            // Migrate PerAppConfigs
            if (Config.PerAppConfigs.Count > 0)
            {
                bool perAppChanged = false;
                Dictionary<string, PerAppConfig> nextPerApp = new Dictionary<string, PerAppConfig>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, double> winnerTime = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

                foreach (KeyValuePair<string, PerAppConfig> kv in Config.PerAppConfigs)
                {
                    string targetPath = resolvePath(kv.Key);
                    bool isExactTarget = string.Equals(kv.Key, targetPath, StringComparison.OrdinalIgnoreCase);
                    if (!isExactTarget) perAppChanged = true;

                    double ts = 0;
                    origLastUsed.TryGetValue(kv.Key, out ts);
                    if (isExactTarget) ts = double.MaxValue;

                    double prevTs;
                    if (!nextPerApp.ContainsKey(targetPath) || (winnerTime.TryGetValue(targetPath, out prevTs) && ts > prevTs))
                    {
                        nextPerApp[targetPath] = kv.Value;
                        winnerTime[targetPath] = ts;
                    }
                }

                if (perAppChanged)
                {
                    Config.PerAppConfigs = nextPerApp;
                    changed = true;
                }
            }

            // Migrate & merge UsageHistory
            if (Config.UsageHistory.Count > 0)
            {
                bool usageChanged = false;
                Dictionary<string, AppUsageRecord> nextUsage = new Dictionary<string, AppUsageRecord>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, AppUsageRecord> kv in Config.UsageHistory)
                {
                    if (kv.Value == null) continue;
                    string targetPath = resolvePath(kv.Key);
                    if (!string.Equals(kv.Key, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        usageChanged = true;
                    }

                    AppUsageRecord existing;
                    if (nextUsage.TryGetValue(targetPath, out existing))
                    {
                        existing.LaunchCount += kv.Value.LaunchCount;
                        if (kv.Value.LastLaunchedAt > existing.LastLaunchedAt)
                        {
                            existing.LastLaunchedAt = kv.Value.LastLaunchedAt;
                        }
                        usageChanged = true;
                    }
                    else
                    {
                        AppUsageRecord copy = new AppUsageRecord();
                        copy.LaunchCount = kv.Value.LaunchCount;
                        copy.LastLaunchedAt = kv.Value.LastLaunchedAt;
                        nextUsage[targetPath] = copy;
                    }
                }

                if (usageChanged)
                {
                    Config.UsageHistory = nextUsage;
                    changed = true;
                }
            }

            // Migrate in-memory _proxiedPaths and active AppDetail screen if applicable
            if (_proxiedPaths.Count > 0)
            {
                List<string> snapshot = new List<string>(_proxiedPaths);
                for (int i = 0; i < snapshot.Count; i++)
                {
                    string next = resolvePath(snapshot[i]);
                    if (!string.Equals(snapshot[i], next, StringComparison.OrdinalIgnoreCase))
                    {
                        _proxiedPaths.Remove(snapshot[i]);
                        _proxiedPaths.Add(next);
                    }
                }
            }

            if (ActiveScreen != null && ActiveScreen.Kind == ActiveScreenKind.AppDetail && !string.IsNullOrEmpty(ActiveScreen.AppPath))
            {
                string nextDetail = resolvePath(ActiveScreen.AppPath);
                if (!string.Equals(ActiveScreen.AppPath, nextDetail, StringComparison.OrdinalIgnoreCase))
                {
                    ActiveScreen = ActiveScreen.AppDetail(nextDetail);
                }
            }

            return changed;
        }

        private static bool MigratePathList(List<string> list, Func<string, string> resolver)
        {
            if (list == null || list.Count == 0) return false;
            bool changed = false;
            List<string> updated = new List<string>(list.Count);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < list.Count; i++)
            {
                string orig = list[i];
                string next = resolver(orig);
                if (!string.Equals(orig, next, StringComparison.OrdinalIgnoreCase))
                {
                    changed = true;
                }
                if (!string.IsNullOrEmpty(next))
                {
                    if (seen.Add(next))
                    {
                        updated.Add(next);
                    }
                    else
                    {
                        changed = true;
                    }
                }
                else
                {
                    changed = true;
                }
            }
            if (changed)
            {
                list.Clear();
                list.AddRange(updated);
            }
            return changed;
        }

        private static bool HasAppsSnapshotChanged(List<AppEntry> oldList, List<AppEntry> newList)
        {
            if (oldList == null && newList == null) return false;
            if (oldList == null || newList == null || oldList.Count != newList.Count) return true;
            for (int i = 0; i < oldList.Count; i++)
            {
                AppEntry a = oldList[i];
                AppEntry b = newList[i];
                if (!string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal)) return true;
                if (a.IsPinned != b.IsPinned
                    || a.IsRunning != b.IsRunning
                    || a.IsProxiedByUs != b.IsProxiedByUs
                    || a.IsProxyBridgeSelected != b.IsProxyBridgeSelected)
                {
                    return true;
                }
            }
            return false;
        }

        private bool HasMissingManagedOrProxyBridgeApp()
        {
            HashSet<string> scannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Apps.Count; i++) scannedPaths.Add(Apps[i].Path);

            HashSet<string> managed = GetManagedSet();
            foreach (string path in managed)
            {
                if (!string.IsNullOrWhiteSpace(path) && !scannedPaths.Contains(path))
                {
                    return true;
                }
            }
            return false;
        }

        private bool HasMissingVersionedManagedApp()
        {
            HashSet<string> scannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Apps.Count; i++) scannedPaths.Add(Apps[i].Path);

            HashSet<string> managed = GetManagedSet();
            foreach (string path in managed)
            {
                if (!string.IsNullOrWhiteSpace(path)
                    && !scannedPaths.Contains(path)
                    && !string.IsNullOrEmpty(AppScanner.GetVersionAgnosticAppKey(path)))
                {
                    return true;
                }
            }
            return false;
        }

        private void ScheduleStartupMissingAppRetryIfNeeded()
        {
            if (_disposed || !HasMissingManagedOrProxyBridgeApp()) return;
            try
            {
                CancellationTokenSource cts = new CancellationTokenSource();
                CancellationTokenSource prev = Interlocked.Exchange(ref _startupRescanCts, cts);
                if (prev != null)
                {
                    try { prev.Cancel(); } catch { }
                }
                CancellationToken token = cts.Token;
                Task.Run(async delegate()
                {
                    // Covers Windows Store / MSIX deferred logon servicing (often completes 15-45s after logon)
                    int[] delaysMs = new int[] { 15000, 30000 };
                    for (int i = 0; i < delaysMs.Length; i++)
                    {
                        try
                        {
                            await Task.Delay(delaysMs[i], token);
                        }
                        catch (TaskCanceledException)
                        {
                            return;
                        }
                        if (token.IsCancellationRequested || _disposed) return;

                        TaskCompletionSource<bool> stillMissingTcs = new TaskCompletionSource<bool>();
                        RunOnUI(delegate()
                        {
                            if (_disposed || token.IsCancellationRequested || !HasMissingManagedOrProxyBridgeApp())
                            {
                                stillMissingTcs.TrySetResult(false);
                                return;
                            }
                            RefreshAppsAsync(true, delegate()
                            {
                                stillMissingTcs.TrySetResult(!_disposed && HasMissingManagedOrProxyBridgeApp());
                            });
                        });

                        bool stillMissing = await stillMissingTcs.Task;
                        if (!stillMissing) return;
                    }
                });
            }
            catch { }
        }

        private void SyncRunningStatesAsync()
        {
            Task.Run(delegate()
            {
                HashSet<string> running = AppLauncher.SnapshotRunningPaths();
                RunOnUI(delegate()
                {
                    bool changed = false;
                    for (int i = 0; i < Apps.Count; i++)
                    {
                        AppEntry entry = Apps[i];
                        bool nowRunning = AppScanner.IsPathRunning(entry.Path, running);
                        if (!nowRunning) _proxiedPaths.Remove(entry.Path);
                        bool nowProxied = nowRunning && _proxiedPaths.Contains(entry.Path);
                        if (entry.IsRunning != nowRunning || entry.IsProxiedByUs != nowProxied)
                        {
                            entry.IsRunning = nowRunning;
                            entry.IsProxiedByUs = nowProxied;
                            changed = true;
                        }
                    }
                    if (changed) NotifyStateChanged();
                });
            });
        }

        // ── Managed / Unmanaged Lists ────────────────────────────────────────

        private HashSet<string> GetManagedSet()
        {
            HashSet<string> set = new HashSet<string>(Config.ManagedAppPaths, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Config.ProxyBridgeAppPaths.Count; i++) set.Add(Config.ProxyBridgeAppPaths[i]);
            return set;
        }

        public List<AppEntry> ManagedApps
        {
            get
            {
                HashSet<string> managed = GetManagedSet();
                List<AppEntry> list = new List<AppEntry>();
                for (int i = 0; i < Apps.Count; i++)
                {
                    if (managed.Contains(Apps[i].Path)) list.Add(Apps[i]);
                }

                list.Sort(delegate(AppEntry lhs, AppEntry rhs)
                {
                    if (lhs.IsProxyBridgeSelected != rhs.IsProxyBridgeSelected)
                        return lhs.IsProxyBridgeSelected ? -1 : 1;
                    AppUsageRecord lRec = GetUsageRecord(lhs.Path);
                    AppUsageRecord rRec = GetUsageRecord(rhs.Path);
                    if (Math.Abs(lRec.LastLaunchedAt - rRec.LastLaunchedAt) > 0.001)
                        return lRec.LastLaunchedAt > rRec.LastLaunchedAt ? -1 : 1;
                    return StringComparer.CurrentCultureIgnoreCase.Compare(lhs.Name, rhs.Name);
                });
                return list;
            }
        }

        public List<AppEntry> GetAllUnmanagedApps(string query)
        {
            HashSet<string> managed = GetManagedSet();
            string q = (query ?? "").Trim();
            List<AppEntry> list = new List<AppEntry>();
            for (int i = 0; i < Apps.Count; i++)
            {
                AppEntry e = Apps[i];
                if (managed.Contains(e.Path)) continue;
                if (q.Length > 0 && !MatchesQuery(e, q)) continue;
                list.Add(e);
            }
            list.Sort(delegate(AppEntry a, AppEntry b)
            {
                return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            });
            return list;
        }

        public List<AppEntry> FindMatchingManagedApps(string query)
        {
            string q = (query ?? "").Trim();
            List<AppEntry> list = new List<AppEntry>();
            if (q.Length == 0) return list;

            HashSet<string> managed = GetManagedSet();
            for (int i = 0; i < Apps.Count; i++)
            {
                AppEntry e = Apps[i];
                if (!managed.Contains(e.Path)) continue;
                if (MatchesQuery(e, q)) list.Add(e);
            }
            list.Sort(delegate(AppEntry a, AppEntry b)
            {
                return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
            });
            return list;
        }

        private static bool MatchesQuery(AppEntry e, string q)
        {
            return e.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || e.ExecutableName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || e.Path.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || (!string.IsNullOrEmpty(e.PackageName) && e.PackageName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                || (!string.IsNullOrEmpty(e.Aumid) && e.Aumid.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public AppEntry FindAppByPath(string path)
        {
            for (int i = 0; i < Apps.Count; i++)
            {
                if (string.Equals(Apps[i].Path, path, StringComparison.OrdinalIgnoreCase)) return Apps[i];
            }
            return null;
        }

        public void AddManagedApp(AppEntry entry, bool enableProxy)
        {
            AddUniquePath(Config.ManagedAppPaths, entry.Path);
            RecordUsage(entry.Path);

            if (enableProxy && IsProxyBridgeInstalled)
            {
                SetProxyBridgeSelected(true, entry);
            }
            else
            {
                SaveConfig();
                NotifyStateChanged();
                NotifyPreferredSize();
                ShowToast(ToastKind.Success, string.Format("已添加「{0}」到列表", entry.Name));
            }
        }

        public void RemoveManagedApp(AppEntry entry)
        {
            bool wasPbSelected = ContainsPath(Config.ProxyBridgeAppPaths, entry.Path);
            RemovePath(Config.ManagedAppPaths, entry.Path);
            RemovePath(Config.ProxyBridgeAppPaths, entry.Path);
            RemovePath(Config.PinnedPaths, entry.Path);
            if (entry.IsCustomAdded)
            {
                RemovePath(Config.CustomAppPaths, entry.Path);
            }
            SaveConfig();

            AppEntry found = FindAppByPath(entry.Path);
            if (found != null) found.IsProxyBridgeSelected = false;

            if (ActiveScreen.Kind == ActiveScreenKind.AppDetail
                && string.Equals(ActiveScreen.AppPath, entry.Path, StringComparison.OrdinalIgnoreCase))
            {
                ActiveScreen = ActiveScreen.Apps();
            }

            if (entry.IsCustomAdded)
            {
                RefreshAppsInternal();
            }

            if (wasPbSelected && Config.ProxyBridgeEnabled && IsAdmin)
            {
                ScheduleProxyBridgeReload();
            }

            NotifyStateChanged();
            NotifyPreferredSize();
            ShowToast(ToastKind.Info, string.Format("已从列表移除「{0}」", entry.Name));
        }

        // ── ProxyBridge Controls ─────────────────────────────────────────────

        public void SetProxyBridgeMasterEnabled(bool enabled)
        {
            if (!IsProxyBridgeInstalled)
            {
                ShowToast(ToastKind.Warning, "未检测到 ProxyBridge，请先安装或在设置中指定路径");
                return;
            }

            CancelPendingTunAutoResume();
            PausedByTunConflict = false;
            Config.ProxyBridgeEnabled = enabled;
            SaveConfig();
            CancelPendingReload();

            if (enabled)
            {
                if (!IsAdmin)
                {
                    PbState = ProxyBridgeEngineState.NeedAdmin();
                    NotifyStateChanged();
                    NotifyPreferredSize();
                    TriggerRestartAsAdmin("");
                    return;
                }
                Task.Run(async delegate() { await ApplyProxyBridgeNowAsync(); });
                if (!string.IsNullOrEmpty(ActiveTunAdapterName))
                {
                    ShowToast(ToastKind.Warning, string.Format("检测到 TUN（{0}）仍在运行，建议先关闭 Clash TUN 以防冲突", ActiveTunAdapterName));
                }
                else
                {
                    ShowToast(ToastKind.Info, "正在启动 ProxyBridge 系统级分流...");
                }
            }
            else
            {
                Task.Run(async delegate() { await _pbController.StopAsync(); });
                ShowToast(ToastKind.Info, "已暂停 ProxyBridge 分流（可安全开启 Clash TUN）");
            }
            NotifyStateChanged();
            NotifyPreferredSize();
        }

        private void OnNetworkChanged(object sender, EventArgs e)
        {
            ScheduleDebouncedTunCheck();
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            ScheduleDebouncedTunCheck();
        }

        private void ScheduleDebouncedTunCheck()
        {
            if (_disposed) return;
            try
            {
                CancellationTokenSource prev = Interlocked.Exchange(ref _tunDebounceCts, new CancellationTokenSource());
                if (prev != null)
                {
                    try { prev.Cancel(); } catch { }
                }
                CancellationToken token = _tunDebounceCts.Token;
                Task.Run(async delegate()
                {
                    try
                    {
                        await Task.Delay(500, token);
                        if (!token.IsCancellationRequested && !_disposed)
                        {
                            CheckTunConflictAsync(false);
                        }
                    }
                    catch (TaskCanceledException) { }
                });
            }
            catch { }
        }

        private void CheckTunConflictAsync(bool isInitialCheck)
        {
            if (_disposed) return;
            Task.Run(delegate()
            {
                string detected = TunDetector.DetectActiveTunAdapter();
                RunOnUI(delegate()
                {
                    if (!_disposed)
                    {
                        HandleTunDetectionResult(detected, isInitialCheck);
                    }
                });
            });
        }

        private void HandleTunDetectionResult(string detectedAdapter, bool isInitialCheck)
        {
            bool wasActive = !string.IsNullOrEmpty(ActiveTunAdapterName);
            bool nowActive = !string.IsNullOrEmpty(detectedAdapter);

            if (nowActive)
            {
                // 若正处于 TUN 闪断后的自动恢复等待期，立即取消恢复，保留 PausedByTunConflict 状态
                CancelPendingTunAutoResume();

                bool nameChanged = !string.Equals(ActiveTunAdapterName, detectedAdapter, StringComparison.OrdinalIgnoreCase);
                ActiveTunAdapterName = detectedAdapter;

                if ((!wasActive || isInitialCheck) && IsProxyBridgeInstalled && Config.ProxyBridgeEnabled)
                {
                    Config.ProxyBridgeEnabled = false;
                    SaveConfig();
                    CancelPendingReload();
                    PausedByTunConflict = true;
                    Task.Run(async delegate() { await _pbController.StopAsync(); });

                    ShowToast(ToastKind.Warning, string.Format("检测到 TUN（{0}），已自动关闭分流引擎", detectedAdapter));
                    NotifyTray(
                        "检测到 Clash TUN 已开启",
                        string.Format("检测到虚拟网卡「{0}」，已自动关闭 ProxyBridge 分流引擎以避免冲突。", detectedAdapter),
                        true);
                    NotifyStateChanged();
                    NotifyPreferredSize();
                }
                else if (!wasActive || nameChanged)
                {
                    NotifyStateChanged();
                    NotifyPreferredSize();
                }
            }
            else if (wasActive)
            {
                string prevName = ActiveTunAdapterName;
                bool wasPausedByTun = PausedByTunConflict;
                ActiveTunAdapterName = null;

                if (wasPausedByTun && IsProxyBridgeInstalled && !Config.ProxyBridgeEnabled)
                {
                    if (Config.AutoResumeAfterTun && IsAdmin)
                    {
                        ScheduleTunAutoResume(prevName);
                    }
                    else
                    {
                        PausedByTunConflict = false;
                        NotifyTray(
                            "Clash TUN 已关闭",
                            string.Format("虚拟网卡「{0}」已停止，如需恢复按应用分流请在 ProxyLauncher 中重新开启总开关。", prevName),
                            false);
                    }
                }
                else
                {
                    PausedByTunConflict = false;
                }

                NotifyStateChanged();
                NotifyPreferredSize();
            }
        }

        private void CancelPendingTunAutoResume()
        {
            CancellationTokenSource prev = Interlocked.Exchange(ref _tunAutoResumeCts, null);
            if (prev != null)
            {
                try { prev.Cancel(); } catch { }
            }
        }

        private void ScheduleTunAutoResume(string prevName)
        {
            if (_disposed) return;
            try
            {
                CancellationTokenSource cts = new CancellationTokenSource();
                CancellationTokenSource prev = Interlocked.Exchange(ref _tunAutoResumeCts, cts);
                if (prev != null)
                {
                    try { prev.Cancel(); } catch { }
                }
                CancellationToken token = cts.Token;
                Task.Run(async delegate()
                {
                    try
                    {
                        // 4 秒防抖，避开 Clash 切换配置/重载内核时的 TUN 短暂闪断
                        await Task.Delay(4000, token);
                        if (token.IsCancellationRequested || _disposed) return;

                        string stillTun = TunDetector.DetectActiveTunAdapter();
                        if (token.IsCancellationRequested || _disposed) return;
                        if (!string.IsNullOrEmpty(stillTun))
                        {
                            RunOnUI(delegate()
                            {
                                if (!_disposed) HandleTunDetectionResult(stillTun, false);
                            });
                            return;
                        }

                        string proxyURL = Config.ProxyURL;
                        ProxyStatus probe = await ProxyProbe.CheckAsync(proxyURL);
                        if (token.IsCancellationRequested || _disposed) return;

                        RunOnUI(delegate()
                        {
                            if (token.IsCancellationRequested || _disposed) return;

                            ProxyStatus = probe;
                            Action<ProxyStatus> statusHandler = ProxyStatusChanged;
                            if (statusHandler != null) statusHandler(probe);

                            if (!string.IsNullOrEmpty(ActiveTunAdapterName)
                                || !PausedByTunConflict
                                || !IsProxyBridgeInstalled
                                || Config.ProxyBridgeEnabled
                                || !Config.AutoResumeAfterTun
                                || !IsAdmin)
                            {
                                return;
                            }

                            PausedByTunConflict = false;
                            if (probe.IsOnline)
                            {
                                Config.ProxyBridgeEnabled = true;
                                SaveConfig();
                                CancelPendingReload();
                                Task.Run(async delegate() { await ApplyProxyBridgeNowAsync(); });

                                ShowToast(ToastKind.Success, "Clash TUN 已关闭，已自动恢复分流");
                                NotifyTray(
                                    "Clash TUN 已关闭",
                                    string.Format("虚拟网卡「{0}」已停止，已自动恢复 ProxyBridge 按应用分流。", prevName),
                                    false);
                                NotifyStateChanged();
                                NotifyPreferredSize();
                            }
                            else
                            {
                                NotifyTray(
                                    "Clash TUN 已关闭",
                                    string.Format("虚拟网卡「{0}」已停止，但代理端口未在线，未自动恢复分流。", prevName),
                                    false);
                                NotifyStateChanged();
                            }
                        });
                    }
                    catch (TaskCanceledException) { }
                    catch { }
                });
            }
            catch { }
        }

        private void NotifyTray(string title, string message, bool isWarning)
        {
            Action<string, string, bool> handler = TrayNotificationRequested;
            if (handler != null) handler(title, message, isWarning);
        }

        public void SetProxyBridgeSelected(bool selected, AppEntry entry)
        {
            if (selected)
            {
                AddUniquePath(Config.ManagedAppPaths, entry.Path);
                AddUniquePath(Config.ProxyBridgeAppPaths, entry.Path);
                RecordUsage(entry.Path);
            }
            else
            {
                RemovePath(Config.ProxyBridgeAppPaths, entry.Path);
            }

            if (selected && IsProxyBridgeInstalled && !Config.ProxyBridgeEnabled)
            {
                Config.ProxyBridgeEnabled = true;
            }

            SaveConfig();
            AppEntry found = FindAppByPath(entry.Path);
            if (found != null) found.IsProxyBridgeSelected = selected;

            if (IsProxyBridgeInstalled && Config.ProxyBridgeEnabled)
            {
                if (IsAdmin)
                {
                    ScheduleProxyBridgeReload();
                }
                else
                {
                    PbState = ProxyBridgeEngineState.NeedAdmin();
                }

                if (selected && entry.IsRunning)
                {
                    ShowToast(ToastKind.Success, string.Format("已启用「{0}」代理规则（如旧连接未切走可点重启）", entry.Name));
                }
                else if (selected)
                {
                    ShowToast(ToastKind.Success, string.Format("已为「{0}」开启系统级代理", entry.Name));
                }
                else
                {
                    ShowToast(ToastKind.Info, string.Format("已取消「{0}」系统级代理", entry.Name));
                }
            }

            NotifyStateChanged();
            NotifyPreferredSize();
        }

        public void ScheduleProxyBridgeReload()
        {
            ScheduleProxyBridgeReload(450);
        }

        public void ScheduleProxyBridgeReload(int delayMs)
        {
            if (!IsProxyBridgeInstalled || !Config.ProxyBridgeEnabled || !IsAdmin) return;
            int effectiveDelay = Math.Max(50, delayMs);
            DateTime candidateDue = DateTime.UtcNow.AddMilliseconds(effectiveDelay);
            if (_pbReloadCts != null && _pendingReloadDueUtc > DateTime.UtcNow && candidateDue > _pendingReloadDueUtc)
            {
                // Keep an already-sooner reload (e.g. 450ms user toggle) rather than delaying it for a 2000ms auto-discovery window
                return;
            }

            CancelPendingReload();

            CancellationTokenSource cts = new CancellationTokenSource();
            _pbReloadCts = cts;
            _pendingReloadDueUtc = candidateDue;
            Task.Run(async delegate()
            {
                try
                {
                    await Task.Delay(effectiveDelay, cts.Token);
                    if (!cts.IsCancellationRequested)
                    {
                        RunOnUI(delegate()
                        {
                            if (ReferenceEquals(_pbReloadCts, cts))
                            {
                                _pbReloadCts = null;
                                _pendingReloadDueUtc = DateTime.MinValue;
                            }
                        });
                        await ApplyProxyBridgeNowAsync();
                    }
                }
                catch (TaskCanceledException) { }
            });
        }

        private void CancelPendingReload()
        {
            if (_pbReloadCts != null)
            {
                try { _pbReloadCts.Cancel(); } catch { }
                _pbReloadCts = null;
            }
            _pendingReloadDueUtc = DateTime.MinValue;
        }

        // ── Companion Auto-Discovery Engine ──────────────────────────────────

        public void TriggerCompanionDiscoveryAsync()
        {
            if (_disposed) return;
            RunOnUI(delegate()
            {
                if (_disposed
                    || !IsProxyBridgeInstalled
                    || !Config.ProxyBridgeEnabled
                    || !IsAdmin
                    || !Config.AutoDiscoverCompanions
                    || PbState == null
                    || PbState.Kind != ProxyBridgeEngineStateKind.Running
                    || Config.ProxyBridgeAppPaths.Count == 0)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref _companionScanRunning, 1, 0) != 0)
                {
                    return;
                }

                ProxyConfig cfgCopy = Config.Clone();
                List<AppEntry> allAppsCopy = new List<AppEntry>(Apps.Count);
                List<AppEntry> selectedCopy = new List<AppEntry>();
                HashSet<string> pbSet = new HashSet<string>(cfgCopy.ProxyBridgeAppPaths, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < Apps.Count; i++)
                {
                    AppEntry cloned = Apps[i].Clone();
                    allAppsCopy.Add(cloned);
                    if (pbSet.Contains(cloned.Path))
                    {
                        selectedCopy.Add(cloned);
                    }
                }

                if (selectedCopy.Count == 0)
                {
                    Interlocked.Exchange(ref _companionScanRunning, 0);
                    return;
                }

                DiscoverySnapshot snapshot = CompanionDiscovery.BuildDiscoverySnapshot(cfgCopy, allAppsCopy, selectedCopy);

                Task.Run(delegate()
                {
                    Dictionary<string, List<string>> found = null;
                    try
                    {
                        found = CompanionDiscovery.DiscoverNewPatterns(snapshot);
                    }
                    catch { }
                    finally
                    {
                        Interlocked.Exchange(ref _companionScanRunning, 0);
                    }

                    if (found == null || found.Count == 0 || _disposed) return;

                    RunOnUI(delegate()
                    {
                        if (_disposed || !Config.AutoDiscoverCompanions) return;
                        MergeDiscoveredCompanionsOnUI(found);
                    });
                });
            });
        }

        private void MergeDiscoveredCompanionsOnUI(Dictionary<string, List<string>> found)
        {
            bool anyAdded = false;
            List<string> toastSummaries = new List<string>();

            foreach (KeyValuePair<string, List<string>> kv in found)
            {
                string appPath = kv.Key;
                List<string> candidates = kv.Value;
                if (candidates == null || candidates.Count == 0) continue;
                if (!ContainsPath(Config.ProxyBridgeAppPaths, appPath)) continue;

                PerAppConfig perApp;
                if (!Config.PerAppConfigs.TryGetValue(appPath, out perApp))
                {
                    perApp = new PerAppConfig();
                }
                if (perApp.PbAutoPatterns == null) perApp.PbAutoPatterns = new List<string>();
                if (perApp.PbIgnoredPatterns == null) perApp.PbIgnoredPatterns = new List<string>();

                List<string> addedForApp = new List<string>();
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (perApp.PbAutoPatterns.Count >= CompanionDiscovery.MaxAutoPatternsPerApp) break;
                    string pat = (candidates[i] ?? "").Trim();
                    if (pat.Length == 0) continue;
                    if (ContainsPath(perApp.PbIgnoredPatterns, pat)) continue;
                    if (ContainsPath(perApp.PbAutoPatterns, pat)) continue;

                    perApp.PbAutoPatterns.Add(pat);
                    addedForApp.Add(pat);
                }

                if (addedForApp.Count > 0)
                {
                    Config.PerAppConfigs[appPath] = perApp;
                    anyAdded = true;

                    AppEntry app = FindAppByPath(appPath);
                    string appName = app != null ? app.Name : Path.GetFileNameWithoutExtension(appPath);
                    string patList = string.Join(", ", addedForApp.ToArray());
                    _pbController.AppendExternalLog(
                        string.Format("[AUTO] 为「{0}」自动关联进程规则：{1}", appName, patList),
                        false);
                    toastSummaries.Add(string.Format("「{0}」+{1}", appName, patList));
                }
            }

            if (anyAdded)
            {
                SaveConfig();
                ScheduleProxyBridgeReload(2000);
                NotifyStateChanged();
                NotifyPreferredSize();
                if (_isPopoverOpen && toastSummaries.Count > 0)
                {
                    ShowToast(ToastKind.Info, "已自动关联伴生进程：" + toastSummaries[0]);
                }
            }
        }

        public void IgnoreAutoLearnedPattern(string appPath, string pattern)
        {
            if (string.IsNullOrWhiteSpace(appPath) || string.IsNullOrWhiteSpace(pattern)) return;
            string trimmed = pattern.Trim();

            PerAppConfig perApp;
            if (!Config.PerAppConfigs.TryGetValue(appPath, out perApp))
            {
                perApp = new PerAppConfig();
            }
            if (perApp.PbAutoPatterns == null) perApp.PbAutoPatterns = new List<string>();
            if (perApp.PbIgnoredPatterns == null) perApp.PbIgnoredPatterns = new List<string>();

            RemovePath(perApp.PbAutoPatterns, trimmed);
            AddUniquePath(perApp.PbIgnoredPatterns, trimmed);
            Config.PerAppConfigs[appPath] = perApp;

            SaveConfig();
            if (ContainsPath(Config.ProxyBridgeAppPaths, appPath) && Config.ProxyBridgeEnabled && IsAdmin)
            {
                ScheduleProxyBridgeReload(450);
            }
            NotifyStateChanged();
            NotifyPreferredSize();
        }

        public void ResetIgnoredPatterns(string appPath)
        {
            if (string.IsNullOrWhiteSpace(appPath)) return;

            PerAppConfig perApp;
            if (!Config.PerAppConfigs.TryGetValue(appPath, out perApp))
            {
                return;
            }
            if (perApp.PbIgnoredPatterns == null || perApp.PbIgnoredPatterns.Count == 0) return;

            perApp.PbIgnoredPatterns.Clear();
            if (perApp.IsCustomized)
            {
                Config.PerAppConfigs[appPath] = perApp;
            }
            else
            {
                Config.PerAppConfigs.Remove(appPath);
            }

            SaveConfig();
            if (ContainsPath(Config.ProxyBridgeAppPaths, appPath) && Config.ProxyBridgeEnabled && IsAdmin)
            {
                ScheduleProxyBridgeReload(450);
            }
            NotifyStateChanged();
            NotifyPreferredSize();
            TriggerCompanionDiscoveryAsync();
        }

        private Task<CompanionCleanupContext> CaptureCompanionCleanupContextAsync(string appPath)
        {
            Func<CompanionCleanupContext> capture = delegate()
            {
                if (_disposed) return null;
                CompanionCleanupContext ctx = new CompanionCleanupContext();
                ctx.PerApp = GetPerAppConfig(appPath);
                ctx.AllAppsOwnership = CompanionDiscovery.BuildOwnershipList(Apps);
                ctx.ProxyPorts = CompanionDiscovery.CollectConfiguredProxyPorts(Config);
                return ctx;
            };

            if (_dispatcher.CheckAccess())
            {
                return Task.FromResult(capture());
            }
            if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            {
                return Task.FromResult<CompanionCleanupContext>(null);
            }

            TaskCompletionSource<CompanionCleanupContext> tcs = new TaskCompletionSource<CompanionCleanupContext>();
            try
            {
                DispatcherOperation op = _dispatcher.BeginInvoke(new Action(delegate()
                {
                    try { tcs.TrySetResult(capture()); }
                    catch { tcs.TrySetResult(null); }
                }));
                op.Aborted += delegate(object s, EventArgs e) { tcs.TrySetResult(null); };
            }
            catch
            {
                tcs.TrySetResult(null);
            }
            return tcs.Task;
        }

        private sealed class ProxyBridgeApplySnapshot
        {
            public bool IsInstalled;
            public bool IsAdmin;
            public ProxyConfig Config;
            public List<AppEntry> SelectedApps;
        }

        private Task<ProxyBridgeApplySnapshot> CaptureProxyBridgeSnapshotAsync()
        {
            Func<ProxyBridgeApplySnapshot> capture = delegate()
            {
                if (_disposed) return null;
                ProxyConfig cfgCopy = Config.Clone();
                List<AppEntry> selected = new List<AppEntry>();
                HashSet<string> pbSet = new HashSet<string>(cfgCopy.ProxyBridgeAppPaths, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < Apps.Count; i++)
                {
                    if (pbSet.Contains(Apps[i].Path)) selected.Add(Apps[i].Clone());
                }
                ProxyBridgeApplySnapshot snap = new ProxyBridgeApplySnapshot();
                snap.IsInstalled = IsProxyBridgeInstalled;
                snap.IsAdmin = IsAdmin;
                snap.Config = cfgCopy;
                snap.SelectedApps = selected;
                return snap;
            };

            if (_dispatcher.CheckAccess())
            {
                return Task.FromResult(capture());
            }

            if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            {
                return Task.FromResult<ProxyBridgeApplySnapshot>(null);
            }

            TaskCompletionSource<ProxyBridgeApplySnapshot> tcs = new TaskCompletionSource<ProxyBridgeApplySnapshot>();
            try
            {
                DispatcherOperation op = _dispatcher.BeginInvoke(new Action(delegate()
                {
                    try { tcs.TrySetResult(capture()); }
                    catch { tcs.TrySetResult(null); }
                }));
                op.Aborted += delegate(object s, EventArgs e) { tcs.TrySetResult(null); };
            }
            catch
            {
                tcs.TrySetResult(null);
            }
            return tcs.Task;
        }

        public async Task ApplyProxyBridgeNowAsync()
        {
            ProxyBridgeApplySnapshot snap = await CaptureProxyBridgeSnapshotAsync();
            if (snap == null) return;

            if (!snap.IsInstalled)
            {
                RunOnUI(delegate() { PbState = ProxyBridgeEngineState.NotInstalled(); NotifyStateChanged(); });
                return;
            }
            if (!snap.Config.ProxyBridgeEnabled)
            {
                await _pbController.StopAsync();
                return;
            }
            if (!snap.IsAdmin)
            {
                RunOnUI(delegate() { PbState = ProxyBridgeEngineState.NeedAdmin(); NotifyStateChanged(); NotifyPreferredSize(); });
                return;
            }

            await _pbController.ApplyAsync(snap.Config, snap.SelectedApps);
        }

        public void ClearPBLogs()
        {
            PbLogs.Clear();
            _pbController.ClearLogFile();
            Action handler = LogsUpdated;
            if (handler != null) handler();
        }

        public void ExportPBProfile()
        {
            List<AppEntry> selected = new List<AppEntry>();
            HashSet<string> pbSet = new HashSet<string>(Config.ProxyBridgeAppPaths, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Apps.Count; i++)
            {
                if (pbSet.Contains(Apps[i].Path)) selected.Add(Apps[i]);
            }

            string json;
            int droppedCustomProxyApps = 0;
            try
            {
                json = ProxyBridgeController.BuildProfileJson(Config, selected, out droppedCustomProxyApps);
            }
            catch
            {
                ShowToast(ToastKind.Error, "生成 .pbprofile 失败，请检查代理地址格式");
                return;
            }

            _isModalDialogOpen = true;
            try
            {
                SaveFileDialog dlg = new SaveFileDialog();
                dlg.Title = "导出 ProxyBridge 配置文件";
                dlg.FileName = "ProxyLauncher-Clash.pbprofile";
                dlg.Filter = "ProxyBridge Profile (*.pbprofile)|*.pbprofile|JSON Files (*.json)|*.json|All Files (*.*)|*.*";
                if (dlg.ShowDialog() == true)
                {
                    try
                    {
                        File.WriteAllText(dlg.FileName, json, new UTF8Encoding(false));
                        if (droppedCustomProxyApps > 0)
                        {
                            ShowToast(
                                ToastKind.Warning,
                                string.Format("已导出配置，但自定义代理超出 32 上限，{0} 个应用已回退默认代理", droppedCustomProxyApps));
                        }
                        else
                        {
                            ShowToast(ToastKind.Success, "已导出配置到 " + Path.GetFileName(dlg.FileName));
                        }
                    }
                    catch (Exception ex)
                    {
                        ShowToast(ToastKind.Error, "导出失败：" + ex.Message);
                    }
                }
            }
            finally
            {
                _isModalDialogOpen = false;
            }
        }

        public void PickCustomApp()
        {
            _isModalDialogOpen = true;
            try
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Title = "选择要添加的应用程序 (.exe / .lnk)";
                dlg.Filter = "应用程序 (*.exe;*.lnk)|*.exe;*.lnk|所有文件 (*.*)|*.*";
                dlg.Multiselect = true;
                dlg.DereferenceLinks = false; // We resolve Squirrel shortcuts properly ourselves!

                string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (Directory.Exists(progFiles)) dlg.InitialDirectory = progFiles;

                if (dlg.ShowDialog() == true)
                {
                    int addedCount = 0;
                    for (int i = 0; i < dlg.FileNames.Length; i++)
                    {
                        string resolved = AppScanner.ResolvePotentialShortcut(dlg.FileNames[i]);
                        if (string.IsNullOrEmpty(resolved) || !File.Exists(resolved)) continue;
                        if (!resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;

                        string std = ProxyURLParser.StandardizePath(resolved);
                        AddUniquePath(Config.CustomAppPaths, std);
                        AddUniquePath(Config.ManagedAppPaths, std);
                        if (IsProxyBridgeInstalled)
                        {
                            AddUniquePath(Config.ProxyBridgeAppPaths, std);
                        }
                        RecordUsage(std);
                        addedCount++;
                    }

                    if (addedCount > 0)
                    {
                        SaveConfig();
                        RefreshAppsInternal();
                        if (IsProxyBridgeInstalled && Config.ProxyBridgeEnabled && IsAdmin)
                        {
                            ScheduleProxyBridgeReload();
                        }
                        ActiveScreen = ActiveScreen.Apps();
                        NotifyStateChanged();
                        NotifyPreferredSize();
                        ShowToast(ToastKind.Success, string.Format("已添加 {0} 个应用", addedCount));
                    }
                }
            }
            finally
            {
                _isModalDialogOpen = false;
            }
        }

        public void PickProxyBridgeDir()
        {
            _isModalDialogOpen = true;
            try
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Title = "定位 ProxyBridge_CLI.exe 所在位置";
                dlg.Filter = "ProxyBridge CLI (ProxyBridge_CLI.exe)|ProxyBridge_CLI.exe|可执行文件 (*.exe)|*.exe";
                if (Directory.Exists(@"C:\Program Files\ProxyBridge"))
                {
                    dlg.InitialDirectory = @"C:\Program Files\ProxyBridge";
                }
                if (dlg.ShowDialog() == true)
                {
                    string dir = Path.GetDirectoryName(dlg.FileName);
                    string cli = Path.Combine(dir, "ProxyBridge_CLI.exe");
                    string dll = Path.Combine(dir, "ProxyBridgeCore.dll");
                    if (!File.Exists(cli) || !File.Exists(dll))
                    {
                        ShowToast(ToastKind.Error, "所选目录缺少 ProxyBridge_CLI.exe 或 ProxyBridgeCore.dll");
                        return;
                    }
                    Config.ProxyBridgeCustomDir = dir;
                    SaveConfig();
                    RecheckProxyBridgeInstallation();
                }
            }
            finally
            {
                _isModalDialogOpen = false;
            }
        }

        public void RecheckProxyBridgeInstallation()
        {
            ProxyBridgeController.InvalidateExecutablePathCache();
            ProxyBridgeVersion = ProxyBridgeController.GetInstalledVersion(Config.ProxyBridgeCustomDir);

            if (IsProxyBridgeInstalled)
            {
                if (!IsProxyBridgeVersionTooOld)
                {
                    IsProxyBridgeOutdatedBannerDismissed = false;
                }

                // Re-evaluate cached remote release against the freshly detected local version
                if (ProxyBridgeUpdateState != null && ProxyBridgeUpdateState.Release != null)
                {
                    ProxyBridgeCheckResult reEval = ProxyBridgeUpdater.EvaluateRelease(ProxyBridgeVersion, ProxyBridgeUpdateState.Release);
                    if (reEval.Status == ProxyBridgeCheckStatus.UpToDate)
                    {
                        ProxyBridgeUpdateState = ProxyBridgeUpdateState.UpToDate();
                    }
                    else if (reEval.Status == ProxyBridgeCheckStatus.Available && reEval.Release != null)
                    {
                        ProxyBridgeUpdateState = ProxyBridgeUpdateState.Available(reEval.Release);
                    }
                    else if (reEval.Status == ProxyBridgeCheckStatus.MajorVersionNotice && reEval.Release != null)
                    {
                        ProxyBridgeUpdateState = ProxyBridgeUpdateState.MajorVersionNotice(reEval.Release);
                    }
                }

                string verSuffix = string.IsNullOrEmpty(ProxyBridgeVersion) ? "" : (" v" + ProxyBridgeVersion);
                if (!IsAdmin)
                {
                    PbState = ProxyBridgeEngineState.NeedAdmin();
                    if (IsProxyBridgeVersionTooOld)
                    {
                        ShowToast(ToastKind.Warning, string.Format("已检测到 ProxyBridge{0}（版本过旧，建议升级至 v{1}+）", verSuffix, ProxyBridgeUpdater.MinSupportedVersion));
                    }
                    else
                    {
                        ShowToast(ToastKind.Info, string.Format("已检测到 ProxyBridge{0}（需以管理员权限启动生效）", verSuffix));
                    }
                }
                else
                {
                    PbState = ProxyBridgeEngineState.Stopped();
                    if (Config.ProxyBridgeEnabled)
                    {
                        Task.Run(async delegate() { await ApplyProxyBridgeNowAsync(); });
                    }
                    if (IsProxyBridgeVersionTooOld)
                    {
                        ShowToast(ToastKind.Warning, string.Format("已检测到 ProxyBridge{0}（版本过旧，建议升级至 v{1}+）", verSuffix, ProxyBridgeUpdater.MinSupportedVersion));
                    }
                    else if (ProxyBridgeUpdateState != null && ProxyBridgeUpdateState.Kind == ProxyBridgeUpdateStateKind.UpToDate)
                    {
                        ShowToast(ToastKind.Success, string.Format("已检测到 ProxyBridge{0}（已是最新）", verSuffix));
                    }
                    else
                    {
                        ShowToast(ToastKind.Success, string.Format("已检测到 ProxyBridge{0}", verSuffix));
                    }
                }
            }
            else
            {
                ProxyBridgeVersion = "";
                IsProxyBridgeOutdatedBannerDismissed = false;
                ProxyBridgeUpdateState = ProxyBridgeUpdateState.Idle();
                PbState = ProxyBridgeEngineState.NotInstalled();
                ShowToast(ToastKind.Warning, "未检测到 ProxyBridge，请先安装");
            }
            NotifyStateChanged();
            NotifyPreferredSize();
        }

        public void OpenProxyBridgeDownloadPage()
        {
            OpenProxyBridgeDownloadPage(null);
        }

        public void OpenProxyBridgeDownloadPage(string overrideUrl)
        {
            string candidate = !string.IsNullOrWhiteSpace(overrideUrl)
                ? overrideUrl
                : (ProxyBridgeUpdateState != null && ProxyBridgeUpdateState.Release != null
                    ? ProxyBridgeUpdateState.Release.HtmlUrl
                    : "");
            string url = ProxyBridgeUpdater.SanitizeReleaseUrl(candidate);
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                if (IsProxyBridgeInstalled && PbState != null && PbState.IsActive)
                {
                    ShowToast(ToastKind.Info, "已打开下载页；运行安装器前建议先关顶部总开关，装完点「重新检测」");
                }
            }
            catch (Exception ex)
            {
                ShowToast(ToastKind.Error, "无法打开浏览器：" + ex.Message);
            }
        }

        public void DismissProxyBridgeOutdatedBanner()
        {
            if (IsProxyBridgeOutdatedBannerDismissed) return;
            IsProxyBridgeOutdatedBannerDismissed = true;
            NotifyStateChanged();
            NotifyPreferredSize();
        }

        public void TriggerRestartAsAdmin(string extraArgs)
        {
            Action<string> handler = RequestRestartAsAdmin;
            if (handler != null) handler(extraArgs ?? "");
        }

        public void TriggerRestartAsAdmin()
        {
            TriggerRestartAsAdmin("");
        }

        public void DismissProxyBridgeBanner()
        {
            if (IsProxyBridgeBannerDismissed) return;
            IsProxyBridgeBannerDismissed = true;
            NotifyStateChanged();
            NotifyPreferredSize();
        }

        public void TriggerInstallToLocal()
        {
            Action handler = RequestInstallToLocal;
            if (handler != null) handler();
        }

        public void TriggerUninstall()
        {
            Action handler = RequestUninstall;
            if (handler != null) handler();
        }

        public void TriggerQuit()
        {
            Action handler = RequestQuit;
            if (handler != null) handler();
        }

        // ── Usage & Per-App Config ───────────────────────────────────────────

        public AppUsageRecord GetUsageRecord(string path)
        {
            AppUsageRecord rec;
            if (Config.UsageHistory.TryGetValue(path, out rec)) return rec;
            return new AppUsageRecord();
        }

        public void RecordUsage(string path)
        {
            AppUsageRecord rec;
            if (!Config.UsageHistory.TryGetValue(path, out rec))
            {
                rec = new AppUsageRecord();
                Config.UsageHistory[path] = rec;
            }
            rec.LaunchCount += 1;
            rec.LastLaunchedAt = (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
            SaveConfig();
        }

        public PerAppConfig GetPerAppConfig(string path)
        {
            PerAppConfig cfg;
            if (Config.PerAppConfigs.TryGetValue(path, out cfg)) return cfg.Clone();
            return new PerAppConfig();
        }

        public void UpdatePerAppConfig(PerAppConfig perApp, string path)
        {
            PerAppConfig current;
            if (!Config.PerAppConfigs.TryGetValue(path, out current))
            {
                current = new PerAppConfig();
            }

            // Preserve latest auto-discovered / ignored patterns so detail screen Save() never clobbers background updates
            PerAppConfig merged = new PerAppConfig();
            merged.CustomProxyURL = perApp.CustomProxyURL ?? "";
            merged.ChromiumFlagMode = perApp.ChromiumFlagMode;
            merged.ExtraEnvText = perApp.ExtraEnvText ?? "";
            merged.ExtraArgsText = perApp.ExtraArgsText ?? "";
            merged.PbProtocol = perApp.PbProtocol;
            merged.PbExtraPatterns = perApp.PbExtraPatterns ?? "";
            merged.PbAutoPatterns = current.PbAutoPatterns != null
                ? new List<string>(current.PbAutoPatterns)
                : new List<string>();
            merged.PbIgnoredPatterns = current.PbIgnoredPatterns != null
                ? new List<string>(current.PbIgnoredPatterns)
                : new List<string>();

            bool editableChanged = !string.Equals(current.CustomProxyURL ?? "", merged.CustomProxyURL, StringComparison.Ordinal)
                || current.ChromiumFlagMode != merged.ChromiumFlagMode
                || !string.Equals(current.ExtraEnvText ?? "", merged.ExtraEnvText, StringComparison.Ordinal)
                || !string.Equals(current.ExtraArgsText ?? "", merged.ExtraArgsText, StringComparison.Ordinal)
                || current.PbProtocol != merged.PbProtocol
                || !string.Equals(current.PbExtraPatterns ?? "", merged.PbExtraPatterns, StringComparison.Ordinal);

            if (!editableChanged) return;

            if (merged.IsCustomized)
            {
                Config.PerAppConfigs[path] = merged;
            }
            else
            {
                Config.PerAppConfigs.Remove(path);
            }
            SaveConfig();
            if (ContainsPath(Config.ProxyBridgeAppPaths, path) && Config.ProxyBridgeEnabled && IsAdmin)
            {
                ScheduleProxyBridgeReload(450);
            }
            NotifyStateChanged();
        }

        public void UpdateGlobalSettings(string rawProxyURL, ProxyBridgeProxyType pbType, bool enableDNS, bool autoResumeAfterTun)
        {
            string oldURL = Config.ProxyURL;
            ProxyBridgeProxyType oldType = Config.ProxyBridgeProxyType;
            bool oldDNS = Config.ProxyBridgeEnableDNS;

            string norm = ProxyURLParser.Normalize(rawProxyURL);
            Config.ProxyURL = string.IsNullOrEmpty(norm) ? "http://127.0.0.1:7897" : norm;
            Config.ProxyBridgeProxyType = pbType;
            Config.ProxyBridgeEnableDNS = enableDNS;
            Config.AutoResumeAfterTun = autoResumeAfterTun;
            SaveConfig();

            if (Config.ProxyBridgeEnabled && IsAdmin
                && (oldURL != Config.ProxyURL || oldType != pbType || oldDNS != enableDNS))
            {
                ScheduleProxyBridgeReload();
            }
            NotifyStateChanged();
        }

        public void RefreshLaunchAtLoginState()
        {
            IsLaunchAtLoginElevatedTask = LaunchAtLoginManager.IsElevatedTaskEnabled;
            LaunchAtLogin = IsLaunchAtLoginElevatedTask || LaunchAtLoginManager.IsEnabled;
        }

        public void UpdateLaunchAtLogin(bool enabled)
        {
            if (enabled && IsProxyBridgeInstalled && !IsAdmin)
            {
                // Auto-request UAC elevation so we can register the UAC-free HighestAvailable logon task directly
                TriggerRestartAsAdmin("--enable-autostart");
                RefreshLaunchAtLoginState();
                NotifyStateChanged();
                return;
            }

            string err;
            if (LaunchAtLoginManager.SetEnabled(enabled, out err))
            {
                RefreshLaunchAtLoginState();
                ShowToast(ToastKind.Success, enabled
                    ? (IsLaunchAtLoginElevatedTask ? "已开启开机自启（管理员免 UAC 模式）" : "已开启开机自动启动")
                    : "已关闭开机自动启动");
            }
            else
            {
                RefreshLaunchAtLoginState();
                ShowToast(ToastKind.Error, "设置开机启动失败：" + err);
            }
            NotifyStateChanged();
        }

        public void SaveConfig()
        {
            if (!_store.Save(Config) && !string.IsNullOrEmpty(_store.LastError))
            {
                DateTime now = DateTime.UtcNow;
                if ((now - _lastSaveErrorWarnUtc).TotalSeconds >= 10.0)
                {
                    _lastSaveErrorWarnUtc = now;
                    ShowToast(ToastKind.Warning, "配置保存失败：" + _store.LastError);
                }
            }
        }

        // ── Update Check & Auto-Update ───────────────────────────────────────

        private static double CurrentUnixSeconds()
        {
            return (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        }

        private const double ProxyBridgeUpdateIntervalSeconds = 259200.0; // 3 days

        private void MaybeRunScheduledUpdateCheck()
        {
            if (_disposed || !Config.AutoCheckUpdates) return;
            double now = CurrentUnixSeconds();
            if ((UpdateState == null || !UpdateState.IsBusy) && now - Config.LastUpdateCheckAt >= 86400.0)
            {
                CheckForUpdatesAsync(false);
            }
            MaybeRunScheduledProxyBridgeUpdateCheck();
        }

        private void MaybeRunScheduledProxyBridgeUpdateCheck()
        {
            if (_disposed || !Config.AutoCheckUpdates || !IsProxyBridgeInstalled) return;
            if (ProxyBridgeUpdateState != null && ProxyBridgeUpdateState.IsBusy) return;
            double now = CurrentUnixSeconds();
            if (now - Config.LastProxyBridgeUpdateCheckAt >= ProxyBridgeUpdateIntervalSeconds)
            {
                CheckProxyBridgeUpdateAsync(false);
            }
        }

        public void SetAutoCheckUpdates(bool enabled)
        {
            if (Config.AutoCheckUpdates == enabled) return;
            Config.AutoCheckUpdates = enabled;
            SaveConfig();
            NotifyStateChanged();
        }

        public void SkipAvailableUpdate()
        {
            if (UpdateState == null || UpdateState.Release == null) return;
            Config.SkippedUpdateVersion = UpdateState.Release.Version;
            SaveConfig();
            if (UpdateState.Kind == UpdateStateKind.Error)
            {
                UpdateState = UpdateState.Available(UpdateState.Release);
            }
            NotifyStateChanged();
            NotifyPreferredSize();
        }

        public void OpenUpdateReleaseNotes()
        {
            string url = (UpdateState != null && UpdateState.Release != null && !string.IsNullOrEmpty(UpdateState.Release.HtmlUrl))
                ? UpdateState.Release.HtmlUrl
                : AppUpdater.ReleasesPageUrl;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = url;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                ShowToast(ToastKind.Error, "无法打开浏览器：" + ex.Message);
            }
        }

        public void CheckForUpdatesAsync(bool manual)
        {
            if (_disposed) return;
            if (manual && IsProxyBridgeInstalled)
            {
                CheckProxyBridgeUpdateAsync(true);
            }
            if (UpdateState != null && UpdateState.IsBusy) return;

            UpdateReleaseInfo prevRelease = UpdateState != null ? UpdateState.Release : null;
            bool wasBannerVisible = ShowUpdateBanner;

            if (_updateCheckCts != null)
            {
                try { _updateCheckCts.Cancel(); } catch { }
            }
            CancellationTokenSource cts = new CancellationTokenSource();
            _updateCheckCts = cts;

            if (manual)
            {
                UpdateState = UpdateState.Checking(prevRelease);
                NotifyStateChanged();
                if (wasBannerVisible != ShowUpdateBanner) NotifyPreferredSize();
            }

            string currentVer = CurrentVersion;
            string proxyUrl = Config.ProxyURL;
            bool proxyOnline = ProxyStatus != null && ProxyStatus.IsOnline;

            Task.Run(async delegate()
            {
                UpdateCheckResult res = await AppUpdater.CheckForUpdatesAsync(currentVer, proxyUrl, proxyOnline, cts.Token);
                if (_disposed || cts.IsCancellationRequested) return;

                RunOnUI(delegate()
                {
                    if (_disposed) return;
                    // Do not overwrite an in-progress download
                    if (UpdateState != null && (UpdateState.Kind == UpdateStateKind.Downloading
                        || UpdateState.Kind == UpdateStateKind.Verifying
                        || UpdateState.Kind == UpdateStateKind.Installing))
                    {
                        return;
                    }

                    bool prevBanner = ShowUpdateBanner;
                    if (!string.IsNullOrEmpty(res.ErrorMessage))
                    {
                        if (manual)
                        {
                            UpdateState = UpdateState.Error(res.ErrorMessage, prevRelease);
                            NotifyStateChanged();
                            if (prevBanner != ShowUpdateBanner) NotifyPreferredSize();
                            ShowToast(ToastKind.Error, "检查更新失败：" + res.ErrorMessage);
                        }
                        return;
                    }

                    Config.LastUpdateCheckAt = CurrentUnixSeconds();
                    if (res.HasUpdate && res.Release != null)
                    {
                        if (manual && string.Equals(Config.SkippedUpdateVersion, res.Release.Version, StringComparison.OrdinalIgnoreCase))
                        {
                            Config.SkippedUpdateVersion = "";
                        }
                        SaveConfig();
                        UpdateState = UpdateState.Available(res.Release);
                        NotifyStateChanged();
                        if (prevBanner != ShowUpdateBanner) NotifyPreferredSize();
                        if (manual)
                        {
                            ShowToast(ToastKind.Info, "发现新版本 v" + res.Release.Version);
                        }
                    }
                    else
                    {
                        SaveConfig();
                        UpdateState = UpdateState.UpToDate();
                        NotifyStateChanged();
                        if (prevBanner != ShowUpdateBanner) NotifyPreferredSize();
                        if (manual)
                        {
                            ShowToast(ToastKind.Success, "当前已是最新版本 v" + CurrentVersion);
                        }
                    }
                });
            });
        }

        public void CheckProxyBridgeUpdateAsync(bool manual)
        {
            if (_disposed || !IsProxyBridgeInstalled) return;
            if (ProxyBridgeUpdateState != null && ProxyBridgeUpdateState.IsBusy) return;

            ProxyBridgeReleaseInfo prevRelease = ProxyBridgeUpdateState != null ? ProxyBridgeUpdateState.Release : null;

            if (_pbUpdateCheckCts != null)
            {
                try { _pbUpdateCheckCts.Cancel(); } catch { }
            }
            CancellationTokenSource cts = new CancellationTokenSource();
            _pbUpdateCheckCts = cts;

            if (manual)
            {
                ProxyBridgeController.InvalidateExecutablePathCache();
                ProxyBridgeVersion = ProxyBridgeController.GetInstalledVersion(Config.ProxyBridgeCustomDir);
                ProxyBridgeUpdateState = ProxyBridgeUpdateState.Checking(prevRelease);
                NotifyStateChanged();
            }

            string installedVer = ProxyBridgeVersion;
            string proxyUrl = Config.ProxyURL;
            bool proxyOnline = ProxyStatus != null && ProxyStatus.IsOnline;

            Task.Run(async delegate()
            {
                ProxyBridgeCheckResult res = await ProxyBridgeUpdater.CheckForUpdatesAsync(installedVer, proxyUrl, proxyOnline, cts.Token);
                if (_disposed || cts.IsCancellationRequested) return;

                RunOnUI(delegate()
                {
                    if (_disposed || !IsProxyBridgeInstalled) return;

                    switch (res.Status)
                    {
                        case ProxyBridgeCheckStatus.Failed:
                            if (manual)
                            {
                                ProxyBridgeUpdateState = ProxyBridgeUpdateState.Error(res.ErrorMessage, prevRelease);
                                NotifyStateChanged();
                            }
                            break;

                        case ProxyBridgeCheckStatus.UpToDate:
                            Config.LastProxyBridgeUpdateCheckAt = CurrentUnixSeconds();
                            SaveConfig();
                            ProxyBridgeUpdateState = ProxyBridgeUpdateState.UpToDate();
                            NotifyStateChanged();
                            break;

                        case ProxyBridgeCheckStatus.Available:
                            Config.LastProxyBridgeUpdateCheckAt = CurrentUnixSeconds();
                            SaveConfig();
                            ProxyBridgeUpdateState = ProxyBridgeUpdateState.Available(res.Release);
                            NotifyStateChanged();
                            break;

                        case ProxyBridgeCheckStatus.MajorVersionNotice:
                            Config.LastProxyBridgeUpdateCheckAt = CurrentUnixSeconds();
                            SaveConfig();
                            ProxyBridgeUpdateState = ProxyBridgeUpdateState.MajorVersionNotice(res.Release);
                            NotifyStateChanged();
                            break;
                    }
                });
            });
        }

        public void StartDownloadAndInstallUpdate()
        {
            if (_disposed || UpdateState == null || UpdateState.Release == null || UpdateState.IsBusy)
            {
                return;
            }

            UpdateReleaseInfo release = UpdateState.Release;
            bool prevBanner = ShowUpdateBanner;

            if (_updateDownloadCts != null)
            {
                try { _updateDownloadCts.Cancel(); } catch { }
            }
            CancellationTokenSource cts = new CancellationTokenSource();
            _updateDownloadCts = cts;

            UpdateState = UpdateState.Downloading(release, 0.0, 0, release.AssetSize);
            NotifyStateChanged();
            if (prevBanner != ShowUpdateBanner) NotifyPreferredSize();

            string proxyUrl = Config.ProxyURL;
            bool proxyOnline = ProxyStatus != null && ProxyStatus.IsOnline;
            string currentVer = CurrentVersion;

            Task.Run(async delegate()
            {
                try
                {
                    string downloadedExe = await AppUpdater.DownloadAndVerifyAsync(
                        release,
                        proxyUrl,
                        proxyOnline,
                        delegate(double pct, long downloaded, long total)
                        {
                            if (_disposed || cts.IsCancellationRequested) return;
                            RunOnUI(delegate()
                            {
                                if (_disposed || cts.IsCancellationRequested) return;
                                UpdateState = UpdateState.Downloading(release, pct, downloaded, total);
                                NotifyStateChanged();
                            });
                        },
                        delegate()
                        {
                            if (_disposed || cts.IsCancellationRequested) return;
                            RunOnUI(delegate()
                            {
                                if (_disposed || cts.IsCancellationRequested) return;
                                UpdateState = UpdateState.Verifying(release);
                                NotifyStateChanged();
                            });
                        },
                        cts.Token);

                    if (_disposed || cts.IsCancellationRequested)
                    {
                        AppUpdater.ScheduleTempCleanup(downloadedExe);
                        return;
                    }

                    RunOnUI(delegate()
                    {
                        if (_disposed) return;
                        UpdateState = UpdateState.Installing(release);
                        NotifyStateChanged();

                        string installErr;
                        bool launched = AppUpdater.LaunchSelfUpdateInstaller(
                            downloadedExe,
                            AppInstaller.CurrentExePath,
                            Process.GetCurrentProcess().Id,
                            currentVer,
                            out installErr);

                        if (launched)
                        {
                            TriggerQuit();
                        }
                        else
                        {
                            AppUpdater.ScheduleTempCleanup(downloadedExe);
                            UpdateState = UpdateState.Error(installErr, release);
                            NotifyStateChanged();
                            ShowToast(ToastKind.Error, "启动更新失败：" + installErr);
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    RunOnUI(delegate()
                    {
                        if (_disposed) return;
                        UpdateState = UpdateState.Available(release);
                        NotifyStateChanged();
                        ShowToast(ToastKind.Info, "已取消下载更新");
                    });
                }
                catch (Exception ex)
                {
                    RunOnUI(delegate()
                    {
                        if (_disposed) return;
                        UpdateState = UpdateState.Error(ex.Message, release);
                        NotifyStateChanged();
                        ShowToast(ToastKind.Error, "更新失败：" + ex.Message);
                    });
                }
            });
        }

        public void CancelUpdateDownload()
        {
            if (_updateDownloadCts != null)
            {
                try { _updateDownloadCts.Cancel(); } catch { }
            }
        }

        // ── App Launch / Restart / Quit ──────────────────────────────────────

        public void ActivateOrOpenApp(AppEntry entry)
        {
            if (AppLauncher.TryActivateApp(entry))
            {
                return;
            }

            // If ProxyBridge is installed, enabled, and elevated: launch normally so ProxyBridge handles traffic transparently
            if (IsProxyBridgeInstalled && Config.ProxyBridgeEnabled && IsAdmin)
            {
                Task.Run(async delegate()
                {
                    await ExecuteLaunchAsync(entry, false, false, false);
                });
            }
            else
            {
                RequestProxyLaunch(entry, false);
            }
        }

        public void OpenOrRestartApp(AppEntry entry)
        {
            bool useEnvProxy = !(IsProxyBridgeInstalled && Config.ProxyBridgeEnabled && IsAdmin && entry.IsProxyBridgeSelected);
            if (useEnvProxy)
            {
                RequestProxyLaunch(entry, true);
            }
            else
            {
                Task.Run(async delegate()
                {
                    await ExecuteLaunchAsync(entry, false, entry.IsRunning, false);
                });
            }
        }

        public void RequestProxyLaunch(AppEntry entry, bool restartIfRunning)
        {
            Task.Run(async delegate()
            {
                PerAppConfig perApp = GetPerAppConfig(entry.Path);
                string effectiveProxy = string.IsNullOrWhiteSpace(perApp.CustomProxyURL)
                    ? Config.ProxyURL
                    : perApp.CustomProxyURL;

                if (Config.WarnWhenProxyOffline)
                {
                    ProxyStatus probe = await ProxyProbe.CheckAsync(effectiveProxy);
                    if (string.Equals(effectiveProxy, Config.ProxyURL, StringComparison.OrdinalIgnoreCase))
                    {
                        RunOnUI(delegate()
                        {
                            ProxyStatus = probe;
                            Action<ProxyStatus> handler = ProxyStatusChanged;
                            if (handler != null) handler(probe);
                            NotifyStateChanged();
                        });
                    }
                    if (!probe.IsOnline)
                    {
                        RunOnUI(delegate()
                        {
                            PendingAlert = PendingActionAlert.ProxyOffline(entry, restartIfRunning);
                            NotifyStateChanged();
                            NotifyPreferredSize();
                        });
                        return;
                    }
                }

                await ExecuteLaunchAsync(entry, true, restartIfRunning, false);
            });
        }

        public async Task ExecuteLaunchAsync(AppEntry entry, bool useProxy, bool restartIfRunning, bool forceQuit)
        {
            RunOnUI(delegate() { BusyAppPath = entry.Path; NotifyStateChanged(); });
            try
            {
                PerAppConfig perApp = GetPerAppConfig(entry.Path);
                CompanionCleanupContext cleanupCtx = restartIfRunning
                    ? await CaptureCompanionCleanupContextAsync(entry.Path)
                    : null;
                bool wasRunning = entry.IsRunning;
                LaunchResult result = await AppLauncher.LaunchAsync(entry, useProxy, Config, perApp, restartIfRunning, forceQuit, cleanupCtx);

                RunOnUI(delegate()
                {
                    switch (result.Kind)
                    {
                        case LaunchResultKind.Launched:
                            RecordUsage(entry.Path);
                            if (useProxy)
                            {
                                _proxiedPaths.Add(entry.Path);
                                string verb = (restartIfRunning && wasRunning) ? "代理重启" : "代理启动";
                                ShowToast(ToastKind.Success, string.Format("已{0} {1}", verb, entry.Name));
                            }
                            else
                            {
                                _proxiedPaths.Remove(entry.Path);
                                bool isPB = IsProxyBridgeInstalled && Config.ProxyBridgeEnabled && IsAdmin && entry.IsProxyBridgeSelected;
                                string verb = (restartIfRunning && wasRunning) ? "重启" : "打开";
                                ShowToast(
                                    isPB ? ToastKind.Success : ToastKind.Info,
                                    isPB
                                        ? string.Format("已{0} {1}（由 ProxyBridge 接管代理）", verb, entry.Name)
                                        : string.Format("已直连{0} {1}", verb, entry.Name));
                            }
                            break;

                        case LaunchResultKind.TimeoutWaitingForQuit:
                            PendingAlert = PendingActionAlert.QuitTimedOut(entry, useProxy);
                            NotifyPreferredSize();
                            break;

                        case LaunchResultKind.Failed:
                            ShowToast(ToastKind.Error, string.Format("启动 {0} 失败：{1}", entry.Name, result.ErrorMessage));
                            break;
                    }
                });

                if (result.Kind == LaunchResultKind.Launched)
                {
                    await Task.Delay(350);
                    SyncRunningStatesAsync();

                    // Trigger an eager companion scan ~2.5s after launch so sidecars are discovered quickly
                    Task delayedScan = Task.Run(async delegate()
                    {
                        try
                        {
                            await Task.Delay(2500);
                            if (!_disposed) TriggerCompanionDiscoveryAsync();
                        }
                        catch { }
                    });
                    if (delayedScan == null) { }
                }
            }
            finally
            {
                RunOnUI(delegate() { BusyAppPath = null; NotifyStateChanged(); });
            }
        }

        public void DismissPendingAlert()
        {
            PendingAlert = null;
            NotifyStateChanged();
            NotifyPreferredSize();
        }

        public void QuitOnly(AppEntry entry)
        {
            QuitOnly(entry, false);
        }

        public void QuitOnly(AppEntry entry, bool force)
        {
            Task.Run(async delegate()
            {
                RunOnUI(delegate() { BusyAppPath = entry.Path; NotifyStateChanged(); });
                try
                {
                    CompanionCleanupContext cleanupCtx = await CaptureCompanionCleanupContextAsync(entry.Path);
                    bool exited = await AppLauncher.QuitAppAsync(entry, force, cleanupCtx);
                    RunOnUI(delegate()
                    {
                        if (exited)
                        {
                            _proxiedPaths.Remove(entry.Path);
                            SyncRunningStatesAsync();
                            ShowToast(ToastKind.Info, (force ? "已强制退出 " : "已退出 ") + entry.Name);
                        }
                        else if (!force)
                        {
                            PendingAlert = PendingActionAlert.QuitOnlyTimedOut(entry);
                            NotifyPreferredSize();
                        }
                        else
                        {
                            ShowToast(ToastKind.Warning, "无法终止 " + entry.Name + "（可能权限不足或受系统保护）");
                        }
                    });
                }
                finally
                {
                    RunOnUI(delegate() { BusyAppPath = null; NotifyStateChanged(); });
                }
            });
        }

        public void RevealInExplorer(AppEntry entry)
        {
            try
            {
                if (File.Exists(entry.Path))
                {
                    Process.Start("explorer.exe", "/select,\"" + entry.Path + "\"");
                }
            }
            catch { }
        }

        public void ShowToast(ToastKind kind, string text)
        {
            RunOnUI(delegate()
            {
                if (_toastCts != null)
                {
                    try { _toastCts.Cancel(); } catch { }
                }
                ToastMessage msg = new ToastMessage(kind, text);
                Toast = msg;
                NotifyStateChanged();

                CancellationTokenSource cts = new CancellationTokenSource();
                _toastCts = cts;
                Task.Run(async delegate()
                {
                    try
                    {
                        await Task.Delay(3800, cts.Token);
                        if (!cts.IsCancellationRequested)
                        {
                            RunOnUI(delegate()
                            {
                                if (Toast != null && Toast.Id == msg.Id)
                                {
                                    Toast = null;
                                    NotifyStateChanged();
                                }
                            });
                        }
                    }
                    catch (TaskCanceledException) { }
                });
            });
        }

        public void StopProxyBridgeForTermination()
        {
            CancelPendingReload();
            _pbController.StopSyncForTermination();
        }

        public void Dispose()
        {
            _disposed = true;
            try { NetworkChange.NetworkAddressChanged -= OnNetworkChanged; } catch { }
            try { NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged; } catch { }
            _runningPollTimer.Stop();
            _tunPollTimer.Stop();
            _updatePollTimer.Stop();
            _companionPollTimer.Stop();
            CancelPendingReload();
            CancelPendingTunAutoResume();
            if (_updateCheckCts != null)
            {
                try { _updateCheckCts.Cancel(); } catch { }
            }
            if (_pbUpdateCheckCts != null)
            {
                try { _pbUpdateCheckCts.Cancel(); } catch { }
            }
            if (_updateDownloadCts != null)
            {
                try { _updateDownloadCts.Cancel(); } catch { }
            }
            if (_tunDebounceCts != null)
            {
                try { _tunDebounceCts.Cancel(); } catch { }
            }
            if (_toastCts != null)
            {
                try { _toastCts.Cancel(); } catch { }
            }
            if (_startupRescanCts != null)
            {
                try { _startupRescanCts.Cancel(); } catch { }
            }
            _pbController.Dispose();
        }

        private void RunOnUI(Action action)
        {
            if (_dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                _dispatcher.BeginInvoke(action);
            }
        }

        private void NotifyStateChanged()
        {
            Action handler = StateChanged;
            if (handler != null) handler();
        }

        private static bool ContainsPath(List<string> list, string target)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], target, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static void AddUniquePath(List<string> list, string path)
        {
            if (!ContainsPath(list, path)) list.Add(path);
        }

        private static void RemovePath(List<string> list, string target)
        {
            list.RemoveAll(delegate(string p)
            {
                return string.Equals(p, target, StringComparison.OrdinalIgnoreCase);
            });
        }
    }
}
