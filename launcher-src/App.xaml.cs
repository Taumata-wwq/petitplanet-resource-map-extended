using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace PetitPlanetMap
{
    public class UiPrefs
    {
        public string mouse_mode { get; set; } = "native";
        public int auto_interval { get; set; } = 10;
        public bool labels { get; set; } = true;
        public bool alt_hide_quality { get; set; } = false;
        public bool alt_hide_rainbow { get; set; } = false;
        public bool alt_hide_uncollected { get; set; } = false;
        public bool show_craftable_mark { get; set; } = true;
        public int bio_icon_scale { get; set; } = 100;
    }

    public class LauncherSettings
    {
        public string hotkey_capture { get; set; } = "Ctrl+Shift+F8";
        public string hotkey_toggle_auto { get; set; } = "Ctrl+Shift+F9";
        public string theme { get; set; } = "light";
        public string capture_mode { get; set; } = "single";
        public bool window_placement { get; set; } = false;
        public double window_left { get; set; } = 0;
        public double window_top { get; set; } = 0;
        public double window_width { get; set; } = 1440;
        public double window_height { get; set; } = 900;
        public bool window_maximized { get; set; } = false;
        public string accent_preset { get; set; } = "green";
        public string accent_custom { get; set; } = "#7B5EA7";
        public bool auto_check_update { get; set; } = false;
        public UiPrefs ui { get; set; } = new UiPrefs();
    }

    public partial class App : Application
    {
        public static App Instance => (App)Current;
        public const string AppVersion = "v1.1.2-6";

        public string Root { get; } = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        public string StateDir => Path.Combine(Root, "state");
        public string BaseUrl => "http://127.0.0.1:8791";
        public int Port => 8791;

        public LauncherSettings Settings { get; private set; } = new LauncherSettings();
        public UiPrefs Ui
        {
            get
            {
                if (Settings.ui == null) Settings.ui = new UiPrefs();
                return Settings.ui;
            }
        }
        public bool IsDark { get; private set; }
        public Process ServerProcess { get; private set; }
        public bool ServerRunning => ServerProcess != null && !ServerProcess.HasExited;

        public SettingsWindow SettingsWindow { get; private set; }

        private readonly object _logLock = new object();
        private readonly SemaphoreSlim _serverLock = new SemaphoreSlim(1, 1);
        private HttpClient _http;

        public HttpClient Http
        {
            get
            {
                if (_http == null)
                {
                    var handler = new HttpClientHandler { UseProxy = false };
                    _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
                }
                return _http;
            }
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Directory.CreateDirectory(StateDir);
            TrimLog();
            LoadSettings();
            string stateTheme = ReadStateTheme();
            ApplyTheme((stateTheme ?? Settings.theme) == "dark");
            var win = new MainWindow();
            MainWindow = win;
            win.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                if (ServerRunning)
                {
                    Task.Run(async () => await StopServerAsync()).Wait(TimeSpan.FromSeconds(16));
                }
                if (ServerProcess != null)
                {
                    try { KillTree(ServerProcess); } catch { }
                }
            }
            catch { }
            base.OnExit(e);
        }

        // ---------- settings / theme ----------
        public void LoadSettings()
        {
            try
            {
                string path = Path.Combine(StateDir, "launcher_settings.json");
                if (File.Exists(path))
                {
                    var loaded = Json.Deserialize<LauncherSettings>(File.ReadAllText(path, Encoding.UTF8));
                    if (loaded != null) Settings = loaded;
                }
            }
            catch { }
            if (Settings.hotkey_capture == null) Settings.hotkey_capture = "";
            if (Settings.hotkey_toggle_auto == null) Settings.hotkey_toggle_auto = "";
            if (Settings.capture_mode != "auto") Settings.capture_mode = "single";
            if (Settings.accent_preset == null) Settings.accent_preset = "green";
            if (Settings.accent_preset != "custom" && Settings.accent_preset != "green" && Settings.accent_preset != "blue" &&
                Settings.accent_preset != "purple" && Settings.accent_preset != "orange" && Settings.accent_preset != "rose")
                Settings.accent_preset = "green";
            Settings.accent_custom = NormalizeAccentHex(Settings.accent_custom) ?? "#7B5EA7";
            if (Settings.ui == null) Settings.ui = new UiPrefs();
            ClampUi();
        }

        private void ClampUi()
        {
            var ui = Ui;
            if (ui.mouse_mode != "game" && ui.mouse_mode != "native") ui.mouse_mode = "native";
            if (ui.auto_interval < 5) ui.auto_interval = 5;
            if (ui.auto_interval > 60) ui.auto_interval = 60;
            if (ui.bio_icon_scale < 40) ui.bio_icon_scale = 40;
            if (ui.bio_icon_scale > 125) ui.bio_icon_scale = 125;
        }

        // Page-side UI preferences are the source of truth while the map is open;
        // the launcher mirrors them for the settings window and persists them.
        public void UpdateUiPrefsFromPage(Dictionary<string, object> prefs)
        {
            if (prefs == null) return;
            var ui = Ui;
            bool changed = false;
            string mm = Json.GetString(prefs, "mouseMode");
            if ((mm == "native" || mm == "game") && ui.mouse_mode != mm) { ui.mouse_mode = mm; changed = true; }
            if (Json.TryGet(prefs, "autoInterval", out var ivObj))
            {
                int iv = Math.Max(5, Math.Min(60, Json.GetInt(prefs, "autoInterval", ui.auto_interval)));
                if (ui.auto_interval != iv) { ui.auto_interval = iv; changed = true; }
            }
            bool? lb = ReadBool(prefs, "labels");
            if (lb.HasValue && ui.labels != lb.Value) { ui.labels = lb.Value; changed = true; }
            bool? aq = ReadBool(prefs, "altHideQuality");
            if (aq.HasValue && ui.alt_hide_quality != aq.Value) { ui.alt_hide_quality = aq.Value; changed = true; }
            bool? ar = ReadBool(prefs, "altHideRainbow");
            if (ar.HasValue && ui.alt_hide_rainbow != ar.Value) { ui.alt_hide_rainbow = ar.Value; changed = true; }
            bool? au = ReadBool(prefs, "altHideUncollected");
            if (au.HasValue && ui.alt_hide_uncollected != au.Value) { ui.alt_hide_uncollected = au.Value; changed = true; }
            bool? sc = ReadBool(prefs, "showCraftableMark");
            if (sc.HasValue && ui.show_craftable_mark != sc.Value) { ui.show_craftable_mark = sc.Value; changed = true; }
            if (Json.TryGet(prefs, "bioIconScale", out var bsObj))
            {
                int pct = Math.Max(40, Math.Min(125, Json.GetInt(prefs, "bioIconScale", ui.bio_icon_scale)));
                if (ui.bio_icon_scale != pct) { ui.bio_icon_scale = pct; changed = true; }
            }
            if (changed)
            {
                ClampUi();
                SaveSettings();
                try { SettingsWindow?.LoadFromUi(); } catch { }
            }
        }

        private static bool? ReadBool(Dictionary<string, object> prefs, string name)
        {
            if (Json.TryGet(prefs, name, out var v) && v is bool) return (bool)v;
            return null;
        }

        public string UiPrefsJsonForPage()
        {
            var ui = Ui;
            var dict = new Dictionary<string, object>
            {
                ["mouseMode"] = ui.mouse_mode,
                ["autoInterval"] = ui.auto_interval,
                ["labels"] = ui.labels,
                ["altHideQuality"] = ui.alt_hide_quality,
                ["altHideRainbow"] = ui.alt_hide_rainbow,
                ["altHideUncollected"] = ui.alt_hide_uncollected,
                ["showCraftableMark"] = ui.show_craftable_mark,
                ["bioIconScale"] = ui.bio_icon_scale
            };
            return Json.Stringify(dict);
        }

        public void SetCaptureMode(string mode)
        {
            Settings.capture_mode = mode == "auto" ? "auto" : "single";
            SaveSettings();
        }

        public void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(StateDir);
                string path = Path.Combine(StateDir, "launcher_settings.json");
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, Json.Stringify(Settings), new UTF8Encoding(false));
                MoveReplace(tmp, path);
            }
            catch { }
        }

        public void ApplyTheme(bool dark)
        {
            IsDark = dark;
            Settings.theme = dark ? "dark" : "light";
            var r = Resources;
            if (dark)
            {
                r["BgBrush"] = Brush("#14181D");
                r["PanelBrush"] = Brush("#1B2026");
                r["TextBrush"] = Brush("#E4EAF0");
                r["MutedBrush"] = Brush("#95A2B0");
                r["LineBrush"] = Brush("#333D48");
                r["InputBrush"] = Brush("#171C22");
                r["HoverBrush"] = Brush("#2C343E");
                r["DangerBrush"] = Brush("#EF8878");
                r["OkBrush"] = Brush("#84C47A");
            }
            else
            {
                r["BgBrush"] = Brush("#E8EAED");
                r["PanelBrush"] = Brush("#F5F6F8");
                r["TextBrush"] = Brush("#252B32");
                r["MutedBrush"] = Brush("#6C7785");
                r["LineBrush"] = Brush("#D5DBE2");
                r["InputBrush"] = Brush("#FFFFFF");
                r["HoverBrush"] = Brush("#E5E9EE");
                r["DangerBrush"] = Brush("#C13D2E");
                r["OkBrush"] = Brush("#4F8F4E");
            }
            ApplyAccentBrushes();
        }

        public static string NormalizeAccentHex(string value)
        {
            try
            {
                string s = (value ?? "").Trim();
                if (s.StartsWith("#")) s = s.Substring(1);
                if (s.Length != 6) return null;
                foreach (char c in s)
                {
                    bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                    if (!hex) return null;
                }
                return "#" + s.ToUpperInvariant();
            }
            catch { return null; }
        }

        public string ResolveAccentHex()
        {
            string preset = (Settings.accent_preset ?? "green").ToLowerInvariant();
            if (preset == "custom")
            {
                string custom = NormalizeAccentHex(Settings.accent_custom);
                if (custom != null) return custom;
                preset = "green";
            }
            switch (preset)
            {
                case "blue": return IsDark ? "#58A6CC" : "#2F7EA6";
                case "purple": return IsDark ? "#9283D9" : "#6B5BB5";
                case "orange": return IsDark ? "#DE9448" : "#B86A24";
                case "rose": return IsDark ? "#DB6B80" : "#B4465B";
                default: return IsDark ? "#4F9A78" : "#3D7F5F";
            }
        }

        private static string AccentInkFor(string hex)
        {
            try
            {
                Color c = (Color)ColorConverter.ConvertFromString(hex);
                double lum = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
                return lum > 160 ? "#1B2026" : "#FFFFFF";
            }
            catch { return "#FFFFFF"; }
        }

        private void ApplyAccentBrushes()
        {
            string hex = ResolveAccentHex();
            Resources["AccentBrush"] = Brush(hex);
            Resources["AccentTextBrush"] = Brush(AccentInkFor(hex));
        }

        public void SetAccent(string preset, string custom)
        {
            string p = (preset ?? "green").ToLowerInvariant();
            if (p != "custom" && p != "green" && p != "blue" && p != "purple" && p != "orange" && p != "rose") p = "green";
            string c = NormalizeAccentHex(custom) ?? Settings.accent_custom ?? "#7B5EA7";
            bool changed = Settings.accent_preset != p || Settings.accent_custom != c;
            Settings.accent_preset = p;
            Settings.accent_custom = c;
            ApplyAccentBrushes();
            if (changed) SaveSettings();
        }

        private static SolidColorBrush Brush(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

        public string ReadStateTheme()
        {
            try
            {
                string path = Path.Combine(StateDir, "theme.json");
                if (!File.Exists(path)) return null;
                var root = Json.Parse(File.ReadAllText(path, Encoding.UTF8));
                string v = Json.GetString(root, "theme");
                if (v == "dark" || v == "light") return v;
            }
            catch { }
            return null;
        }

        public async Task SetThemeAsync(bool dark)
        {
            ApplyTheme(dark);
            SaveSettings();
            if (ServerRunning)
            {
                try
                {
                    await PostJsonAsync("/api/theme", Json.Stringify(new { theme = dark ? "dark" : "light" }), null, 2500);
                }
                catch { }
            }
            else
            {
                try
                {
                    Directory.CreateDirectory(StateDir);
                    string path = Path.Combine(StateDir, "theme.json");
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, Json.Stringify(new { theme = dark ? "dark" : "light" }), new UTF8Encoding(false));
                    MoveReplace(tmp, path);
                }
                catch { }
            }
        }

        // ---------- game profile ----------
        public string ReadProfile()
        {
            try
            {
                string path = Path.Combine(StateDir, "game_profile.json");
                if (!File.Exists(path)) return "auto";
                var root = Json.Parse(File.ReadAllText(path, Encoding.UTF8));
                string v = (Json.GetString(root, "profile") ?? "auto").ToLowerInvariant();
                if (v == "auto" || v == "domestic" || v == "international") return v;
            }
            catch { }
            return "auto";
        }

        public void WriteProfile(string profile)
        {
            try
            {
                Directory.CreateDirectory(StateDir);
                string path = Path.Combine(StateDir, "game_profile.json");
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, Json.Stringify(new { profile }), new UTF8Encoding(false));
                MoveReplace(tmp, path);
            }
            catch { }
        }

        // ---------- logging ----------
        private void TrimLog()
        {
            try
            {
                string path = Path.Combine(StateDir, "launcher.log");
                if (!File.Exists(path)) return;
                var fi = new FileInfo(path);
                if (fi.Length <= 2 * 1024 * 1024) return;
                byte[] all = File.ReadAllBytes(path);
                int keep = 512 * 1024;
                byte[] tail = new byte[Math.Min(keep, all.Length)];
                Buffer.BlockCopy(all, all.Length - tail.Length, tail, 0, tail.Length);
                File.WriteAllBytes(path, tail);
            }
            catch { }
        }

        public void Log(string message)
        {
            try
            {
                lock (_logLock)
                {
                    string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
                    File.AppendAllText(Path.Combine(StateDir, "launcher.log"), line, new UTF8Encoding(false));
                }
            }
            catch { }
        }

        // ---------- server process ----------
        public async Task<bool> StartServerAsync(Action<string> onProgress = null)
        {
            await _serverLock.WaitAsync();
            try
            {
                if (ServerRunning) return true;
                string python = Path.Combine(Root, "runtime", "python.exe");
                string script = Path.Combine(Root, "snapshot_server.py");
                if (!File.Exists(python) || !File.Exists(script))
                {
                    Log($"启动失败：缺少运行时或服务脚本 python={File.Exists(python)} script={File.Exists(script)}");
                    return false;
                }
                var psi = new ProcessStartInfo
                {
                    FileName = python,
                    Arguments = $"-X utf8 snapshot_server.py {Port}",
                    WorkingDirectory = Root,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                psi.Environment["PYTHONUTF8"] = "1";
                psi.Environment["PYTHONIOENCODING"] = "utf-8";
                Log($"启动本地服务：{python} -X utf8 snapshot_server.py {Port}");
                if (onProgress != null) onProgress("正在启动本地服务进程…");
                var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                proc.OutputDataReceived += (s, e) => { if (e.Data != null) Log("PY " + e.Data); };
                proc.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Log("PY-ERR " + e.Data); };
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                ServerProcess = proc;
                if (onProgress != null) onProgress("正在等待本地服务就绪…");
                bool ready = await WaitServerReadyAsync(TimeSpan.FromSeconds(20));
                if (ready)
                {
                    Log("本地服务已就绪");
                    return true;
                }
                Log("本地服务启动超时或失败");
                try { KillTree(proc); } catch { }
                ServerProcess = null;
                return false;
            }
            finally
            {
                _serverLock.Release();
            }
        }

        public async Task<bool> WaitServerReadyAsync(TimeSpan timeout)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < timeout)
            {
                if (ServerProcess != null && ServerProcess.HasExited) return false;
                try
                {
                    var doc = await GetJsonAsync("/api/health", 1200);
                    if (doc != null) return true;
                }
                catch { }
                await Task.Delay(150);
            }
            return false;
        }

        public async Task StopServerAsync()
        {
            await _serverLock.WaitAsync();
            try
            {
                var proc = ServerProcess;
                if (proc == null) return;
                Log("停止本地服务");
                try
                {
                    if (!proc.HasExited)
                    {
                        await PostJsonAsync("/api/shutdown", null,
                            new Dictionary<string, string> { ["X-PetitPlanet-Stop"] = "1" }, 15000);
                    }
                }
                catch { }
                try
                {
                    if (!proc.HasExited) proc.WaitForExit(4000);
                    if (!proc.HasExited) KillTree(proc);
                }
                catch { }
                ServerProcess = null;
            }
            finally
            {
                _serverLock.Release();
            }
        }

        // ---------- HTTP ----------
        public async Task<Dictionary<string, object>> GetJsonAsync(string path, int timeoutMs = 4000)
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            using var req = new HttpRequestMessage(HttpMethod.Get, BaseUrl + path);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token);
            string text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) return null;
            return Json.Parse(text);
        }

        public async Task<(bool ok, string error, Dictionary<string, object> doc)> PostJsonAsync(string path, string jsonBody, Dictionary<string, string> headers = null, int timeoutMs = 30000)
        {
            try
            {
                using var cts = new CancellationTokenSource(timeoutMs);
                using var req = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path);
                req.Headers.TryAddWithoutValidation("X-PetitPlanet-Action", "1");
                if (headers != null)
                {
                    foreach (var kv in headers) req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                }
                string body = jsonBody ?? "";
                req.Content = new StringContent(body, Encoding.UTF8, "application/json");
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token);
                string text = await resp.Content.ReadAsStringAsync();
                Dictionary<string, object> doc = null;
                try { doc = Json.Parse(text); } catch { }
                if (resp.IsSuccessStatusCode)
                {
                    bool ok = true;
                    if (doc != null && Json.TryGet(doc, "ok", out var okEl) && okEl is bool && !(bool)okEl)
                    {
                        ok = false;
                    }
                    string err = null;
                    if (!ok && doc != null) err = Json.GetScalar(doc, "error");
                    return (ok, err, doc);
                }
                string error = doc != null ? (Json.GetScalar(doc, "error") ?? $"HTTP {(int)resp.StatusCode}") : $"HTTP {(int)resp.StatusCode}";
                return (false, error, doc);
            }
            catch (Exception ex)
            {
                return (false, ex.Message, null);
            }
        }

        // ---------- child windows ----------
        public void OpenSettingsWindow()
        {
            if (SettingsWindow != null && SettingsWindow.IsLoaded) { SettingsWindow.Activate(); return; }
            SettingsWindow = new SettingsWindow { Owner = MainWindow };
            SettingsWindow.Closed += (s, e) => SettingsWindow = null;
            SettingsWindow.Show();
        }

        public void OpenPath(string path)
        {
            try
            {
                if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        }

        // .NET Framework 4.8 没有 File.Move(src, dst, overwrite) 与 Process.Kill(entireProcessTree)。
        private static void MoveReplace(string tmp, string path)
        {
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static void KillTree(Process proc)
        {
            if (proc == null || proc.HasExited) return;
            try
            {
                var psi = new ProcessStartInfo("taskkill", $"/PID {proc.Id} /T /F")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var killer = Process.Start(psi))
                {
                    if (killer != null) killer.WaitForExit(3000);
                }
            }
            catch { }
            try { if (!proc.HasExited) proc.Kill(); } catch { }
        }
    }
}
