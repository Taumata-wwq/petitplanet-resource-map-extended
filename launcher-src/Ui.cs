using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PetitPlanetMap
{
    public static class Ui
    {
        public static void ApplyWindow(Window w, double width, double height, double minWidth = 0, double minHeight = 0)
        {
            w.Width = width;
            w.Height = height;
            if (minWidth > 0) w.MinWidth = minWidth;
            if (minHeight > 0) w.MinHeight = minHeight;
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            w.UseLayoutRounding = true;
            w.SetResourceReference(Control.BackgroundProperty, "BgBrush");
            w.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            SetWindowIcon(w);
        }

        // .NET Framework 下 pack:// 资源图标在不同 WPF 运行时里解析不一致，优先直接取 exe 自带图标，失败再回退资源。
        public static void SetWindowIcon(Window w)
        {
            try
            {
                var exe = System.Reflection.Assembly.GetEntryAssembly()?.Location;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                    {
                        if (ico != null)
                        {
                            w.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            return;
                        }
                    }
                }
            }
            catch { }
            try { w.Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { }
        }

        public static TextBlock Text(string text, double size = 13, bool bold = false, string brush = "TextBrush")
        {
            var tb = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };
            tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return tb;
        }

        public static Button Button(string text, RoutedEventHandler click, bool primary = false)
        {
            var b = new Button { Content = text, MinHeight = 30, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
            b.Style = (Style)Application.Current.FindResource(primary ? "PrimaryButton" : "FlatButton");
            if (click != null) b.Click += click;
            return b;
        }

        public static ComboBox Combo(IEnumerable<string> items, double width = 120, int selectedIndex = 0)
        {
            var c = new ComboBox { Width = width, MinHeight = 30, Margin = new Thickness(0, 0, 8, 0) };
            c.Style = (Style)Application.Current.FindResource("FlatCombo");
            foreach (var s in items) c.Items.Add(s);
            if (c.Items.Count > 0) c.SelectedIndex = Math.Min(Math.Max(selectedIndex, 0), c.Items.Count - 1);
            return c;
        }

        public static TextBox Input(double width = 180)
        {
            var t = new TextBox { Width = width, MinHeight = 30, Margin = new Thickness(0, 0, 8, 0) };
            t.Style = (Style)Application.Current.FindResource("FlatInput");
            return t;
        }

        public static DataGrid Grid()
        {
            var g = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserReorderColumns = false,
                CanUserResizeRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                SelectionMode = DataGridSelectionMode.Single,
                RowHeight = 38,
                EnableRowVirtualization = true,
                EnableColumnVirtualization = true
            };
            g.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
            g.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            g.SetResourceReference(Control.BorderBrushProperty, "LineBrush");
            g.SetResourceReference(DataGrid.RowBackgroundProperty, "PanelBrush");
            g.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "PanelBrush");
            g.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "LineBrush");
            g.SetResourceReference(DataGrid.VerticalGridLinesBrushProperty, "LineBrush");
            var headerStyle = new Style(typeof(DataGridColumnHeader));
            headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("PanelBrush")));
            headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("MutedBrush")));
            headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("LineBrush")));
            headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
            headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
            headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            headerStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            g.ColumnHeaderStyle = headerStyle;

            var rowStyle = new Style(typeof(DataGridRow));
            rowStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            rowStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
            rowStyle.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            var rowSelected = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
            rowSelected.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("HoverBrush")));
            rowSelected.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
            rowStyle.Triggers.Add(rowSelected);
            g.RowStyle = rowStyle;

            var cellStyle = new Style(typeof(DataGridCell));
            cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            cellStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 0, 8, 0)));
            cellStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            cellStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
            cellStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            cellStyle.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
            var cellSelected = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
            cellSelected.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            cellSelected.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
            cellStyle.Triggers.Add(cellSelected);
            g.CellStyle = cellStyle;
            return g;
        }

        public static void AddTextColumn(DataGrid g, string header, string bindingPath, double width = 0, bool star = false)
        {
            var textStyle = new Style(typeof(TextBlock));
            textStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextBrush")));
            var col = new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(bindingPath) { Mode = BindingMode.OneWay },
                ElementStyle = textStyle
            };
            if (width > 0) { col.Width = new DataGridLength(width); col.MinWidth = width; }
            else { col.Width = new DataGridLength(1, DataGridLengthUnitType.Star); }
            g.Columns.Add(col);
        }

        public static void AddIconColumn(DataGrid g, string header, string bindingPath, double width = 48, double size = 32)
        {
            var factory = new FrameworkElementFactory(typeof(Image));
            factory.SetBinding(Image.SourceProperty, new Binding(bindingPath) { Mode = BindingMode.OneWay });
            factory.SetValue(FrameworkElement.WidthProperty, size);
            factory.SetValue(FrameworkElement.HeightProperty, size);
            factory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            factory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            factory.SetValue(Image.StretchProperty, Stretch.Uniform);
            var template = new DataTemplate { VisualTree = factory };
            var col = new DataGridTemplateColumn { Header = header, CellTemplate = template, Width = new DataGridLength(width), MinWidth = width };
            g.Columns.Add(col);
        }

        public static Border HeaderBar(string title, string subtitle, UIElement right = null)
        {
            return HeaderBar(title, subtitle, right, out _);
        }

        public static Border HeaderBar(string title, string subtitle, UIElement right, out TextBlock subtitleBlock)
        {
            var dp = new DockPanel { LastChildFill = true };
            if (right != null)
            {
                DockPanel.SetDock(right, Dock.Right);
                dp.Children.Add(right);
            }
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(Text(title, 15.5, true));
            var sub = Text(subtitle ?? "", 11.5, false, "MutedBrush");
            sub.Margin = new Thickness(10, 0, 0, 0);
            left.Children.Add(sub);
            subtitleBlock = sub;
            dp.Children.Add(left);
            var bar = new Border { Height = 44, Padding = new Thickness(14, 0, 10, 0), BorderThickness = new Thickness(0, 0, 0, 1), Child = dp };
            bar.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            bar.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            return bar;
        }

        public static Border FooterBar(UIElement child)
        {
            var bar = new Border { Padding = new Thickness(12, 5, 12, 5), BorderThickness = new Thickness(0, 1, 0, 0), Child = child };
            bar.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            bar.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            return bar;
        }

        public static Border CardBox(UIElement child, Thickness margin, Thickness padding)
        {
            var card = new Border { Child = child, Margin = margin, Padding = padding, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1) };
            card.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            return card;
        }

        public static BitmapSource LoadBitmap(string path, int decodeWidth = 64)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }
    }
}
