using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ProxyLauncher
{
    public sealed class ShellLinkInfo
    {
        public string TargetPath { get; set; }
        public string Arguments { get; set; }
        public string WorkingDirectory { get; set; }
        public string IconPath { get; set; }
        public int IconIndex { get; set; }
        public string Description { get; set; }
    }

    public static class Win32Interop
    {
        // ── Admin / Elevation ────────────────────────────────────────────────

        private static bool? _cachedIsAdmin;

        public static bool IsRunningAsAdmin()
        {
            if (_cachedIsAdmin.HasValue) return _cachedIsAdmin.Value;
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(id);
                    bool isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
                    _cachedIsAdmin = isAdmin;
                    return isAdmin;
                }
            }
            catch
            {
                _cachedIsAdmin = false;
                return false;
            }
        }

        public static bool LaunchSelfAsAdmin(string arguments)
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = arguments ?? "";
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // ── Windows Theme Detection ──────────────────────────────────────────

        public static bool IsAppsDarkTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int) return ((int)val) == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool IsSystemTrayDarkTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("SystemUsesLightTheme");
                        if (val is int) return ((int)val) == 0;
                    }
                }
            }
            catch { }
            return true;
        }

        // ── DWM Win11 Rounded Corners & Dark Mode ────────────────────────────

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyWin11WindowStyle(Window window, bool darkMode)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int corner = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
                int dark = darkMode ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            }
            catch { }
        }

        // ── Short Path (8.3) for ANSI CLI Safety ─────────────────────────────

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetShortPathNameW(string lpszLongPath, StringBuilder lpszShortPath, uint cchBuffer);

        public static string GetAnsiSafePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try
            {
                byte[] ansi = Encoding.Default.GetBytes(path);
                string roundTrip = Encoding.Default.GetString(ansi);
                if (string.Equals(roundTrip, path, StringComparison.Ordinal))
                {
                    return path;
                }
                StringBuilder sb = new StringBuilder(1024);
                uint len = GetShortPathNameW(path, sb, (uint)sb.Capacity);
                if (len > 0 && len < sb.Capacity)
                {
                    return sb.ToString();
                }
            }
            catch { }
            return path;
        }

        // ── Process Image Path (Works Across Privileges) ─────────────────────

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public static string GetProcessImagePath(int pid)
        {
            if (pid <= 4) return null;
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return null;
            try
            {
                int capacity = 1024;
                StringBuilder sb = new StringBuilder(capacity);
                if (QueryFullProcessImageNameW(hProc, 0, sb, ref capacity) && capacity > 0)
                {
                    return sb.ToString(0, capacity);
                }
                return null;
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        // ── Window Activation (Bring Running App to Foreground) ──────────────

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(uint dwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLengthW(IntPtr hWnd);

        private const int SW_RESTORE = 9;
        private const int SW_SHOW = 5;
        private const uint GW_OWNER = 4;

        public static bool ActivateAnyWindowForPids(HashSet<int> pids)
        {
            if (pids == null || pids.Count == 0) return false;
            IntPtr bestHwnd = IntPtr.Zero;
            uint bestPid = 0;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd)) return true;
                if (GetWindow(hWnd, GW_OWNER) != IntPtr.Zero) return true;
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (!pids.Contains((int)pid)) return true;

                if (bestHwnd == IntPtr.Zero || GetWindowTextLengthW(hWnd) > 0)
                {
                    bestHwnd = hWnd;
                    bestPid = pid;
                    if (GetWindowTextLengthW(hWnd) > 0) return false;
                }
                return true;
            }, IntPtr.Zero);

            if (bestHwnd == IntPtr.Zero) return false;

            if (IsIconic(bestHwnd))
            {
                ShowWindow(bestHwnd, SW_RESTORE);
            }
            else
            {
                ShowWindow(bestHwnd, SW_SHOW);
            }
            AllowSetForegroundWindow(bestPid);
            SetForegroundWindow(bestHwnd);
            return true;
        }

        public static bool HasAnyVisibleWindowForPids(HashSet<int> pids)
        {
            if (pids == null || pids.Count == 0) return false;
            bool found = false;
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd)) return true;
                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (!pids.Contains((int)pid)) return true;
                if (GetWindow(hWnd, GW_OWNER) == IntPtr.Zero || GetWindowTextLengthW(hWnd) > 0)
                {
                    found = true;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // ── De-elevated Process Launch via Explorer Shell Token ──────────────

        private const uint PROCESS_QUERY_INFORMATION = 0x0400;
        private const uint TOKEN_DUPLICATE = 0x0002;
        private const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
        private const uint TOKEN_QUERY = 0x0008;
        private const uint TOKEN_ADJUST_DEFAULT = 0x0080;
        private const uint TOKEN_ADJUST_SESSIONID = 0x0100;
        private const int SecurityImpersonation = 2;
        private const int TokenPrimary = 1;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const uint LOGON_WITH_PROFILE = 0x00000001;

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(
            IntPtr hExistingToken,
            uint dwDesiredAccess,
            IntPtr lpTokenAttributes,
            int ImpersonationLevel,
            int TokenType,
            out IntPtr phNewToken);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessWithTokenW(
            IntPtr hToken,
            uint dwLogonFlags,
            string lpApplicationName,
            string lpCommandLine,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        private static byte[] BuildUnicodeEnvironmentBlock(Dictionary<string, string> env)
        {
            List<string> keys = new List<string>(env.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                if (string.IsNullOrEmpty(k)) continue;
                string v = env[k] ?? "";
                sb.Append(k);
                sb.Append('=');
                sb.Append(v);
                sb.Append('\0');
            }
            sb.Append('\0');
            return Encoding.Unicode.GetBytes(sb.ToString());
        }

        public static bool TryLaunchDeElevated(
            string exePath,
            string arguments,
            string workingDirectory,
            Dictionary<string, string> environment,
            out string errorMessage)
        {
            errorMessage = "";
            IntPtr shellWnd = GetShellWindow();
            if (shellWnd == IntPtr.Zero) return false;

            uint shellPid;
            GetWindowThreadProcessId(shellWnd, out shellPid);
            if (shellPid == 0) return false;

            IntPtr hShellProc = OpenProcess(PROCESS_QUERY_INFORMATION, false, (int)shellPid);
            if (hShellProc == IntPtr.Zero) return false;

            IntPtr hShellToken = IntPtr.Zero;
            IntPtr hPrimaryToken = IntPtr.Zero;
            IntPtr envPtr = IntPtr.Zero;

            try
            {
                if (!OpenProcessToken(hShellProc, TOKEN_DUPLICATE, out hShellToken))
                    return false;

                uint access = TOKEN_QUERY | TOKEN_ASSIGN_PRIMARY | TOKEN_DUPLICATE | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID;
                if (!DuplicateTokenEx(hShellToken, access, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out hPrimaryToken))
                    return false;

                string cmdLine = ProxyURLParser.QuoteWindowsArg(exePath);
                if (!string.IsNullOrWhiteSpace(arguments))
                {
                    cmdLine = cmdLine + " " + arguments;
                }

                byte[] envBytes = BuildUnicodeEnvironmentBlock(environment);
                envPtr = Marshal.AllocHGlobal(envBytes.Length);
                Marshal.Copy(envBytes, 0, envPtr, envBytes.Length);

                STARTUPINFO si = new STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
                si.lpDesktop = @"winsta0\default";

                PROCESS_INFORMATION pi;
                bool ok = CreateProcessWithTokenW(
                    hPrimaryToken,
                    0,
                    null,
                    cmdLine,
                    CREATE_UNICODE_ENVIRONMENT,
                    envPtr,
                    string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory,
                    ref si,
                    out pi);

                if (ok)
                {
                    if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                    if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
                    return true;
                }
                errorMessage = "Win32 error " + Marshal.GetLastWin32Error();
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
            finally
            {
                if (envPtr != IntPtr.Zero) Marshal.FreeHGlobal(envPtr);
                if (hPrimaryToken != IntPtr.Zero) CloseHandle(hPrimaryToken);
                if (hShellToken != IntPtr.Zero) CloseHandle(hShellToken);
                CloseHandle(hShellProc);
            }
        }

        // ── Graceful Console Ctrl+C for ProxyBridge_CLI.exe ──────────────────

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();

        private delegate bool ConsoleCtrlDelegate(uint CtrlType);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetConsoleCtrlHandler(ConsoleCtrlDelegate HandlerRoutine, bool Add);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);

        private const uint CTRL_C_EVENT = 0;
        private const uint CTRL_BREAK_EVENT = 1;
        private static readonly object CtrlCLock = new object();
        // Pinned static delegate so GC never collects it; swallows CTRL_C/CTRL_BREAK in this GUI parent
        // WITHOUT calling SetConsoleCtrlHandler(null, true) (which would be inherited by child processes).
        private static readonly ConsoleCtrlDelegate KeepAliveCtrlHandler = delegate(uint ev)
        {
            return ev == CTRL_C_EVENT || ev == CTRL_BREAK_EVENT;
        };

        public static void TrySendCtrlC(int pid)
        {
            lock (CtrlCLock)
            {
                try
                {
                    FreeConsole();
                    if (AttachConsole((uint)pid))
                    {
                        SetConsoleCtrlHandler(KeepAliveCtrlHandler, true);
                        try
                        {
                            GenerateConsoleCtrlEvent(CTRL_C_EVENT, 0);
                            System.Threading.Thread.Sleep(200);
                        }
                        finally
                        {
                            FreeConsole();
                        }
                    }
                }
                catch { }
            }
        }

        // ── Win32 Job Object (Auto-Kill Child on Parent Crash/Exit) ──────────

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr hJob, int JobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        public sealed class ChildProcessJob : IDisposable
        {
            private IntPtr _hJob;

            public ChildProcessJob()
            {
                _hJob = CreateJobObjectW(IntPtr.Zero, null);
                if (_hJob == IntPtr.Zero) return;

                JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;

                int size = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, ptr, false);
                    SetInformationJobObject(_hJob, JobObjectExtendedLimitInformation, ptr, (uint)size);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }

            public void Assign(Process proc)
            {
                if (_hJob == IntPtr.Zero || proc == null) return;
                try
                {
                    AssignProcessToJobObject(_hJob, proc.Handle);
                }
                catch { }
            }

            public void Dispose()
            {
                if (_hJob != IntPtr.Zero)
                {
                    CloseHandle(_hJob);
                    _hJob = IntPtr.Zero;
                }
            }
        }

        // ── Shell Shortcut (.lnk) Resolution via COM IShellLinkW ─────────────

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLinkCoClass { }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            void Resolve(IntPtr hwnd, uint fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("0000010b-0000-0000-C000-000000000046")]
        private interface IPersistFile
        {
            void GetClassID(out Guid pClassID);
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }

        public static ShellLinkInfo ResolveShortcut(string lnkPath)
        {
            if (string.IsNullOrEmpty(lnkPath) || !File.Exists(lnkPath)) return null;
            IShellLinkW link = null;
            try
            {
                link = (IShellLinkW)new ShellLinkCoClass();
                IPersistFile pf = (IPersistFile)link;
                pf.Load(lnkPath, 0);

                StringBuilder target = new StringBuilder(1024);
                link.GetPath(target, target.Capacity, IntPtr.Zero, 0);

                StringBuilder args = new StringBuilder(1024);
                link.GetArguments(args, args.Capacity);

                StringBuilder workDir = new StringBuilder(1024);
                link.GetWorkingDirectory(workDir, workDir.Capacity);

                StringBuilder iconPath = new StringBuilder(1024);
                int iconIndex;
                link.GetIconLocation(iconPath, iconPath.Capacity, out iconIndex);

                StringBuilder desc = new StringBuilder(512);
                link.GetDescription(desc, desc.Capacity);

                ShellLinkInfo info = new ShellLinkInfo();
                info.TargetPath = Environment.ExpandEnvironmentVariables(target.ToString().Trim());
                info.Arguments = args.ToString().Trim();
                info.WorkingDirectory = Environment.ExpandEnvironmentVariables(workDir.ToString().Trim());
                info.IconPath = Environment.ExpandEnvironmentVariables(iconPath.ToString().Trim());
                info.IconIndex = iconIndex;
                info.Description = desc.ToString().Trim();
                return info;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (link != null) Marshal.ReleaseComObject(link);
            }
        }

        // ── High-DPI Alpha-Preserving Shell Icon Extraction ──────────────────

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int x, int y) { cx = x; cy = y; }
        }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAP
        {
            public int bmType;
            public int bmWidth;
            public int bmHeight;
            public int bmWidthBytes;
            public ushort bmPlanes;
            public ushort bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [DllImport("gdi32.dll")]
        private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);

        [DllImport("gdi32.dll")]
        private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint uUsage);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbSizeFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private const int SIIGBF_ICONONLY = 0x00000004;
        private const int SIIGBF_BIGGERSIZEOK = 0x00000001;
        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;

        public static BitmapSource ExtractHighResIcon(string filePath, int sizePx)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;

            // Primary: IShellItemImageFactory (exact crisp Windows 11 Explorer / Start Menu icon)
            IShellItemImageFactory factory = null;
            IntPtr hBitmap = IntPtr.Zero;
            try
            {
                Guid iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                int hr = SHCreateItemFromParsingName(filePath, IntPtr.Zero, ref iid, out factory);
                if (hr == 0 && factory != null)
                {
                    hr = factory.GetImage(new SIZE(sizePx, sizePx), SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hBitmap);
                    if (hr == 0 && hBitmap != IntPtr.Zero)
                    {
                        BitmapSource bmp = HBitmapToBgraBitmapSource(hBitmap);
                        if (bmp != null) return bmp;
                    }
                }
            }
            catch { }
            finally
            {
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                if (factory != null) Marshal.ReleaseComObject(factory);
            }

            // Fallback: SHGetFileInfo large icon
            try
            {
                SHFILEINFO shfi = new SHFILEINFO();
                IntPtr res = SHGetFileInfoW(filePath, 0, ref shfi, (uint)Marshal.SizeOf(shfi), SHGFI_ICON | SHGFI_LARGEICON);
                if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        DestroyIcon(shfi.hIcon);
                    }
                }
            }
            catch { }

            return null;
        }

        private static BitmapSource HBitmapToBgraBitmapSource(IntPtr hBitmap)
        {
            BITMAP bm;
            if (GetObject(hBitmap, Marshal.SizeOf(typeof(BITMAP)), out bm) == 0) return null;
            int w = bm.bmWidth;
            int h = bm.bmHeight;
            if (w <= 0 || h <= 0) return null;

            int stride = w * 4;
            byte[] pixels = new byte[stride * h];

            BITMAPINFOHEADER bmi = new BITMAPINFOHEADER();
            bmi.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bmi.biWidth = w;
            bmi.biHeight = -h; // top-down
            bmi.biPlanes = 1;
            bmi.biBitCount = 32;
            bmi.biCompression = 0; // BI_RGB

            IntPtr hdc = GetDC(IntPtr.Zero);
            try
            {
                int lines = GetDIBits(hdc, hBitmap, 0, (uint)h, pixels, ref bmi, 0);
                if (lines <= 0) return null;
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, hdc);
            }

            // Check if alpha channel is completely zero (legacy non-alpha icon)
            bool hasAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0) { hasAlpha = true; break; }
            }
            if (!hasAlpha)
            {
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            }

            BitmapSource bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            bmp.Freeze();
            return bmp;
        }

        // ── Win32 IPv4 Routing Table (iphlpapi.dll) ──────────────────────────

        public sealed class Ipv4RouteEntry
        {
            public uint Dest;
            public uint Mask;
            public uint IfIndex;
            public uint Metric;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_IPFORWARDROW
        {
            public uint dwForwardDest;
            public uint dwForwardMask;
            public uint dwForwardPolicy;
            public uint dwForwardNextHop;
            public uint dwForwardIfIndex;
            public uint dwForwardType;
            public uint dwForwardProto;
            public uint dwForwardAge;
            public uint dwForwardNextHopAS;
            public uint dwForwardMetric1;
            public uint dwForwardMetric2;
            public uint dwForwardMetric3;
            public uint dwForwardMetric4;
            public uint dwForwardMetric5;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern int GetIpForwardTable(IntPtr pIpForwardTable, ref int pdwSize, bool bOrder);

        public static List<Ipv4RouteEntry> SnapshotIpv4Routes()
        {
            List<Ipv4RouteEntry> result = new List<Ipv4RouteEntry>();
            int size = 0;
            int ret = GetIpForwardTable(IntPtr.Zero, ref size, false);
            if (size <= 0 || (ret != 0 && ret != 122))
            {
                return result;
            }

            for (int attempt = 0; attempt < 2; attempt++)
            {
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    ret = GetIpForwardTable(buf, ref size, false);
                    if (ret == 122 && size > 0)
                    {
                        continue;
                    }
                    if (ret != 0)
                    {
                        return result;
                    }

                    int count = Marshal.ReadInt32(buf);
                    if (count <= 0) return result;
                    int rowSize = Marshal.SizeOf(typeof(MIB_IPFORWARDROW));
                    if (4 + count * rowSize > size) return result;

                    IntPtr rowPtr = new IntPtr(buf.ToInt64() + 4);
                    for (int i = 0; i < count; i++)
                    {
                        MIB_IPFORWARDROW row = (MIB_IPFORWARDROW)Marshal.PtrToStructure(rowPtr, typeof(MIB_IPFORWARDROW));
                        rowPtr = new IntPtr(rowPtr.ToInt64() + rowSize);

                        Ipv4RouteEntry entry = new Ipv4RouteEntry();
                        entry.Dest = row.dwForwardDest;
                        entry.Mask = row.dwForwardMask;
                        entry.IfIndex = row.dwForwardIfIndex;
                        entry.Metric = row.dwForwardMetric1;
                        result.Add(entry);
                    }
                    return result;
                }
                catch
                {
                    return result;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
            return result;
        }

        public static BitmapSource CreateGrayscalePreservingAlpha(BitmapSource source)
        {
            if (source == null) return null;
            try
            {
                FormatConvertedBitmap bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                int w = bgra.PixelWidth;
                int h = bgra.PixelHeight;
                int stride = w * 4;
                byte[] pixels = new byte[stride * h];
                bgra.CopyPixels(pixels, stride, 0);

                for (int i = 0; i < pixels.Length; i += 4)
                {
                    byte b = pixels[i];
                    byte g = pixels[i + 1];
                    byte r = pixels[i + 2];
                    byte gray = (byte)(0.114 * b + 0.587 * g + 0.299 * r);
                    pixels[i] = gray;
                    pixels[i + 1] = gray;
                    pixels[i + 2] = gray;
                }

                BitmapSource dst = BitmapSource.Create(w, h, source.DpiX, source.DpiY, PixelFormats.Bgra32, null, pixels, stride);
                dst.Freeze();
                return dst;
            }
            catch
            {
                return source;
            }
        }

        // ── Process Tree, Creation Time & Loopback TCP Snapshots ─────────────

        public sealed class ProcessTreeEntry
        {
            public int Pid;
            public int ParentPid;
            public string ExeName;
        }

        public sealed class LoopbackTcpPair
        {
            public int PidA;
            public int PortA;
            public int PidB;
            public int PortB;
        }

        public sealed class LoopbackTcpSnapshot
        {
            public Dictionary<int, HashSet<int>> ListenersByPort;
            public List<LoopbackTcpPair> Pairs;

            public LoopbackTcpSnapshot()
            {
                ListenersByPort = new Dictionary<int, HashSet<int>>();
                Pairs = new List<LoopbackTcpPair>();
            }
        }

        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private const int AF_INET = 2;
        private const int AF_INET6 = 23;
        private const int TCP_TABLE_OWNER_PID_ALL = 5;
        private const uint MIB_TCP_STATE_LISTEN = 2;
        private const uint MIB_TCP_STATE_ESTAB = 5;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(
            IntPtr hProcess,
            out long lpCreationTime,
            out long lpExitTime,
            out long lpKernelTime,
            out long lpUserTime);

        public static List<ProcessTreeEntry> SnapshotProcessTree()
        {
            List<ProcessTreeEntry> result = new List<ProcessTreeEntry>();
            IntPtr hSnap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
            if (hSnap == IntPtr.Zero || hSnap == new IntPtr(-1))
            {
                return result;
            }

            try
            {
                PROCESSENTRY32W entry = new PROCESSENTRY32W();
                entry.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                if (Process32FirstW(hSnap, ref entry))
                {
                    do
                    {
                        ProcessTreeEntry item = new ProcessTreeEntry();
                        item.Pid = (int)entry.th32ProcessID;
                        item.ParentPid = (int)entry.th32ParentProcessID;
                        item.ExeName = entry.szExeFile ?? "";
                        result.Add(item);
                    }
                    while (Process32NextW(hSnap, ref entry));
                }
            }
            catch { }
            finally
            {
                CloseHandle(hSnap);
            }
            return result;
        }

        public static long GetProcessCreationTimeUtcTicks(int pid)
        {
            if (pid <= 4) return 0;
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return 0;
            try
            {
                long createTime;
                long exitTime;
                long kernelTime;
                long userTime;
                if (GetProcessTimes(hProc, out createTime, out exitTime, out kernelTime, out userTime))
                {
                    return createTime;
                }
                return 0;
            }
            catch
            {
                return 0;
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint dwState;
            public uint dwLocalAddr;
            public uint dwLocalPort;
            public uint dwRemoteAddr;
            public uint dwRemotePort;
            public uint dwOwningPid;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCP6ROW_OWNER_PID
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] ucLocalAddr;
            public uint dwLocalScopeId;
            public uint dwLocalPort;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
            public byte[] ucRemoteAddr;
            public uint dwRemoteScopeId;
            public uint dwRemotePort;
            public uint dwState;
            public uint dwOwningPid;
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(
            IntPtr pTcpTable,
            ref int pdwSize,
            bool bOrder,
            int ulAf,
            int TableClass,
            uint Reserved);

        private sealed class LoopbackEstabRow
        {
            public string LocalAddr;
            public int LocalPort;
            public string RemoteAddr;
            public int RemotePort;
            public int Pid;
        }

        private static int NetworkToHostPort(uint rawPort)
        {
            int p = (int)(rawPort & 0xFFFF);
            return ((p & 0xFF) << 8) | ((p >> 8) & 0xFF);
        }

        private static string CanonicalLoopbackIpv4(uint addrNetworkOrder)
        {
            uint b0 = addrNetworkOrder & 0xFF;
            if (b0 != 127) return null;
            uint b1 = (addrNetworkOrder >> 8) & 0xFF;
            uint b2 = (addrNetworkOrder >> 16) & 0xFF;
            uint b3 = (addrNetworkOrder >> 24) & 0xFF;
            return string.Format("v4:{0}.{1}.{2}.{3}", b0, b1, b2, b3);
        }

        private static string CanonicalLoopbackIpv6(byte[] addr)
        {
            if (addr == null || addr.Length < 16) return null;

            bool isPureV6Loopback = true;
            for (int i = 0; i < 15; i++)
            {
                if (addr[i] != 0)
                {
                    isPureV6Loopback = false;
                    break;
                }
            }
            if (isPureV6Loopback && addr[15] == 1)
            {
                return "v6:::1";
            }

            // Dual-stack IPv4-mapped IPv6 (::ffff:127.x.y.z) -> normalize to same canonical form as IPv4
            bool isV4Mapped = true;
            for (int i = 0; i < 10; i++)
            {
                if (addr[i] != 0)
                {
                    isV4Mapped = false;
                    break;
                }
            }
            if (isV4Mapped && addr[10] == 0xFF && addr[11] == 0xFF && addr[12] == 127)
            {
                return string.Format("v4:{0}.{1}.{2}.{3}", addr[12], addr[13], addr[14], addr[15]);
            }
            return null;
        }

        private static void AddListener(Dictionary<int, HashSet<int>> map, int port, int pid)
        {
            if (port <= 0 || pid <= 0) return;
            HashSet<int> set;
            if (!map.TryGetValue(port, out set))
            {
                set = new HashSet<int>();
                map[port] = set;
            }
            set.Add(pid);
        }

        private static void CollectTcp4Rows(Dictionary<int, HashSet<int>> listeners, List<LoopbackEstabRow> estabRows)
        {
            int size = 0;
            uint ret = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
            if (size <= 0 || (ret != 0 && ret != ERROR_INSUFFICIENT_BUFFER)) return;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int allocSize = size + 16384;
                int reqSize = allocSize;
                IntPtr buf = Marshal.AllocHGlobal(allocSize);
                try
                {
                    ret = GetExtendedTcpTable(buf, ref reqSize, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
                    if (ret == ERROR_INSUFFICIENT_BUFFER && reqSize > 0)
                    {
                        size = reqSize;
                        continue;
                    }
                    if (ret != 0) return;

                    int count = Marshal.ReadInt32(buf);
                    if (count <= 0) return;
                    int rowSize = Marshal.SizeOf(typeof(MIB_TCPROW_OWNER_PID));
                    if (4L + (long)count * rowSize > allocSize) return;

                    IntPtr rowPtr = new IntPtr(buf.ToInt64() + 4);
                    for (int i = 0; i < count; i++)
                    {
                        MIB_TCPROW_OWNER_PID row = (MIB_TCPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(MIB_TCPROW_OWNER_PID));
                        rowPtr = new IntPtr(rowPtr.ToInt64() + rowSize);

                        int localPort = NetworkToHostPort(row.dwLocalPort);
                        int pid = (int)row.dwOwningPid;
                        if (row.dwState == MIB_TCP_STATE_LISTEN)
                        {
                            AddListener(listeners, localPort, pid);
                        }
                        else if (row.dwState == MIB_TCP_STATE_ESTAB)
                        {
                            string lAddr = CanonicalLoopbackIpv4(row.dwLocalAddr);
                            if (lAddr == null) continue;
                            string rAddr = CanonicalLoopbackIpv4(row.dwRemoteAddr);
                            if (rAddr == null) continue;
                            int remotePort = NetworkToHostPort(row.dwRemotePort);
                            if (localPort <= 0 || remotePort <= 0 || pid <= 0) continue;

                            LoopbackEstabRow er = new LoopbackEstabRow();
                            er.LocalAddr = lAddr;
                            er.LocalPort = localPort;
                            er.RemoteAddr = rAddr;
                            er.RemotePort = remotePort;
                            er.Pid = pid;
                            estabRows.Add(er);
                        }
                    }
                    return;
                }
                catch
                {
                    return;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }

        private static void CollectTcp6Rows(Dictionary<int, HashSet<int>> listeners, List<LoopbackEstabRow> estabRows)
        {
            int size = 0;
            uint ret = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AF_INET6, TCP_TABLE_OWNER_PID_ALL, 0);
            if (size <= 0 || (ret != 0 && ret != ERROR_INSUFFICIENT_BUFFER)) return;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int allocSize = size + 16384;
                int reqSize = allocSize;
                IntPtr buf = Marshal.AllocHGlobal(allocSize);
                try
                {
                    ret = GetExtendedTcpTable(buf, ref reqSize, false, AF_INET6, TCP_TABLE_OWNER_PID_ALL, 0);
                    if (ret == ERROR_INSUFFICIENT_BUFFER && reqSize > 0)
                    {
                        size = reqSize;
                        continue;
                    }
                    if (ret != 0) return;

                    int count = Marshal.ReadInt32(buf);
                    if (count <= 0) return;
                    int rowSize = Marshal.SizeOf(typeof(MIB_TCP6ROW_OWNER_PID));
                    if (4L + (long)count * rowSize > allocSize) return;

                    IntPtr rowPtr = new IntPtr(buf.ToInt64() + 4);
                    for (int i = 0; i < count; i++)
                    {
                        MIB_TCP6ROW_OWNER_PID row = (MIB_TCP6ROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(MIB_TCP6ROW_OWNER_PID));
                        rowPtr = new IntPtr(rowPtr.ToInt64() + rowSize);

                        int localPort = NetworkToHostPort(row.dwLocalPort);
                        int pid = (int)row.dwOwningPid;
                        if (row.dwState == MIB_TCP_STATE_LISTEN)
                        {
                            AddListener(listeners, localPort, pid);
                        }
                        else if (row.dwState == MIB_TCP_STATE_ESTAB)
                        {
                            string lAddr = CanonicalLoopbackIpv6(row.ucLocalAddr);
                            if (lAddr == null) continue;
                            string rAddr = CanonicalLoopbackIpv6(row.ucRemoteAddr);
                            if (rAddr == null) continue;
                            int remotePort = NetworkToHostPort(row.dwRemotePort);
                            if (localPort <= 0 || remotePort <= 0 || pid <= 0) continue;

                            LoopbackEstabRow er = new LoopbackEstabRow();
                            er.LocalAddr = lAddr;
                            er.LocalPort = localPort;
                            er.RemoteAddr = rAddr;
                            er.RemotePort = remotePort;
                            er.Pid = pid;
                            estabRows.Add(er);
                        }
                    }
                    return;
                }
                catch
                {
                    return;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
        }

        public static LoopbackTcpSnapshot SnapshotLoopbackTcpConnections()
        {
            LoopbackTcpSnapshot snap = new LoopbackTcpSnapshot();
            List<LoopbackEstabRow> estabRows = new List<LoopbackEstabRow>();

            CollectTcp4Rows(snap.ListenersByPort, estabRows);
            CollectTcp6Rows(snap.ListenersByPort, estabRows);

            if (estabRows.Count == 0) return snap;

            Dictionary<string, int> tupleToPid = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < estabRows.Count; i++)
            {
                LoopbackEstabRow row = estabRows[i];
                string key = string.Format("{0}:{1}->{2}:{3}", row.LocalAddr, row.LocalPort, row.RemoteAddr, row.RemotePort);
                if (!tupleToPid.ContainsKey(key))
                {
                    tupleToPid[key] = row.Pid;
                }
            }

            HashSet<string> emittedPairs = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < estabRows.Count; i++)
            {
                LoopbackEstabRow row = estabRows[i];
                string reverseKey = string.Format("{0}:{1}->{2}:{3}", row.RemoteAddr, row.RemotePort, row.LocalAddr, row.LocalPort);
                int peerPid;
                if (!tupleToPid.TryGetValue(reverseKey, out peerPid)) continue;
                if (peerPid == row.Pid || peerPid <= 0) continue;

                int pidA = row.Pid;
                int portA = row.LocalPort;
                int pidB = peerPid;
                int portB = row.RemotePort;
                if (pidA > pidB || (pidA == pidB && portA > portB))
                {
                    int tmpPid = pidA; pidA = pidB; pidB = tmpPid;
                    int tmpPort = portA; portA = portB; portB = tmpPort;
                }

                string pairKey = string.Format("{0}:{1}|{2}:{3}", pidA, portA, pidB, portB);
                if (emittedPairs.Add(pairKey))
                {
                    LoopbackTcpPair pair = new LoopbackTcpPair();
                    pair.PidA = pidA;
                    pair.PortA = portA;
                    pair.PidB = pidB;
                    pair.PortB = portB;
                    snap.Pairs.Add(pair);
                }
            }

            return snap;
        }

        // ── Authenticode Signer Organization Reader (Cached, Quote-Aware DN) ─

        private sealed class SignerCacheItem
        {
            public long LastWriteTicks;
            public string Organization;
        }

        private static readonly object SignerCacheLock = new object();
        private static readonly Dictionary<string, SignerCacheItem> SignerCache =
            new Dictionary<string, SignerCacheItem>(StringComparer.OrdinalIgnoreCase);

        public static string GetAuthenticodeSignerOrg(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return "";
            string std = ProxyURLParser.StandardizePath(filePath);
            if (string.IsNullOrEmpty(std)) return "";

            long mtimeTicks = 0;
            try
            {
                if (!File.Exists(std)) return "";
                mtimeTicks = File.GetLastWriteTimeUtc(std).Ticks;
            }
            catch
            {
                return "";
            }

            lock (SignerCacheLock)
            {
                SignerCacheItem cached;
                if (SignerCache.TryGetValue(std, out cached) && cached.LastWriteTicks == mtimeTicks)
                {
                    return cached.Organization;
                }
            }

            string org = ReadAuthenticodeSignerOrgUncached(std);

            lock (SignerCacheLock)
            {
                if (SignerCache.Count > 2048) SignerCache.Clear();
                SignerCacheItem item = new SignerCacheItem();
                item.LastWriteTicks = mtimeTicks;
                item.Organization = org;
                SignerCache[std] = item;
            }
            return org;
        }

        private static string ReadAuthenticodeSignerOrgUncached(string filePath)
        {
            X509Certificate rawCert = null;
            X509Certificate2 cert2 = null;
            try
            {
                rawCert = X509Certificate.CreateFromSignedFile(filePath);
                if (rawCert == null) return "";
                cert2 = new X509Certificate2(rawCert);
                string multiline = cert2.SubjectName.Format(true);
                string parsed = ParseOrgFromMultilineDn(multiline);
                if (!string.IsNullOrEmpty(parsed)) return parsed;
                return ParseOrgFromQuotedDn(cert2.Subject);
            }
            catch
            {
                return "";
            }
            finally
            {
                if (cert2 != null) { try { cert2.Reset(); } catch { } }
                if (rawCert != null) { try { rawCert.Reset(); } catch { } }
            }
        }

        private static string ParseOrgFromMultilineDn(string multiline)
        {
            if (string.IsNullOrWhiteSpace(multiline)) return "";
            string org = "";
            string cn = "";
            string[] lines = multiline.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = UnquoteDnValue(line.Substring(eq + 1).Trim());
                if (string.IsNullOrEmpty(val)) continue;
                if (string.Equals(key, "O", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(org))
                {
                    org = val;
                }
                else if (string.Equals(key, "CN", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(cn))
                {
                    cn = val;
                }
            }
            return !string.IsNullOrEmpty(org) ? org : cn;
        }

        private static string ParseOrgFromQuotedDn(string dn)
        {
            if (string.IsNullOrWhiteSpace(dn)) return "";
            string org = "";
            string cn = "";
            List<string> parts = SplitDnPreservingQuotes(dn);
            for (int i = 0; i < parts.Count; i++)
            {
                string part = parts[i].Trim();
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string key = part.Substring(0, eq).Trim();
                string val = UnquoteDnValue(part.Substring(eq + 1).Trim());
                if (string.IsNullOrEmpty(val)) continue;
                if (string.Equals(key, "O", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(org))
                {
                    org = val;
                }
                else if (string.Equals(key, "CN", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(cn))
                {
                    cn = val;
                }
            }
            return !string.IsNullOrEmpty(org) ? org : cn;
        }

        private static List<string> SplitDnPreservingQuotes(string dn)
        {
            List<string> result = new List<string>();
            StringBuilder current = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < dn.Length; i++)
            {
                char ch = dn[i];
                if (ch == '"')
                {
                    if (inQuotes && i + 1 < dn.Length && dn[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                        current.Append(ch);
                    }
                }
                else if (ch == ',' && !inQuotes)
                {
                    result.Add(current.ToString());
                    current.Length = 0;
                }
                else
                {
                    current.Append(ch);
                }
            }
            if (current.Length > 0) result.Add(current.ToString());
            return result;
        }

        private static string UnquoteDnValue(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
            {
                s = s.Substring(1, s.Length - 2).Replace("\"\"", "\"");
            }
            return s.Trim();
        }
    }
}
