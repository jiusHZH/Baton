using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace CollaborationChatPreview
{
    internal sealed class DotGridBackground : FrameworkElement
    {
        private double zoom = 1.0;
        private double offsetX;
        private double offsetY;
        private bool showGrid = true;
        private DrawingBrush cachedTileBrush;
        private Brush cachedDotBrush;
        private double cachedStep;
        private double cachedRadius;

        public DotGridBackground()
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
        }

        public void UpdateTransform(double z, double ox, double oy, bool visible)
        {
            zoom = z;
            offsetX = ox;
            offsetY = oy;
            showGrid = visible;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (!showGrid || ActualWidth <= 0 || ActualHeight <= 0) return;

            var brush = TryFindResource("GridDotBrush") as Brush;
            if (brush == null) return;

            double step = 28.0 * zoom;
            if (double.IsNaN(step) || double.IsInfinity(step) || step <= 0) return;
            while (step < 14.0) step *= 2.0;
            while (step > 56.0) step *= 0.5;

            double startX = offsetX % step;
            if (startX < 0) startX += step;
            double startY = offsetY % step;
            if (startY < 0) startY += step;

            double r = zoom < 0.55 ? 0.9 : 1.15;
            if (cachedTileBrush == null || cachedDotBrush != brush
                || Math.Abs(cachedStep - step) > 0.01 || Math.Abs(cachedRadius - r) > 0.01)
            {
                cachedDotBrush = brush;
                cachedStep = step;
                cachedRadius = r;
                var geom = new EllipseGeometry(new Point(step * 0.5, step * 0.5), r, r);
                geom.Freeze();
                var drawing = new GeometryDrawing(brush, null, geom);
                drawing.Freeze();
                cachedTileBrush = new DrawingBrush(drawing)
                {
                    TileMode = TileMode.Tile,
                    ViewportUnits = BrushMappingMode.Absolute,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(0, 0, step, step),
                    Stretch = Stretch.None
                };
            }

            cachedTileBrush.Viewport = new Rect(startX - step * 0.5, startY - step * 0.5, step, step);
            dc.DrawRectangle(cachedTileBrush, null, new Rect(0, 0, ActualWidth, ActualHeight));
        }
    }

    internal sealed class CanvasMinimap : FrameworkElement
    {
        private Rect mainRect = Rect.Empty;
        private readonly List<Tuple<Rect, bool, string>> nodeRects = new List<Tuple<Rect, bool, string>>();
        private Rect viewportWorld = Rect.Empty;
        private Rect boundsWorld = Rect.Empty;
        private double mapScale = 1.0;
        private double mapPadX;
        private double mapPadY;
        private static readonly Pen MainNodeOutlinePen = CreateFrozenPen(Brushes.White, 1.0);
        private Pen cachedBorderPen;
        private Brush cachedBorderBrush;
        private Pen cachedEdgePen;
        private Brush cachedEdgeBrush;
        private Pen cachedViewportPen;
        private Brush cachedViewportBrush;
        private bool dragging;
        private readonly Action<Point> onNavigateWorldCenter;

        private static Pen CreateFrozenPen(Brush brush, double thickness)
        {
            var pen = new Pen(brush, thickness);
            pen.Freeze();
            return pen;
        }

        private Pen ResolvePen(string key, Brush fallback, double thickness, ref Pen cachedPen, ref Brush cachedBrush)
        {
            var brush = TryFindResource(key) as Brush ?? fallback;
            if (cachedPen == null || cachedBrush != brush)
            {
                cachedBrush = brush;
                cachedPen = CreateFrozenPen(brush, thickness);
            }
            return cachedPen;
        }

        public CanvasMinimap(Action<Point> onNavigateWorldCenter)
        {
            this.onNavigateWorldCenter = onNavigateWorldCenter;
            Width = 196;
            Height = 122;
            Cursor = Cursors.Hand;
            ClipToBounds = true;

            MouseLeftButtonDown += (s, e) =>
            {
                dragging = true;
                CaptureMouse();
                NavigateAt(e.GetPosition(this));
                e.Handled = true;
            };
            MouseMove += (s, e) =>
            {
                if (!dragging) return;
                NavigateAt(e.GetPosition(this));
            };
            MouseLeftButtonUp += (s, e) =>
            {
                if (!dragging) return;
                dragging = false;
                ReleaseMouseCapture();
                e.Handled = true;
            };
            LostMouseCapture += (s, e) => dragging = false;
        }

        public void Refresh(Rect main, IList<Tuple<Rect, bool, string>> nodes, Rect viewport)
        {
            mainRect = main;
            nodeRects.Clear();
            if (nodes != null) nodeRects.AddRange(nodes);
            viewportWorld = viewport;
            InvalidateVisual();
        }

        private void NavigateAt(Point pt)
        {
            if (boundsWorld.IsEmpty || mapScale <= 0.0001 || onNavigateWorldCenter == null) return;
            double wx = boundsWorld.X + (pt.X - mapPadX) / mapScale;
            double wy = boundsWorld.Y + (pt.Y - mapPadY) / mapScale;
            onNavigateWorldCenter(new Point(wx, wy));
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (ActualWidth <= 0 || ActualHeight <= 0) return;

            var bg = TryFindResource("MenuBrush") as Brush ?? Brushes.Black;
            Pen borderPen = ResolvePen("MenuLineBrush", Brushes.Gray, 1.0, ref cachedBorderPen, ref cachedBorderBrush);
            dc.DrawRoundedRectangle(bg, borderPen, new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1), 8, 8);

            Rect union = viewportWorld;
            foreach (var item in nodeRects)
                union = union.IsEmpty ? item.Item1 : Rect.Union(union, item.Item1);
            if (union.IsEmpty || union.Width < 1 || union.Height < 1) return;

            union.Inflate(160, 120);
            boundsWorld = union;
            double innerW = ActualWidth - 16;
            double innerH = ActualHeight - 16;
            mapScale = Math.Min(innerW / union.Width, innerH / union.Height);
            mapPadX = 8 + (innerW - union.Width * mapScale) * 0.5;
            mapPadY = 8 + (innerH - union.Height * mapScale) * 0.5;

            var mainBrush = TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue;
            var activeBrush = TryFindResource("TransferBrush") as Brush ?? Brushes.CornflowerBlue;
            var okBrush = TryFindResource("CompleteBrush") as Brush ?? Brushes.SeaGreen;
            var errBrush = TryFindResource("ErrorBrush") as Brush ?? Brushes.IndianRed;
            var warnBrush = TryFindResource("AttentionBrush") as Brush ?? Brushes.Goldenrod;
            var mutedBrush = TryFindResource("MutedBrush") as Brush ?? Brushes.SlateGray;

            if (!mainRect.IsEmpty)
            {
                Point mCenter = ToMap(new Point(mainRect.X + mainRect.Width * 0.5, mainRect.Y + mainRect.Height * 0.5));
                Pen edgePen = ResolvePen("LineBrush", Brushes.Gray, 1.0, ref cachedEdgePen, ref cachedEdgeBrush);
                foreach (var item in nodeRects)
                {
                    if (item.Item2) continue;
                    Point pCenter = ToMap(new Point(item.Item1.X + item.Item1.Width * 0.5, item.Item1.Y + item.Item1.Height * 0.5));
                    dc.DrawLine(edgePen, mCenter, pCenter);
                }
            }

            foreach (var item in nodeRects)
            {
                Rect r = ToMapRect(item.Item1);
                Brush fill = item.Item2 ? mainBrush : mutedBrush;
                string st = item.Item3;
                if (st == "running" || st == "sending") fill = activeBrush;
                else if (st == "approval") fill = warnBrush;
                else if (st == "failed") fill = errBrush;
                else if (st == "completed" || st == "returning") fill = okBrush;
                Pen nodeOutline = item.Item2 ? MainNodeOutlinePen : null;
                dc.DrawRoundedRectangle(fill, nodeOutline, r, 2.5, 2.5);
            }

            if (!viewportWorld.IsEmpty)
            {
                Rect vp = ToMapRect(viewportWorld);
                Pen vpPen = ResolvePen("AccentBrush", Brushes.DodgerBlue, 1.3, ref cachedViewportPen, ref cachedViewportBrush);
                dc.DrawRectangle(null, vpPen, vp);
            }
        }

        private Point ToMap(Point world)
        {
            return new Point(mapPadX + (world.X - boundsWorld.X) * mapScale, mapPadY + (world.Y - boundsWorld.Y) * mapScale);
        }

        private Rect ToMapRect(Rect world)
        {
            Point tl = ToMap(world.TopLeft);
            return new Rect(tl.X, tl.Y, Math.Max(4, world.Width * mapScale), Math.Max(3, world.Height * mapScale));
        }
    }

    internal sealed class NodeCanvasWorkspace
    {
        private const double MinZoom = 0.28;
        private const double MaxZoom = 1.85;
        private const double DefaultMainWidth = 520;
        private const double DefaultMainHeight = 600;
        private const double DefaultPeerWidth = 420;
        private const double DefaultPeerHeight = 360;
        private const double CollapsedHeight = 132;
        private const double MinNodeWidth = 280;
        private const double MinNodeHeight = 220;

        private sealed class NodeEntry
        {
            public PaneView Pane;
            public Grid Frame;
            public Border ShadowBackdrop;
            public Border ShadowHost;
            public Thumb TopResize;
            public Thumb BottomResize;
            public MouseButtonEventHandler HeaderDownHandler;
            public MouseEventHandler HeaderMoveHandler;
            public MouseButtonEventHandler HeaderUpHandler;
            public MouseEventHandler HeaderLostCaptureHandler;
            public bool DragArmed;
            public bool Dragging;
            public Point DragStartScreen;
            public double DragStartX;
            public double DragStartY;
        }

        private readonly Grid root;
        private readonly DotGridBackground dotGrid;
        private readonly Border viewportSurface;
        private readonly Grid worldRoot;
        private readonly MatrixTransform worldTransform;
        private readonly NodeEdgeLayer edgeLayer;
        private readonly Canvas nodeLayer;
        private readonly Canvas overlayLayer;
        private readonly Border ghostBorder;
        private readonly Border hudBar;
        private readonly TextBlock zoomLabel;
        private readonly Button foldAllButton;
        private readonly Button gridToggleButton;
        private readonly Button minimapToggleButton;
        private readonly CanvasMinimap minimap;
        private readonly Grid focusOverlay;

        private readonly Dictionary<string, NodeEntry> nodes = new Dictionary<string, NodeEntry>(StringComparer.Ordinal);
        private readonly Action onChanged;
        private readonly Action<PaneView> onSelectPane;
        private readonly Action<PaneView> onEdgeBadgeClick;

        private Conversation currentConversation;
        private PaneView mainPaneView;
        private PaneView focusedPaneView;
        private IDictionary<string, EdgeTelemetryState> lastEdgeStates = new Dictionary<string, EdgeTelemetryState>(StringComparer.Ordinal);
        private double zoom = 1.0;
        private double offsetX = 48;
        private double offsetY = 36;
        private bool showGrid = true;
        private bool showMinimap = true;
        private bool panning;
        private bool spacePressed;
        private Point panStartScreen;
        private double panStartOffsetX;
        private double panStartOffsetY;
        private int zCounter = 10;
        private readonly DispatcherTimer crispTimer;
        private bool hasInitialFitted;

        public UIElement RootElement { get { return root; } }

        public NodeCanvasWorkspace(Window ownerWindow, Action onChanged, Action<PaneView> onSelectPane, Action<PaneView> onEdgeBadgeClick)
        {
            this.onChanged = onChanged;
            this.onSelectPane = onSelectPane;
            this.onEdgeBadgeClick = onEdgeBadgeClick;

            root = new Grid { ClipToBounds = true };
            root.SetResourceReference(Panel.BackgroundProperty, "StageBrush");

            dotGrid = new DotGridBackground();
            root.Children.Add(dotGrid);

            worldTransform = new MatrixTransform();
            worldRoot = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                RenderTransform = worldTransform,
                UseLayoutRounding = false,
                SnapsToDevicePixels = false
            };
            TextOptions.SetTextFormattingMode(worldRoot, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(worldRoot, TextRenderingMode.ClearType);

            edgeLayer = new NodeEdgeLayer(HandleEdgeBadgeClicked);
            nodeLayer = new Canvas { ClipToBounds = false };
            overlayLayer = new Canvas { ClipToBounds = false, IsHitTestVisible = false };

            ghostBorder = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(2),
                Visibility = Visibility.Collapsed,
                Opacity = 0.72
            };
            ghostBorder.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            ghostBorder.SetResourceReference(Border.BackgroundProperty, "AccentSubtleBrush");
            overlayLayer.Children.Add(ghostBorder);

            worldRoot.Children.Add(edgeLayer);
            worldRoot.Children.Add(nodeLayer);
            worldRoot.Children.Add(overlayLayer);

            viewportSurface = new Border
            {
                Background = Brushes.Transparent,
                ClipToBounds = true,
                Child = worldRoot
            };
            root.Children.Add(viewportSurface);

            // HUD Layer (Screen space)
            var hudLayer = new Grid { Margin = new Thickness(14) };

            var hudStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            hudStack.Children.Add(MakeHudButton(ownerWindow, UiIcons.Icon("minus", 12.5), "缩小画布 (Ctrl+滚轮)", () => ZoomAroundViewportCenter(zoom / 1.18)));

            zoomLabel = new TextBlock { Text = "100%", FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MinWidth = 42, TextAlignment = TextAlignment.Center };
            zoomLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var zoomResetBtn = MakeHudButton(ownerWindow, zoomLabel, "重置缩放到 100% (Ctrl+0)", ResetZoomOneToOne);
            hudStack.Children.Add(zoomResetBtn);

            hudStack.Children.Add(MakeHudButton(ownerWindow, UiIcons.Icon("plus", 12.5), "放大画布 (Ctrl+滚轮)", () => ZoomAroundViewportCenter(zoom * 1.18)));
            hudStack.Children.Add(MakeHudSeparator());
            hudStack.Children.Add(MakeHudButton(ownerWindow, UiIcons.Label("target", "主控", 12.5), "将视图平滑定位到主控卡片中心", CenterOnMainNode));
            hudStack.Children.Add(MakeHudButton(ownerWindow, UiIcons.Label("fit", "适应", 12.5), "自动缩放使全部节点完整可见 (双击空白画布)", () => FitToContent(true)));
            hudStack.Children.Add(MakeHudButton(ownerWindow, UiIcons.Label("layout", "排布", 12.5), "按主左副右重新整齐排布所有节点", AutoArrangeAndFit));

            foldAllButton = MakeHudButton(ownerWindow, UiIcons.Label("chevron-up", "折叠", 12.5), "一键全部折叠为摘要卡 / 全部展开完整对话", ToggleFoldAll);
            hudStack.Children.Add(foldAllButton);
            hudStack.Children.Add(MakeHudSeparator());

            gridToggleButton = MakeHudButton(ownerWindow, UiIcons.Label("grid", "网格", 12), "显示或隐藏画布点阵网格", ToggleGrid, "ToggleChipButton");
            hudStack.Children.Add(gridToggleButton);

            minimapToggleButton = MakeHudButton(ownerWindow, UiIcons.Label("map", "小地图", 12), "显示或隐藏右下角导航小地图", ToggleMinimap, "ToggleChipButton");
            minimapToggleButton.Margin = new Thickness(3, 0, 0, 0);
            hudStack.Children.Add(minimapToggleButton);
            SyncHudToggleStates();

            hudBar = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 4, 6, 4),
                Child = hudStack,
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.22, Color = Colors.Black }
            };
            hudBar.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
            hudBar.SetResourceReference(Border.BorderBrushProperty, "MenuLineBrush");
            hudLayer.Children.Add(hudBar);

            minimap = new CanvasMinimap(NavigateWorldCenter);
            minimap.HorizontalAlignment = HorizontalAlignment.Right;
            minimap.VerticalAlignment = VerticalAlignment.Bottom;
            minimap.Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.22, Color = Colors.Black };
            hudLayer.Children.Add(minimap);

            root.Children.Add(hudLayer);

            focusOverlay = new Grid { Visibility = Visibility.Collapsed };
            focusOverlay.SetResourceReference(Panel.BackgroundProperty, "StageBrush");
            root.Children.Add(focusOverlay);

            crispTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            crispTimer.Tick += (s, e) =>
            {
                crispTimer.Stop();
                if (Math.Abs(zoom - 1.0) < 0.005)
                {
                    offsetX = Math.Round(offsetX);
                    offsetY = Math.Round(offsetY);
                    ApplyWorldMatrix(false);
                    TextOptions.SetTextRenderingMode(worldRoot, TextRenderingMode.ClearType);
                }
                PersistViewport();
            };

            BindViewportGestures();
            root.SizeChanged += (s, e) =>
            {
                dotGrid.UpdateTransform(zoom, offsetX, offsetY, showGrid);
                RefreshMinimap();
                if (!hasInitialFitted && currentConversation != null && currentConversation.CanvasViewport == null && nodes.Count > 0 && root.ActualWidth > 100)
                {
                    hasInitialFitted = true;
                    FitToContent(false);
                }
            };
        }

        private static Button MakeHudButton(Window ownerWindow, object content, string tooltip, Action onClick, string styleKey = "QuietButton")
        {
            var btn = new Button
            {
                Content = content,
                ToolTip = tooltip,
                Padding = new Thickness(7, 4, 7, 4),
                MinHeight = 26,
                MinWidth = 26,
                FontSize = 11.5
            };
            var style = ownerWindow != null ? (ownerWindow.Content as FrameworkElement ?? ownerWindow).TryFindResource(styleKey) as Style : null;
            if (style != null) btn.Style = style;
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private void SyncHudToggleStates()
        {
            if (gridToggleButton != null) gridToggleButton.Tag = showGrid ? "active" : null;
            if (minimapToggleButton != null) minimapToggleButton.Tag = showMinimap ? "active" : null;
        }

        private void CenterOnMainNode()
        {
            if (mainPaneView == null || !nodes.ContainsKey(mainPaneView.PaneId)) return;
            Rect r = GetNodeRect(nodes[mainPaneView.PaneId]);
            NavigateWorldCenter(new Point(r.X + r.Width * 0.5, r.Y + r.Height * 0.5));
        }

        private static Border MakeHudSeparator()
        {
            var sep = new Border { Width = 1, Height = 16, Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            sep.SetResourceReference(Border.BackgroundProperty, "LineBrush");
            return sep;
        }

        public void HandleKeyDown(KeyEventArgs args)
        {
            if (args.Key == Key.Space && !(Keyboard.FocusedElement is TextBoxBase))
            {
                spacePressed = true;
                viewportSurface.Cursor = Cursors.Hand;
            }
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                if (args.Key == Key.D0 || args.Key == Key.NumPad0) { ResetZoomOneToOne(); args.Handled = true; }
                else if (args.Key == Key.D1 || args.Key == Key.NumPad1) { FitToContent(true); args.Handled = true; }
            }
        }

        public void HandleKeyUp(KeyEventArgs args)
        {
            if (args.Key == Key.Space)
            {
                spacePressed = false;
                if (!panning) viewportSurface.Cursor = Cursors.Arrow;
            }
        }

        private void BindViewportGestures()
        {
            viewportSurface.PreviewMouseWheel += (s, e) =>
            {
                if (focusedPaneView != null || e.Delta == 0 || nodes.Values.Any(n => n.Dragging)) return;
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                bool overBlank = e.OriginalSource == viewportSurface || e.OriginalSource == worldRoot || e.OriginalSource == nodeLayer || e.OriginalSource == edgeLayer;
                if (ctrl || overBlank || zoom < 0.62)
                {
                    double factor = e.Delta > 0 ? 1.08 : (1.0 / 1.08);
                    Point mouseScreen = e.GetPosition(viewportSurface);
                    ZoomAtPoint(zoom * factor, mouseScreen);
                    e.Handled = true;
                }
            };

            viewportSurface.MouseDown += (s, e) =>
            {
                if (focusedPaneView != null) return;
                bool middle = e.ChangedButton == MouseButton.Middle;
                bool leftOnBlank = e.ChangedButton == MouseButton.Left &&
                    (e.OriginalSource == viewportSurface || e.OriginalSource == worldRoot || e.OriginalSource == nodeLayer || e.OriginalSource == edgeLayer);
                if (leftOnBlank && e.ClickCount == 2)
                {
                    FitToContent(true);
                    e.Handled = true;
                    return;
                }
                if (middle || leftOnBlank || (e.ChangedButton == MouseButton.Left && spacePressed))
                {
                    panning = true;
                    panStartScreen = e.GetPosition(viewportSurface);
                    panStartOffsetX = offsetX;
                    panStartOffsetY = offsetY;
                    viewportSurface.CaptureMouse();
                    viewportSurface.Cursor = Cursors.SizeAll;
                    TextOptions.SetTextRenderingMode(worldRoot, TextRenderingMode.Grayscale);
                    e.Handled = true;
                }
            };

            viewportSurface.MouseMove += (s, e) =>
            {
                if (!panning) return;
                Point curr = e.GetPosition(viewportSurface);
                offsetX = panStartOffsetX + (curr.X - panStartScreen.X);
                offsetY = panStartOffsetY + (curr.Y - panStartScreen.Y);
                ApplyWorldMatrix(true);
            };

            viewportSurface.MouseUp += (s, e) =>
            {
                if (!panning) return;
                panning = false;
                viewportSurface.ReleaseMouseCapture();
                viewportSurface.Cursor = spacePressed ? Cursors.Hand : Cursors.Arrow;
                ScheduleCrispSettle();
                e.Handled = true;
            };

            viewportSurface.LostMouseCapture += (s, e) =>
            {
                if (!panning) return;
                panning = false;
                viewportSurface.Cursor = spacePressed ? Cursors.Hand : Cursors.Arrow;
                TextOptions.SetTextRenderingMode(worldRoot, TextRenderingMode.ClearType);
                ScheduleCrispSettle();
            };
        }

        public void Render(Grid host, Conversation conversation, IList<PaneView> panes, PaneView main, PaneView focused, IDictionary<string, EdgeTelemetryState> edgeStates)
        {
            bool conversationChanged = currentConversation != conversation;
            currentConversation = conversation;
            mainPaneView = main;
            focusedPaneView = focused;
            lastEdgeStates = edgeStates ?? new Dictionary<string, EdgeTelemetryState>(StringComparer.Ordinal);

            if (conversationChanged)
            {
                hasInitialFitted = false;
                if (conversation != null && conversation.CanvasViewport != null && IsFinite(conversation.CanvasViewport.Zoom) && conversation.CanvasViewport.Zoom > 0.05)
                {
                    zoom = ClampZoom(conversation.CanvasViewport.Zoom);
                    offsetX = IsFinite(conversation.CanvasViewport.OffsetX) ? conversation.CanvasViewport.OffsetX : 48;
                    offsetY = IsFinite(conversation.CanvasViewport.OffsetY) ? conversation.CanvasViewport.OffsetY : 36;
                    showGrid = !conversation.CanvasViewport.HideGrid;
                    showMinimap = conversation.CanvasViewport.ShowMinimap;
                    hasInitialFitted = true;
                }
                else
                {
                    zoom = 1.0;
                    offsetX = 48;
                    offsetY = 36;
                    showGrid = true;
                    showMinimap = true;
                }
                minimap.Visibility = showMinimap ? Visibility.Visible : Visibility.Collapsed;
                SyncHudToggleStates();
            }

            if (root.Parent != host)
            {
                var oldParent = root.Parent as Panel;
                if (oldParent != null) oldParent.Children.Remove(root);
                host.Children.Clear();
                host.RowDefinitions.Clear();
                host.ColumnDefinitions.Clear();
                host.Children.Add(root);
            }

            // Detach focus overlay first
            focusOverlay.Children.Clear();
            focusOverlay.Visibility = Visibility.Collapsed;

            // Remove stale nodes
            var activeIds = new HashSet<string>(panes.Select(p => p.PaneId), StringComparer.Ordinal);
            var stale = nodes.Keys.Where(id => !activeIds.Contains(id)).ToList();
            foreach (string id in stale)
            {
                DetachNodeEntry(nodes[id]);
                nodes.Remove(id);
            }

            // Ensure all panes have node states & entries
            bool anyAutoPlaced = EnsureNodePositions(panes, main);
            foreach (PaneView pane in panes)
            {
                NodeEntry entry;
                if (!nodes.TryGetValue(pane.PaneId, out entry))
                {
                    entry = CreateNodeEntry(pane);
                    nodes[pane.PaneId] = entry;
                    nodeLayer.Children.Add(entry.Frame);
                }
                else if (entry.Pane != pane)
                {
                    DetachNodeEntry(entry);
                    entry = CreateNodeEntry(pane);
                    nodes[pane.PaneId] = entry;
                    nodeLayer.Children.Add(entry.Frame);
                }

                bool isFocusedHere = focused != null && focused == pane;
                if (isFocusedHere)
                {
                    entry.ShadowHost.Child = null;
                    entry.Frame.Visibility = Visibility.Collapsed;
                    SplitWorkspace.ResetPaneLayoutProperties(pane);
                    pane.SetSinglePaneMode(true);
                    pane.SetCanvasInteraction(false, false, false);
                    if (pane.IsCollapsed) pane.SetCollapsedView(false);
                    focusOverlay.Children.Add(pane.Container);
                    focusOverlay.Visibility = Visibility.Visible;
                }
                else
                {
                    entry.Frame.Visibility = Visibility.Visible;
                    AttachPaneToNodeFrame(entry);
                    ApplyNodeGeometryFromData(entry);
                }
            }

            UpdateFoldAllButtonLabel();
            UpdateEdges(lastEdgeStates);
            ApplyWorldMatrix(false);

            if ((anyAutoPlaced || !hasInitialFitted) && currentConversation != null && currentConversation.CanvasViewport == null && root.ActualWidth > 100 && focused == null)
            {
                hasInitialFitted = true;
                FitToContent(false);
            }
        }

        public void CancelActiveInteractions()
        {
            crispTimer.Stop();
            spacePressed = false;
            if (panning)
            {
                panning = false;
                if (viewportSurface.IsMouseCaptured) viewportSurface.ReleaseMouseCapture();
                viewportSurface.Cursor = Cursors.Arrow;
            }
            TextOptions.SetTextRenderingMode(worldRoot, TextRenderingMode.ClearType);
            ghostBorder.Visibility = Visibility.Collapsed;
            foreach (NodeEntry entry in nodes.Values)
            {
                entry.DragArmed = false;
                if (entry.Dragging)
                {
                    entry.Dragging = false;
                    SetCardElevation(entry.ShadowBackdrop, false);
                }
                if (entry.Pane.Header.IsMouseCaptured) entry.Pane.Header.ReleaseMouseCapture();
            }
        }

        public void Reset()
        {
            CancelActiveInteractions();
            DetachAllPanes();
            currentConversation = null;
            mainPaneView = null;
            focusedPaneView = null;
            lastEdgeStates = new Dictionary<string, EdgeTelemetryState>(StringComparer.Ordinal);
            hasInitialFitted = false;
        }

        public void DetachAllPanes()
        {
            focusOverlay.Children.Clear();
            focusOverlay.Visibility = Visibility.Collapsed;
            foreach (NodeEntry entry in nodes.Values) DetachNodeEntry(entry);
            nodes.Clear();
            nodeLayer.Children.Clear();
            edgeLayer.ClearAll();
        }

        public void UpdateEdges(IDictionary<string, EdgeTelemetryState> edgeStates)
        {
            lastEdgeStates = edgeStates ?? new Dictionary<string, EdgeTelemetryState>(StringComparer.Ordinal);
            if (mainPaneView == null || !nodes.ContainsKey(mainPaneView.PaneId))
            {
                edgeLayer.ClearAll();
                RefreshMinimap();
                return;
            }
            Rect mainRect = GetNodeRect(nodes[mainPaneView.PaneId]);
            var peerRects = new Dictionary<string, Rect>(StringComparer.Ordinal);
            foreach (var pair in nodes)
            {
                if (pair.Key == mainPaneView.PaneId) continue;
                peerRects[pair.Key] = GetNodeRect(pair.Value);
            }
            edgeLayer.SyncEdges(mainRect, peerRects, lastEdgeStates);
            RefreshMinimap();
        }

        public void PlayEdgeFlight(string peerPaneId, bool reverse = false)
        {
            if (edgeLayer != null && !string.IsNullOrEmpty(peerPaneId))
                edgeLayer.PlayMessageFlight(peerPaneId, reverse);
        }

        public void FocusPeerNodeAndFly(PaneView peer)
        {
            if (peer == null) return;
            NodeEntry entry;
            if (!nodes.TryGetValue(peer.PaneId, out entry)) return;
            if (peer.IsCollapsed) ToggleNodeFold(entry);
            BringToFront(entry);
            Rect r = GetNodeRect(entry);
            Rect vpWorld = new Rect(-offsetX / zoom, -offsetY / zoom, viewportSurface.ActualWidth / zoom, viewportSurface.ActualHeight / zoom);
            Point center = new Point(r.X + r.Width * 0.5, r.Y + r.Height * 0.5);
            if (!vpWorld.Contains(center))
                NavigateWorldCenter(center);
            edgeLayer.PlayMessageFlight(peer.PaneId, false);
        }

        private bool EnsureNodePositions(IList<PaneView> panes, PaneView main)
        {
            bool placedAny = false;
            PaneView anchor = main ?? panes.FirstOrDefault();
            if (anchor != null && anchor.Data.CanvasNode == null)
            {
                anchor.Data.CanvasNode = new CanvasNodeState
                {
                    X = 60,
                    Y = 80,
                    Width = DefaultMainWidth,
                    Height = DefaultMainHeight,
                    ZIndex = ++zCounter
                };
                placedAny = true;
            }

            double mainRight = anchor != null && anchor.Data.CanvasNode != null
                ? anchor.Data.CanvasNode.X + (anchor.Data.CanvasNode.Width > 0 ? anchor.Data.CanvasNode.Width : DefaultMainWidth)
                : 580;
            double mainTop = anchor != null && anchor.Data.CanvasNode != null ? anchor.Data.CanvasNode.Y : 80;

            int peerIndex = 0;
            foreach (PaneView pane in panes)
            {
                if (pane == anchor) continue;
                if (pane.Data.CanvasNode == null)
                {
                    int col = peerIndex / 2;
                    int row = peerIndex % 2;
                    double targetX = mainRight + 140 + col * (DefaultPeerWidth + 70);
                    double targetY = mainTop + row * (DefaultPeerHeight + 48);
                    // Avoid exact overlap with any existing node
                    while (HasNearbyNode(panes, pane, targetX, targetY))
                    {
                        targetY += 48;
                        targetX += 32;
                    }
                    pane.Data.CanvasNode = new CanvasNodeState
                    {
                        X = targetX,
                        Y = targetY,
                        Width = DefaultPeerWidth,
                        Height = DefaultPeerHeight,
                        ZIndex = ++zCounter
                    };
                    placedAny = true;
                }
                if (pane.Data.CanvasNode.ZIndex > zCounter) zCounter = pane.Data.CanvasNode.ZIndex;
                peerIndex++;
            }
            return placedAny;
        }

        private static bool HasNearbyNode(IList<PaneView> panes, PaneView self, double x, double y)
        {
            foreach (PaneView other in panes)
            {
                if (other == self || other.Data.CanvasNode == null) continue;
                if (Math.Abs(other.Data.CanvasNode.X - x) < 40 && Math.Abs(other.Data.CanvasNode.Y - y) < 40) return true;
            }
            return false;
        }

        private NodeEntry CreateNodeEntry(PaneView pane)
        {
            var shadowBackdrop = new Border
            {
                CornerRadius = new CornerRadius(12),
                IsHitTestVisible = false,
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.22, Color = Colors.Black }
            };
            shadowBackdrop.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            var shadowHost = new Border
            {
                CornerRadius = new CornerRadius(12)
            };
            var frame = new Grid();
            frame.Children.Add(shadowBackdrop);
            frame.Children.Add(shadowHost);

            // 4 edges outset outside card boundary so right-edge resize never overlaps the inner scrollbar
            var leftResize = MakeResizeThumb(Cursors.SizeWE, HorizontalAlignment.Left, VerticalAlignment.Stretch, 8, double.NaN, new Thickness(-6, 14, 0, 14));
            var rightResize = MakeResizeThumb(Cursors.SizeWE, HorizontalAlignment.Right, VerticalAlignment.Stretch, 8, double.NaN, new Thickness(0, 14, -6, 14));
            var topResize = MakeResizeThumb(Cursors.SizeNS, HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, 8, new Thickness(14, -6, 14, 0));
            var bottomResize = MakeResizeThumb(Cursors.SizeNS, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 8, new Thickness(14, 0, 14, -6));

            // All 4 corner handles (outset to match edge resize handles and keep header/scrollbar corners clear)
            var topLeftResize = MakeResizeThumb(Cursors.SizeNWSE, HorizontalAlignment.Left, VerticalAlignment.Top, 14, 14, new Thickness(-5, -5, 0, 0));
            var topRightResize = MakeResizeThumb(Cursors.SizeNESW, HorizontalAlignment.Right, VerticalAlignment.Top, 14, 14, new Thickness(0, -5, -5, 0));
            var bottomLeftResize = MakeResizeThumb(Cursors.SizeNESW, HorizontalAlignment.Left, VerticalAlignment.Bottom, 14, 14, new Thickness(-5, 0, 0, -5));
            var bottomRightResize = MakeResizeThumb(Cursors.SizeNWSE, HorizontalAlignment.Right, VerticalAlignment.Bottom, 16, 16, new Thickness(0, 0, -5, -5));

            var brGrip = MakeCornerGrip("M 11,4 L 4,11 M 11,8 L 8,11", HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 3, 3), 0.45);
            var blGrip = MakeCornerGrip("M 3,4 L 10,11 M 3,8 L 6,11", HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(3, 0, 0, 3), 0.18);
            var tlGrip = MakeCornerGrip("M 3,10 L 10,3 M 3,6 L 6,3", HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(3, 3, 0, 0), 0.18);
            var trGrip = MakeCornerGrip("M 11,10 L 4,3 M 11,6 L 8,3", HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 3, 3, 0), 0.18);

            BindGripHover(bottomRightResize, brGrip, 0.45);
            BindGripHover(bottomLeftResize, blGrip, 0.18);
            BindGripHover(topLeftResize, tlGrip, 0.18);
            BindGripHover(topRightResize, trGrip, 0.18);

            frame.Children.Add(brGrip);
            frame.Children.Add(blGrip);
            frame.Children.Add(tlGrip);
            frame.Children.Add(trGrip);
            frame.Children.Add(leftResize);
            frame.Children.Add(rightResize);
            frame.Children.Add(topResize);
            frame.Children.Add(bottomResize);
            frame.Children.Add(topLeftResize);
            frame.Children.Add(topRightResize);
            frame.Children.Add(bottomLeftResize);
            frame.Children.Add(bottomRightResize);

            var entry = new NodeEntry
            {
                Pane = pane,
                Frame = frame,
                ShadowBackdrop = shadowBackdrop,
                ShadowHost = shadowHost,
                TopResize = topResize,
                BottomResize = bottomResize
            };

            AttachPaneToNodeFrame(entry);

            frame.PreviewMouseDown += (s, e) =>
            {
                BringToFront(entry);
                if (onSelectPane != null) onSelectPane(pane);
            };

            pane.OnFoldToggled = toggled => ToggleNodeFold(entry);

            // Drag entire card from anywhere on the top header row (excluding header buttons)
            pane.Header.Cursor = Cursors.SizeAll;
            entry.HeaderDownHandler = (s, e) =>
            {
                if (e.ClickCount >= 2 || e.ChangedButton != MouseButton.Left) return;
                if (focusedPaneView != null) return;
                if (IsInsideInteractiveControl(e.OriginalSource as DependencyObject)) return;
                entry.DragArmed = true;
                entry.Dragging = false;
                entry.DragStartScreen = e.GetPosition(viewportSurface);
                entry.DragStartX = pane.Data.CanvasNode.X;
                entry.DragStartY = pane.Data.CanvasNode.Y;
                BringToFront(entry);
                pane.Header.CaptureMouse();
            };
            entry.HeaderMoveHandler = (s, e) =>
            {
                if (!entry.DragArmed) return;
                Point curr = e.GetPosition(viewportSurface);
                double dxScreen = curr.X - entry.DragStartScreen.X;
                double dyScreen = curr.Y - entry.DragStartScreen.Y;
                if (!entry.Dragging && Math.Abs(dxScreen) < 4 && Math.Abs(dyScreen) < 4) return;
                if (!entry.Dragging)
                {
                    entry.Dragging = true;
                    SetCardElevation(entry.ShadowBackdrop, true);
                }
                pane.Data.CanvasNode.X = entry.DragStartX + dxScreen / zoom;
                pane.Data.CanvasNode.Y = entry.DragStartY + dyScreen / zoom;
                Canvas.SetLeft(entry.Frame, pane.Data.CanvasNode.X);
                Canvas.SetTop(entry.Frame, pane.Data.CanvasNode.Y);
                UpdateEdges(lastEdgeStates);
            };
            entry.HeaderUpHandler = (s, e) =>
            {
                if (!entry.DragArmed) return;
                entry.DragArmed = false;
                pane.Header.ReleaseMouseCapture();
                if (entry.Dragging)
                {
                    entry.Dragging = false;
                    SetCardElevation(entry.ShadowBackdrop, false);
                    bool snapToGrid = (Keyboard.Modifiers & ModifierKeys.Alt) == 0;
                    if (snapToGrid)
                    {
                        const double snap = 16.0;
                        pane.Data.CanvasNode.X = Math.Round(pane.Data.CanvasNode.X / snap) * snap;
                        pane.Data.CanvasNode.Y = Math.Round(pane.Data.CanvasNode.Y / snap) * snap;
                    }
                    else if (Math.Abs(zoom - 1.0) < 0.005)
                    {
                        pane.Data.CanvasNode.X = Math.Round(pane.Data.CanvasNode.X);
                        pane.Data.CanvasNode.Y = Math.Round(pane.Data.CanvasNode.Y);
                    }
                    Canvas.SetLeft(entry.Frame, pane.Data.CanvasNode.X);
                    Canvas.SetTop(entry.Frame, pane.Data.CanvasNode.Y);
                    UpdateEdges(lastEdgeStates);
                    if (onChanged != null) onChanged();
                }
            };
            entry.HeaderLostCaptureHandler = (s, e) =>
            {
                if (!entry.DragArmed && !entry.Dragging) return;
                entry.DragArmed = false;
                if (entry.Dragging)
                {
                    entry.Dragging = false;
                    SetCardElevation(entry.ShadowBackdrop, false);
                    UpdateEdges(lastEdgeStates);
                }
            };
            pane.Header.MouseLeftButtonDown += entry.HeaderDownHandler;
            pane.Header.MouseMove += entry.HeaderMoveHandler;
            pane.Header.MouseLeftButtonUp += entry.HeaderUpHandler;
            pane.Header.LostMouseCapture += entry.HeaderLostCaptureHandler;

            WireGhostResize(entry, leftResize, -1, 0);
            WireGhostResize(entry, rightResize, 1, 0);
            WireGhostResize(entry, topResize, 0, -1);
            WireGhostResize(entry, bottomResize, 0, 1);
            WireGhostResize(entry, topLeftResize, -1, -1);
            WireGhostResize(entry, topRightResize, 1, -1);
            WireGhostResize(entry, bottomLeftResize, -1, 1);
            WireGhostResize(entry, bottomRightResize, 1, 1);

            return entry;
        }

        private static bool IsInsideInteractiveControl(DependencyObject source)
        {
            DependencyObject current = source;
            while (current != null)
            {
                if (current is ButtonBase || current is Thumb) return true;
                if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
                    current = VisualTreeHelper.GetParent(current);
                else
                    current = LogicalTreeHelper.GetParent(current);
            }
            return false;
        }

        private static System.Windows.Shapes.Path MakeCornerGrip(string data, HorizontalAlignment ha, VerticalAlignment va, Thickness margin, double baseOpacity)
        {
            var grip = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Width = 14,
                Height = 14,
                HorizontalAlignment = ha,
                VerticalAlignment = va,
                Margin = margin,
                Opacity = baseOpacity,
                IsHitTestVisible = false
            };
            grip.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "MutedBrush");
            return grip;
        }

        private static void BindGripHover(Thumb thumb, System.Windows.Shapes.Path grip, double baseOpacity)
        {
            thumb.MouseEnter += (s, e) => grip.Opacity = 0.95;
            thumb.MouseLeave += (s, e) => grip.Opacity = baseOpacity;
        }

        private void AttachPaneToNodeFrame(NodeEntry entry)
        {
            PaneView pane = entry.Pane;
            if (entry.ShadowHost.Child != pane.Container)
            {
                SplitWorkspace.DetachAll(new[] { pane });
                SplitWorkspace.ResetPaneLayoutProperties(pane);
                pane.SetSinglePaneMode(false);
                entry.ShadowHost.Child = pane.Container;
            }
            bool collapsed = string.Equals(pane.Data.CanvasNode.ViewMode, "collapsed", StringComparison.OrdinalIgnoreCase);
            pane.SetCanvasInteraction(true, true, zoom >= 0.62 && !collapsed);
            if (pane.IsCollapsed != collapsed) pane.SetCollapsedView(collapsed);
        }

        private void DetachNodeEntry(NodeEntry entry)
        {
            if (entry == null) return;
            entry.DragArmed = false;
            if (entry.Dragging)
            {
                entry.Dragging = false;
                SetCardElevation(entry.ShadowBackdrop, false);
            }
            entry.Pane.Header.MouseLeftButtonDown -= entry.HeaderDownHandler;
            entry.Pane.Header.MouseMove -= entry.HeaderMoveHandler;
            entry.Pane.Header.MouseLeftButtonUp -= entry.HeaderUpHandler;
            entry.Pane.Header.LostMouseCapture -= entry.HeaderLostCaptureHandler;
            entry.Pane.Header.Cursor = Cursors.Arrow;
            entry.Pane.OnFoldToggled = null;
            if (entry.ShadowHost.Child == entry.Pane.Container) entry.ShadowHost.Child = null;
            nodeLayer.Children.Remove(entry.Frame);
        }

        private static Thumb MakeResizeThumb(Cursor cursor, HorizontalAlignment ha, VerticalAlignment va, double w, double h, Thickness margin)
        {
            var thumb = new Thumb
            {
                Cursor = cursor,
                HorizontalAlignment = ha,
                VerticalAlignment = va,
                Margin = margin,
                Opacity = 0,
                Background = Brushes.Transparent
            };
            if (!double.IsNaN(w)) thumb.Width = w;
            if (!double.IsNaN(h)) thumb.Height = h;
            return thumb;
        }

        private void WireGhostResize(NodeEntry entry, Thumb thumb, int hDir, int vDir)
        {
            Point startScreen = new Point();
            double startX = 0;
            double startY = 0;
            double startW = 0;
            double startH = 0;
            double ghostX = 0;
            double ghostY = 0;
            double ghostW = 0;
            double ghostH = 0;
            thumb.DragStarted += (s, e) =>
            {
                if (entry.Pane.IsCollapsed && vDir != 0 && hDir == 0) return;
                Rect current = GetNodeRect(entry);
                startScreen = Mouse.GetPosition(viewportSurface);
                startX = current.X;
                startY = current.Y;
                startW = current.Width;
                startH = current.Height;
                ghostX = startX;
                ghostY = startY;
                ghostW = startW;
                ghostH = startH;
                Canvas.SetLeft(ghostBorder, ghostX);
                Canvas.SetTop(ghostBorder, ghostY);
                ghostBorder.Width = ghostW;
                ghostBorder.Height = ghostH;
                ghostBorder.Visibility = Visibility.Visible;
                BringToFront(entry);
            };
            thumb.DragDelta += (s, e) =>
            {
                if (ghostBorder.Visibility != Visibility.Visible) return;
                Point currScreen = Mouse.GetPosition(viewportSurface);
                double safeZoom = zoom > 0.05 ? zoom : 1.0;
                double dx = (currScreen.X - startScreen.X) / safeZoom;
                double dy = (currScreen.Y - startScreen.Y) / safeZoom;

                if (hDir > 0)
                {
                    ghostW = Math.Max(MinNodeWidth, Math.Min(1400, startW + dx));
                    ghostX = startX;
                }
                else if (hDir < 0)
                {
                    double clampedW = Math.Max(MinNodeWidth, Math.Min(1400, startW - dx));
                    ghostW = clampedW;
                    ghostX = (startX + startW) - clampedW;
                }

                if (!entry.Pane.IsCollapsed)
                {
                    if (vDir > 0)
                    {
                        ghostH = Math.Max(MinNodeHeight, Math.Min(1200, startH + dy));
                        ghostY = startY;
                    }
                    else if (vDir < 0)
                    {
                        double clampedH = Math.Max(MinNodeHeight, Math.Min(1200, startH - dy));
                        ghostH = clampedH;
                        ghostY = (startY + startH) - clampedH;
                    }
                }

                Canvas.SetLeft(ghostBorder, ghostX);
                Canvas.SetTop(ghostBorder, ghostY);
                ghostBorder.Width = ghostW;
                ghostBorder.Height = ghostH;
            };
            thumb.DragCompleted += (s, e) =>
            {
                if (ghostBorder.Visibility != Visibility.Visible) return;
                ghostBorder.Visibility = Visibility.Collapsed;
                if (e.Canceled) return;
                entry.Pane.Data.CanvasNode.X = Math.Round(ghostX);
                entry.Pane.Data.CanvasNode.Y = Math.Round(ghostY);
                entry.Pane.Data.CanvasNode.Width = Math.Round(ghostW);
                if (!entry.Pane.IsCollapsed) entry.Pane.Data.CanvasNode.Height = Math.Round(ghostH);
                ApplyNodeGeometryFromData(entry);
                UpdateEdges(lastEdgeStates);
                if (onChanged != null) onChanged();
            };
        }

        private void ApplyNodeGeometryFromData(NodeEntry entry)
        {
            CanvasNodeState node = entry.Pane.Data.CanvasNode;
            double x = IsFinite(node.X) ? node.X : 60;
            double y = IsFinite(node.Y) ? node.Y : 80;
            if (!IsFinite(node.X)) node.X = x;
            if (!IsFinite(node.Y)) node.Y = y;
            double w = IsFinite(node.Width) && node.Width > 0 ? node.Width : (entry.Pane.Data.IsMain ? DefaultMainWidth : DefaultPeerWidth);
            double h = entry.Pane.IsCollapsed
                ? CollapsedHeight
                : (IsFinite(node.Height) && node.Height > 0 ? node.Height : (entry.Pane.Data.IsMain ? DefaultMainHeight : DefaultPeerHeight));
            entry.Frame.Width = w;
            entry.Frame.Height = h;
            Canvas.SetLeft(entry.Frame, x);
            Canvas.SetTop(entry.Frame, y);
            Panel.SetZIndex(entry.Frame, node.ZIndex > 0 ? node.ZIndex : 1);
            Visibility vResize = entry.Pane.IsCollapsed ? Visibility.Collapsed : Visibility.Visible;
            entry.TopResize.Visibility = vResize;
            entry.BottomResize.Visibility = vResize;
        }

        private Rect GetNodeRect(NodeEntry entry)
        {
            CanvasNodeState node = entry.Pane.Data.CanvasNode;
            double x = IsFinite(node.X) ? node.X : 0;
            double y = IsFinite(node.Y) ? node.Y : 0;
            double w = IsFinite(entry.Frame.Width) ? entry.Frame.Width : (IsFinite(node.Width) && node.Width > 0 ? node.Width : DefaultPeerWidth);
            double h = IsFinite(entry.Frame.Height) ? entry.Frame.Height : (entry.Pane.IsCollapsed ? CollapsedHeight : (IsFinite(node.Height) && node.Height > 0 ? node.Height : DefaultPeerHeight));
            return new Rect(x, y, w, h);
        }

        private void BringToFront(NodeEntry entry)
        {
            entry.Pane.Data.CanvasNode.ZIndex = ++zCounter;
            Panel.SetZIndex(entry.Frame, zCounter);
        }

        private void ToggleNodeFold(NodeEntry entry)
        {
            bool nextCollapsed = !entry.Pane.IsCollapsed;
            entry.Pane.Data.CanvasNode.ViewMode = nextCollapsed ? "collapsed" : "expanded";
            entry.Pane.SetCollapsedView(nextCollapsed);
            entry.Pane.SetCanvasInteraction(true, true, zoom >= 0.62 && !nextCollapsed);
            ApplyNodeGeometryFromData(entry);
            UpdateFoldAllButtonLabel();
            UpdateEdges(lastEdgeStates);
            if (onChanged != null) onChanged();
        }

        private void ToggleFoldAll()
        {
            if (nodes.Count == 0) return;
            bool shouldCollapse = nodes.Values.Any(n => !n.Pane.IsCollapsed);
            foreach (NodeEntry entry in nodes.Values)
            {
                entry.Pane.Data.CanvasNode.ViewMode = shouldCollapse ? "collapsed" : "expanded";
                entry.Pane.SetCollapsedView(shouldCollapse);
                entry.Pane.SetCanvasInteraction(true, true, zoom >= 0.62 && !shouldCollapse);
                ApplyNodeGeometryFromData(entry);
            }
            UpdateFoldAllButtonLabel();
            UpdateEdges(lastEdgeStates);
            if (onChanged != null) onChanged();
        }

        private void UpdateFoldAllButtonLabel()
        {
            bool anyExpanded = nodes.Values.Any(n => !n.Pane.IsCollapsed);
            foldAllButton.Content = UiIcons.Label(anyExpanded ? "chevron-up" : "chevron-down", anyExpanded ? "全部折叠" : "全部展开", 12.5);
        }

        private static void SetCardElevation(Border shadowBackdrop, bool lifted)
        {
            if (shadowBackdrop == null) return;
            var fx = shadowBackdrop.Effect as DropShadowEffect;
            if (fx == null) return;
            fx.BlurRadius = lifted ? 28 : 18;
            fx.ShadowDepth = lifted ? 8 : 4;
            fx.Opacity = lifted ? 0.34 : 0.22;
        }

        private void ToggleGrid()
        {
            showGrid = !showGrid;
            dotGrid.UpdateTransform(zoom, offsetX, offsetY, showGrid);
            SyncHudToggleStates();
            PersistViewport();
        }

        private void ToggleMinimap()
        {
            showMinimap = !showMinimap;
            minimap.Visibility = showMinimap ? Visibility.Visible : Visibility.Collapsed;
            SyncHudToggleStates();
            if (showMinimap) RefreshMinimap();
            PersistViewport();
        }

        public void AutoArrangeAndFit()
        {
            if (nodes.Count == 0) return;
            NodeEntry mainEntry = mainPaneView != null && nodes.ContainsKey(mainPaneView.PaneId)
                ? nodes[mainPaneView.PaneId]
                : nodes.Values.First();
            var peers = nodes.Values.Where(n => n != mainEntry).ToList();

            double mainW = mainEntry.Pane.Data.CanvasNode.Width > 0 ? mainEntry.Pane.Data.CanvasNode.Width : DefaultMainWidth;
            double mainH = mainEntry.Pane.IsCollapsed ? CollapsedHeight : (mainEntry.Pane.Data.CanvasNode.Height > 0 ? mainEntry.Pane.Data.CanvasNode.Height : DefaultMainHeight);

            double totalPeerH = 0;
            double gapY = 38;
            int rowsPerCol = peers.Count <= 3 ? peers.Count : (int)Math.Ceiling(peers.Count / 2.0);
            for (int r = 0; r < rowsPerCol && r < peers.Count; r++)
            {
                double h = peers[r].Pane.IsCollapsed ? CollapsedHeight : (peers[r].Pane.Data.CanvasNode.Height > 0 ? peers[r].Pane.Data.CanvasNode.Height : DefaultPeerHeight);
                totalPeerH += h + (r > 0 ? gapY : 0);
            }

            mainEntry.Pane.Data.CanvasNode.X = 60;
            mainEntry.Pane.Data.CanvasNode.Y = Math.Max(60, 60 + (totalPeerH - mainH) * 0.5);
            ApplyNodeGeometryFromData(mainEntry);

            double startX = 60 + mainW + 145;
            double colX = startX;
            double colY = 60;
            double maxColW = DefaultPeerWidth;
            for (int i = 0; i < peers.Count; i++)
            {
                if (i > 0 && i % Math.Max(1, rowsPerCol) == 0)
                {
                    colX += maxColW + 80;
                    colY = 60;
                    maxColW = DefaultPeerWidth;
                }
                NodeEntry peer = peers[i];
                double pw = peer.Pane.Data.CanvasNode.Width > 0 ? peer.Pane.Data.CanvasNode.Width : DefaultPeerWidth;
                double ph = peer.Pane.IsCollapsed ? CollapsedHeight : (peer.Pane.Data.CanvasNode.Height > 0 ? peer.Pane.Data.CanvasNode.Height : DefaultPeerHeight);
                peer.Pane.Data.CanvasNode.X = colX;
                peer.Pane.Data.CanvasNode.Y = colY;
                ApplyNodeGeometryFromData(peer);
                colY += ph + gapY;
                if (pw > maxColW) maxColW = pw;
            }
            UpdateEdges(lastEdgeStates);
            FitToContent(true);
            if (onChanged != null) onChanged();
        }

        public void FitToContent(bool persist)
        {
            if (nodes.Count == 0 || viewportSurface.ActualWidth <= 40 || viewportSurface.ActualHeight <= 40) return;
            Rect bounds = Rect.Empty;
            foreach (NodeEntry entry in nodes.Values)
            {
                Rect r = GetNodeRect(entry);
                bounds = bounds.IsEmpty ? r : Rect.Union(bounds, r);
            }
            if (bounds.IsEmpty) return;

            double padX = 64;
            double padY = 64;
            double availW = Math.Max(100, viewportSurface.ActualWidth - padX * 2);
            double availH = Math.Max(100, viewportSurface.ActualHeight - padY * 2 - 42);
            double targetZoom = ClampZoom(Math.Min(1.0, Math.Min(availW / bounds.Width, availH / bounds.Height)));
            zoom = targetZoom;
            offsetX = (viewportSurface.ActualWidth - bounds.Width * zoom) * 0.5 - bounds.X * zoom;
            offsetY = (viewportSurface.ActualHeight - 30 - bounds.Height * zoom) * 0.5 - bounds.Y * zoom;
            ApplyWorldMatrix(false);
            if (persist) ScheduleCrispSettle();
        }

        private void ResetZoomOneToOne()
        {
            ZoomAroundViewportCenter(1.0);
        }

        private void ZoomAroundViewportCenter(double newZoom)
        {
            Point center = new Point(viewportSurface.ActualWidth * 0.5, viewportSurface.ActualHeight * 0.5);
            ZoomAtPoint(newZoom, center);
        }

        private void ZoomAtPoint(double targetZoom, Point anchorScreen)
        {
            double clamped = ClampZoom(targetZoom);
            if (Math.Abs(clamped - zoom) < 0.001) return;
            double worldX = (anchorScreen.X - offsetX) / zoom;
            double worldY = (anchorScreen.Y - offsetY) / zoom;
            zoom = clamped;
            offsetX = anchorScreen.X - worldX * zoom;
            offsetY = anchorScreen.Y - worldY * zoom;
            TextOptions.SetTextRenderingMode(worldRoot, TextRenderingMode.Grayscale);
            ApplyWorldMatrix(true);
            ScheduleCrispSettle();
        }

        private void NavigateWorldCenter(Point worldCenter)
        {
            offsetX = viewportSurface.ActualWidth * 0.5 - worldCenter.X * zoom;
            offsetY = viewportSurface.ActualHeight * 0.5 - worldCenter.Y * zoom;
            ApplyWorldMatrix(true);
            ScheduleCrispSettle();
        }

        private void ApplyWorldMatrix(bool interactive)
        {
            if (!IsFinite(zoom) || zoom <= 0.05) zoom = 1.0;
            if (!IsFinite(offsetX)) offsetX = 48;
            if (!IsFinite(offsetY)) offsetY = 36;
            worldTransform.Matrix = new Matrix(zoom, 0, 0, zoom, offsetX, offsetY);
            zoomLabel.Text = Math.Round(zoom * 100) + "%";
            dotGrid.UpdateTransform(zoom, offsetX, offsetY, showGrid);
            foreach (NodeEntry entry in nodes.Values)
            {
                if (entry.Pane == focusedPaneView) continue;
                entry.Pane.SetCanvasInteraction(true, true, zoom >= 0.62 && !entry.Pane.IsCollapsed);
            }
            RefreshMinimap();
        }

        private void RefreshMinimap()
        {
            if (!showMinimap || minimap.Visibility != Visibility.Visible || viewportSurface.ActualWidth <= 0 || viewportSurface.ActualHeight <= 0) return;
            Rect mainRect = mainPaneView != null && nodes.ContainsKey(mainPaneView.PaneId)
                ? GetNodeRect(nodes[mainPaneView.PaneId])
                : Rect.Empty;
            var list = new List<Tuple<Rect, bool, string>>(nodes.Count);
            foreach (NodeEntry entry in nodes.Values)
            {
                EdgeTelemetryState st = null;
                if (lastEdgeStates != null) lastEdgeStates.TryGetValue(entry.Pane.PaneId, out st);
                list.Add(Tuple.Create(GetNodeRect(entry), entry.Pane == mainPaneView, st == null ? null : st.Status));
            }
            Rect vpWorld = new Rect(-offsetX / zoom, -offsetY / zoom, viewportSurface.ActualWidth / zoom, viewportSurface.ActualHeight / zoom);
            minimap.Refresh(mainRect, list, vpWorld);
        }

        private void ScheduleCrispSettle()
        {
            crispTimer.Stop();
            crispTimer.Start();
        }

        private void PersistViewport()
        {
            if (currentConversation == null) return;
            if (currentConversation.CanvasViewport == null) currentConversation.CanvasViewport = new CanvasViewportState();
            currentConversation.CanvasViewport.Zoom = Math.Round(zoom, 4);
            currentConversation.CanvasViewport.OffsetX = Math.Round(offsetX, 1);
            currentConversation.CanvasViewport.OffsetY = Math.Round(offsetY, 1);
            currentConversation.CanvasViewport.HideGrid = !showGrid;
            currentConversation.CanvasViewport.ShowMinimap = showMinimap;
            if (onChanged != null) onChanged();
        }

        private void HandleEdgeBadgeClicked(string peerPaneId)
        {
            NodeEntry entry;
            if (!nodes.TryGetValue(peerPaneId, out entry)) return;
            if (onEdgeBadgeClick != null) onEdgeBadgeClick(entry.Pane);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static double ClampZoom(double value)
        {
            if (!IsFinite(value)) return 1.0;
            if (value < MinZoom) return MinZoom;
            if (value > MaxZoom) return MaxZoom;
            return value;
        }
    }
}
