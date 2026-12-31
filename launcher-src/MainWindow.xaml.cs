using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace PetitPlanetMap
{
    public partial class MainWindow : Window
    {
        private const int HOTKEY_CAPTURE = 0x1001;
        private const int HOTKEY_TOGGLE_AUTO = 0x1002;
        private const int WM_HOTKEY = 0x0312;
        private const int WH_MOUSE_LL = 14;
        private const int WM_XBUTTONDOWN = 0x020B;
        private const int WM_XBUTTONUP = 0x020C;
        private const int WM_XBUTTONDBLCLK = 0x020D;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        private readonly DispatcherTimer _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        private readonly DispatcherTimer _bootAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        private double _bootShown = 4;
        private double _bootTarget = 4;

        private HwndSource _hwndSource;
        private IntPtr _hwnd;
        private IntPtr _mouseHook = IntPtr.Zero;
        private LowLevelMouseProc _mouseHookProc;
        private CoreWebView2Environment _env;
        private CoreWebView2Controller _controller;
        private System.Drawing.Rectangle _lastBounds;
        private bool _closed;
        private bool _exiting;
        private bool _starting;

        private bool _polling;
        private bool _installingUpdate;
        private bool _manualBusy;
        private bool _capturing;
        private bool _autoOn;
        private bool _lastRunning;

        private bool _navPending;
        private int _revealSeq;
        private string _captureMode = "single";
        private string _extentMode = "main";
        private DateTime _infoErrorUntil = DateTime.MinValue;
        private double _lastShownErrorAt;
        private string _hotkeyCapture = "";
        private string _hotkeyAuto = "";
        private bool _hotkeyCaptureOk;
        private bool _hotkeyAutoOk;
        private string _hotkeyMessage = "";
        private string _lastHostSig = "";

        public MainWindow()
        {
            InitializeComponent();
            Ui.SetWindowIcon(this);
            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnClosing;
            SizeChanged += (s, e) => UpdateWebBounds();
            LocationChanged += (s, e) => UpdateWebBounds();
            StateChanged += (s, e) => UpdateWebBounds();
            DpiChanged += (s, e) => UpdateWebBounds();
            webHost.SizeChanged += (s, e) => UpdateWebBounds();
            webHost.LayoutUpdated += (s, e) => UpdateWebBounds();
            _pollTimer.Tick += async (s, e) => await PollAsync();
            _bootAnimTimer.Tick += (s, e) => StepBootProgress();

            _captureMode = App.Instance.Settings.capture_mode == "auto" ? "auto" : "single";
            RestoreWindowPlacement();
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            RegisterHotKeys();
            UpdateMemoryStatus();
            _pollTimer.Start();
            SetBootStage("正在准备本地运行环境…", 6);
            var webInit = InitializeWebViewAsync();
            await StartLocalServiceAsync();
            await webInit;
            if (App.Instance.ServerRunning && _controller != null)
            {
                SetBootStage("正在准备地图窗口…", 62);
                NavigateToMap();
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(_hwnd);
            _hwndSource?.AddHook(WndProc);
            InstallMouseNavHook();
        }

        // WebView2 的 XButton 鼠标侧键默认可能触发内置浏览器导航，这里在程序前台时统一接管：
        // 侧键 1 返回上个界面，侧键 2 打开刚刚关闭/历史中的下个界面。
        private void InstallMouseNavHook()
        {
            try
            {
                if (_mouseHook != IntPtr.Zero) return;
                _mouseHookProc = MouseNavHookProc;
                IntPtr mod = IntPtr.Zero;
                try { mod = GetModuleHandle(Process.GetCurrentProcess().MainModule.ModuleName); } catch { }
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseHookProc, mod, 0);
            }
            catch { }
        }

        private void UninstallMouseNavHook()
        {
            try
            {
                if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
            }
            catch { }
            _mouseHook = IntPtr.Zero;
        }

        private bool IsAppForeground()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                return pid == (uint)Process.GetCurrentProcess().Id;
            }
            catch { return false; }
        }

        private IntPtr MouseNavHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    int msg = wParam.ToInt32();
                    if (msg == WM_XBUTTONDOWN || msg == WM_XBUTTONUP || msg == WM_XBUTTONDBLCLK)
                    {
                        var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                        int xb = (int)((info.mouseData >> 16) & 0xFFFF);
                        if ((xb == 1 || xb == 2) && IsAppForeground())
                        {
                            if (msg == WM_XBUTTONUP)
                            {
                                int dir = xb == 1 ? -1 : 1;
                                Dispatcher.BeginInvoke(new Action(async () =>
                                {
                                    try
                                    {
                                        await ExecuteScriptSafeAsync($"if(window.ppHandleMouseNav){{window.ppHandleMouseNav({dir});}}");
                                    }
                                    catch { }
                                }));
                            }
                            return (IntPtr)1;
                        }
                    }
                }
            }
            catch { }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_CAPTURE)
                {
                    handled = true;
                    Dispatcher.BeginInvoke(new Action(async () => await CaptureAsync("hotkey")));
                }
                else if (id == HOTKEY_TOGGLE_AUTO)
                {
                    handled = true;
                    Dispatcher.BeginInvoke(new Action(async () => await ToggleAutoAsync()));
                }
            }
            return IntPtr.Zero;
        }

        // ---------- WebView2 ----------
        private async Task InitializeWebViewAsync()
        {
            try
            {
                CoreWebView2Environment.SetLoaderDllFolderPath(AppContext.BaseDirectory);
                string udf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PetitPlanetMap", "WebView2");
                Directory.CreateDirectory(udf);
                _env = await CoreWebView2Environment.CreateAsync(null, udf, null);
                if (_closed) return;
                _controller = await _env.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(this).Handle);
                if (_closed)
                {
                    try { _controller.Close(); } catch { }
                    _controller = null;
                    return;
                }
                var settings = _controller.CoreWebView2.Settings;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreDevToolsEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = false;
                settings.IsPasswordAutosaveEnabled = false;
                settings.IsGeneralAutofillEnabled = false;
                _controller.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
                _controller.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                _controller.AcceleratorKeyPressed += OnAcceleratorKeyPressed;
                try { _controller.IsVisible = false; } catch { }
                UpdateWebBounds();
            }
            catch (Exception ex)
            {
                App.Instance.Log("WebView2 初始化失败：" + ex);
                SetError("内置浏览器初始化失败：" + ex.Message, 15);
            }
        }

        // 禁止内置浏览器响应 Ctrl+J / Ctrl+P（下载、打印等默认快捷键）。
        private void OnAcceleratorKeyPressed(object sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
        {
            try
            {
                uint vk = Convert.ToUInt32(e.VirtualKey);
                if (vk != 0x4A && vk != 0x50) return;
                bool ctrl = (GetKeyState(0x11) & 0x8000) != 0;
                if (ctrl) e.Handled = true;
            }
            catch { }
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var msg = Json.Parse(e.WebMessageAsJson);
                if (msg == null) return;
                string type = Json.GetString(msg, "type");
                if (type == "pageReady")
                {
                    ShowWebWhenReady();
                    return;
                }
                if (type == "openSettings")
                {
                    _ = ExecuteScriptSafeAsync("if(window.ppOpenSettings){window.ppOpenSettings();}");
                }
                else if (type == "uiSettings")
                {
                    App.Instance.UpdateUiPrefsFromPage(Json.GetObject(msg, "settings"));
                }
                else if (type == "extent")
                {
                    string v = Json.GetString(msg, "value");
                    if (v == "plan" || v == "main") SetExtentUi(v);
                }
                else if (type == "captureAction")
                {
                    _ = HandleCaptureActionAsync();
                }
                else if (type == "setCaptureMode")
                {
                    _ = SetCaptureModeFromPageAsync(Json.GetString(msg, "value"));
                }
                else if (type == "requestHostState")
                {
                    _ = SendHostStateAsync(true);
                }
                else if (type == "requestAppSettings")
                {
                    _ = SendAppSettingsAsync();
                }
                else if (type == "saveAppSettings")
                {
                    ApplyAppSettingsFromPage(Json.GetObject(msg, "settings") ?? msg);
                }
                else if (type == "installUpdate")
                {
                    _ = InstallUpdateAsync(msg);
                }
                else if (type == "exportMap")
                {
                    _ = SaveExportPngAsync(msg);
                }
                else if (type == "exportJson")
                {
                    _ = SaveExportJsonAsync(msg);
                }
            }
            catch (Exception ex)
            {
                App.Instance.Log("处理页面消息失败：" + ex.Message);
            }
        }

        private async void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            try
            {
                if (!e.IsSuccess)
                {
                    _navPending = false;
                    HideWebWithMessage("界面加载失败，请查看 state/launcher.log", true);
                    SetError("界面加载失败：" + e.WebErrorStatus, 12);
                    return;
                }
                UpdateWebBounds();
                // 导航完成后仍保持 WebView 隐藏和启动遮罩，等页面前端完成首轮数据加载
                // 并发送 pageReady 后再显示，避免露出页面自身的加载界面或白屏。
                SetBootStage("正在载入地图、图鉴与菜谱数据…", 84);
                await Task.Delay(140);
                await ApplyUiPrefsToPageAsync();
                await SendHostStateAsync(true);
                await SendAppSettingsAsync();
            }
            catch { }
        }

        private void NavigateToMap()
        {
            if (_controller?.CoreWebView2 == null) return;
            UpdateWebBounds();
            SetBootStage("正在打开地图界面…", 70);
            // 页面加载和首帧绘制都隐藏在启动遮罩后面，由页面发送 pageReady 后一次性显示。
            _navPending = true;
            _ = NavFallbackAsync();
            _controller.CoreWebView2.Navigate(App.Instance.BaseUrl + "/");
        }

        private async void ShowWebWhenReady()
        {
            if (_closed || !_navPending) return;
            _navPending = false;
            int seq = ++_revealSeq;
            SetBootStage("正在完成首屏渲染…", 100);
            try
            {
                UpdateWebBounds();
                if (_controller != null) _controller.IsVisible = true;
            }
            catch { }
            // 给 WebView 一帧合成时间后再收起启动遮罩，避免切换瞬间露出白色背景。
            await Task.Delay(50);
            if (_closed || seq != _revealSeq) return;
            _bootAnimTimer.Stop();
            bootOverlay.Visibility = Visibility.Collapsed;
        }

        private async Task NavFallbackAsync()
        {
            await Task.Delay(12000);
            if (!_navPending || _closed) return;
            ShowWebWhenReady();
        }

        private void UpdateWebBounds()
        {
            if (_controller == null || _closed || _hwnd == IntPtr.Zero) return;
            try
            {
                if (ActualWidth <= 0 || ActualHeight <= 0 || webHost.ActualWidth <= 0 || webHost.ActualHeight <= 0) return;
                var dpi = VisualTreeHelper.GetDpi(this);
                Point hostScreen = webHost.PointToScreen(new Point(0, 0));
                POINT origin = new POINT();
                ClientToScreen(_hwnd, ref origin);
                int x = (int)Math.Round(hostScreen.X - origin.X);
                int y = (int)Math.Round(hostScreen.Y - origin.Y);
                int w = Math.Max(1, (int)Math.Round(webHost.ActualWidth * dpi.DpiScaleX));
                int h = Math.Max(1, (int)Math.Round(webHost.ActualHeight * dpi.DpiScaleY));
                var rect = new System.Drawing.Rectangle(x, y, w, h);
                if (rect == _lastBounds) return;
                _lastBounds = rect;
                _controller.Bounds = rect;
                try { _controller.RasterizationScale = dpi.DpiScaleX; } catch { }
                _controller.NotifyParentWindowPositionChanged();
            }
            catch { }
        }

        private async Task ExecuteScriptSafeAsync(string script)
        {
            try
            {
                if (_controller?.CoreWebView2 == null) return;
                await _controller.CoreWebView2.ExecuteScriptAsync(script);
            }
            catch { }
        }

        private async Task RefreshPageAsync()
        {
            await ExecuteScriptSafeAsync(
                "if(window.refreshFromServer){window.refreshFromServer();}else if(typeof loadLatest==='function'){loadLatest(false);}");
        }

        public async Task ApplyUiPrefsToPageAsync()
        {
            string json = App.Instance.UiPrefsJsonForPage();
            await ExecuteScriptSafeAsync("if(window.applyUiSettings){window.applyUiSettings(" + json + ");}");
        }

        // ---------- top bar / status ----------
        private void SetInfo(string message, bool error = false, int errorSeconds = 8)
        {
            infoText.Text = message ?? "";
            infoText.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerBrush" : "MutedBrush");
            if (error) _infoErrorUntil = DateTime.UtcNow.AddSeconds(errorSeconds);
            else _infoErrorUntil = DateTime.MinValue;
        }

        private void SetError(string message, int seconds = 8)
        {
            SetInfo(message, true, seconds);
        }

        private void SetNormalStatusInfo(string message)
        {
            if (DateTime.UtcNow < _infoErrorUntil) return;
            infoText.Text = message ?? "";
            infoText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        }

        private void ApplyRunningUi(bool running, string statusOverride = null)
        {
            _lastRunning = running;
            statusText.Text = statusOverride ?? (running ? "运行中" : "已停止");
            statusDot.Fill = (Brush)FindResource(running ? "OkBrush" : (_starting ? "MutedBrush" : "DangerBrush"));
            _ = SendHostStateAsync();
        }

        private void ApplyTopBarState()
        {
            // Capture / mode / extent controls now live in the page sidebar.
            _ = SendHostStateAsync();
        }

        private void SetExtentUi(string mode)
        {
            _extentMode = mode == "plan" ? "plan" : "main";
            _ = SendHostStateAsync();
        }

        private void EnsureModeAutoUi()
        {
            _captureMode = "auto";
            App.Instance.SetCaptureMode("auto");
            _ = SendHostStateAsync();
        }

        private async Task SendHostStateAsync(bool force = false)
        {
            if (_controller?.CoreWebView2 == null) return;
            bool busy = _starting;
            string status = statusText != null ? statusText.Text : "";
            string sig = string.Join("|", _lastRunning, _capturing, _autoOn, _captureMode, _extentMode, _manualBusy, busy, _starting, status);
            if (!force && sig == _lastHostSig) return;
            _lastHostSig = sig;
            var state = new Dictionary<string, object>
            {
                ["running"] = _lastRunning,
                ["capturing"] = _capturing,
                ["autoOn"] = _autoOn,
                ["mode"] = _captureMode,
                ["extent"] = _extentMode,
                ["manualBusy"] = _manualBusy,
                ["busy"] = busy,
                ["starting"] = _starting,
                ["status"] = status
            };
            string json = Json.Stringify(state);
            await ExecuteScriptSafeAsync("if(window.ppSetHostState){window.ppSetHostState(" + json + ");}");
        }

        private async Task SendAppSettingsAsync()
        {
            if (_controller?.CoreWebView2 == null) return;
            var st = App.Instance.Settings;
            var dict = new Dictionary<string, object>
            {
                ["theme"] = App.Instance.IsDark ? "dark" : "light",
                ["hotkeyCapture"] = st.hotkey_capture ?? "",
                ["hotkeyToggleAuto"] = st.hotkey_toggle_auto ?? "",
                ["accentPreset"] = st.accent_preset ?? "green",
                ["accentCustom"] = st.accent_custom ?? "#7B5EA7",
                ["accentColor"] = App.Instance.ResolveAccentHex(),
                ["autoCheckUpdate"] = st.auto_check_update,
                ["version"] = App.AppVersion
            };
            string json = Json.Stringify(dict);
            await ExecuteScriptSafeAsync("if(window.ppReceiveAppSettings){window.ppReceiveAppSettings(" + json + ");}");
        }

        private void ApplyAppSettingsFromPage(Dictionary<string, object> settings)
        {
            if (settings == null) return;
            string theme = Json.GetString(settings, "theme");
            if ((theme == "dark" && !App.Instance.IsDark) || (theme == "light" && App.Instance.IsDark))
            {
                bool dark = theme == "dark";
                App.Instance.ApplyTheme(dark);
                _ = App.Instance.SetThemeAsync(dark);
            }
            string hkCap = Json.GetString(settings, "hotkeyCapture");
            string hkAuto = Json.GetString(settings, "hotkeyToggleAuto");
            string accentPreset = Json.GetString(settings, "accentPreset");
            string accentCustom = Json.GetString(settings, "accentCustom");
            bool changed = false;
            if (Json.TryGet(settings, "autoCheckUpdate", out var autoObj) && autoObj is bool)
            {
                bool autoCheck = (bool)autoObj;
                if (App.Instance.Settings.auto_check_update != autoCheck)
                {
                    App.Instance.Settings.auto_check_update = autoCheck;
                    changed = true;
                }
            }
            if (hkCap != null && hkCap != App.Instance.Settings.hotkey_capture) { App.Instance.Settings.hotkey_capture = hkCap; changed = true; }
            if (hkAuto != null && hkAuto != App.Instance.Settings.hotkey_toggle_auto) { App.Instance.Settings.hotkey_toggle_auto = hkAuto; changed = true; }
            if (accentPreset != null || accentCustom != null)
            {
                string p = accentPreset != null ? accentPreset : App.Instance.Settings.accent_preset;
                string c = accentCustom != null ? accentCustom : App.Instance.Settings.accent_custom;
                string prevPreset = App.Instance.Settings.accent_preset, prevCustom = App.Instance.Settings.accent_custom;
                App.Instance.SetAccent(p, c);
                if (App.Instance.Settings.accent_preset != prevPreset || App.Instance.Settings.accent_custom != prevCustom) changed = true;
            }
            if (changed)
            {
                App.Instance.SaveSettings();
                RegisterHotKeys();
            }
            _ = SendAppSettingsAsync();
        }

        private async Task InstallUpdateAsync(Dictionary<string, object> msg)
        {
            if (_exiting || _installingUpdate) return;
            _installingUpdate = true;
            try
            {
                string root = App.Instance.Root;
                string version, error;
                int fileCount;
                if (!UpdateInstaller.ReadManifest(root, out version, out fileCount, out error))
                {
                    App.Instance.Log("应用更新失败：" + error);
                    await UpdateApplyFailedAsync(error ?? "更新包无效");
                    _installingUpdate = false;
                    return;
                }
                string wantVersion = Json.GetString(msg, "version");
                if (!string.IsNullOrEmpty(wantVersion) && !string.Equals(wantVersion, version, StringComparison.OrdinalIgnoreCase))
                {
                    await UpdateApplyFailedAsync("更新版本不匹配，请重新检查更新");
                    _installingUpdate = false;
                    return;
                }
                string staging = UpdateInstaller.StagingDir(root);
                if (!UpdateInstaller.Launch(root, Process.GetCurrentProcess().Id, staging, out error))
                {
                    App.Instance.Log("启动更新程序失败：" + error);
                    await UpdateApplyFailedAsync(error ?? "无法启动更新程序");
                    _installingUpdate = false;
                    return;
                }
                App.Instance.Log("准备应用更新：" + version + " files=" + fileCount + "，即将重启启动器");
                await ExecuteScriptSafeAsync("if(window.ppUpdateApplying){window.ppUpdateApplying(" + Json.Stringify(version ?? "") + ");}");
                await ExitAppAsync();
            }
            catch (Exception ex)
            {
                _installingUpdate = false;
                App.Instance.Log("应用更新异常：" + ex.Message);
                await UpdateApplyFailedAsync(ex.Message);
            }
        }

        private async Task UpdateApplyFailedAsync(string message)
        {
            await ExecuteScriptSafeAsync("if(window.ppUpdateFailed){window.ppUpdateFailed(" + Json.Stringify(message ?? "更新失败") + ");}");
        }

        private async Task HandleCaptureActionAsync()
        {
            if (_starting || _manualBusy) return;
            if (!App.Instance.ServerRunning)
            {
                await StartLocalServiceAsync();
                if (!App.Instance.ServerRunning) return;
                NavigateToMap();
                await Task.Delay(700);
            }
            if (_captureMode == "auto") await ToggleAutoAsync();
            else await CaptureAsync("manual");
        }

        private async Task SetCaptureModeFromPageAsync(string mode)
        {
            string m = mode == "auto" ? "auto" : "single";
            if (m == _captureMode) { await SendHostStateAsync(true); return; }
            _captureMode = m;
            App.Instance.SetCaptureMode(m);
            ApplyTopBarState();
            if (m == "single" && _autoOn) await StopAutoAsync();
            await SendHostStateAsync(true);
        }

        // ---------- hotkeys ----------
        public void RegisterHotKeys()
        {
            if (_hwnd == IntPtr.Zero) return;
            try { UnregisterHotKey(_hwnd, HOTKEY_CAPTURE); } catch { }
            try { UnregisterHotKey(_hwnd, HOTKEY_TOGGLE_AUTO); } catch { }
            var s = App.Instance.Settings;
            _hotkeyCapture = s.hotkey_capture ?? "";
            _hotkeyAuto = s.hotkey_toggle_auto ?? "";
            _hotkeyCaptureOk = RegisterOne(HOTKEY_CAPTURE, _hotkeyCapture, out string e1);
            _hotkeyAutoOk = RegisterOne(HOTKEY_TOGGLE_AUTO, _hotkeyAuto, out string e2);
            var msgs = new List<string>();
            if (!string.IsNullOrEmpty(_hotkeyCapture) && !_hotkeyCaptureOk) msgs.Add($"快捷键 {_hotkeyCapture} 未生效：{e1}");
            if (!string.IsNullOrEmpty(_hotkeyAuto) && !_hotkeyAutoOk) msgs.Add($"快捷键 {_hotkeyAuto} 未生效：{e2}");
            _hotkeyMessage = string.Join("；", msgs);
            if (!string.IsNullOrEmpty(_hotkeyMessage))
            {
                App.Instance.Log("hotkey: " + _hotkeyMessage);
                if (IsLoaded) SetError(_hotkeyMessage, 15);
            }
        }

        private bool RegisterOne(int id, string combo, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(combo)) return true;
            if (!HotkeyUtil.TryParse(combo, out uint mods, out uint vk, out error))
            {
                return false;
            }
            if (!RegisterHotKey(_hwnd, id, mods | HotkeyUtil.MOD_NOREPEAT, vk))
            {
                error = "可能已被其他程序占用";
                return false;
            }
            return true;
        }

        public string HotkeyStatusText
        {
            get
            {
                if (!string.IsNullOrEmpty(_hotkeyMessage)) return _hotkeyMessage;
                return "快捷键已生效";
            }
        }

        // ---------- polling ----------
        private async Task PollAsync()
        {
            if (_polling || _exiting) return;
            _polling = true;
            try
            {
                UpdateMemoryStatus();
                bool running = App.Instance.ServerRunning;
                if (running)
                {
                    bool got = false;
                    try
                    {
                        var root = await App.Instance.GetJsonAsync("/api/health", 1500);
                        if (root != null)
                        {
                            got = true;
                            _capturing = GetBool(root, "capturing");
                            bool autoOn = GetBool(root, "auto_on");
                            if (autoOn && !_autoOn)
                            {
                                EnsureModeAutoUi();
                            }
                            _autoOn = autoOn;
                            if (!_lastRunning || statusText.Text == "启动中…" || statusText.Text == "已停止")
                            {
                                ApplyRunningUi(true, "运行中");
                            }
                            statusText.Text = _capturing || _manualBusy ? "抓取中…" : "运行中";
                            ApplyTopBarState();
                            string err = GetString(root, "last_error");
                            double last = GetDouble(root, "last_capture", 0);
                            double errAt = GetDouble(root, "last_error_at", 0);
                            if (!string.IsNullOrEmpty(err))
                            {
                                // Show each distinct capture failure once; polling /api/health
                                // every 1.5s must not keep re-raising the same resource error.
                                if (errAt <= 0 || Math.Abs(errAt - _lastShownErrorAt) > 0.0005)
                                {
                                    if (errAt > 0) _lastShownErrorAt = errAt;
                                    SetError("抓取错误：" + err, 6);
                                }
                            }
                            else
                            {
                                _lastShownErrorAt = 0;
                                if (DateTime.UtcNow >= _infoErrorUntil)
                                {
                                if (_manualBusy || _capturing)
                                {
                                    if (_autoOn) SetNormalStatusInfo("持续抓取中…");
                                    else SetNormalStatusInfo("正在抓取…");
                                }
                                else if (last > 0)
                                {
                                    var dt = DateTimeOffset.FromUnixTimeSeconds((long)last).ToLocalTime();
                                    SetNormalStatusInfo($"上次抓取：{dt:HH:mm:ss}");
                                }
                                else SetNormalStatusInfo("服务已就绪");
                                }
                            }
                        }
                    }
                    catch { }
                    if (!got) SetNormalStatusInfo("正在连接本地服务…");
                    try
                    {
                        var td = await App.Instance.GetJsonAsync("/api/theme", 1200);
                        if (td != null)
                        {
                            string tv = Json.GetString(td, "theme");
                            if ((tv == "dark" && !App.Instance.IsDark) || (tv == "light" && App.Instance.IsDark))
                            {
                                App.Instance.ApplyTheme(tv == "dark");
                            }
                        }
                    }
                    catch { }
                }
                else
                {
                    if (_lastRunning || statusText.Text == "运行中" || statusText.Text == "抓取中…" || statusText.Text == "启动中…")
                    {
                        if (!_starting)
                        {
                            bool wasRunning = _lastRunning;
                            _autoOn = false;
                            _capturing = false;
                            ApplyRunningUi(false, "已停止");
                            if (wasRunning)
                            {
                                HideWebWithMessage("本地服务已停止，点击顶部“开始抓取”可重新启动");
                                SetError("本地服务已停止，点击“开始抓取”可重新启动", 12);
                            }
                        }
                    }
                    string stateTheme = App.Instance.ReadStateTheme();
                    if ((stateTheme == "dark" && !App.Instance.IsDark) || (stateTheme == "light" && App.Instance.IsDark))
                    {
                        App.Instance.ApplyTheme(stateTheme == "dark");
                    }
                }
            }
            finally
            {
                _polling = false;
            }
        }

        private static string FormatGb(long bytes)
        {
            return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.0") + " GB";
        }

        private static bool TryReadGamePrivateBytes(out long privateBytes, out bool ambiguous, out int count)
        {
            privateBytes = 0;
            ambiguous = false;
            count = 0;
            Process[] procs;
            try { procs = Process.GetProcessesByName("PetitPlanet"); }
            catch { return false; }
            if (procs == null || procs.Length == 0) return false;
            count = procs.Length;
            try
            {
                Process selected = null;
                try
                {
                    IntPtr hwnd = FindWindow(null, "星布谷地");
                    if (hwnd != IntPtr.Zero)
                    {
                        uint pid;
                        if (GetWindowThreadProcessId(hwnd, out pid) != 0)
                        {
                            foreach (var p in procs)
                            {
                                try { if ((uint)p.Id == pid) { selected = p; break; } } catch { }
                            }
                        }
                    }
                }
                catch { }
                if (selected == null && procs.Length == 1)
                {
                    selected = procs[0];
                }
                else if (selected == null)
                {
                    foreach (var p in procs)
                    {
                        try
                        {
                            if (p.MainWindowTitle == "星布谷地") { selected = p; break; }
                        }
                        catch { }
                    }
                }
                if (selected == null)
                {
                    ambiguous = true;
                    return false;
                }
                try
                {
                    privateBytes = selected.PrivateMemorySize64;
                    return privateBytes > 0;
                }
                catch { return false; }
            }
            finally
            {
                foreach (var p in procs)
                {
                    try { p.Dispose(); } catch { }
                }
            }
        }

        private void UpdateMemoryStatus()
        {
            try
            {
                var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
                if (!GlobalMemoryStatusEx(ref mem))
                {
                    memoryText.Text = "内存 —/—";
                    memoryText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                    memoryText.ToolTip = "无法读取系统内存状态";
                    return;
                }
                long avail = (long)Math.Min(mem.ullAvailPageFile, (ulong)long.MaxValue);
                long physAvail = (long)Math.Min(mem.ullAvailPhys, (ulong)long.MaxValue);
                bool hasGame = TryReadGamePrivateBytes(out long gamePrivate, out bool ambiguous, out int gameCount);
                long need = hasGame ? gamePrivate + (long)(1.5 * 1024 * 1024 * 1024) : 0;
                bool tight = hasGame && avail < need;
                string needText = hasGame ? FormatGb(need) : "—";
                string availText = FormatGb(avail);
                string needCompact = hasGame ? needText.Replace(" ", "") : "—";
                string availCompact = availText.Replace(" ", "");
                memoryText.Text = $"内存 {needCompact}/{availCompact}";
                memoryText.SetResourceReference(TextBlock.ForegroundProperty, tight ? "DangerBrush" : "MutedBrush");

                string state;
                if (tight) state = "内存不足，PSS 快照可能等待或失败";
                else if (hasGame) state = "内存充足，可创建 PSS 快照";
                else if (ambiguous) state = $"检测到 {gameCount} 个 PetitPlanet.exe 进程，无法确定活动实例";
                else if (gameCount > 0) state = "检测到 PetitPlanet.exe，但无法读取其内存";
                else state = "未检测到 PetitPlanet.exe";
                var tip = new System.Text.StringBuilder();
                tip.AppendLine("当前状态：" + state);
                tip.AppendLine(hasGame
                    ? $"预计需要：{needText}（游戏私有提交 {FormatGb(gamePrivate)} + 1.5 GB 余量）"
                    : (gameCount > 0 ? "预计需要：—（无法读取游戏进程内存）" : "预计需要：—（未检测到游戏进程）"));
                tip.AppendLine($"可用提交内存：{availText}");
                tip.AppendLine($"物理内存可用：{FormatGb(physAvail)}（负载 {mem.dwMemoryLoad}%）");
                if (tight) tip.Append("建议：关闭部分占用内存的程序后重试，或等待后台任务释放内存。");
                memoryText.ToolTip = tip.ToString();
            }
            catch
            {
                memoryText.Text = "内存 —/—";
                memoryText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                memoryText.ToolTip = "无法读取系统内存状态";
            }
        }

        private static bool GetBool(Dictionary<string, object> el, string name)
        {
            return Json.GetBool(el, name);
        }

        private static double GetDouble(Dictionary<string, object> el, string name, double def)
        {
            return Json.GetDouble(el, name, def);
        }

        private static string GetString(Dictionary<string, object> el, string name)
        {
            return Json.GetString(el, name);
        }

        private void HideWebWithMessage(string message, bool error = false)
        {
            _navPending = false;
            _revealSeq++;
            _bootAnimTimer.Stop();
            try { if (_controller != null) _controller.IsVisible = false; } catch { }
            bootOverlay.Visibility = Visibility.Visible;
            webMessage.Text = message ?? "";
            _bootShown = _bootTarget = 0;
            bootProgress.Value = 0;
        }

        private void StepBootProgress()
        {
            double diff = _bootTarget - _bootShown;
            if (Math.Abs(diff) < 0.25)
            {
                _bootShown = _bootTarget;
                bootProgress.Value = _bootShown;
                _bootAnimTimer.Stop();
                return;
            }
            double step = Math.Max(1.5, Math.Abs(diff) * 0.38);
            _bootShown += Math.Sign(diff) * step;
            if ((diff > 0 && _bootShown > _bootTarget) || (diff < 0 && _bootShown < _bootTarget)) _bootShown = _bootTarget;
            bootProgress.Value = Math.Max(0, Math.Min(100, _bootShown));
        }

        private void SetBootStage(string detail, double percent)
        {
            bootOverlay.Visibility = Visibility.Visible;
            if (!string.IsNullOrEmpty(detail)) webMessage.Text = detail;
            _bootTarget = Math.Max(0, Math.Min(100, percent));
            if (!_bootAnimTimer.IsEnabled) _bootAnimTimer.Start();
        }

        // ---------- window placement ----------
        private void RestoreWindowPlacement()
        {
            try
            {
                var s = App.Instance.Settings;
                if (!s.window_placement) return;
                double w = s.window_width, h = s.window_height;
                if (double.IsNaN(w) || double.IsInfinity(w) || w < MinWidth) w = Width;
                if (double.IsNaN(h) || double.IsInfinity(h) || h < MinHeight) h = Height;
                double vx = SystemParameters.VirtualScreenLeft, vy = SystemParameters.VirtualScreenTop;
                double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
                if (vw > 0 && vh > 0)
                {
                    w = Math.Min(w, Math.Max(MinWidth, vw));
                    h = Math.Min(h, Math.Max(MinHeight, vh));
                }
                Width = w;
                Height = h;
                double left = s.window_left, top = s.window_top;
                bool valid = !double.IsNaN(left) && !double.IsInfinity(left) && !double.IsNaN(top) && !double.IsInfinity(top);
                bool visible = valid && vw > 0 && vh > 0 &&
                    left + w > vx + 80 && left < vx + vw - 80 &&
                    top + 40 > vy && top < vy + vh - 60;
                if (visible)
                {
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
                    Left = left;
                    Top = top;
                }
                if (s.window_maximized) WindowState = WindowState.Maximized;
            }
            catch { }
        }

        private void SaveWindowPlacement()
        {
            try
            {
                var s = App.Instance.Settings;
                Rect r = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, Width, Height)
                    : RestoreBounds;
                if (r.IsEmpty || double.IsNaN(r.Left) || double.IsNaN(r.Top) || double.IsNaN(r.Width) || double.IsNaN(r.Height)) return;
                if (r.Width < 200 || r.Height < 150) return;
                s.window_placement = true;
                s.window_left = r.Left;
                s.window_top = r.Top;
                s.window_width = r.Width;
                s.window_height = r.Height;
                s.window_maximized = WindowState == WindowState.Maximized;
                App.Instance.SaveSettings();
            }
            catch { }
        }

        // ---------- service / capture actions ----------
        private async Task StartLocalServiceAsync()
        {
            if (_starting || App.Instance.ServerRunning) return;
            _starting = true;
            ApplyRunningUi(false, "启动中…");
            SetBootStage("正在启动本地服务…", 10);
            bool ok = await App.Instance.StartServerAsync((msg) =>
            {
                double pct = msg.Contains("等待") ? 30 : 14;
                SetBootStage(msg, pct);
            });
            _starting = false;
            if (ok)
            {
                ApplyRunningUi(true, "运行中");
                SetNormalStatusInfo("服务已就绪");
                if (App.Instance.ReadStateTheme() == null)
                {
                    await App.Instance.SetThemeAsync(App.Instance.IsDark);
                }
                SetBootStage("本地服务已就绪，正在初始化内置浏览器…", 52);
            }
            else
            {
                ApplyRunningUi(false, "启动失败");
                HideWebWithMessage("本地服务启动失败，请查看 state/launcher.log", true);
                SetError("本地服务启动失败，请查看 state/launcher.log", 20);
            }
            ApplyTopBarState();
        }

        private async Task StopAutoAsync()
        {
            if (!App.Instance.ServerRunning) { _autoOn = false; return; }
            var (ok, err, doc) = await App.Instance.PostJsonAsync("/api/auto",
                Json.Stringify(new { on = false }), null, 4000);
            if (ok && doc != null)
            {
                _autoOn = GetBool(doc, "on");
                SetInfo("已停止持续抓取");
            }
            else if (!ok)
            {
                SetError("停止持续抓取失败：" + (err ?? ""), 10);
            }
            ApplyTopBarState();
        }

        private async Task CaptureAsync(string trigger)
        {
            if (!App.Instance.ServerRunning || _manualBusy || _starting) return;
            _manualBusy = true;
            ApplyTopBarState();
            statusText.Text = "抓取中…";
            SetInfo("正在抓取…");
            try
            {
                var headers = new Dictionary<string, string> { ["X-PetitPlanet-Trigger"] = trigger };
                var (ok, err, doc) = await App.Instance.PostJsonAsync("/api/snapshot/capture", null, headers, 920000);
                if (ok)
                {
                    await RefreshPageAsync();
                    SetInfo($"抓取完成：{DateTime.Now:HH:mm:ss}");
                }
                else
                {
                    string msg = err ?? "未知错误";
                    if (msg == "capture_in_progress") msg = "已有抓取任务进行中";
                    double errAt = doc != null ? GetDouble(doc, "last_error_at", 0) : 0;
                    if (errAt > 0) _lastShownErrorAt = errAt;
                    SetError("抓取失败：" + msg, 12);
                    App.Instance.Log("抓取失败：" + msg);
                }
            }
            finally
            {
                _manualBusy = false;
                if (App.Instance.ServerRunning) statusText.Text = _capturing ? "抓取中…" : "运行中";
                ApplyTopBarState();
            }
        }

        private async Task ToggleAutoAsync()
        {
            if (!App.Instance.ServerRunning) return;
            if (_autoOn)
            {
                await StopAutoAsync();
                return;
            }
            var (ok, err, doc) = await App.Instance.PostJsonAsync("/api/auto",
                Json.Stringify(new { on = true, interval = App.Instance.Ui.auto_interval }), null, 4000);
            if (ok && doc != null)
            {
                var root = doc;
                _autoOn = GetBool(root, "on");
                double iv = GetDouble(root, "interval", App.Instance.Ui.auto_interval);
                if (_autoOn) EnsureModeAutoUi();
                SetInfo(_autoOn ? $"已开启持续抓取（{Math.Round(iv)} 秒）" : "已停止持续抓取");
            }
            else if (!ok)
            {
                SetError("持续抓取失败：" + (err ?? ""), 10);
            }
            ApplyTopBarState();
        }

        // ---------- event handlers ----------
        public async Task ExportMapPngAsync()
        {
            await ExecuteScriptSafeAsync("if(window.exportMapPng){window.exportMapPng();}");
        }

        private async Task SaveExportPngAsync(Dictionary<string, object> msg)
        {
            try
            {
                string data = Json.GetString(msg, "dataUrl");
                if (string.IsNullOrEmpty(data))
                {
                    SetError("导出失败：页面未返回图像数据");
                    await SendExportResultAsync("map", false, "页面未返回图像数据", false);
                    return;
                }
                int comma = data.IndexOf(',');
                string b64 = comma >= 0 ? data.Substring(comma + 1) : data;
                byte[] bytes = Convert.FromBase64String(b64);
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "保存地图 PNG",
                    Filter = "PNG 图片 (*.png)|*.png",
                    FileName = Json.GetString(msg, "filename") ?? "PetitPlanet-map.png",
                    AddExtension = true,
                    DefaultExt = ".png"
                };
                if (dlg.ShowDialog(this) != true)
                {
                    SetInfo("已取消导出地图 PNG");
                    await SendExportResultAsync("map", false, "已取消导出地图 PNG", true);
                    return;
                }
                await Task.Run(() => File.WriteAllBytes(dlg.FileName, bytes));
                SetInfo("已导出地图 PNG：" + dlg.FileName);
                await SendExportResultAsync("map", true, "已导出地图 PNG：" + Path.GetFileName(dlg.FileName), false);
            }
            catch (Exception ex)
            {
                SetError("导出地图 PNG 失败：" + ex.Message);
                await SendExportResultAsync("map", false, ex.Message, false);
            }
        }

        private async Task SaveExportJsonAsync(Dictionary<string, object> msg)
        {
            try
            {
                string content = Json.GetString(msg, "content");
                if (string.IsNullOrEmpty(content))
                {
                    SetError("导出失败：页面未返回 JSON 数据");
                    await SendExportResultAsync("json", false, "页面未返回 JSON 数据", false);
                    return;
                }
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "导出 JSON 数据",
                    Filter = "JSON 文件 (*.json)|*.json|所有文件 (*.*)|*.*",
                    FileName = Json.GetString(msg, "filename") ?? "PetitPlanet-data.json",
                    AddExtension = true,
                    DefaultExt = ".json"
                };
                if (dlg.ShowDialog(this) != true)
                {
                    SetInfo("已取消导出 JSON");
                    await SendExportResultAsync("json", false, "已取消导出 JSON", true);
                    return;
                }
                await Task.Run(() => File.WriteAllText(dlg.FileName, content, new System.Text.UTF8Encoding(false)));
                SetInfo("已导出 JSON 数据：" + dlg.FileName);
                await SendExportResultAsync("json", true, "已导出 JSON 数据：" + Path.GetFileName(dlg.FileName), false);
            }
            catch (Exception ex)
            {
                SetError("导出 JSON 数据失败：" + ex.Message);
                await SendExportResultAsync("json", false, ex.Message, false);
            }
        }

        private async Task SendExportResultAsync(string kind, bool ok, string message, bool cancelled)
        {
            try
            {
                var payload = new Dictionary<string, object>
                {
                    ["kind"] = kind,
                    ["ok"] = ok,
                    ["message"] = message ?? "",
                    ["error"] = ok ? "" : (message ?? ""),
                    ["cancelled"] = cancelled
                };
                await ExecuteScriptSafeAsync("if(window.ppExportResult){window.ppExportResult(" + Json.Stringify(payload) + ");}");
            }
            catch { }
        }

        public async Task ExitAppAsync()
        {
            if (_exiting) return;
            _exiting = true;
            _closed = true;
            SaveWindowPlacement();
            _pollTimer.Stop();
            _bootAnimTimer.Stop();
            UninstallMouseNavHook();
            try { if (_hwnd != IntPtr.Zero) { UnregisterHotKey(_hwnd, HOTKEY_CAPTURE); UnregisterHotKey(_hwnd, HOTKEY_TOGGLE_AUTO); } } catch { }
            try { await App.Instance.StopServerAsync(); } catch { }
            try { _controller?.Close(); } catch { }
            _controller = null;
            Application.Current.Shutdown();
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_exiting) return;
            SaveWindowPlacement();
            e.Cancel = true;
            _ = ExitAppAsync();
        }
    }
}
