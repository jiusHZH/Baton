using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CollaborationChatPreview
{
    internal static class UiIcons
    {
        private static readonly Dictionary<string, string> Paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "history", "M 3,12 A 9,9 0 1 0 5.64,5.64 L 3,8 M 3,3 L 3,8 L 8,8 M 12,7 L 12,12 L 15.5,14" },
            { "plus", "M 12,5 L 12,19 M 5,12 L 19,12" },
            { "minus", "M 5,12 L 19,12" },
            { "folder", "M 3,6.5 C 3,5.4 3.9,4.5 5,4.5 L 9.5,4.5 L 11.5,7 L 19,7 C 20.1,7 21,7.9 21,9 L 21,17.5 C 21,18.6 20.1,19.5 19,19.5 L 5,19.5 C 3.9,19.5 3,18.6 3,17.5 Z" },
            { "globe", "M 12,3 A 9,9 0 1 0 12,21 A 9,9 0 1 0 12,3 Z M 3.5,12 L 20.5,12 M 12,3 C 9.4,5.8 8.3,8.8 8.3,12 C 8.3,15.2 9.4,18.2 12,21 C 14.6,18.2 15.7,15.2 15.7,12 C 15.7,8.8 14.6,5.8 12,3 Z" },
            { "sliders", "M 4,7 L 20,7 M 4,17 L 20,17 M 9,4.5 L 9,9.5 M 15,14.5 L 15,19.5" },
            { "zap", "M 13,2 L 4,14 L 11.5,14 L 11,22 L 20,10 L 12.5,10 Z" },
            { "refresh", "M 20,11 A 8,8 0 0 0 6.3,5.3 L 3.5,8 M 3.5,3.5 L 3.5,8 L 8,8 M 4,13 A 8,8 0 0 0 17.7,18.7 L 20.5,16 M 20.5,20.5 L 20.5,16 L 16,16" },
            { "split", "M 4,5.5 C 4,4.7 4.7,4 5.5,4 L 18.5,4 C 19.3,4 20,4.7 20,5.5 L 20,18.5 C 20,19.3 19.3,20 18.5,20 L 5.5,20 C 4.7,20 4,19.3 4,18.5 Z M 10.5,4.2 L 10.5,19.8 M 10.5,12 L 19.6,12" },
            { "grid", "M 4,4 L 10,4 L 10,10 L 4,10 Z M 14,4 L 20,4 L 20,10 L 14,10 Z M 4,14 L 10,14 L 10,20 L 4,20 Z M 14,14 L 20,14 L 20,20 L 14,20 Z" },
            { "canvas", "M 3.5,9.5 L 9.5,9.5 L 9.5,14.5 L 3.5,14.5 Z M 14.5,4 L 20.5,4 L 20.5,9 L 14.5,9 Z M 14.5,15 L 20.5,15 L 20.5,20 L 14.5,20 Z M 9.5,12 C 12,12 12,6.5 14.5,6.5 M 9.5,12 C 12,12 12,17.5 14.5,17.5" },
            { "sun", "M 12,7.5 A 4.5,4.5 0 1 0 12,16.5 A 4.5,4.5 0 1 0 12,7.5 Z M 12,2.5 L 12,4.5 M 12,19.5 L 12,21.5 M 4.9,4.9 L 6.3,6.3 M 17.7,17.7 L 19.1,19.1 M 2.5,12 L 4.5,12 M 19.5,12 L 21.5,12 M 4.9,19.1 L 6.3,17.7 M 17.7,6.3 L 19.1,4.9" },
            { "moon", "M 19.5,14.5 A 7.5,7.5 0 1 1 9.5,4.5 A 6,6 0 0 0 19.5,14.5 Z" },
            { "monitor", "M 3,5 C 3,4.4 3.4,4 4,4 L 20,4 C 20.6,4 21,4.4 21,5 L 21,15 C 21,15.6 20.6,16 20,16 L 4,16 C 3.4,16 3,15.6 3,15 Z M 8.5,20 L 15.5,20 M 12,16 L 12,20" },
            { "gear", "M 12,8.5 A 3.5,3.5 0 1 0 12,15.5 A 3.5,3.5 0 1 0 12,8.5 Z M 12,3 L 12,5.2 M 12,18.8 L 12,21 M 5.6,5.6 L 7.2,7.2 M 16.8,16.8 L 18.4,18.4 M 3,12 L 5.2,12 M 18.8,12 L 21,12 M 5.6,18.4 L 7.2,16.8 M 16.8,7.2 L 18.4,5.6" },
            { "external", "M 14,4 L 20,4 L 20,10 M 10,14 L 20,4 M 18,13 L 18,19 C 18,19.6 17.6,20 17,20 L 5,20 C 4.4,20 4,19.6 4,19 L 4,7 C 4,6.4 4.4,6 5,6 L 11,6" },
            { "branch", "M 7,6 A 2,2 0 1 0 7,10 A 2,2 0 1 0 7,6 Z M 7,14 A 2,2 0 1 0 7,18 A 2,2 0 1 0 7,14 Z M 17,6 A 2,2 0 1 0 17,10 A 2,2 0 1 0 17,6 Z M 7,10 L 7,14 M 17,10 C 17,13 13,14 9,16" },
            { "cpu", "M 7,7 L 17,7 L 17,17 L 7,17 Z M 10,3 L 10,7 M 14,3 L 14,7 M 10,17 L 10,21 M 14,17 L 14,21 M 3,10 L 7,10 M 3,14 L 7,14 M 17,10 L 21,10 M 17,14 L 21,14" },
            { "shield", "M 12,3 L 19,6 L 19,12 C 19,16.5 16,19.6 12,21 C 8,19.6 5,16.5 5,12 L 5,6 Z" },
            { "gauge", "M 4.5,17 A 8.5,8.5 0 1 1 19.5,17 M 12,14 L 16.2,9.8" },
            { "expand", "M 15,4 L 20,4 L 20,9 M 20,4 L 14,10 M 9,20 L 4,20 L 4,15 M 4,20 L 10,14" },
            { "collapse", "M 14,10 L 20,4 M 14,5 L 14,10 L 19,10 M 10,14 L 4,20 M 10,19 L 10,14 L 5,14" },
            { "more", "M 5.5,12 A 1,1 0 1 0 5.51,12 Z M 12,12 A 1,1 0 1 0 12.01,12 Z M 18.5,12 A 1,1 0 1 0 18.51,12 Z" },
            { "copy", "M 9,9 L 19,9 L 19,19 L 9,19 Z M 15,9 L 15,5 L 5,5 L 5,15 L 9,15" },
            { "paperclip", "M 9,13 L 15.4,6.6 A 2.6,2.6 0 0 1 19.1,10.3 L 10.7,18.7 A 4.1,4.1 0 0 1 4.9,12.9 L 13.7,4.1 M 8.1,14 L 15,7.1" },
            { "check", "M 5,12.5 L 9.5,17 L 19,7.5" },
            { "stop", "M 7,7 L 17,7 L 17,17 L 7,17 Z" },
            { "close", "M 6,6 L 18,18 M 18,6 L 6,18" },
            { "fit", "M 4,9 L 4,4 L 9,4 M 15,4 L 20,4 L 20,9 M 20,15 L 20,20 L 15,20 M 9,20 L 4,20 L 4,15" },
            { "layout", "M 4,5 L 20,5 M 4,12 L 13,12 M 4,19 L 17,19" },
            { "map", "M 3,6 L 9,4 L 15,6 L 21,4 L 21,18 L 15,20 L 9,18 L 3,20 Z M 9,4 L 9,18 M 15,6 L 15,20" },
            { "chevron-down", "M 6,9 L 12,15 L 18,9" },
            { "chevron-up", "M 6,15 L 12,9 L 18,15" },
            { "alert", "M 12,4 L 21,19 L 3,19 Z M 12,10 L 12,14 M 12,16.8 L 12.01,16.8" },
            { "info", "M 12,3 A 9,9 0 1 0 12,21 A 9,9 0 1 0 12,3 Z M 12,11 L 12,16.5 M 12,7.8 L 12.01,7.8" },
            { "question", "M 7,19 L 3.5,21 L 3.5,7 C 3.5,5.4 4.6,4.5 6,4.5 L 18,4.5 C 19.4,4.5 20.5,5.5 20.5,7 L 20.5,15.5 C 20.5,17 19.4,18 18,18 L 8.5,18 Z M 9.5,9.4 C 9.8,7.4 14.1,7.3 14.1,9.5 C 14.1,11.2 12,11.2 12,12.5 M 12,15 L 12.01,15" },
            { "sleep", "M 4,7 L 10,7 L 4,13 L 10,13 M 13,11 L 19,11 L 13,17 L 19,17" },
            { "search", "M 11,4 A 7,7 0 1 0 11,18 A 7,7 0 1 0 11,4 Z M 16.2,16.2 L 20.5,20.5" },
            { "arrow-down", "M 12,5 L 12,19 M 6.5,13.5 L 12,19 L 17.5,13.5" },
            { "target", "M 12,4 A 8,8 0 1 0 12,20 A 8,8 0 1 0 12,4 Z M 12,9 A 3,3 0 1 0 12,15 A 3,3 0 1 0 12,9 Z M 12,2 L 12,5 M 12,19 L 12,22 M 2,12 L 5,12 M 19,12 L 22,12" },
            { "code", "M 8.5,7.5 L 3.5,12 L 8.5,16.5 M 15.5,7.5 L 20.5,12 L 15.5,16.5 M 13.5,5.5 L 10.5,18.5" },
            { "send", "M 21,3.5 L 10,14.5 M 21,3.5 L 14.2,20.5 L 10,14.5 L 3.5,10.2 Z" },
            { "chevron-right", "M 9,6 L 15,12 L 9,18" },
            { "file", "M 6,3.5 L 14,3.5 L 18.5,8 L 18.5,20.5 L 6,20.5 Z M 14,3.5 L 14,8 L 18.5,8" },
            { "trash", "M 4.5,6.5 L 19.5,6.5 M 9.5,6.5 L 9.5,4 L 14.5,4 L 14.5,6.5 M 6.8,6.5 L 7.6,19.5 C 7.7,20.1 8.1,20.5 8.7,20.5 L 15.3,20.5 C 15.9,20.5 16.3,20.1 16.4,19.5 L 17.2,6.5" },
            { "clock", "M 12,3.5 A 8.5,8.5 0 1 0 12,20.5 A 8.5,8.5 0 1 0 12,3.5 Z M 12,7.5 L 12,12 L 15.5,14" },
            { "users", "M 9,11 A 3.2,3.2 0 1 0 9,4.6 A 3.2,3.2 0 1 0 9,11 Z M 3.5,19.5 C 3.5,16.4 6,14.5 9,14.5 C 12,14.5 14.5,16.4 14.5,19.5 M 16,10.5 A 2.5,2.5 0 1 0 16,5.5 M 16.5,14.8 C 18.8,15.1 20.5,16.8 20.5,19.5" },
            { "edit", "M 15.5,4.5 L 19.5,8.5 L 9,19 L 4.5,19.5 L 5,15 Z" },
            { "mail", "M 3.5,6.5 C 3.5,5.7 4.2,5 5,5 L 19,5 C 19.8,5 20.5,5.7 20.5,6.5 L 20.5,17.5 C 20.5,18.3 19.8,19 19,19 L 5,19 C 4.2,19 3.5,18.3 3.5,17.5 Z M 4,6.5 L 12,12.5 L 20,6.5" }
        };

        public static FrameworkElement Icon(string name, double size = 14, string brushKey = null, double strokeThickness = 1.8)
        {
            string data;
            if (!Paths.TryGetValue(name ?? "", out data)) data = Paths["info"];
            var path = new Path
            {
                Data = Geometry.Parse(data),
                StrokeThickness = strokeThickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.None,
                SnapsToDevicePixels = false
            };
            if (!string.IsNullOrEmpty(brushKey))
                path.SetResourceReference(Shape.StrokeProperty, brushKey);
            else
                path.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground")
                {
                    RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Control), 1)
                });

            var canvas = new Canvas { Width = 26, Height = 26, ClipToBounds = false };
            Canvas.SetLeft(path, 1);
            Canvas.SetTop(path, 1);
            canvas.Children.Add(path);
            return new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                UseLayoutRounding = true,
                Child = canvas,
                IsHitTestVisible = false
            };
        }

        public static FrameworkElement Label(string iconName, string text, double iconSize = 13.5, string iconBrushKey = null, bool showChevron = false)
        {
            var dock = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(iconName))
            {
                FrameworkElement icon = Icon(iconName, iconSize, iconBrushKey);
                icon.Margin = new Thickness(0, 0, string.IsNullOrEmpty(text) ? 0 : 6, 0);
                DockPanel.SetDock(icon, Dock.Left);
                dock.Children.Add(icon);
            }
            if (showChevron)
            {
                FrameworkElement chev = Chevron();
                chev.Margin = new Thickness(5, 1, 0, 0);
                DockPanel.SetDock(chev, Dock.Right);
                dock.Children.Add(chev);
            }
            if (!string.IsNullOrEmpty(text))
            {
                dock.Children.Add(new TextBlock
                {
                    Text = text,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            return dock;
        }

        public static Path Chevron(string brushKey = "MutedBrush")
        {
            var arrow = new Path
            {
                Data = Geometry.Parse("M 0,1 L 3.4,4.4 L 6.8,1"),
                StrokeThickness = 1.35,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = false,
                IsHitTestVisible = false
            };
            arrow.SetResourceReference(Shape.StrokeProperty, brushKey);
            return arrow;
        }
    }
}
