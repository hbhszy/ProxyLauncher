using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using WpfApp = System.Windows.Application;
using WpfSize = System.Windows.Size;

namespace ProxyLauncher
{
    public sealed class PopoverWindow : Window
    {
        private readonly AppViewModel _vm;
        private readonly PopoverRootControl _root;
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;

        public PopoverWindow(AppViewModel vm)
        {
            _vm = vm;
            _root = new PopoverRootControl(vm);

            Title = "ProxyLauncher";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            SizeToContent = SizeToContent.Manual;
            Background = _root.Background;
            Content = _root;

            WpfSize initial = _vm.PreferredPopoverSize;
            Width = initial.Width;
            Height = initial.Height;

            _vm.PreferredSizeChanged += OnPreferredSizeChanged;

            SourceInitialized += delegate(object s, EventArgs e)
            {
                Win32Interop.ApplyWin11WindowStyle(this, _root.IsDarkTheme);
                PositionNearTray(false);
            };

            Deactivated += delegate(object s, EventArgs e)
            {
                if (_vm.IsModalDialogOpen) return;
                _lastDeactivatedUtc = DateTime.UtcNow;
                HidePopover();
            };

            PreviewKeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    if (_vm.ActiveScreen.Kind == ActiveScreenKind.Logs)
                    {
                        _vm.NavigateTo(ActiveScreen.Settings());
                    }
                    else if (_vm.ActiveScreen.Kind != ActiveScreenKind.Apps)
                    {
                        _vm.NavigateTo(ActiveScreen.Apps());
                    }
                    else
                    {
                        HidePopover();
                    }
                }
            };
        }

        public bool WasJustDeactivated()
        {
            return (DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 220;
        }

        public void RefreshTheme()
        {
            _root.RefreshTheme();
            Background = _root.Background;
            Win32Interop.ApplyWin11WindowStyle(this, _root.IsDarkTheme);
        }

        public void ShowPopover(bool anchorToCursor)
        {
            WpfSize target = _vm.PreferredPopoverSize;
            if (Math.Abs(Width - target.Width) > 0.5) Width = target.Width;
            if (Math.Abs(Height - target.Height) > 0.5) Height = target.Height;

            bool hadSource = PresentationSource.FromVisual(this) != null;
            if (hadSource)
            {
                PositionNearTray(anchorToCursor);
            }

            if (!IsVisible)
            {
                Show();
            }

            if (!hadSource)
            {
                PositionNearTray(anchorToCursor);
            }

            Activate();
            Focus();

            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(delegate() { _vm.OnPopoverOpened(); }));
        }

        public void HidePopover()
        {
            if (IsVisible)
            {
                Hide();
                _vm.OnPopoverClosed();
            }
        }

        public void TogglePopover()
        {
            if (IsVisible)
            {
                HidePopover();
            }
            else
            {
                ShowPopover(true);
            }
        }

        private void OnPreferredSizeChanged(WpfSize newSize)
        {
            Width = newSize.Width;
            Height = newSize.Height;
            if (IsVisible)
            {
                PositionNearTray(false);
            }
        }

        private void PositionNearTray(bool useCursorScreen)
        {
            try
            {
                Screen screen = useCursorScreen
                    ? Screen.FromPoint(System.Windows.Forms.Cursor.Position)
                    : Screen.PrimaryScreen;
                Rectangle wa = screen.WorkingArea;

                double scaleX = 1.0;
                double scaleY = 1.0;
                PresentationSource source = PresentationSource.FromVisual(this);
                if (source != null && source.CompositionTarget != null)
                {
                    System.Windows.Media.Matrix m = source.CompositionTarget.TransformFromDevice;
                    scaleX = m.M11;
                    scaleY = m.M22;
                }

                double workLeft = wa.Left * scaleX;
                double workTop = wa.Top * scaleY;
                double workRight = wa.Right * scaleX;
                double workBottom = wa.Bottom * scaleY;

                const double margin = 12.0;
                double left = workRight - Width - margin;
                double top = workBottom - Height - margin;

                if (left < workLeft + margin) left = workLeft + margin;
                if (top < workTop + margin) top = workTop + margin;

                Left = left;
                Top = top;
            }
            catch { }
        }
    }

    internal static class TrayIconRenderer
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon RenderTrayIcon(ProxyStatusKind status)
        {
            bool darkTaskbar = Win32Interop.IsSystemTrayDarkTheme();
            System.Drawing.Color fg = darkTaskbar
                ? System.Drawing.Color.FromArgb(245, 245, 245)
                : System.Drawing.Color.FromArgb(28, 28, 32);

            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);

                if (status == ProxyStatusKind.Invalid)
                {
                    using (System.Drawing.Pen pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(245, 158, 11), 2.6f))
                    {
                        pen.LineJoin = LineJoin.Round;
                        System.Drawing.PointF[] tri = new System.Drawing.PointF[]
                        {
                            new System.Drawing.PointF(16, 4),
                            new System.Drawing.PointF(28, 26),
                            new System.Drawing.PointF(4, 26)
                        };
                        g.DrawPolygon(pen, tri);
                        g.DrawLine(pen, 16, 12, 16, 19);
                        using (System.Drawing.Brush b = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(245, 158, 11)))
                        {
                            g.FillEllipse(b, 14.5f, 21.5f, 3, 3);
                        }
                    }
                }
                else
                {
                    using (System.Drawing.Pen pen = new System.Drawing.Pen(fg, 2.2f))
                    {
                        g.DrawEllipse(pen, 4, 4, 24, 24);
                        g.DrawEllipse(pen, 10, 4, 12, 24);
                        g.DrawLine(pen, 4, 16, 28, 16);
                    }

                    if (status == ProxyStatusKind.Online)
                    {
                        using (System.Drawing.Brush ring = new System.Drawing.SolidBrush(darkTaskbar ? System.Drawing.Color.FromArgb(24, 24, 24) : System.Drawing.Color.White))
                        using (System.Drawing.Brush dot = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(34, 197, 94)))
                        {
                            g.FillEllipse(ring, 19, 19, 12, 12);
                            g.FillEllipse(dot, 21, 21, 8, 8);
                        }
                    }
                    else if (status == ProxyStatusKind.Offline)
                    {
                        using (System.Drawing.Pen slash = new System.Drawing.Pen(System.Drawing.Color.FromArgb(245, 158, 11), 3.0f))
                        {
                            slash.StartCap = LineCap.Round;
                            slash.EndCap = LineCap.Round;
                            g.DrawLine(slash, 5, 27, 27, 5);
                        }
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
    }

    public sealed class ProxyLauncherApp : WpfApp
    {
        private const string MutexName = @"Local\ProxyLauncher_SingleInstance_Mutex";
        private const string ShowEventName = @"Local\ProxyLauncher_ShowPopover_Event";

        private Mutex _instanceMutex;
        private EventWaitHandle _showEvent;
        private EventWaitHandle _quitEvent;
        private CancellationTokenSource _ipcCts;
        private AppViewModel _vm;
        private PopoverWindow _popover;
        private NotifyIcon _trayIcon;
        private Icon _currentTrayIconHandle;
        private ProxyStatusKind? _lastTrayStatusKind;
        private bool? _lastTrayDarkTaskbar;
        private string _lastTrayTip;
        private bool _startMinimized;
        private bool _enableAutostartOnLaunch;
        private string _updatedFromVersion;
        private bool _isShuttingDown;

        [STAThread]
        public static void Main(string[] args)
        {
            // Clear polluted Electron/Node env vars inherited from parent shells
            Environment.SetEnvironmentVariable("ELECTRON_RUN_AS_NODE", null);
            Environment.SetEnvironmentVariable("ELECTRON_NO_ASAR", null);
            Environment.SetEnvironmentVariable("NODE_OPTIONS", null);

            bool startMinimized = false;
            bool elevatedHandoff = false;
            bool noAutoElevate = false;
            bool enableAutostartOnLaunch = false;
            bool cmdQuit = false;
            bool cmdInstall = false;
            bool cmdUninstall = false;
            bool cmdRemoveAutostartTask = false;
            bool cmdQuiet = false;
            bool cmdNoLaunch = false;
            bool cmdPurgeConfig = false;
            string applyUpdateTarget = null;
            int waitPid = 0;
            string prevVersion = "";
            bool applyUpdateDeElevate = false;
            string cleanupUpdatePath = null;
            string updatedFromVersion = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(args[i], "--silent", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                    else if (string.Equals(args[i], "--elevated-handoff", StringComparison.OrdinalIgnoreCase))
                    {
                        elevatedHandoff = true;
                    }
                    else if (string.Equals(args[i], "--no-auto-elevate", StringComparison.OrdinalIgnoreCase))
                    {
                        noAutoElevate = true;
                    }
                    else if (string.Equals(args[i], "--enable-autostart", StringComparison.OrdinalIgnoreCase))
                    {
                        enableAutostartOnLaunch = true;
                    }
                    else if (string.Equals(args[i], "--quit", StringComparison.OrdinalIgnoreCase))
                    {
                        cmdQuit = true;
                    }
                    else if (string.Equals(args[i], "--install", StringComparison.OrdinalIgnoreCase))
                    {
                        cmdInstall = true;
                    }
                    else if (string.Equals(args[i], "--uninstall", StringComparison.OrdinalIgnoreCase))
                    {
                        cmdUninstall = true;
                    }
                    else if (string.Equals(args[i], "--remove-autostart-task", StringComparison.OrdinalIgnoreCase))
                    {
                        cmdRemoveAutostartTask = true;
                    }
                    else if (string.Equals(args[i], "--quiet", StringComparison.OrdinalIgnoreCase))
                    {
                        cmdQuiet = true;
                    }
                    else if (string.Equals(args[i], "--no-launch", StringComparison.OrdinalIgnoreCase))
                    {
                        cmdNoLaunch = true;
                    }
                    else if (string.Equals(args[i], "--purge-config", StringComparison.OrdinalIgnoreCase))
                    {
                        cmdPurgeConfig = true;
                    }
                    else if (string.Equals(args[i], "--apply-update", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        applyUpdateTarget = args[++i];
                    }
                    else if (string.Equals(args[i], "--wait-pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int parsedPid;
                        if (int.TryParse(args[++i], out parsedPid)) waitPid = parsedPid;
                    }
                    else if (string.Equals(args[i], "--prev-version", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        prevVersion = args[++i];
                    }
                    else if (string.Equals(args[i], "--de-elevate", StringComparison.OrdinalIgnoreCase))
                    {
                        applyUpdateDeElevate = true;
                    }
                    else if (string.Equals(args[i], "--cleanup-update", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        cleanupUpdatePath = args[++i];
                    }
                    else if (string.Equals(args[i], "--updated-from", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        updatedFromVersion = args[++i];
                    }
                }
            }

            if (!string.IsNullOrEmpty(applyUpdateTarget))
            {
                Environment.ExitCode = AppUpdater.RunApplyUpdate(applyUpdateTarget, waitPid, prevVersion, applyUpdateDeElevate);
                return;
            }

            if (!string.IsNullOrEmpty(cleanupUpdatePath))
            {
                AppUpdater.ScheduleTempCleanup(cleanupUpdatePath);
            }

            if (cmdRemoveAutostartTask)
            {
                Environment.ExitCode = LaunchAtLoginManager.RemoveScheduledTaskOnly() ? 0 : 1;
                return;
            }

            if (cmdQuit)
            {
                bool blockedByElevation;
                bool ok = AppInstaller.SignalQuitAndWait(5000, out blockedByElevation);
                Environment.ExitCode = ok ? 0 : (blockedByElevation ? 2 : 1);
                return;
            }

            if (cmdInstall)
            {
                string installErr;
                bool ok = AppInstaller.InstallSelf(!cmdNoLaunch, out installErr);
                if (!ok && !cmdQuiet)
                {
                    System.Windows.MessageBox.Show(
                        "安装 ProxyLauncher 失败：\n\n" + installErr,
                        "安装失败",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                Environment.ExitCode = ok ? 0 : 1;
                return;
            }

            if (cmdUninstall)
            {
                Environment.ExitCode = AppInstaller.RunInteractiveUninstall(cmdQuiet, cmdPurgeConfig);
                return;
            }

            bool createdNew;
            Mutex mutex = CreateOrOpenUserMutex(out createdNew);

            if (!createdNew && elevatedHandoff)
            {
                // Wait briefly for the previous non-elevated instance to release the mutex
                try
                {
                    createdNew = mutex != null && mutex.WaitOne(3500);
                }
                catch (AbandonedMutexException)
                {
                    createdNew = true;
                }
            }

            if (!createdNew)
            {
                // Signal existing instance to pop open!
                SignalExistingInstance();
                if (mutex != null) mutex.Dispose();
                return;
            }

            // Auto-pop Windows UAC on startup when ProxyBridge is installed & enabled,
            // so the user never has to manually click "Restart as Administrator" every time!
            if (!Win32Interop.IsRunningAsAdmin() && !noAutoElevate)
            {
                try
                {
                    ConfigStore preStore = new ConfigStore();
                    ProxyConfig preCfg = preStore.Load();
                    if (preCfg.ProxyBridgeEnabled && ProxyBridgeController.IsInstalled(preCfg.ProxyBridgeCustomDir))
                    {
                        // Release mutex before spawning elevated child so child takes over cleanly
                        try { mutex.ReleaseMutex(); } catch { }
                        mutex.Dispose();

                        string childArgs = "--elevated-handoff" + (startMinimized ? " --minimized" : "");
                        if (!string.IsNullOrEmpty(updatedFromVersion))
                        {
                            childArgs = childArgs + " --updated-from " + ProxyURLParser.QuoteWindowsArg(updatedFromVersion);
                        }
                        if (Win32Interop.LaunchSelfAsAdmin(childArgs))
                        {
                            return;
                        }

                        // User declined UAC (or elevation unavailable): re-acquire mutex and continue in standard mode
                        mutex = CreateOrOpenUserMutex(out createdNew);
                        if (!createdNew)
                        {
                            if (mutex != null) mutex.Dispose();
                            return;
                        }
                    }
                }
                catch { }
            }

            ProxyLauncherApp app = new ProxyLauncherApp();
            app._instanceMutex = mutex;
            app._startMinimized = startMinimized;
            app._enableAutostartOnLaunch = enableAutostartOnLaunch;
            app._updatedFromVersion = updatedFromVersion;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.Run();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _vm = new AppViewModel(Dispatcher);
            _popover = new PopoverWindow(_vm);

            _vm.ProxyStatusChanged += delegate(ProxyStatus status)
            {
                UpdateTrayIcon(status);
            };
            _vm.TrayNotificationRequested += delegate(string title, string message, bool isWarning)
            {
                ShowTrayNotification(title, message, isWarning);
            };
            _vm.RequestRestartAsAdmin += OnRequestRestartAsAdmin;
            _vm.RequestInstallToLocal += OnRequestInstallToLocal;
            _vm.RequestUninstall += OnRequestUninstall;
            _vm.RequestQuit += delegate() { PerformShutdown(); };

            if (_enableAutostartOnLaunch && _vm.IsAdmin)
            {
                _vm.UpdateLaunchAtLogin(true);
            }

            SetupTrayIcon();
            StartShowPopoverListener();

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            SessionEnding += delegate(object s, SessionEndingCancelEventArgs ev) { CleanupBeforeExit(); };

            if (!_startMinimized)
            {
                // Briefly delay and pop open once on first launch, matching macOS UX
                Task.Run(delegate()
                {
                    Thread.Sleep(350);
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (!_isShuttingDown && _popover != null)
                        {
                            _popover.ShowPopover(false);
                        }
                    }));
                });
            }

            if (!string.IsNullOrEmpty(_updatedFromVersion))
            {
                Task.Run(delegate()
                {
                    Thread.Sleep(600);
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (!_isShuttingDown && _vm != null)
                        {
                            _vm.ShowToast(ToastKind.Success, "已更新至 v" + _vm.CurrentVersion);
                        }
                    }));
                });
            }
        }

        private void SetupTrayIcon()
        {
            _trayIcon = new NotifyIcon();
            _trayIcon.Visible = true;
            UpdateTrayIcon(ProxyStatus.Checking());

            _trayIcon.MouseUp += delegate(object s, System.Windows.Forms.MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        if (_popover == null) return;
                        if (_popover.WasJustDeactivated()) return;
                        _popover.TogglePopover();
                    }));
                }
                else if (e.Button == MouseButtons.Right)
                {
                    Dispatcher.BeginInvoke(new Action(ShowTrayContextMenu));
                }
            };
        }

        private void UpdateTrayIcon(ProxyStatus status)
        {
            if (_trayIcon == null) return;
            try
            {
                bool darkTaskbar = Win32Interop.IsSystemTrayDarkTheme();
                if (!_lastTrayStatusKind.HasValue || _lastTrayStatusKind.Value != status.Kind
                    || !_lastTrayDarkTaskbar.HasValue || _lastTrayDarkTaskbar.Value != darkTaskbar)
                {
                    Icon next = TrayIconRenderer.RenderTrayIcon(status.Kind);
                    Icon prev = _currentTrayIconHandle;
                    _currentTrayIconHandle = next;
                    _trayIcon.Icon = next;
                    if (prev != null) prev.Dispose();
                    _lastTrayStatusKind = status.Kind;
                    _lastTrayDarkTaskbar = darkTaskbar;
                }

                string tip = "ProxyLauncher · " + status.Label;
                if (tip.Length > 63) tip = tip.Substring(0, 63);
                if (!string.Equals(_lastTrayTip, tip, StringComparison.Ordinal))
                {
                    _trayIcon.Text = tip;
                    _lastTrayTip = tip;
                }
            }
            catch { }
        }

        private void ShowTrayNotification(string title, string message, bool isWarning)
        {
            if (_trayIcon == null || _isShuttingDown) return;
            try
            {
                _trayIcon.BalloonTipTitle = string.IsNullOrEmpty(title) ? "ProxyLauncher" : title;
                _trayIcon.BalloonTipText = message ?? "";
                _trayIcon.BalloonTipIcon = isWarning ? ToolTipIcon.Warning : ToolTipIcon.Info;
                _trayIcon.ShowBalloonTip(5000);
            }
            catch { }
        }

        private void ShowTrayContextMenu()
        {
            if (_popover != null) _popover.HidePopover();

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem statusItem = new ToolStripMenuItem(_vm.ProxyStatus.Label);
            statusItem.Enabled = false;
            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem openItem = new ToolStripMenuItem("打开 ProxyLauncher");
            openItem.Click += delegate(object s, EventArgs e)
            {
                if (_popover != null) _popover.ShowPopover(true);
            };
            menu.Items.Add(openItem);

            if (_vm.IsProxyBridgeInstalled)
            {
                string toggleText = _vm.Config.ProxyBridgeEnabled ? "暂停系统级分流" : "开启系统级分流";
                ToolStripMenuItem toggleItem = new ToolStripMenuItem(toggleText);
                toggleItem.Click += delegate(object s, EventArgs e)
                {
                    _vm.SetProxyBridgeMasterEnabled(!_vm.Config.ProxyBridgeEnabled);
                };
                menu.Items.Add(toggleItem);

                if (!_vm.IsAdmin)
                {
                    ToolStripMenuItem adminItem = new ToolStripMenuItem("以管理员权限重启");
                    adminItem.Click += delegate(object s, EventArgs e) { OnRequestRestartAsAdmin(""); };
                    menu.Items.Add(adminItem);
                }
            }

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem quitItem = new ToolStripMenuItem("退出 ProxyLauncher");
            quitItem.Click += delegate(object s, EventArgs e) { PerformShutdown(); };
            menu.Items.Add(quitItem);

            _trayIcon.ContextMenuStrip = menu;
            // Use WinForms NotifyIcon's internal ShowContextMenu so it tracks taskbar & closes cleanly on click-away
            try
            {
                System.Reflection.MethodInfo mi = typeof(NotifyIcon).GetMethod(
                    "ShowContextMenu",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (mi != null)
                {
                    mi.Invoke(_trayIcon, null);
                }
                else
                {
                    menu.Show(System.Windows.Forms.Cursor.Position);
                }
            }
            catch
            {
                menu.Show(System.Windows.Forms.Cursor.Position);
            }
        }

        private static Mutex CreateOrOpenUserMutex(out bool createdNew)
        {
            createdNew = false;
            try
            {
                SecurityIdentifier userSid = WindowsIdentity.GetCurrent().User;
                MutexSecurity sec = new MutexSecurity();
                sec.AddAccessRule(new MutexAccessRule(userSid, MutexRights.FullControl, AccessControlType.Allow));
                return new Mutex(true, MutexName, out createdNew, sec);
            }
            catch (UnauthorizedAccessException)
            {
                createdNew = false;
                return null;
            }
            catch
            {
                try
                {
                    return new Mutex(true, MutexName, out createdNew);
                }
                catch
                {
                    createdNew = false;
                    return null;
                }
            }
        }

        private static void SignalExistingInstance()
        {
            try
            {
                EventWaitHandle existingEvent;
                if (EventWaitHandle.TryOpenExisting(ShowEventName, EventWaitHandleRights.Modify, out existingEvent))
                {
                    existingEvent.Set();
                    existingEvent.Dispose();
                }
            }
            catch { }
        }

        private void StartShowPopoverListener()
        {
            try
            {
                SecurityIdentifier userSid = WindowsIdentity.GetCurrent().User;
                EventWaitHandleSecurity sec = new EventWaitHandleSecurity();
                sec.AddAccessRule(new EventWaitHandleAccessRule(userSid, EventWaitHandleRights.FullControl, AccessControlType.Allow));
                bool createdShow;
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName, out createdShow, sec);
                bool createdQuit;
                _quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppInstaller.QuitEventName, out createdQuit, sec);
                _ipcCts = new CancellationTokenSource();
                CancellationToken token = _ipcCts.Token;

                Task.Run(delegate()
                {
                    WaitHandle[] handles = new WaitHandle[] { _showEvent, _quitEvent, token.WaitHandle };
                    while (!token.IsCancellationRequested)
                    {
                        int signaled = WaitHandle.WaitAny(handles);
                        if (signaled == 0 && !token.IsCancellationRequested)
                        {
                            Dispatcher.BeginInvoke(new Action(delegate()
                            {
                                if (!_isShuttingDown && _popover != null)
                                {
                                    _popover.ShowPopover(false);
                                }
                            }));
                        }
                        else if (signaled == 1 && !token.IsCancellationRequested)
                        {
                            Dispatcher.BeginInvoke(new Action(delegate()
                            {
                                PerformShutdown();
                            }));
                            break;
                        }
                        else
                        {
                            break;
                        }
                    }
                });
            }
            catch { }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General)
            {
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    if (_popover != null) _popover.RefreshTheme();
                    if (_vm != null) UpdateTrayIcon(_vm.ProxyStatus);
                }));
            }
        }

        private void OnRequestRestartAsAdmin(string extraArgs)
        {
            string args = "--elevated-handoff";
            if (!string.IsNullOrWhiteSpace(extraArgs))
            {
                args = args + " " + extraArgs.Trim();
            }
            if (Win32Interop.LaunchSelfAsAdmin(args))
            {
                PerformShutdown();
            }
            else
            {
                _vm.ShowToast(ToastKind.Warning, "已取消管理员提权");
            }
        }

        private void OnRequestInstallToLocal()
        {
            string err;
            if (AppInstaller.InstallFromRunningInstance(out err))
            {
                PerformShutdown();
            }
            else
            {
                _vm.ShowToast(ToastKind.Error, "安装失败：" + err);
            }
        }

        private void OnRequestUninstall()
        {
            try
            {
                if (_popover != null) _popover.HidePopover();
                string exe = AppInstaller.CurrentExePath;
                if (string.IsNullOrEmpty(exe)) return;
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = "--uninstall";
                psi.UseShellExecute = true;
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex)
            {
                _vm.ShowToast(ToastKind.Error, "启动卸载程序失败：" + ex.Message);
            }
        }

        private void PerformShutdown()
        {
            CleanupBeforeExit();
            Shutdown(0);
        }

        private void CleanupBeforeExit()
        {
            if (_isShuttingDown) return;
            _isShuttingDown = true;

            try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }

            if (_ipcCts != null)
            {
                try { _ipcCts.Cancel(); } catch { }
                _ipcCts = null;
            }
            if (_showEvent != null)
            {
                try { _showEvent.Dispose(); } catch { }
                _showEvent = null;
            }
            if (_quitEvent != null)
            {
                try { _quitEvent.Dispose(); } catch { }
                _quitEvent = null;
            }
            if (_vm != null)
            {
                try { _vm.StopProxyBridgeForTermination(); } catch { }
                try { _vm.Dispose(); } catch { }
            }
            if (_trayIcon != null)
            {
                try
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                }
                catch { }
                _trayIcon = null;
            }
            if (_currentTrayIconHandle != null)
            {
                try { _currentTrayIconHandle.Dispose(); } catch { }
                _currentTrayIconHandle = null;
            }
            if (_instanceMutex != null)
            {
                try { _instanceMutex.ReleaseMutex(); } catch { }
                try { _instanceMutex.Dispose(); } catch { }
                _instanceMutex = null;
            }
        }
    }
}
