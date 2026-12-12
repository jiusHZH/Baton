using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CollaborationChatPreview
{
    internal static class SurfaceMenus
    {
        private static readonly string[] Palette = {
            "MenuBrush", "MenuLineBrush", "MenuHoverBrush", "TextBrush", "MutedBrush", "TransferBrush", "ScrollThumbBrush",
            "InputBrush", "CompleteBrush", "AttentionBrush", "ErrorBrush", "AccentBrush", "ActivePillBgBrush", "ActivePillBorderBrush"
        };
        private static readonly Dictionary<AgentKind, Task<ImageSource>> IconSources = new Dictionary<AgentKind, Task<ImageSource>>();

        public static void Apply(ContextMenu menu, FrameworkElement anchor)
        {
            if (menu == null || anchor == null) return;
            var surface = anchor.TryFindResource("SurfaceMenu") as Style;
            if (surface == null) return;
            menu.Style = surface;
            object itemStyle = anchor.TryFindResource("SurfaceMenuItem");
            if (itemStyle != null) menu.Resources[typeof(MenuItem)] = itemStyle;
            object sepStyle = anchor.TryFindResource("SurfaceSeparator");
            if (sepStyle != null) menu.Resources[typeof(Separator)] = sepStyle;
            var scrollStyle = anchor.TryFindResource(typeof(ScrollBar)) as Style;
            if (scrollStyle != null) menu.Resources[typeof(ScrollBar)] = scrollStyle;
            foreach (string brush in Palette)
            {
                object value = anchor.TryFindResource(brush);
                if (value != null) menu.Resources[brush] = value;
            }
            var textBrush = anchor.TryFindResource("TextBrush") as Brush;
            if (textBrush != null) menu.Foreground = textBrush;
            var menuBrush = anchor.TryFindResource("MenuBrush") as Brush;
            if (menuBrush != null) menu.Background = menuBrush;
            var lineBrush = anchor.TryFindResource("MenuLineBrush") as Brush;
            if (lineBrush != null) menu.BorderBrush = lineBrush;
        }

        public static FrameworkElement Heading(string title, string detail = null)
        {
            var head = new StackPanel { Margin = new Thickness(8, 6, 8, 7) };
            head.Children.Add(Text(title, "TextBrush", 15, true));
            if (!string.IsNullOrWhiteSpace(detail))
            {
                TextBlock caption = Text(detail, "MutedBrush", 11);
                caption.Margin = new Thickness(0, 3, 0, 0);
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                caption.ToolTip = detail;
                head.Children.Add(caption);
            }
            return head;
        }

        public static void AddEditorMenu(TextBoxBase editor, bool readOnly = false)
        {
            var menu = new ContextMenu();
            menu.Opened += (sender, args) => Apply(menu, editor);
            if (!readOnly) menu.Items.Add(EditorCommand(editor, "剪切", "Ctrl+X", ApplicationCommands.Cut));
            menu.Items.Add(EditorCommand(editor, "复制", "Ctrl+C", ApplicationCommands.Copy));
            if (!readOnly) menu.Items.Add(EditorCommand(editor, "粘贴", "Ctrl+V", ApplicationCommands.Paste));
            menu.Items.Add(new Separator());
            menu.Items.Add(EditorCommand(editor, "全选", "Ctrl+A", ApplicationCommands.SelectAll));
            editor.ContextMenu = menu;
        }

        private static MenuItem EditorCommand(TextBoxBase editor, string text, string shortcut, ICommand command)
        {
            return new MenuItem { Header = text, InputGestureText = shortcut, Command = command, CommandTarget = editor };
        }

        public static FrameworkElement SectionLabel(string text)
        {
            var label = Text(text, "MutedBrush", 11, true);
            label.Margin = new Thickness(9, 6, 9, 3);
            label.IsHitTestVisible = false;
            return label;
        }

        public static UIElement SectionMenuItem(string text)
        {
            var label = Text(text, "MutedBrush", 10.8, true);
            label.Margin = new Thickness(9, 6, 9, 3);
            label.Opacity = 0.85;
            label.IsHitTestVisible = false;
            label.Focusable = false;
            return label;
        }

        public static TextBlock Text(string value, string brush, double size, bool prominent = false)
        {
            var label = new TextBlock { Text = value, FontSize = size };
            if (prominent) label.FontWeight = FontWeights.SemiBold;
            label.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return label;
        }

        public static FrameworkElement AgentIcon(AgentKind agent, double size = 30)
        {
            double radius = size >= 28 ? 9 : 7;
            if (agent == AgentKind.Dsh)
            {
                ImageSource embedded = LoadEmbeddedPng("DeepSeek.png");
                if (embedded != null)
                {
                    var dsBadge = new Border
                    {
                        Width = size,
                        Height = size,
                        CornerRadius = new CornerRadius(radius),
                        VerticalAlignment = VerticalAlignment.Center,
                        ClipToBounds = true,
                        Clip = new RectangleGeometry(new Rect(0, 0, size, size), radius, radius)
                    };
                    dsBadge.SetResourceReference(Border.BackgroundProperty, "InputBrush");
                    var dsImage = new Image
                    {
                        Source = embedded,
                        Width = Math.Max(14, size - 6),
                        Height = Math.Max(14, size - 6),
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    RenderOptions.SetBitmapScalingMode(dsImage, BitmapScalingMode.HighQuality);
                    dsBadge.Child = dsImage;
                    return dsBadge;
                }
            }
            var icon = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(radius),
                VerticalAlignment = VerticalAlignment.Center,
                Background = BrandGradient(agent),
                ClipToBounds = true,
                Clip = new RectangleGeometry(new Rect(0, 0, size, size), radius, radius)
            };
            icon.Child = VectorBrandGlyph(agent, size);
            if (agent == AgentKind.Codex || agent == AgentKind.Antigravity || agent == AgentKind.WorkBuddy)
                SetNativeIcon(icon, agent, size);
            return icon;
        }

        private static readonly Dictionary<string, ImageSource> EmbeddedImages = new Dictionary<string, ImageSource>(StringComparer.Ordinal);

        private static ImageSource LoadEmbeddedPng(string resourceName)
        {
            ImageSource cached;
            if (EmbeddedImages.TryGetValue(resourceName, out cached)) return cached;
            try
            {
                using (Stream stream = typeof(SurfaceMenus).Assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return null;
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    EmbeddedImages[resourceName] = bitmap;
                    return bitmap;
                }
            }
            catch { return null; }
        }

        private static Brush BrandGradient(AgentKind agent)
        {
            Brush brush;
            switch (agent)
            {
                case AgentKind.Codex:
                    brush = new LinearGradientBrush(Color.FromRgb(13, 148, 136), Color.FromRgb(16, 185, 129), 45);
                    break;
                case AgentKind.Antigravity:
                    brush = new LinearGradientBrush(Color.FromRgb(79, 70, 229), Color.FromRgb(56, 189, 248), 45);
                    break;
                case AgentKind.Dsh:
                    brush = new LinearGradientBrush(Color.FromRgb(37, 99, 235), Color.FromRgb(77, 107, 254), 45);
                    break;
                case AgentKind.WorkBuddy:
                    brush = new LinearGradientBrush(Color.FromRgb(2, 132, 199), Color.FromRgb(6, 182, 212), 45);
                    break;
                default:
                    brush = new SolidColorBrush(Color.FromRgb(71, 85, 105));
                    break;
            }
            brush.Freeze();
            return brush;
        }

        private static UIElement VectorBrandGlyph(AgentKind agent, double size)
        {
            double inner = Math.Max(13, size * 0.64);
            var canvas = new Canvas { Width = 24, Height = 24 };
            Brush white = Brushes.White;
            if (agent == AgentKind.Dsh)
            {
                // DeepSeek whale silhouette vector logo
                var whale = new System.Windows.Shapes.Path
                {
                    Fill = white,
                    Data = Geometry.Parse("M 4.5,14.5 C 4.5,9.5 8.8,6 13.8,6.3 C 17.5,6.5 20,9.2 20,12.5 C 20,15.8 17.4,18.2 13.4,18.4 C 10.6,18.5 8.2,17.4 6.6,15.8 L 3.4,17.3 C 3.9,15.9 4.2,15.1 4.5,14.5 Z M 19.2,9.2 C 20.8,8.5 21.8,7.4 22,6 C 21.2,7.1 20.1,7.5 18.7,7.7 Z")
                };
                var eye = new Ellipse { Width = 2.3, Height = 2.3, Fill = new SolidColorBrush(Color.FromRgb(37, 99, 235)) };
                Canvas.SetLeft(eye, 14.8);
                Canvas.SetTop(eye, 10.6);
                canvas.Children.Add(whale);
                canvas.Children.Add(eye);
            }
            else if (agent == AgentKind.Codex)
            {
                // Geometric interlocking hex/knot glyph for Codex
                var ring = new System.Windows.Shapes.Path
                {
                    Stroke = white,
                    StrokeThickness = 2.1,
                    StrokeLineJoin = PenLineJoin.Round,
                    Data = Geometry.Parse("M 12,3.5 L 19.2,7.6 L 19.2,16.4 L 12,20.5 L 4.8,16.4 L 4.8,7.6 Z M 8.5,10 L 12,12 L 15.5,10 M 12,12 L 12,16.5")
                };
                canvas.Children.Add(ring);
            }
            else if (agent == AgentKind.Antigravity)
            {
                // Four-point star + orbit arc for Antigravity / Gemini
                var star = new System.Windows.Shapes.Path
                {
                    Fill = white,
                    Data = Geometry.Parse("M 12,2.5 C 12.6,8.2 15.8,11.4 21.5,12 C 15.8,12.6 12.6,15.8 12,21.5 C 11.4,15.8 8.2,12.6 2.5,12 C 8.2,11.4 11.4,8.2 12,2.5 Z")
                };
                canvas.Children.Add(star);
            }
            else if (agent == AgentKind.WorkBuddy)
            {
                // Dual interlocking rings for WorkBuddy
                var glyph = new System.Windows.Shapes.Path
                {
                    Stroke = white,
                    StrokeThickness = 2.2,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Data = Geometry.Parse("M 4.5,7.5 L 7.6,17 L 11.8,9.5 L 16,17 L 19.5,7.5")
                };
                canvas.Children.Add(glyph);
            }
            else
            {
                var dot = new Ellipse { Width = 8, Height = 8, Fill = white };
                Canvas.SetLeft(dot, 8);
                Canvas.SetTop(dot, 8);
                canvas.Children.Add(dot);
            }
            return new Viewbox
            {
                Width = inner,
                Height = inner,
                Child = canvas,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static void ApplyNativeImage(Border badge, ImageSource image, double size)
        {
            badge.SetResourceReference(Border.BackgroundProperty, "InputBrush");
            var img = new Image
            {
                Source = image,
                Width = Math.Max(14, size - 6),
                Height = Math.Max(14, size - 6),
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            badge.Child = img;
        }

        private static ImageSource LoadFileBitmap(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            try
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                using (var ms = new MemoryStream(bytes))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch { return null; }
        }

        private static async void SetNativeIcon(Border badge, AgentKind agent, double size)
        {
            try
            {
                Task<ImageSource> load;
                lock (IconSources)
                {
                    if (IconSources.TryGetValue(agent, out load) && load.IsCompleted && (load.IsFaulted || load.IsCanceled || load.Result == null))
                    {
                        IconSources.Remove(agent);
                        load = null;
                    }
                    if (load == null)
                    {
                        load = Task.Run<ImageSource>(() =>
                        {
                            try
                            {
                                string path = NativeAgentPrograms.IconProgramPath(agent);
                                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                {
                                    using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(path))
                                    {
                                        if (icon != null)
                                        {
                                            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
                                                BitmapSizeOptions.FromEmptyOptions());
                                            source.Freeze();
                                            return source;
                                        }
                                    }
                                }
                            }
                            catch { }
                            return LoadFileBitmap(NativeAgentPrograms.IconAssetPath(agent));
                        });
                        IconSources[agent] = load;
                    }
                }
                if (load.IsCompleted && !load.IsFaulted && !load.IsCanceled && load.Result != null)
                {
                    ApplyNativeImage(badge, load.Result, size);
                    return;
                }
                ImageSource image = await load.ConfigureAwait(false);
                if (image == null)
                {
                    lock (IconSyncCleanLock)
                    {
                        lock (IconSources)
                        {
                            Task<ImageSource> current;
                            if (IconSources.TryGetValue(agent, out current) && current == load) IconSources.Remove(agent);
                        }
                    }
                    return;
                }
                if (badge.Dispatcher.HasShutdownStarted || badge.Dispatcher.HasShutdownFinished) return;
                await badge.Dispatcher.InvokeAsync(() =>
                {
                    if (!badge.Dispatcher.HasShutdownStarted) ApplyNativeImage(badge, image, size);
                });
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch { }
        }

        private static readonly object IconSyncCleanLock = new object();

        public static FrameworkElement AgentRow(AgentKind agent, string trailing = null, bool available = true)
        {
            var row = new DockPanel { LastChildFill = true };
            if (!string.IsNullOrEmpty(trailing))
            {
                TextBlock action = Text(trailing, available ? "TransferBrush" : "MutedBrush", 11, available);
                action.Margin = new Thickness(6, 0, 0, 0);
                action.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(action, Dock.Right);
                row.Children.Add(action);
            }
            FrameworkElement icon = AgentIcon(agent);
            icon.Margin = new Thickness(0, 0, 9, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var name = Text(PaneView.AgentName(agent), "TextBrush", 13, true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(name);
            return row;
        }
    }
}
