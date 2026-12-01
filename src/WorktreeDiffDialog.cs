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
        private readonly Button mergeCleanButton;
        private readonly Button mergeButton;
        private readonly Button removeButton;
        private readonly Action<string, Action<bool, IDictionary<string, object>>> onCommand;
        private readonly Action onCleaned;
        private bool busy;
        private bool mergedOnce;

        public WorktreeDiffDialog(Window owner, string paneName, string branch, string worktreePath, string baseDir,
            Action<string, Action<bool, IDictionary<string, object>>> onCommand, Action onCleaned)
        {
            this.onCommand = onCommand;
            this.onCleaned = onCleaned;
            window = SurfaceDialog.NewWindow(owner, paneName + " · Git Worktree 审阅", 780);
            window.MaxHeight = Math.Min(680, SystemParameters.WorkArea.Height - 36);
            window.Height = Math.Min(600, SystemParameters.WorkArea.Height - 48);
            window.SizeToContent = SizeToContent.Manual;

            Border frame = SurfaceDialog.Frame();
            var root = new DockPanel { LastChildFill = true };

            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var branchBadge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3), VerticalAlignment = VerticalAlignment.Center };
            branchBadge.SetResourceReference(Border.BackgroundProperty, "InputBrush");
            branchBadge.Child = SurfaceMenus.Text("分支: " + branch, "TransferBrush", 11.5, true);
            header.Children.Add(SurfaceDialog.Header(window, paneName + " · Worktree 变更审阅",
                "隔离目录: " + worktreePath + "\n主仓库: " + baseDir, branchBadge));

            summaryText = SurfaceMenus.Text("正在读取 Git Diff…", "TransferBrush", 12, true);
            summaryText.Margin = new Thickness(0, 2, 0, 0);
            header.Children.Add(summaryText);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            refreshButton = MakeButton("刷新 Diff", "QuietButton");
            refreshButton.Click += (s, e) => LoadDiff();
            DockPanel.SetDock(refreshButton, Dock.Left);
            footer.Children.Add(refreshButton);

            removeButton = MakeButton("丢弃并清理", "DangerButton");
            removeButton.Margin = new Thickness(8, 0, 0, 0);
            removeButton.Click += (s, e) => ConfirmRemove();
            DockPanel.SetDock(removeButton, Dock.Left);
            footer.Children.Add(removeButton);

            mergeCleanButton = MakeButton("合并并清理", "AccentButton");
            mergeCleanButton.Click += (s, e) => ConfirmMerge(true);
            DockPanel.SetDock(mergeCleanButton, Dock.Right);
            footer.Children.Add(mergeCleanButton);

            mergeButton = MakeButton("仅合并", "QuietButton");
            mergeButton.Margin = new Thickness(0, 0, 6, 0);
            mergeButton.Click += (s, e) => ConfirmMerge(false);
            DockPanel.SetDock(mergeButton, Dock.Right);
            footer.Children.Add(mergeButton);

            var closeBtn = MakeButton("关闭", "QuietButton");
            closeBtn.Margin = new Thickness(0, 0, 6, 0);
            closeBtn.IsCancel = true;
            DockPanel.SetDock(closeBtn, Dock.Right);
            footer.Children.Add(closeBtn);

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

        private Button MakeButton(string label, string styleKey)
        {
            return new Button
            {
                Content = label,
                Style = (Style)window.FindResource(styleKey),
                Padding = new Thickness(11, 5, 11, 5)
            };
        }

        private void SetBusy(bool value, string message = null)
        {
            busy = value;
            refreshButton.IsEnabled = !value;
            mergeCleanButton.IsEnabled = !value;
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
                    run.SetResourceReference(TextElement.ForegroundProperty, "DiffAddTextBrush");
                    run.SetResourceReference(TextElement.BackgroundProperty, "DiffAddBgBrush");
                }
                else if (line.StartsWith("-") && !line.StartsWith("---"))
                {
                    run.SetResourceReference(TextElement.ForegroundProperty, "DiffDelTextBrush");
                    run.SetResourceReference(TextElement.BackgroundProperty, "DiffDelBgBrush");
                }
                else if (line.StartsWith("@@") || line.StartsWith("diff --git"))
                {
                    run.SetResourceReference(TextElement.ForegroundProperty, "DiffHunkBrush");
                    run.FontWeight = FontWeights.SemiBold;
                }
                para.Inlines.Add(run);
            }
            doc.Blocks.Add(para);
            diffViewer.Document = doc;
        }

        private void ConfirmMerge(bool cleanAfter)
        {
            if (busy) return;
            if (!SurfaceDialog.Confirm(window,
                cleanAfter ? "合并到主工作区并清理 Worktree？" : "合并 Worktree 到主工作区？",
                cleanAfter
                    ? "如果 Worktree 中有未提交修改，会先在临时分支自动 commit，再执行 git merge --no-ff 合并到主工作区；合并成功后自动清理临时 Worktree 目录与分支（如遇冲突自动中止保护主工作区）。"
                    : "如果 Worktree 中有未提交修改，会先在临时分支上自动 commit，然后执行 git merge --no-ff 合并到主工作区（如遇冲突将自动中止保护主工作区）。",
                null, cleanAfter ? "合并并清理" : "开始合并", "取消")) return;
            SetBusy(true, "正在合并到主工作区…");
            onCommand("merge", (ok, payload) =>
            {
                if (!window.IsLoaded) return;
                if (!ok)
                {
                    SetBusy(false);
                    string err = payload != null && payload.ContainsKey("text") ? payload["text"] as string : "合并失败。";
                    summaryText.Text = err;
                    summaryText.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
                    return;
                }
                mergedOnce = true;
                removeButton.Content = "清理已合并 Worktree";
                if (cleanAfter)
                {
                    SetBusy(true, "合并成功，正在清理临时 Worktree…");
                    onCommand("remove", (rmOk, rmPayload) =>
                    {
                        if (!window.IsLoaded) return;
                        SetBusy(false);
                        if (rmOk)
                        {
                            onCleaned();
                            window.DialogResult = true;
                        }
                        else
                        {
                            string rmErr = rmPayload != null && rmPayload.ContainsKey("text") ? rmPayload["text"] as string : "合并成功但清理失败。";
                            summaryText.Text = rmErr;
                            summaryText.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
                        }
                    });
                    return;
                }
                SetBusy(false);
                string msg = payload != null && payload.ContainsKey("text") ? payload["text"] as string : "合并成功。";
                summaryText.Text = msg + "（可点击左下角「清理已合并 Worktree」移除临时分支）";
                summaryText.SetResourceReference(TextBlock.ForegroundProperty, "CompleteBrush");
            });
        }

        private void ConfirmRemove()
        {
            if (busy) return;
            string title = mergedOnce ? "清理已合并的 Worktree？" : "丢弃并清理此 Worktree？";
            string body = mergedOnce
                ? "变更已合并至主工作区，现在将移除临时 Worktree 目录与分支并切回主工作区。"
                : "这会删除隔离的 Worktree 目录和临时分支，未合并的修改将丢失。主工作区不受影响。";
            if (!SurfaceDialog.Confirm(window, title, body, null, "确认清理", "取消")) return;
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
