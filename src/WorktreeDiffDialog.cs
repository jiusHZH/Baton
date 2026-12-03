using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace CollaborationChatPreview
{
    internal sealed class WorktreeDiffDialog
    {
        private sealed class DiffSection
        {
            public string Path;
            public List<string> Lines = new List<string>();
            public int Added;
            public int Removed;
        }

        private sealed class FileStatItem
        {
            public string Path;
            public string Status;
            public int Added;
            public int Removed;
            public bool Binary;
        }

        private readonly Window window;
        private readonly TextBlock summaryText;
        private readonly Border statsBadge;
        private readonly TextBlock addedStatText;
        private readonly TextBlock removedStatText;
        private readonly StackPanel fileList;
        private readonly RichTextBox diffViewer;
        private readonly Button refreshButton;
        private readonly Button mergeCleanButton;
        private readonly Button mergeButton;
        private readonly Button removeButton;
        private readonly Action<string, string, Action<bool, IDictionary<string, object>>> onCommand;
        private readonly Action onCleaned;
        private readonly List<Button> fileButtons = new List<Button>();
        private readonly List<DiffSection> parsedSummarySections = new List<DiffSection>();
        private readonly Dictionary<string, string> fileDiffCache = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<DiffSection>> parsedFileCache = new Dictionary<string, List<DiffSection>>(StringComparer.Ordinal);
        private string rawDiffText = "";
        private string selectedFileFilter;
        private int fileRequestToken;
        private bool busy;
        private bool mutating;
        private bool mergedOnce;

        public WorktreeDiffDialog(Window owner, string paneName, string branch, string worktreePath, string baseDir,
            Action<string, string, Action<bool, IDictionary<string, object>>> onCommand, Action onCleaned)
        {
            this.onCommand = onCommand;
            this.onCleaned = onCleaned;
            double desiredW = Math.Min(980, SystemParameters.WorkArea.Width - 64);
            double desiredH = Math.Min(680, SystemParameters.WorkArea.Height - 56);
            window = SurfaceDialog.NewWindow(owner, paneName + " · Git Worktree 审阅", desiredW, desiredH);
            window.Height = Math.Max(460, desiredH);
            window.SizeToContent = SizeToContent.Manual;

            Border frame = SurfaceDialog.Frame();
            var root = new DockPanel { LastChildFill = true };

            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var branchBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 3, 8, 3),
                VerticalAlignment = VerticalAlignment.Center
            };
            branchBadge.SetResourceReference(Border.BackgroundProperty, "ActivePillBgBrush");
            branchBadge.SetResourceReference(Border.BorderBrushProperty, "ActivePillBorderBrush");
            branchBadge.Child = UiIcons.Label("branch", branch, 11.5, "TransferBrush");
            header.Children.Add(SurfaceDialog.Header(window, paneName + " · Worktree 变更审阅",
                "隔离目录: " + worktreePath + "  ·  主仓库: " + baseDir, branchBadge));

            var summaryRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 2, 0, 0) };
            statsBadge = new Border
            {
                Visibility = Visibility.Collapsed,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2, 7, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            statsBadge.SetResourceReference(Border.BackgroundProperty, "InputBrush");
            statsBadge.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            var statsStack = new StackPanel { Orientation = Orientation.Horizontal };
            addedStatText = new TextBlock { FontFamily = new FontFamily("Cascadia Code, Consolas"), FontSize = 11.2, FontWeight = FontWeights.SemiBold };
            addedStatText.SetResourceReference(TextBlock.ForegroundProperty, "DiffAddTextBrush");
            removedStatText = new TextBlock { FontFamily = new FontFamily("Cascadia Code, Consolas"), FontSize = 11.2, FontWeight = FontWeights.SemiBold, Margin = new Thickness(7, 0, 0, 0) };
            removedStatText.SetResourceReference(TextBlock.ForegroundProperty, "DiffDelTextBrush");
            statsStack.Children.Add(addedStatText);
            statsStack.Children.Add(removedStatText);
            statsBadge.Child = statsStack;
            DockPanel.SetDock(statsBadge, Dock.Right);
            summaryRow.Children.Add(statsBadge);

            summaryText = SurfaceMenus.Text("正在读取 Git Diff…", "TransferBrush", 12, true);
            summaryText.VerticalAlignment = VerticalAlignment.Center;
            summaryRow.Children.Add(summaryText);
            header.Children.Add(summaryRow);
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

            // Master-detail split: clickable file navigator with per-file numstat on left, on-demand diff viewer on right
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(256), MinWidth = 190 });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var filePanel = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6)
            };
            filePanel.SetResourceReference(Border.BackgroundProperty, "SubHeaderBrush");
            filePanel.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            var fileDock = new DockPanel { LastChildFill = true };
            var fileHeading = SurfaceMenus.Text("变更文件（点击按需读取完整 Diff）", "MutedBrush", 10.8, true);
            fileHeading.Margin = new Thickness(6, 3, 6, 6);
            DockPanel.SetDock(fileHeading, Dock.Top);
            fileDock.Children.Add(fileHeading);

            fileList = new StackPanel();
            var fileScroll = new ScrollViewer
            {
                Content = fileList,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            fileDock.Children.Add(fileScroll);
            filePanel.Child = fileDock;
            Grid.SetColumn(filePanel, 0);
            bodyGrid.Children.Add(filePanel);

            var diffFrame = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            diffFrame.SetResourceReference(Border.BackgroundProperty, "MarkdownCodeBrush");
            diffFrame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

            diffViewer = new RichTextBox
            {
                IsReadOnly = true,
                FontFamily = new FontFamily("Cascadia Code, Consolas, Microsoft YaHei UI"),
                FontSize = 11.8,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 8, 10, 8),
                Background = Brushes.Transparent,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            diffViewer.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            diffFrame.Child = diffViewer;
            Grid.SetColumn(diffFrame, 2);
            bodyGrid.Children.Add(diffFrame);

            root.Children.Add(bodyGrid);
            frame.Child = root;
            window.Content = frame;
            window.Loaded += (s, e) => LoadDiff();
            window.Closing += (s, e) => { if (mutating) e.Cancel = true; };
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
            fileList.IsEnabled = !value;
            if (message != null)
            {
                summaryText.Text = message;
                summaryText.SetResourceReference(TextBlock.ForegroundProperty, "TransferBrush");
            }
        }

        private static int ReadInt(IDictionary<string, object> bag, string key)
        {
            if (bag == null) return 0;
            object val;
            if (!bag.TryGetValue(key, out val) || val == null) return 0;
            if (val is int) return (int)val;
            int parsed;
            return int.TryParse(val.ToString(), out parsed) ? parsed : 0;
        }

        private void LoadDiff()
        {
            if (busy) return;
            fileDiffCache.Clear();
            parsedFileCache.Clear();
            fileRequestToken++;
            SetBusy(true, "正在读取 Worktree 变更与行数统计…");
            onCommand("status", null, (ok, payload) =>
            {
                if (!window.IsLoaded) return;
                SetBusy(false);
                if (!ok)
                {
                    string err = payload != null && payload.ContainsKey("text") ? payload["text"] as string : "读取失败";
                    summaryText.Text = err;
                    summaryText.SetResourceReference(TextBlock.ForegroundProperty, "AttentionBrush");
                    statsBadge.Visibility = Visibility.Collapsed;
                    RenderPlainMessage(err);
                    return;
                }
                fileList.Children.Clear();
                fileButtons.Clear();
                selectedFileFilter = null;

                var statItems = new List<FileStatItem>();
                object rawStats;
                if (payload != null && payload.TryGetValue("fileStats", out rawStats) && rawStats is IEnumerable)
                {
                    foreach (object item in (IEnumerable)rawStats)
                    {
                        var dict = item as IDictionary<string, object>;
                        if (dict == null) continue;
                        string p = dict.ContainsKey("path") ? dict["path"] as string : null;
                        if (string.IsNullOrWhiteSpace(p)) continue;
                        statItems.Add(new FileStatItem
                        {
                            Path = p,
                            Status = (dict.ContainsKey("status") ? dict["status"] as string : null) ?? "M",
                            Added = ReadInt(dict, "added"),
                            Removed = ReadInt(dict, "removed"),
                            Binary = dict.ContainsKey("binary") && Equals(dict["binary"], true)
                        });
                    }
                }
                if (statItems.Count == 0)
                {
                    object rawFiles;
                    if (payload != null && payload.TryGetValue("files", out rawFiles) && rawFiles is IEnumerable)
                    {
                        foreach (object f in (IEnumerable)rawFiles)
                        {
                            string line = f as string;
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            string code;
                            string p = ParseFileEntry(line, out code);
                            statItems.Add(new FileStatItem { Path = p, Status = code });
                        }
                    }
                }

                rawDiffText = payload != null && payload.ContainsKey("diff") ? (payload["diff"] as string ?? "") : "";
                parsedSummarySections.Clear();
                parsedSummarySections.AddRange(ParseDiffSections(rawDiffText));

                int totalAdd = ReadInt(payload, "totalAdded");
                int totalDel = ReadInt(payload, "totalRemoved");
                if (totalAdd == 0 && totalDel == 0)
                {
                    totalAdd = parsedSummarySections.Sum(s => s.Added);
                    totalDel = parsedSummarySections.Sum(s => s.Removed);
                }
                if (totalAdd > 0 || totalDel > 0)
                {
                    addedStatText.Text = "+" + totalAdd;
                    removedStatText.Text = "-" + totalDel;
                    statsBadge.Visibility = Visibility.Visible;
                }
                else
                {
                    statsBadge.Visibility = Visibility.Collapsed;
                }

                object truncated;
                bool isTruncated = payload != null && payload.TryGetValue("truncated", out truncated) && Equals(truncated, true);
                summaryText.Text = (statItems.Count == 0
                    ? "相对合并基点及当前工作区未检测到变更"
                    : string.Format("共检测到 {0} 个变更文件（含已提交差异）", statItems.Count))
                    + (isTruncated ? " · 汇总预览已截断（点击左侧单文件按需查看完整内容）" : "");
                summaryText.SetResourceReference(TextBlock.ForegroundProperty, statItems.Count == 0 ? "MutedBrush" : "CompleteBrush");

                if (statItems.Count > 0)
                {
                    AddFileNavButton(null, "ALL", "全部变更预览 (" + statItems.Count + ")", null, 0, 0, false);
                    foreach (FileStatItem item in statItems)
                    {
                        string dirName;
                        string fileName;
                        SplitPosixPath(item.Path, out dirName, out fileName);
                        AddFileNavButton(item.Path, item.Status, string.IsNullOrEmpty(fileName) ? item.Path : fileName,
                            dirName, item.Added, item.Removed, item.Binary);
                    }
                    HighlightSelectedFileButton();
                }
                else
                {
                    var empty = SurfaceMenus.Text("当前无文件变更", "MutedBrush", 11.5);
                    empty.Margin = new Thickness(6, 8, 6, 0);
                    fileList.Children.Add(empty);
                }

                RenderSummaryDiff();
            });
        }

        private static void SplitPosixPath(string path, out string dirName, out string fileName)
        {
            if (string.IsNullOrEmpty(path))
            {
                dirName = null;
                fileName = "";
                return;
            }
            string normalized = path.Replace('\\', '/');
            int slash = normalized.LastIndexOf('/');
            if (slash < 0)
            {
                dirName = null;
                fileName = normalized;
                return;
            }
            dirName = slash == 0 ? "/" : normalized.Substring(0, slash);
            fileName = normalized.Substring(slash + 1);
        }

        private static string ParseFileEntry(string raw, out string code)
        {
            string value = raw ?? "";
            if (value.Length > 3 && value[2] == ' ')
            {
                code = value.Substring(0, 2).Trim();
                if (string.IsNullOrEmpty(code)) code = "M";
                return value.Substring(3);
            }
            string trimmed = value.TrimStart();
            int space = trimmed.IndexOf(' ');
            if (space > 0 && space <= 3)
            {
                code = trimmed.Substring(0, space).Trim();
                return trimmed.Substring(space + 1);
            }
            code = "M";
            return value;
        }

        private void AddFileNavButton(string filePath, string statusCode, string primaryLabel, string subPath, int added, int removed, bool binary)
        {
            var dock = new DockPanel { LastChildFill = true };
            string codeBrush = statusCode == "A" || statusCode == "??" ? "CompleteBrush"
                : statusCode == "D" ? "ErrorBrush"
                : statusCode == "ALL" ? "TransferBrush"
                : "AttentionBrush";

            var codeBadge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4.5, 1, 4.5, 1),
                Margin = new Thickness(0, 0, 7, 0),
                MinWidth = 24,
                VerticalAlignment = VerticalAlignment.Center
            };
            codeBadge.SetResourceReference(Border.BackgroundProperty, "InputBrush");
            var codeText = SurfaceMenus.Text(statusCode == "ALL" ? "全部" : statusCode, codeBrush, 10, true);
            codeText.HorizontalAlignment = HorizontalAlignment.Center;
            codeBadge.Child = codeText;
            DockPanel.SetDock(codeBadge, Dock.Left);
            dock.Children.Add(codeBadge);

            if (filePath != null && (binary || added > 0 || removed > 0))
            {
                var statPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) };
                if (binary)
                {
                    statPanel.Children.Add(SurfaceMenus.Text("bin", "MutedBrush", 9.8, true));
                }
                else
                {
                    if (added > 0)
                    {
                        var a = SurfaceMenus.Text("+" + added, "DiffAddTextBrush", 10, true);
                        a.FontFamily = new FontFamily("Cascadia Code, Consolas");
                        statPanel.Children.Add(a);
                    }
                    if (removed > 0)
                    {
                        var r = SurfaceMenus.Text("-" + removed, "DiffDelTextBrush", 10, true);
                        r.FontFamily = new FontFamily("Cascadia Code, Consolas");
                        if (added > 0) r.Margin = new Thickness(4, 0, 0, 0);
                        statPanel.Children.Add(r);
                    }
                }
                DockPanel.SetDock(statPanel, Dock.Right);
                dock.Children.Add(statPanel);
            }

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameText = SurfaceMenus.Text(primaryLabel, "TextBrush", 11.8, filePath == null);
            nameText.TextTrimming = TextTrimming.CharacterEllipsis;
            textStack.Children.Add(nameText);
            if (!string.IsNullOrWhiteSpace(subPath))
            {
                var dirText = SurfaceMenus.Text(subPath, "MutedBrush", 10);
                dirText.TextTrimming = TextTrimming.CharacterEllipsis;
                textStack.Children.Add(dirText);
            }
            dock.Children.Add(textStack);

            var btn = new Button
            {
                Content = dock,
                Style = (Style)window.FindResource("ToggleChipButton"),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(6, 5, 6, 5),
                Margin = new Thickness(0, 0, 0, 3),
                ToolTip = filePath ?? "显示汇总预览 Diff",
                DataContext = filePath
            };
            btn.Click += (s, e) => SelectFile(filePath);
            fileButtons.Add(btn);
            fileList.Children.Add(btn);
        }

        private void SelectFile(string filePath)
        {
            if (busy || mutating) return;
            int token = ++fileRequestToken;
            selectedFileFilter = filePath;
            HighlightSelectedFileButton();
            if (string.IsNullOrEmpty(filePath))
            {
                RenderSummaryDiff();
                return;
            }
            string cached;
            if (fileDiffCache.TryGetValue(filePath, out cached))
            {
                List<DiffSection> cachedSections;
                if (!parsedFileCache.TryGetValue(filePath, out cachedSections))
                {
                    cachedSections = ParseDiffSections(cached);
                    parsedFileCache[filePath] = cachedSections;
                }
                RenderDiffSections(cachedSections, cached);
                return;
            }
            RenderPlainMessage("正在按需读取「" + filePath + "」的完整 Diff…");
            onCommand("fileDiff", filePath, (ok, payload) =>
            {
                if (!window.IsLoaded || token != fileRequestToken) return;
                if (!ok)
                {
                    string err = payload != null && payload.ContainsKey("text") ? payload["text"] as string : "读取单文件 Diff 失败";
                    RenderPlainMessage(err);
                    return;
                }
                string diff = payload != null && payload.ContainsKey("diff") ? (payload["diff"] as string ?? "") : "";
                List<DiffSection> sections = ParseDiffSections(diff);
                fileDiffCache[filePath] = diff;
                parsedFileCache[filePath] = sections;
                RenderDiffSections(sections, diff);
            });
        }

        private void HighlightSelectedFileButton()
        {
            foreach (Button btn in fileButtons)
            {
                string path = btn.DataContext as string;
                bool match = selectedFileFilter == null ? path == null : string.Equals(path, selectedFileFilter, StringComparison.Ordinal);
                btn.Tag = match ? "active" : null;
            }
        }

        private static List<DiffSection> ParseDiffSections(string diff)
        {
            var result = new List<DiffSection>();
            string normalized = (diff ?? "").Replace("\r\n", "\n");
            if (string.IsNullOrWhiteSpace(normalized)) return result;
            string[] lines = normalized.Split('\n');
            DiffSection current = null;
            bool inHeader = false;
            bool inHunk = false;
            foreach (string line in lines)
            {
                if (line.StartsWith("diff --git ", StringComparison.Ordinal))
                {
                    current = new DiffSection { Path = ExtractPathFromDiffHeader(line) };
                    result.Add(current);
                    inHeader = true;
                    inHunk = false;
                }
                else if (current == null)
                {
                    current = new DiffSection { Path = "" };
                    result.Add(current);
                    inHeader = false;
                    inHunk = line.StartsWith("@@", StringComparison.Ordinal);
                }

                current.Lines.Add(line);

                if (inHeader)
                {
                    if (line.StartsWith("@@", StringComparison.Ordinal))
                    {
                        inHeader = false;
                        inHunk = true;
                    }
                    else if (line.StartsWith("rename to ", StringComparison.Ordinal))
                    {
                        string renamed = StripGitDiffPrefix(UnescapeGitPath(line.Substring("rename to ".Length)), "b/");
                        if (!string.IsNullOrWhiteSpace(renamed)) current.Path = renamed;
                    }
                    else if (line.StartsWith("+++ ", StringComparison.Ordinal))
                    {
                        string target = UnescapeGitPath(line.Substring(4));
                        if (!string.Equals(target, "/dev/null", StringComparison.Ordinal))
                        {
                            string stripped = StripGitDiffPrefix(target, "b/");
                            if (!string.IsNullOrWhiteSpace(stripped)) current.Path = stripped;
                        }
                    }
                    continue;
                }

                if (line.StartsWith("@@", StringComparison.Ordinal))
                {
                    inHunk = true;
                    continue;
                }

                if (inHunk)
                {
                    if (line.StartsWith("+", StringComparison.Ordinal)) current.Added++;
                    else if (line.StartsWith("-", StringComparison.Ordinal)) current.Removed++;
                }
            }
            return result;
        }

        private static string ExtractPathFromDiffHeader(string header)
        {
            if (string.IsNullOrEmpty(header)) return "";
            string rest = header.StartsWith("diff --git ", StringComparison.Ordinal)
                ? header.Substring("diff --git ".Length).Trim()
                : header.Trim();
            if (rest.StartsWith("\"", StringComparison.Ordinal))
            {
                int firstEnd = FindClosingQuote(rest, 0);
                if (firstEnd > 0 && firstEnd + 1 < rest.Length)
                {
                    string second = rest.Substring(firstEnd + 1).Trim();
                    return StripGitDiffPrefix(UnescapeGitPath(second), "b/");
                }
            }
            int quotedB = rest.LastIndexOf(" \"b/", StringComparison.Ordinal);
            if (quotedB >= 0 && quotedB + 1 < rest.Length)
                return StripGitDiffPrefix(UnescapeGitPath(rest.Substring(quotedB + 1)), "b/");
            int bIdx = rest.LastIndexOf(" b/", StringComparison.Ordinal);
            if (bIdx >= 0 && bIdx + 1 < rest.Length)
                return StripGitDiffPrefix(UnescapeGitPath(rest.Substring(bIdx + 1)), "b/");
            return header;
        }

        private static int FindClosingQuote(string text, int startQuote)
        {
            for (int i = startQuote + 1; i < text.Length; i++)
            {
                if (text[i] == '\\') { i++; continue; }
                if (text[i] == '"') return i;
            }
            return -1;
        }

        private static string StripGitDiffPrefix(string path, string prefix)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (path.StartsWith(prefix, StringComparison.Ordinal))
                return path.Substring(prefix.Length);
            return path;
        }

        private static string UnescapeGitPath(string raw)
        {
            string trimmed = (raw ?? "").Trim();
            if (trimmed.Length < 2 || trimmed[0] != '"' || trimmed[trimmed.Length - 1] != '"')
                return trimmed;
            var bytes = new List<byte>(trimmed.Length);
            for (int i = 1; i < trimmed.Length - 1; i++)
            {
                char ch = trimmed[i];
                if (ch != '\\' || i + 1 >= trimmed.Length - 1)
                {
                    byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(new[] { ch });
                    bytes.AddRange(utf8);
                    continue;
                }
                char next = trimmed[++i];
                if (next >= '0' && next <= '7' && i + 2 < trimmed.Length - 1
                    && trimmed[i + 1] >= '0' && trimmed[i + 1] <= '7'
                    && trimmed[i + 2] >= '0' && trimmed[i + 2] <= '7')
                {
                    int oct = ((next - '0') * 64) + ((trimmed[i + 1] - '0') * 8) + (trimmed[i + 2] - '0');
                    bytes.Add((byte)oct);
                    i += 2;
                    continue;
                }
                char decoded = next == 'n' ? '\n'
                    : next == 'r' ? '\r'
                    : next == 't' ? '\t'
                    : next == 'b' ? '\b'
                    : next == 'f' ? '\f'
                    : next;
                bytes.AddRange(System.Text.Encoding.UTF8.GetBytes(new[] { decoded }));
            }
            return System.Text.Encoding.UTF8.GetString(bytes.ToArray());
        }

        private void RenderPlainMessage(string text)
        {
            var doc = new FlowDocument { PagePadding = new Thickness(0), ColumnWidth = double.PositiveInfinity };
            var para = new Paragraph(new Run(text ?? "")) { Margin = new Thickness(0), LineHeight = 18 };
            doc.Blocks.Add(para);
            diffViewer.Document = doc;
        }

        private void RenderSummaryDiff()
        {
            RenderDiffSections(parsedSummarySections, rawDiffText);
        }

        private void RenderDiffSections(List<DiffSection> targets, string fallbackRaw)
        {
            if (targets == null || targets.Count == 0)
            {
                RenderPlainMessage(string.IsNullOrWhiteSpace(fallbackRaw) ? "暂无文本 Diff 内容。" : fallbackRaw);
                return;
            }

            var doc = new FlowDocument { PagePadding = new Thickness(0), ColumnWidth = double.PositiveInfinity };
            foreach (DiffSection sec in targets)
            {
                if (!string.IsNullOrEmpty(sec.Path))
                {
                    var headCard = new Border
                    {
                        CornerRadius = new CornerRadius(6),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(9, 5, 9, 5),
                        Margin = new Thickness(0, 2, 0, 4)
                    };
                    headCard.SetResourceReference(Border.BackgroundProperty, "CodeHeaderBrush");
                    headCard.SetResourceReference(Border.BorderBrushProperty, "LineBrush");

                    var hDock = new DockPanel { LastChildFill = true };
                    var stat = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    if (sec.Added > 0)
                        stat.Children.Add(SurfaceMenus.Text("+" + sec.Added, "DiffAddTextBrush", 11, true));
                    if (sec.Removed > 0)
                    {
                        var r = SurfaceMenus.Text("-" + sec.Removed, "DiffDelTextBrush", 11, true);
                        r.Margin = new Thickness(6, 0, 0, 0);
                        stat.Children.Add(r);
                    }
                    DockPanel.SetDock(stat, Dock.Right);
                    hDock.Children.Add(stat);

                    var fileTitle = UiIcons.Label("file", sec.Path, 12, "TransferBrush");
                    hDock.Children.Add(fileTitle);
                    headCard.Child = hDock;
                    doc.Blocks.Add(new BlockUIContainer(headCard) { Margin = new Thickness(0, 4, 0, 4) });
                }

                var para = new Paragraph { Margin = new Thickness(0, 0, 0, 10), LineHeight = 18.5 };
                int lineNo = 0;
                bool inHunk = false;
                for (int i = 0; i < sec.Lines.Count; i++)
                {
                    string line = sec.Lines[i];
                    if (line.StartsWith("diff --git ", StringComparison.Ordinal) && !string.IsNullOrEmpty(sec.Path))
                    {
                        inHunk = false;
                        continue;
                    }
                    if (para.Inlines.Count > 0) para.Inlines.Add(new LineBreak());

                    bool isHunk = line.StartsWith("@@", StringComparison.Ordinal);
                    if (isHunk) inHunk = true;

                    bool isAdd = inHunk && !isHunk && line.StartsWith("+", StringComparison.Ordinal);
                    bool isDel = inHunk && !isHunk && line.StartsWith("-", StringComparison.Ordinal);
                    bool isHeaderMeta = !inHunk && (line.StartsWith("+++", StringComparison.Ordinal)
                        || line.StartsWith("---", StringComparison.Ordinal)
                        || line.StartsWith("index ", StringComparison.Ordinal)
                        || line.StartsWith("new file ", StringComparison.Ordinal)
                        || line.StartsWith("deleted file ", StringComparison.Ordinal)
                        || line.StartsWith("rename ", StringComparison.Ordinal)
                        || line.StartsWith("similarity ", StringComparison.Ordinal));

                    if (isHunk)
                        lineNo = ParseHunkStartLine(line);
                    else if (inHunk && !isDel)
                        lineNo++;

                    string gutter = isHunk || isHeaderMeta || !inHunk
                        ? "     "
                        : isDel ? "  -  " : string.Format("{0,4} ", lineNo);

                    var gutterRun = new Run(gutter);
                    gutterRun.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
                    para.Inlines.Add(gutterRun);

                    var run = new Run(line);
                    if (isAdd)
                    {
                        run.SetResourceReference(TextElement.ForegroundProperty, "DiffAddTextBrush");
                        run.SetResourceReference(TextElement.BackgroundProperty, "DiffAddBgBrush");
                    }
                    else if (isDel)
                    {
                        run.SetResourceReference(TextElement.ForegroundProperty, "DiffDelTextBrush");
                        run.SetResourceReference(TextElement.BackgroundProperty, "DiffDelBgBrush");
                    }
                    else if (isHunk)
                    {
                        run.SetResourceReference(TextElement.ForegroundProperty, "DiffHunkBrush");
                        run.FontWeight = FontWeights.SemiBold;
                    }
                    para.Inlines.Add(run);
                }
                doc.Blocks.Add(para);
            }
            diffViewer.Document = doc;
            diffViewer.ScrollToHome();
        }

        private static int ParseHunkStartLine(string hunkHeader)
        {
            int plusIdx = hunkHeader.IndexOf('+');
            if (plusIdx < 0) return 0;
            int end = plusIdx + 1;
            while (end < hunkHeader.Length && char.IsDigit(hunkHeader[end])) end++;
            int val;
            return int.TryParse(hunkHeader.Substring(plusIdx + 1, end - plusIdx - 1), out val) ? Math.Max(0, val - 1) : 0;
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
            mutating = true;
            SetBusy(true, cleanAfter ? "正在合并并清理 Worktree…" : "正在合并到主工作区…");
            onCommand(cleanAfter ? "mergeClean" : "merge", null, (ok, payload) =>
            {
                mutating = false;
                if (ok && cleanAfter)
                {
                    onCleaned();
                    if (window.IsLoaded) window.DialogResult = true;
                    return;
                }
                if (!window.IsLoaded) return;
                SetBusy(false);
                object merged;
                if (ok || (payload != null && payload.TryGetValue("merged", out merged) && Equals(merged, true)))
                {
                    mergedOnce = true;
                    removeButton.Content = "清理已合并 Worktree";
                }
                if (!ok)
                {
                    string err = payload != null && payload.ContainsKey("text") ? payload["text"] as string : "合并失败。";
                    summaryText.Text = err;
                    summaryText.SetResourceReference(TextBlock.ForegroundProperty, "ErrorBrush");
                    return;
                }
                string msg = payload != null && payload.ContainsKey("text") ? payload["text"] as string : "合并成功。";
                fileDiffCache.Clear();
                parsedFileCache.Clear();
                LoadDiff();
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
            if (!SurfaceDialog.Confirm(window, title, body, null, "确认清理", "取消", !mergedOnce)) return;
            mutating = true;
            SetBusy(true, "正在清理 Worktree…");
            onCommand(mergedOnce ? "cleanupMerged" : "remove", null, (ok, payload) =>
            {
                mutating = false;
                if (ok) onCleaned();
                if (!window.IsLoaded) return;
                SetBusy(false);
                if (ok)
                {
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
