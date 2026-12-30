using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace PetitPlanetMap
{
    public class SettingsWindow : Window
    {
        private TextBox _captureBox;
        private TextBox _autoBox;
        private TextBlock _status;
        private RadioButton _profileAuto;
        private RadioButton _profileDomestic;
        private RadioButton _profileInternational;
        private RadioButton _themeLight;
        private RadioButton _themeDark;
        private RadioButton _mouseNative;
        private RadioButton _mouseGame;
        private CheckBox _chkLabels;
        private CheckBox _chkAltQuality;
        private CheckBox _chkAltRainbow;
        private CheckBox _chkAltUncollected;
        private CheckBox _chkCraftable;
        private TextBlock _exportStatus;
        private ScrollViewer _scroll;
        private Slider _intervalSlider;
        private Slider _scaleSlider;
        private TextBlock _intervalLabel;
        private TextBlock _scaleLabel;
        private DispatcherTimer _applyTimer;
        private bool _loading;

        public SettingsWindow()
        {
            Title = "设置 · 星布谷地资源地图";
            Ui.ApplyWindow(this, 560, 680, 540, 620);
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            _applyTimer.Tick += (s, e) => { _applyTimer.Stop(); CommitSliders(); };
            Closed += (s, e) => { try { if (_applyTimer.IsEnabled) { _applyTimer.Stop(); CommitSliders(); } } catch { } };
            BuildUi();
            RefreshFromSettings();
            LoadProfileUi();
            LoadFromUi();
            Loaded += (s, e) => { try { _scroll?.ScrollToTop(); } catch { } };
        }

        private void BuildUi()
        {
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _scroll = scroll;
            var root = new StackPanel { Margin = new Thickness(12, 10, 12, 10) };
            scroll.Content = root;

            var main = new Grid();
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = Ui.HeaderBar("设置", "更改后自动保存并即时同步到地图");
            Grid.SetRow(header, 0);
            main.Children.Add(header);

            Grid.SetRow(scroll, 1);
            main.Children.Add(scroll);

            _status = Ui.Text("在左侧调整设置，更改后自动保存并即时同步到地图", 11.5, false, "MutedBrush");
            _status.TextTrimming = TextTrimming.CharacterEllipsis;
            var footer = Ui.FooterBar(_status);
            Grid.SetRow(footer, 2);
            main.Children.Add(footer);
            Content = main;

            // 显示
            var displayPanel = new StackPanel();
            var themeRow = RowWithLabel("明暗切换");
            _themeLight = Radio("日间", "settings_theme", Theme_Checked);
            _themeDark = Radio("夜间", "settings_theme", Theme_Checked);
            themeRow.Children.Add(_themeLight);
            themeRow.Children.Add(_themeDark);
            displayPanel.Children.Add(themeRow);

            var mouseRow = RowWithLabel("鼠标模式");
            _mouseNative = Radio("原生", "settings_mouse", MouseMode_Checked);
            _mouseGame = Radio("游戏", "settings_mouse", MouseMode_Checked);
            mouseRow.Children.Add(_mouseNative);
            mouseRow.Children.Add(_mouseGame);
            displayPanel.Children.Add(mouseRow);
            var mouseHint = Ui.Text("原生：左键旋转、右键平移；游戏：左键平移、右键旋转。", 11.5, false, "MutedBrush");
            mouseHint.TextWrapping = TextWrapping.Wrap;
            mouseHint.Margin = new Thickness(110, 0, 0, 2);
            displayPanel.Children.Add(mouseHint);
            root.Children.Add(SectionCard("显示", displayPanel));

            // 地图与抓取
            var mapPanel = new StackPanel();
            _chkLabels = Check("显示矿体 / 玩家标注");
            _chkLabels.Margin = new Thickness(0, 0, 0, 10);
            _chkLabels.Checked += UiSetting_Changed;
            _chkLabels.Unchecked += UiSetting_Changed;
            mapPanel.Children.Add(_chkLabels);

            var intervalRow = RowWithLabel("持续抓取间隔");
            _intervalSlider = Slider(5, 60, 1, 200);
            _intervalSlider.ValueChanged += Slider_ValueChanged;
            _intervalLabel = Ui.Text("10 秒", 12, false, "MutedBrush");
            _intervalLabel.Width = 54;
            _intervalLabel.Margin = new Thickness(8, 0, 0, 0);
            intervalRow.Children.Add(_intervalSlider);
            intervalRow.Children.Add(_intervalLabel);
            mapPanel.Children.Add(intervalRow);

            var scaleRow = RowWithLabel("生物图标大小");
            _scaleSlider = Slider(40, 125, 5, 200);
            _scaleSlider.ValueChanged += Slider_ValueChanged;
            _scaleLabel = Ui.Text("100%", 12, false, "MutedBrush");
            _scaleLabel.Width = 54;
            _scaleLabel.Margin = new Thickness(8, 0, 0, 0);
            scaleRow.Children.Add(_scaleSlider);
            scaleRow.Children.Add(_scaleLabel);
            mapPanel.Children.Add(scaleRow);

            _chkCraftable = Check("未解锁菜谱显示可制作问号标识");
            _chkCraftable.Margin = new Thickness(0, 4, 0, 8);
            _chkCraftable.Checked += UiSetting_Changed;
            _chkCraftable.Unchecked += UiSetting_Changed;
            mapPanel.Children.Add(_chkCraftable);

            var exportRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            var exportBtn = Ui.Button("导出当前地图 PNG", async (s, e) =>
            {
                _status.Text = "正在裁剪当前显示区域并导出 PNG…";
                if (Application.Current.MainWindow is MainWindow mw)
                {
                    await mw.ExportMapPngAsync();
                    _status.Text = "已请求导出当前地图 PNG，请在保存对话框中选择位置";
                }
            });
            exportRow.Children.Add(exportBtn);
            _exportStatus = Ui.Text("仅导出当前视口内有显示的区域（自动裁剪并保留安全边距）", 11.5, false, "MutedBrush");
            _exportStatus.Margin = new Thickness(10, 0, 0, 0);
            _exportStatus.VerticalAlignment = VerticalAlignment.Center;
            exportRow.Children.Add(_exportStatus);
            mapPanel.Children.Add(exportRow);
            root.Children.Add(SectionCard("地图与抓取", mapPanel));

            // 生物描边：三列
            var altPanel = new Grid();
            for (int i = 0; i < 3; i++) altPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _chkAltQuality = Check("品质描边");
            _chkAltRainbow = Check("炫彩描边");
            _chkAltUncollected = Check("未解锁描边");
            var altChecks = new[] { _chkAltQuality, _chkAltRainbow, _chkAltUncollected };
            for (int i = 0; i < altChecks.Length; i++)
            {
                var cb = altChecks[i];
                cb.Margin = new Thickness(0, 0, 8, 2);
                cb.Checked += UiSetting_Changed;
                cb.Unchecked += UiSetting_Changed;
                Grid.SetColumn(cb, i);
                altPanel.Children.Add(cb);
            }
            root.Children.Add(SectionCard("生物描边", altPanel));

            // 游戏区服
            var gamePanel = new StackPanel();
            var profileRow = RowWithLabel("游戏区服");
            _profileAuto = ProfileRadio("自动");
            _profileDomestic = ProfileRadio("国服");
            _profileInternational = ProfileRadio("国际服");
            profileRow.Children.Add(_profileAuto);
            profileRow.Children.Add(_profileDomestic);
            profileRow.Children.Add(_profileInternational);
            gamePanel.Children.Add(profileRow);
            root.Children.Add(SectionCard("游戏", gamePanel));

            // 全局快捷键
            var hotkeyPanel = new StackPanel();
            var hint = Ui.Text("点击输入框后按下组合键；Esc 取消，Backspace 清空（不启用该快捷键）", 11.5, false, "MutedBrush");
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 0, 0, 8);
            hotkeyPanel.Children.Add(hint);
            hotkeyPanel.Children.Add(HotkeyRow("单次抓取", out _captureBox));
            hotkeyPanel.Children.Add(HotkeyRow("持续抓取开关", out _autoBox));
            root.Children.Add(SectionCard("全局快捷键", hotkeyPanel));

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            buttons.Children.Add(Ui.Button("打开启动器日志", (s, e) => App.Instance.OpenPath(Path.Combine(App.Instance.StateDir, "launcher.log"))));
            root.Children.Add(buttons);
        }

        private static Border SectionCard(string title, UIElement body)
        {
            var panel = new StackPanel();
            var header = Ui.Text(title, 12.5, true);
            header.Margin = new Thickness(0, 0, 0, 8);
            panel.Children.Add(header);
            panel.Children.Add(body);
            return Ui.CardBox(panel, new Thickness(0, 0, 0, 10), new Thickness(12, 10, 12, 6));
        }

        private StackPanel RowWithLabel(string label)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var lbl = Ui.Text(label, 12.5);
            lbl.Width = 110;
            row.Children.Add(lbl);
            return row;
        }

        private RadioButton Radio(string text, string group, RoutedEventHandler handler)
        {
            var rb = new RadioButton
            {
                Content = text,
                GroupName = group,
                Style = (Style)Application.Current.FindResource("FlatRadio"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0)
            };
            rb.Checked += handler;
            return rb;
        }

        private RadioButton ProfileRadio(string text)
        {
            var rb = new RadioButton
            {
                Content = text,
                GroupName = "settings_profile",
                Style = (Style)Application.Current.FindResource("FlatRadio"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0)
            };
            rb.Checked += Profile_Checked;
            return rb;
        }

        private CheckBox Check(string text)
        {
            var cb = new CheckBox { Content = text, VerticalContentAlignment = VerticalAlignment.Center };
            cb.Style = (Style)Application.Current.FindResource("FlatCheck");
            return cb;
        }

        private Slider Slider(double min, double max, double tick, double width)
        {
            return new Slider
            {
                Minimum = min,
                Maximum = max,
                TickFrequency = tick,
                SmallChange = tick,
                LargeChange = Math.Max(tick, (max - min) / 5),
                IsSnapToTickEnabled = true,
                Width = width,
                VerticalAlignment = VerticalAlignment.Center,
                FocusVisualStyle = null
            };
        }

        private StackPanel HotkeyRow(string label, out TextBox box)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var lbl = Ui.Text(label, 12.5);
            lbl.Width = 110;
            row.Children.Add(lbl);
            var tb = new TextBox
            {
                Width = 170,
                Height = 26,
                IsReadOnly = true,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Cursor = Cursors.IBeam
            };
            tb.Style = (Style)Application.Current.FindResource("FlatInput");
            tb.PreviewKeyDown += HotkeyBox_PreviewKeyDown;
            tb.GotFocus += (s, e) => _status.Text = "请按下想要的组合键";
            box = tb;
            row.Children.Add(tb);
            return row;
        }

        private void LoadProfileUi()
        {
            _loading = true;
            string p = App.Instance.ReadProfile();
            _profileAuto.IsChecked = p == "auto";
            _profileDomestic.IsChecked = p == "domestic";
            _profileInternational.IsChecked = p == "international";
            _loading = false;
        }

        private void RefreshFromSettings()
        {
            var s = App.Instance.Settings;
            _captureBox.Text = s.hotkey_capture ?? "";
            _autoBox.Text = s.hotkey_toggle_auto ?? "";
        }

        public void LoadFromUi()
        {
            _loading = true;
            try
            {
                var ui = App.Instance.Ui;
                if (App.Instance.IsDark) _themeDark.IsChecked = true; else _themeLight.IsChecked = true;
                if (ui.mouse_mode == "game") _mouseGame.IsChecked = true; else _mouseNative.IsChecked = true;
                _chkLabels.IsChecked = ui.labels;
                _chkAltQuality.IsChecked = !ui.alt_hide_quality;
                _chkAltRainbow.IsChecked = !ui.alt_hide_rainbow;
                _chkAltUncollected.IsChecked = !ui.alt_hide_uncollected;
                _chkCraftable.IsChecked = ui.show_craftable_mark;
                _intervalSlider.Value = Math.Max(5, Math.Min(60, ui.auto_interval));
                _intervalLabel.Text = ((int)Math.Round(_intervalSlider.Value)) + " 秒";
                _scaleSlider.Value = Math.Max(40, Math.Min(125, ui.bio_icon_scale));
                _scaleLabel.Text = ((int)Math.Round(_scaleSlider.Value)) + "%";
            }
            finally
            {
                _loading = false;
            }
        }

        private void ApplyToPage()
        {
            if (Application.Current.MainWindow is MainWindow mw)
            {
                _ = mw.ApplyUiPrefsToPageAsync();
            }
        }

        private void SaveAndApply(string status)
        {
            App.Instance.SaveSettings();
            ApplyToPage();
            if (!string.IsNullOrEmpty(status)) _status.Text = status;
        }

        private async void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            bool dark = ReferenceEquals(sender, _themeDark);
            await App.Instance.SetThemeAsync(dark);
            _status.Text = dark ? "已切换为夜间主题" : "已切换为日间主题";
        }

        private void MouseMode_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            App.Instance.Ui.mouse_mode = ReferenceEquals(sender, _mouseGame) ? "game" : "native";
            SaveAndApply(App.Instance.Ui.mouse_mode == "game" ? "鼠标模式：游戏模式" : "鼠标模式：原生模式");
        }

        private void UiSetting_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var ui = App.Instance.Ui;
            ui.labels = _chkLabels.IsChecked == true;
            ui.alt_hide_quality = _chkAltQuality.IsChecked != true;
            ui.alt_hide_rainbow = _chkAltRainbow.IsChecked != true;
            ui.alt_hide_uncollected = _chkAltUncollected.IsChecked != true;
            ui.show_craftable_mark = _chkCraftable.IsChecked == true;
            SaveAndApply("地图显示设置已保存");
        }

        private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_intervalLabel != null && _intervalSlider != null)
            {
                _intervalLabel.Text = ((int)Math.Round(_intervalSlider.Value)) + " 秒";
            }
            if (_scaleLabel != null && _scaleSlider != null)
            {
                _scaleLabel.Text = ((int)Math.Round(_scaleSlider.Value)) + "%";
            }
            if (_loading) return;
            _applyTimer.Stop();
            _applyTimer.Start();
        }

        private void CommitSliders()
        {
            if (_intervalSlider == null || _scaleSlider == null) return;
            var ui = App.Instance.Ui;
            int iv = (int)Math.Round(_intervalSlider.Value);
            int sc = (int)Math.Round(_scaleSlider.Value);
            bool changed = false;
            if (ui.auto_interval != iv) { ui.auto_interval = iv; changed = true; }
            if (ui.bio_icon_scale != sc) { ui.bio_icon_scale = sc; changed = true; }
            if (changed) SaveAndApply($"已保存：持续抓取间隔 {iv} 秒，生物图标大小 {sc}%");
        }

        private void Profile_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            string p = sender == _profileDomestic ? "domestic" : sender == _profileInternational ? "international" : "auto";
            App.Instance.WriteProfile(p);
            _status.Text = "游戏区服已切换为：" + (p == "domestic" ? "国服" : p == "international" ? "国际服" : "自动");
        }

        private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            e.Handled = true;
            var tb = sender as TextBox;
            if (tb == null) return;
            if (e.Key == Key.Escape)
            {
                _status.Text = "已取消";
                return;
            }
            bool isCapture = ReferenceEquals(tb, _captureBox);
            if (!HotkeyUtil.TryFromKey(Keyboard.Modifiers, e.Key, out string combo, out string error, out bool clear))
            {
                if (!string.IsNullOrEmpty(error)) _status.Text = error;
                return;
            }
            string value = clear ? "" : combo;
            tb.Text = value;
            if (isCapture) App.Instance.Settings.hotkey_capture = value;
            else App.Instance.Settings.hotkey_toggle_auto = value;
            App.Instance.SaveSettings();
            if (Application.Current.MainWindow is MainWindow mw) mw.RegisterHotKeys();
            string status = Application.Current.MainWindow is MainWindow mw2 ? mw2.HotkeyStatusText : "";
            _status.Text = clear ? "已清空（该快捷键不启用）" : ("已保存：" + value + (string.IsNullOrEmpty(status) ? "" : " · " + status));
        }
    }
}
