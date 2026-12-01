using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace CollaborationChatPreview
{
    internal sealed class WorktreeDiffDialog
    {
        private readonly Window window;
        private readonly TextBlock summaryText;
        private readonly StackPanel fileList;
        private readonly RichTextBox diffViewer;
        private readonly Button refreshButton;
        private readonly Button mergeButton;
        private readonly Button removeButton;
        private readonly Action<string, Action<bool, IDictionary<string, object>>> onCommand;
        private readonly Action onCleaned;
        private bool busy;

        public WorktreeDiffDialog(Window owner, string paneName, string branch, string worktreePath, string baseDir,
            Action<string, Action<bool, IDictionary<string, object>>> onCommand, Action onCleaned)
        {
            this.onCommand = onCommand;
            this.onCleaned = onCleaned;
            window = SurfaceDialog.NewWindow(owner, paneName + " · Git Worktree 审阅", 760);
            window.MaxHeight = Math.Min(680, SystemParameters.WorkArea.Height - 36);
            window.Height = Math.Min(600, SystemParameters.WorkArea.Height - 48);
            window.SizeToContent = SizeToContent.Manual;

            Border frame = SurfaceDialog.Frame();
            var root = new DockPanel { LastChildFill = true };

            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var titleRow = new DockPanel();
            var branchBadge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
            branchBadge.SetResourceReference(Border.BackgroundProperty, "InputBrush");
            branchBadge.Child = SurfaceMenus.Text("分支: " + branch, "TransferBrush", 11.5, true);
            DockPanel.SetDock(branchBadge, Dock.Right);
            titleRow.Children.Add(branchBadge);
            titleRow.Children.Add(SurfaceMenus.Text(paneName + " · Worktree 变更审阅", "TextBrush", 17, true));
            header.Children.Add(titleRow);

            var pathInfo = SurfaceMenus.Text("隔离目录: " + worktreePath + "\n主仓库: " + baseDir, "MutedBrush", 11);
            pathInfo.Margin = new Thickness(0, 5, 0, 0);
            pathInfo.TextWrapping = TextWrapping.Wrap;
            header.Children.Add(pathInfo);

            summaryText = SurfaceMenus.Text("正在读取 Git Diff…", "TransferBrush", 12, true);
            summaryText.Margin = new Thickness(0, 7, 0, 0);
            header.Children.Add(summaryText);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            refreshButton = MakeButton("刷新 Diff", false);
            refreshButton.Click += (s, e) => LoadDiff();
            DockPanel.SetDock(refreshButton, Dock.Left);
            footer.Children.Add(refreshButton);

            removeButton = MakeButton("丢弃并清理 Worktree", false);
            removeButton.Margin = new Thickness(8, 0, 0, 0);
            removeButton.SetResourceReference(Control.ForegroundProperty, "AttentionBrush");
            removeButton.Click += (s, e) => ConfirmRemove();
            DockPanel.SetDock(removeButton, Dock.Left);
            footer.Children.Add(removeButton);

            var closeBtn = MakeButton("关闭", false);
            closeBtn.IsCancel = true;
            DockPanel.SetDock(closeBtn, Dock.Right);
            footer.Children.Add(closeBtn);

            mergeButton = MakeButton("合并到主工作区", true);
            mergeButton.Margin = new Thickness(0, 0, 6, 0);
            mergeButton.Click += (s, e) => ConfirmMerge();
            DockPanel.SetDock(mergeButton, Dock.Right);
            footer.Children.Add(mergeButton);

            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            var bodyGrid = new Grid();
            bodyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            bodyGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            fileList = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var fileScroll = new ScrollViewer
            {
                Content = fileList,
                MaxHeight = 110,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            bodyGrid.Children.Add(fileScroll);

            diffViewer = new RichTextBox
            {
                IsReadOnly = true,
                FontFamily = new FontFamily("Cascadia Code, Consolas, Microsoft YaHei UI"),
                FontSize = 12,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            diffViewer.SetResourceReference(Control.BackgroundProperty, "MarkdownCodeBrush");
            diffViewer.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            diffViewer.SetResourceReference(Control.BorderBrushProperty, "MenuLineBrush");
            Grid.SetRow(diffViewer, 1);
            bodyGrid.Children.Add(diffViewer);

            root.Children.Add(bodyGrid);
            frame.Child = root;
            window.Content = frame;
            window.Loaded += (s, e) => LoadDiff();
        }

        public void Show() { window.ShowDialog(); }

        private Button MakeButton(string label, bool primary)
        {
            return new Button
            {
                Content = label,
                Style = (Style)window.FindResource(primary ? "AccentButton" : "QuietButton"),
                Padding = new Thickness(10, 5, 10, 5)
            };
        }

        private void SetBusy(bool value, string message = null)
        {
            busy = value;
            refreshButton.IsEnabled = !value;
            mergeButton.IsEnabled = !value;
            removeButton.IsEnabled = !value;
            if (message != null)
            {
                summaryText.Text = message;
                summaryText.SetResourceReference(TextBlock.ForegroundProperty, "TransferBrush");
            }
        }

        private void LoadDiff()
        {
            if (busy) return;
            SetBusy(true, "正在读取 Worktree 变更与 Diff…");
            onCommand("status", (ok, payload) =>
            {
                if (!window.IsLoaded) return;
                SetBusy(false);
                if (!ok)
                {
                    string err = payload != null && payload.ContainsKey("text") ? payload["text"] as string : "读取失败";
                    summaryText.Text = err;
                    summaryText.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
                    RenderDiff(err);
                    return;
                }
                fileList.Children.Clear();
                var files = new List<string>();
                object rawFiles;
                if (payload != null && payload.TryGetValue("files", out rawFiles) && rawFiles is System.Collections.IEnumerable)
                {
                    foreach (object f in (System.Collections.IEnumerable)rawFiles)
                        if (f is string && !string.IsNullOrWhiteSpace((string)f)) files.Add((string)f);
                }
                summaryText.Text = files.Count == 0
                    ? "工作区干净（当前没有未提交改动，若已有独立提交可直接合并）"
                    : string.Format("共检测到 {0} 个变更文件", files.Count);
                summaryText.SetResourceReference(TextBlock.ForegroundProperty, files.Count == 0 ? "MutedBrush" : "CompleteBrush");
                foreach (string line in files)
                {
                    var chip = new TextBlock
                    {
                        Text = line,
                        FontFamily = new FontFamily("Cascadia Code, Consolas, Microsoft YaHei UI"),
                        FontSize = 11.5,
                        Margin = new Thickness(2, 1, 2, 1)
                    };
                    string brush = line.StartsWith("??") || line.StartsWith("A") ? "CompleteBrush"
                        : line.StartsWith("D") ? "AttentionBrush" : "TextBrush";
                    chip.SetResourceReference(TextBlock.ForegroundProperty, brush);
                    fileList.Children.Add(chip);
                }
                string diff = payload != null && payload.ContainsKey("diff") ? payload["diff"] as string : "";
                RenderDiff(diff);
            });
        }

        private void RenderDiff(string diff)
        {
            var doc = new FlowDocument { PagePadding = new Thickness(0), ColumnWidth = double.PositiveInfinity };
            var para = new Paragraph { Margin = new Thickness(0), LineHeight = 18 };
            string[] lines = (diff ?? "").Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) para.Inlines.Add(new LineBreak());
                string line = lines[i];
                var run = new Run(line);
                if (line.StartsWith("+") && !line.StartsWith("+++"))
                {
                    run.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                    run.Background = new SolidColorBrush(Color.FromArgb(34, 34, 197, 94));
                }
                else if (line.StartsWith("-") && !line.StartsWith("---"))
                {
                    run.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                    run.Background = new SolidColorBrush(Color.FromArgb(34, 239, 68, 68));
                }
                else if (line.StartsWith("@@") || line.StartsWith("diff --git"))
                {
                    run.Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250));
                    run.FontWeight = FontWeights.SemiBold;
                }
                para.Inlines.Add(run);
            }
            doc.Blocks.Add(para);
            diffViewer.Document = doc;
        }

        private void ConfirmMerge()
        {
            if (busy) return;
            if (!SurfaceDialog.Confirm(window, "合并 Worktree 到主工作区？",
                "如果 Worktree 中有未提交修改，会先在临时分支上自动 commit，然后执行 git merge --no-ff 合并到主工作区（如遇冲突将自动中止保护主工作区）。",
                null, "开始合并", "取消")) return;
            SetBusy(true, "正在合并到主工作区…");
            onCommand("merge", (ok, payload) =>
            {
                if (!window.IsLoaded) return;
                SetBusy(false);
                string msg = payload != null && payload.ContainsKey("text") ? payload["text"] as string : (ok ? "合并成功。" : "合并失败。");
                summaryText.Text = msg;
                summaryText.SetResourceReference(TextBlock.ForegroundProperty, ok ? "CompleteBrush" : "AttentionBrush");
            });
        }

        private void ConfirmRemove()
        {
            if (busy) return;
            if (!SurfaceDialog.Confirm(window, "丢弃并清理此 Worktree？",
                "这会删除隔离的 Worktree 目录和临时分支，未合并的修改将丢失。主工作区不受影响。",
                null, "确认清理", "取消")) return;
            SetBusy(true, "正在清理 Worktree…");
            onCommand("remove", (ok, payload) =>
            {
                if (!window.IsLoaded) return;
                SetBusy(false);
                if (ok)
                {
                    onCleaned();
                    window.DialogResult = true;
                }
                else
                {
                    string msg = payload != null && payload.ContainsKey("text") ? payload["text"] as string : "清理失败。";
                    summaryText.Text = msg;
                    summaryText.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
                }
            });
        }
    }
}
