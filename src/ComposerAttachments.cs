using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace CollaborationChatPreview
{
    [DataContract]
    internal sealed class ChatAttachment
    {
        [DataMember] public string Name;
        [DataMember] public string Path;
    }

    internal sealed class ChatInput
    {
        public readonly string Text;
        public readonly ChatAttachment[] Attachments;
        public readonly bool Steer;

        public ChatInput(string text, ChatAttachment[] attachments = null, bool steer = false)
        {
            Text = text ?? "";
            Attachments = attachments ?? new ChatAttachment[0];
            Steer = steer;
        }

        public bool HasContent
        {
            get { return Attachments.Length != 0 || !string.IsNullOrWhiteSpace(Text); }
        }
    }

    internal sealed class ComposerAttachments
    {
        private const int Limit = 8;
        private const int MaxBytes = 20 * 1024 * 1024;
        private readonly string directory;
        private readonly WrapPanel chips;
        private readonly ScrollViewer tray;
        private readonly List<ChatAttachment> files = new List<ChatAttachment>();
        private readonly Action changed;
        private readonly Action<string> reportError;

        public ComposerAttachments(MessageComposer composer, Border inputArea, ScrollViewer tray, WrapPanel chips, Button picker,
            string directory, Action changed, Action<string> reportError)
        {
            this.directory = directory;
            this.tray = tray;
            this.chips = chips;
            this.changed = changed;
            this.reportError = reportError;
            picker.Content = UiIcons.Icon("paperclip", 15, "MutedBrush", 1.8);
            picker.Click += (sender, args) =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "添加附件" };
                if (dialog.ShowDialog(Window.GetWindow(composer)) == true) AddFiles(dialog.FileNames);
            };

            inputArea.AllowDrop = true;
            inputArea.PreviewDragOver += (sender, args) =>
            {
                if (!HasFiles(args.Data)) return;
                args.Effects = files.Count < Limit ? args.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
                args.Handled = true;
            };
            inputArea.PreviewDrop += (sender, args) =>
            {
                if (!HasFiles(args.Data)) return;
                args.Handled = true;
                AddData(args.Data);
                composer.Focus();
            };

            CommandManager.AddPreviewCanExecuteHandler(composer, (sender, args) =>
            {
                if (args.Command != ApplicationCommands.Paste || composer.IsReadOnly || !HasFiles(ReadClipboard())) return;
                args.CanExecute = true;
                args.Handled = true;
            });
            CommandManager.AddPreviewExecutedHandler(composer, (sender, args) =>
            {
                if (args.Command != ApplicationCommands.Paste || composer.IsReadOnly) return;
                IDataObject data = ReadClipboard();
                if (!HasFiles(data)) return;
                args.Handled = true;
                AddData(data);
            });
        }

        public ChatAttachment[] Snapshot() { return files.ToArray(); }

        public bool Any { get { return files.Count != 0; } }

        public void Replace(ChatAttachment[] items)
        {
            files.Clear();
            if (items != null) files.AddRange(items);
            Refresh();
        }

        private static IDataObject ReadClipboard()
        {
            try { return Clipboard.GetDataObject(); }
            catch (ExternalException) { return null; }
        }

        private static bool HasFiles(IDataObject data)
        {
            if (data == null) return false;
            try
            {
                return data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.Bitmap) ||
                    data.GetDataPresent("PNG", false);
            }
            catch (ExternalException) { return false; }
        }

        private void AddData(IDataObject data)
        {
            try
            {
                var paths = data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length != 0)
                {
                    AddFiles(paths);
                    return;
                }

                var image = data.GetData(DataFormats.Bitmap) as BitmapSource;
                var encoded = image == null ? data.GetData("PNG", false) : null;
                if (files.Count >= Limit) throw new IOException("每条消息最多添加 8 个附件。");
                if (image != null && (long)image.PixelWidth * image.PixelHeight > 32000000)
                    throw new IOException("剪贴板图片像素过大。");
                files.Add(Store("剪贴板图片.png", output =>
                {
                    if (image != null)
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(image));
                        encoder.Save(output);
                    }
                    else if (encoded is byte[])
                    {
                        var bytes = (byte[])encoded;
                        if (bytes.Length > MaxBytes) throw new IOException("图片超过 20 MiB。");
                        output.Write(bytes, 0, bytes.Length);
                    }
                    else if (encoded is Stream)
                    {
                        var stream = (Stream)encoded;
                        if (stream.CanSeek) stream.Position = 0;
                        CopyLimited(stream, output);
                    }
                    else throw new IOException("无法读取剪贴板中的图片。");
                }));
                Refresh();
            }
            catch (Exception error)
            {
                if (!IsAttachmentError(error)) throw;
                reportError("添加附件失败 · " + error.Message);
            }
        }

        private void AddFiles(IEnumerable<string> paths)
        {
            foreach (string source in paths)
            {
                if (files.Count >= Limit)
                {
                    reportError("每条消息最多添加 8 个附件。");
                    break;
                }
                try
                {
                    var info = new FileInfo(source);
                    if (!info.Exists) throw new IOException("请选择可读的文件。");
                    if (info.Length > MaxBytes) throw new IOException("单个附件最多 20 MiB。");
                    using (Stream input = info.OpenRead())
                        files.Add(Store(info.Name, output => CopyLimited(input, output)));
                }
                catch (Exception error)
                {
                    if (!IsAttachmentError(error)) throw;
                    reportError("无法添加附件 · " + error.Message);
                }
            }
            Refresh();
        }

        private ChatAttachment Store(string name, Action<Stream> write)
        {
            string folder = System.IO.Path.Combine(directory, Guid.NewGuid().ToString("N"));
            string path = System.IO.Path.Combine(folder, name);
            Directory.CreateDirectory(folder);
            try
            {
                using (var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write(stream);
                    if (stream.Length > MaxBytes) throw new IOException("单个附件最多 20 MiB。");
                }
                return new ChatAttachment { Name = name, Path = path };
            }
            catch
            {
                try { Directory.Delete(folder, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        private static void CopyLimited(Stream input, Stream output)
        {
            var buffer = new byte[65536];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (output.Length + read > MaxBytes) throw new IOException("单个附件最多 20 MiB。");
                output.Write(buffer, 0, read);
            }
        }

        private static bool IsAttachmentError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                error is NotSupportedException || error is ExternalException || error is InvalidOperationException;
        }

        private void Refresh()
        {
            chips.Children.Clear();
            foreach (ChatAttachment file in files)
            {
                ChatAttachment attachment = file;
                var title = SurfaceMenus.Text(attachment.Name, "TextBrush", 11.5);
                title.MaxWidth = 166;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.VerticalAlignment = VerticalAlignment.Center;
                var remove = new Button { Content = UiIcons.Icon("close", 11, "MutedBrush"), Padding = new Thickness(2),
                    MinWidth = 20, MinHeight = 20, Margin = new Thickness(3, 0, 0, 0), ToolTip = "移除 " + attachment.Name };
                remove.SetResourceReference(FrameworkElement.StyleProperty, "QuietButton");
                AutomationProperties.SetName(remove, "移除附件 " + attachment.Name);
                remove.Click += (sender, args) => { files.Remove(attachment); Refresh(); };
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(title);
                content.Children.Add(remove);
                var chip = new Border { Child = content, ToolTip = attachment.Name, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 0, 1, 0), Margin = new Thickness(0, 0, 5, 4) };
                chip.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
                chips.Children.Add(chip);
            }
            tray.Visibility = files.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            changed();
        }
    }
}
