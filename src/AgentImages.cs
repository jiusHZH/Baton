using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CollaborationChatPreview
{
    internal static class AgentImages
    {
        private const int MaxBytes = 5 * 1024 * 1024;
        private const int MaxDimension = 8192;
        private const int MaxPixels = 24 * 1024 * 1024;
        private const int ThumbnailWidth = 420;
        private const int ThumbnailHeight = 244;

        public static string Store(string directory, string mimeType, string encoded)
        {
            if (string.IsNullOrEmpty(encoded) || encoded.Length > ((MaxBytes + 2) / 3) * 4) return null;
            try
            {
                byte[] bytes = Convert.FromBase64String(encoded);
                string detected = DetectMimeType(bytes);
                if (bytes.Length > MaxBytes || detected == null || detected != mimeType) return null;
                if (Decode(bytes, ThumbnailWidth, ThumbnailHeight) == null) return null;

                string id;
                using (var sha = SHA256.Create()) id = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                Directory.CreateDirectory(directory);
                string target = CachePath(directory, id);
                if (File.Exists(target)) return id;
                string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, bytes);
                    try { File.Move(temp, target); }
                    catch (IOException) { if (!File.Exists(target)) throw; }
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                return id;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (FormatException) { return null; }
        }

        private static string CachePath(string directory, string id)
        {
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(id) || id.Length != 64) return null;
            foreach (char c in id)
                if ((c < '0' || c > '9') && (c < 'a' || c > 'f')) return null;
            return Path.Combine(directory, id + ".image");
        }

        private static string DetectMimeType(byte[] bytes)
        {
            if (bytes.Length >= 33 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4e && bytes[3] == 0x47
                && bytes[4] == 0x0d && bytes[5] == 0x0a && bytes[6] == 0x1a && bytes[7] == 0x0a
                && bytes[12] == 'I' && bytes[13] == 'H' && bytes[14] == 'D' && bytes[15] == 'R') return "image/png";
            if (bytes.Length >= 4 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff) return "image/jpeg";
            if (bytes.Length >= 13 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == '8'
                && (bytes[4] == '7' || bytes[4] == '9') && bytes[5] == 'a') return "image/gif";
            return null;
        }

        private static BitmapSource Decode(byte[] bytes, int maxWidth, int maxHeight)
        {
            try
            {
                using (var stream = new MemoryStream(bytes, false))
                {
                    const BitmapCreateOptions options = BitmapCreateOptions.IgnoreColorProfile;
                    var header = BitmapDecoder.Create(stream, options | BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    if (header.Frames.Count == 0) return null;
                    int width = header.Frames[0].PixelWidth, height = header.Frames[0].PixelHeight;
                    if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension || (long)width * height > MaxPixels)
                        return null;

                    stream.Position = 0;
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.StreamSource = stream;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.CreateOptions = options;
                    if (width > maxWidth || height > maxHeight)
                    {
                        if ((long)width * maxHeight >= (long)height * maxWidth) bitmap.DecodePixelWidth = maxWidth;
                        else bitmap.DecodePixelHeight = maxHeight;
                    }
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                }
            }
            catch (IOException) { return null; }
            catch (FormatException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (System.Runtime.InteropServices.COMException) { return null; }
        }

        private static BitmapSource Load(string directory, string id, int maxWidth, int maxHeight)
        {
            string path = CachePath(directory, id);
            if (path == null) return null;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length <= 0 || stream.Length > MaxBytes) return null;
                    byte[] bytes = new byte[(int)stream.Length];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int count = stream.Read(bytes, offset, bytes.Length - offset);
                        if (count == 0) return null;
                        offset += count;
                    }
                    return DetectMimeType(bytes) == null ? null : Decode(bytes, maxWidth, maxHeight);
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static FrameworkElement BuildThumbnail(string directory, string id, string alt)
        {
            var bitmap = Load(directory, id, ThumbnailWidth, ThumbnailHeight);
            if (bitmap == null)
            {
                var unavailable = SurfaceMenus.Text("图片不可用", "MutedBrush", 11.5);
                unavailable.Margin = new Thickness(9, 6, 9, 6);
                return unavailable;
            }

            var content = new StackPanel { MaxWidth = ThumbnailWidth };
            content.Children.Add(new Image
            {
                Source = bitmap, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                MaxWidth = ThumbnailWidth, MaxHeight = ThumbnailHeight
            });
            var footer = new DockPanel { Margin = new Thickness(3, 7, 3, 1) };
            var icon = UiIcons.Icon("expand", 13, "MutedBrush");
            icon.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(icon, Dock.Right);
            footer.Children.Add(icon);
            var label = SurfaceMenus.Text(string.IsNullOrWhiteSpace(alt) ? "查看图片" : alt, "MutedBrush", 11.5);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            footer.Children.Add(label);
            content.Children.Add(footer);

            var button = new Button
            {
                Content = content, Padding = new Thickness(5), BorderThickness = new Thickness(1),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ToolTip = string.IsNullOrWhiteSpace(alt) ? "查看大图" : alt
            };
            button.SetResourceReference(FrameworkElement.StyleProperty, "QuietButton");
            AutomationProperties.SetName(button, string.IsNullOrWhiteSpace(alt) ? "查看大图" : "查看大图 · " + alt);
            button.Click += (sender, args) => Show(Window.GetWindow(button), directory, id, alt);
            return button;
        }

        private static void Show(Window owner, string directory, string id, string alt)
        {
            int maxHeight = Math.Max(180, (int)SystemParameters.WorkArea.Height - 140);
            var bitmap = Load(directory, id, 1120, maxHeight);
            if (bitmap == null) return;
            var dialog = SurfaceDialog.NewWindow(owner, "图片预览", Math.Max(375, bitmap.PixelWidth + 56), maxHeight + 105);
            var frame = SurfaceDialog.Frame();
            var panel = new StackPanel();
            panel.Children.Add(SurfaceDialog.Header(dialog, "图片预览", alt));
            panel.Children.Add(new Image
            {
                Source = bitmap, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                MaxHeight = maxHeight
            });
            frame.Child = panel;
            dialog.Content = frame;
            dialog.ShowDialog();
        }
    }

    internal sealed partial class ChatWindow
    {
        private void ReceiveAgentImage(PaneView pane, IDictionary<string, object> packet)
        {
            string id = AgentImages.Store(store.ImageDirectory, Read(packet, "mimeType"), Read(packet, "data"));
            if (id == null)
            {
                Append(pane, "图片无法显示。", pane.Name, false);
                return;
            }
            string alt = LiveBridge.SafeSubstring(Read(packet, "alt"), 360).Trim();
            pane.AddMessage(new ChatMessage
            {
                Kind = "assistant",
                Speaker = pane.Name,
                CreatedAt = DateTime.UtcNow,
                Text = string.IsNullOrEmpty(alt) ? "[图片]" : alt,
                ImageId = id,
                ImageAlt = alt
            });
            RememberMessage(pane);
        }
    }
}
