using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace CollaborationChatPreview
{
    internal static class SurfaceDialog
    {
        public static bool Confirm(Window owner, string title, string body, string detail, string confirm, string cancel, bool destructive = false)
        {
            return Create(owner, title, body, detail, confirm, cancel, destructive).ShowDialog() == true;
        }

        public static void Alert(Window owner, string title, string body, string detail = null, string ok = "知道了")
        {
            Window dialog = NewWindow(owner, title, 470);
            var panel = Frame();
            var layout = new DockPanel { LastChildFill = true };
            FrameworkElement head = Header(dialog, title);
            DockPanel.SetDock(head, Dock.Top);
            layout.Children.Add(head);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 15, 0, 0) };
            var okButton = new Button { Content = ok, IsDefault = true, IsCancel = true, Style = (Style)dialog.FindResource("AccentButton"), MinWidth = 78 };
            okButton.Click += (sender, args) => dialog.DialogResult = true;
            controls.Children.Add(okButton);
            DockPanel.SetDock(controls, Dock.Bottom);
            layout.Children.Add(controls);

            var bodyStack = new StackPanel();
            var description = SurfaceMenus.Text(body, "MutedBrush", 12.8);
            description.Margin = new Thickness(0, 2, 0, 0);
            description.TextWrapping = TextWrapping.Wrap;
            bodyStack.Children.Add(description);

            if (!string.IsNullOrWhiteSpace(detail))
                bodyStack.Children.Add(DetailExcerpt(detail));

            layout.Children.Add(new ScrollViewer
            {
                Content = bodyStack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });

            panel.Child = layout;
            dialog.Content = panel;
            dialog.Loaded += (sender, args) => okButton.Focus();
            dialog.ShowDialog();
        }

        public static string PromptText(Window owner, string title, string body, string initial, string confirm = "确定", string cancel = "取消")
        {
            Window dialog = NewWindow(owner, title, 470);
            var panel = Frame();
            var layout = new StackPanel();
            layout.Children.Add(Header(dialog, title, body));

            var input = new TextBox
            {
                Text = initial ?? "",
                FontSize = 13,
                Padding = new Thickness(8, 6, 8, 6),
                BorderThickness = new Thickness(1),
                MinHeight = 33
            };
            input.SetResourceReference(FrameworkElement.StyleProperty, "EditorTextBox");
            input.SetResourceReference(Control.BackgroundProperty, "InputBrush");
            input.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            input.SetResourceReference(Control.BorderBrushProperty, "MenuLineBrush");
            SurfaceMenus.AddEditorMenu(input);
            layout.Children.Add(input);
            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancelButton = new Button { Content = cancel, IsCancel = true, Style = (Style)dialog.FindResource("QuietButton"), MinWidth = 62 };
            var confirmButton = new Button { Content = confirm, IsDefault = true, Style = (Style)dialog.FindResource("AccentButton"), MinWidth = 76, Margin = new Thickness(7, 0, 0, 0) };
            confirmButton.Click += (sender, args) => dialog.DialogResult = true;
            controls.Children.Add(cancelButton);
            controls.Children.Add(confirmButton);
            layout.Children.Add(controls);
            panel.Child = layout;
            dialog.Content = panel;
            dialog.Loaded += (sender, args) => { input.Focus(); input.SelectAll(); };
            return dialog.ShowDialog() == true ? (input.Text ?? "").Trim() : null;
        }

        internal static Window NewWindow(Window owner, string title, double desiredWidth, double maxHeight = 540)
        {
            bool validOwner = owner != null && owner.IsLoaded && owner.IsVisible;
            FrameworkElement styles = (owner != null ? owner.Content as FrameworkElement : null)
                ?? (Application.Current != null && Application.Current.MainWindow != null
                    ? Application.Current.MainWindow.Content as FrameworkElement
                    : null)
                ?? owner;
            double ownerW = validOwner && owner.ActualWidth > 0 ? owner.ActualWidth : SystemParameters.WorkArea.Width;
            var dialog = new Window
            {
                Owner = validOwner ? owner : null, Title = title, ShowInTaskbar = !validOwner,
                WindowStartupLocation = validOwner ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen, WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
                Width = Math.Min(desiredWidth, Math.Max(346, ownerW - 16)), SizeToContent = SizeToContent.Height,
                MaxHeight = Math.Min(maxHeight, SystemParameters.WorkArea.Height - 26),
                FontFamily = owner != null ? owner.FontFamily : SystemFonts.MessageFontFamily, UseLayoutRounding = true
            };
            if (owner != null)
            {
                foreach (System.Collections.DictionaryEntry entry in owner.Resources)
                    if (entry.Key is string && entry.Value is Brush) dialog.Resources[entry.Key] = entry.Value;
            }
            if (styles != null)
            {
                foreach (string name in new[] { "SurfaceMenu", "SurfaceMenuItem", "SurfaceSeparator", "QuietButton", "ChipButton", "InlineMetaButton", "AccentButton", "DangerButton", "SegmentedButton", "ToggleChipButton", "EditorTextBox", "SurfaceCheckBox", "SurfaceSelectButton" })
                {
                    object style = styles.TryFindResource(name);
                    if (style != null) dialog.Resources[name] = style;
                }
                object scrollStyle = styles.TryFindResource(typeof(ScrollBar));
                if (scrollStyle != null) dialog.Resources[typeof(ScrollBar)] = scrollStyle;
            }
            var backdrop = validOwner && styles != null ? styles.FindName("DialogBackdrop") as Border : null;
            if (backdrop != null)
            {
                bool dimmed = false;
                dialog.Loaded += (sender, args) =>
                {
                    if (dimmed) return;
                    dimmed = true;
                    backdrop.Tag = (backdrop.Tag as int? ?? 0) + 1;
                    backdrop.Visibility = Visibility.Visible;
                };
                dialog.Closed += (sender, args) =>
                {
                    if (!dimmed) return;
                    int remaining = Math.Max(0, (backdrop.Tag as int? ?? 1) - 1);
                    backdrop.Tag = remaining;
                    if (remaining == 0) backdrop.Visibility = Visibility.Collapsed;
                };
            }
            return dialog;
        }

        internal static FrameworkElement Header(Window dialog, string title, string subtitle = null, UIElement trailing = null)
        {
            var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var bar = new DockPanel { LastChildFill = true, Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.SizeAll };
            bar.MouseLeftButtonDown += (sender, args) =>
            {
                if (args.ChangedButton == System.Windows.Input.MouseButton.Left)
                {
                    try { dialog.DragMove(); } catch (InvalidOperationException) { }
                }
            };
            var close = new Button
            {
                Content = UiIcons.Icon("close", 13.5, "MutedBrush", 1.9),
                Style = (Style)dialog.FindResource("QuietButton"),
                MinWidth = 28,
                MinHeight = 28,
                Padding = new Thickness(5),
                Margin = new Thickness(6, 0, 0, 0),
                IsCancel = true,
                ToolTip = "关闭 (Esc)"
            };
            System.Windows.Automation.AutomationProperties.SetName(close, "关闭弹窗");
            DockPanel.SetDock(close, Dock.Right);
            bar.Children.Add(close);
            if (trailing != null)
            {
                DockPanel.SetDock(trailing, Dock.Right);
                bar.Children.Add(trailing);
            }
            var titleText = SurfaceMenus.Text(title, "TextBrush", 16.5, true);
            titleText.VerticalAlignment = VerticalAlignment.Center;
            titleText.TextTrimming = TextTrimming.CharacterEllipsis;
            bar.Children.Add(titleText);
            outer.Children.Add(bar);

            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                var sub = SurfaceMenus.Text(subtitle, "MutedBrush", 11.5);
                sub.TextWrapping = TextWrapping.Wrap;
                sub.Margin = new Thickness(0, 5, 0, 0);
                outer.Children.Add(sub);
            }
            return outer;
        }

        internal static Border Frame()
        {
            var panel = new Border
            {
                Margin = new Thickness(10), Padding = new Thickness(17), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Opacity = 0.30, Color = Colors.Black }
            };
            panel.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
            panel.SetResourceReference(Border.BorderBrushProperty, "MenuLineBrush");
            return panel;
        }

        private static Border DetailExcerpt(string detail)
        {
            var excerpt = new TextBox
            {
                Text = detail, IsReadOnly = true, IsReadOnlyCaretVisible = false, TextWrapping = TextWrapping.Wrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 166, Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 12
            };
            excerpt.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            excerpt.SetResourceReference(FrameworkElement.StyleProperty, "EditorTextBox");
            SurfaceMenus.AddEditorMenu(excerpt, true);
            var excerptPanel = new Border
            {
                Child = excerpt, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 7, 9, 7), Margin = new Thickness(0, 9, 0, 0)
            };
            excerptPanel.SetResourceReference(Border.BackgroundProperty, "InputBrush");
            excerptPanel.SetResourceReference(Border.BorderBrushProperty, "SubtleLineBrush");
            return excerptPanel;
        }

        internal static Window Create(Window owner, string title, string body, string detail, string confirm, string cancel, bool destructive = false)
        {
            Window dialog = NewWindow(owner, title, 476);
            var panel = Frame();
            var layout = new DockPanel { LastChildFill = true };
            var header = new DockPanel { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.SizeAll };
            header.MouseLeftButtonDown += (sender, args) =>
            {
                if (args.ChangedButton == System.Windows.Input.MouseButton.Left)
                {
                    try { dialog.DragMove(); } catch (InvalidOperationException) { }
                }
            };
            var badge = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center
            };
            badge.SetResourceReference(Border.BackgroundProperty, destructive ? "DangerBgBrush" : "InputBrush");
            badge.SetResourceReference(Border.BorderBrushProperty, destructive ? "DangerBorderBrush" : "LineBrush");
            badge.Child = UiIcons.Icon("alert", 15, destructive ? "ErrorBrush" : "AttentionBrush", 1.95);
            DockPanel.SetDock(badge, Dock.Left);
            header.Children.Add(badge);

            var closeBtn = new Button
            {
                Content = UiIcons.Icon("close", 13, "MutedBrush", 1.9),
                Style = (Style)dialog.FindResource("QuietButton"),
                MinWidth = 26, MinHeight = 26, Padding = new Thickness(4),
                Margin = new Thickness(6, 0, 0, 0), IsCancel = true, ToolTip = "关闭 (Esc)"
            };
            DockPanel.SetDock(closeBtn, Dock.Right);
            header.Children.Add(closeBtn);

            TextBlock caption = SurfaceMenus.Text(title, "TextBrush", 15.5, true);
            caption.VerticalAlignment = VerticalAlignment.Center;
            caption.TextWrapping = TextWrapping.Wrap;
            header.Children.Add(caption);
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 15, 0, 0) };
            var cancelButton = new Button { Content = cancel, IsCancel = true, Style = (Style)dialog.FindResource("QuietButton"), MinWidth = 64 };
            var confirmButton = new Button
            {
                Content = confirm,
                Style = (Style)dialog.FindResource(destructive ? "DangerButton" : "AccentButton"),
                MinWidth = 84,
                Margin = new Thickness(7, 0, 0, 0)
            };
            confirmButton.Click += (sender, args) => dialog.DialogResult = true;
            controls.Children.Add(cancelButton);
            controls.Children.Add(confirmButton);
            DockPanel.SetDock(controls, Dock.Bottom);
            layout.Children.Add(controls);

            var bodyStack = new StackPanel();
            var description = SurfaceMenus.Text(body, "MutedBrush", 12.8);
            description.Margin = new Thickness(0, 11, 0, 0);
            description.TextWrapping = TextWrapping.Wrap;
            bodyStack.Children.Add(description);
            if (!string.IsNullOrWhiteSpace(detail))
                bodyStack.Children.Add(DetailExcerpt(detail));

            layout.Children.Add(new ScrollViewer
            {
                Content = bodyStack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });

            panel.Child = layout;
            dialog.Content = panel;
            dialog.Loaded += (sender, args) => cancelButton.Focus();
            return dialog;
        }
    }
}
