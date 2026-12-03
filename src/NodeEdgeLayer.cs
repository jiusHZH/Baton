using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace CollaborationChatPreview
{
    internal sealed class EdgeTelemetryState
    {
        public string Status; // idle | connected | offline | sending | running | approval | returning | completed | failed | cancelled
        public bool IsAsync;
        public string Label;
        public string Detail;
        public string WorktreeBranch;
    }

    internal sealed class NodeEdgeLayer : Canvas
    {
        private sealed class EdgeVisual
        {
            public string PeerPaneId;
            public Path GlowPath;
            public Path MainPath;
            public Path ArrowHead;
            public Ellipse StartDot;
            public Ellipse EndDot;
            public Border Badge;
            public TextBlock BadgeText;
            public string CurrentAnimMode;
            public string LastStatus;
            public string LastBrushKey;
            public string LastBadgeLabel;
            public string LastTooltip;
            public Point P0, P1, P2, P3;
        }

        private static readonly DoubleCollection Dash64 = FreezeDash(6, 4);
        private static readonly DoubleCollection Dash54 = FreezeDash(5, 4);
        private static readonly DoubleCollection Dash43 = FreezeDash(4, 3);
        private static readonly DoubleCollection Dash44 = FreezeDash(4, 4);

        private static DoubleCollection FreezeDash(params double[] values)
        {
            var dc = new DoubleCollection(values);
            dc.Freeze();
            return dc;
        }

        private readonly Dictionary<string, EdgeVisual> visuals = new Dictionary<string, EdgeVisual>(StringComparer.Ordinal);
        private readonly Action<string> onBadgeClick;

        public NodeEdgeLayer(Action<string> onBadgeClick)
        {
            this.onBadgeClick = onBadgeClick;
            ClipToBounds = false;
        }

        public void ClearAll()
        {
            foreach (EdgeVisual v in visuals.Values) StopAnimation(v);
            visuals.Clear();
            Children.Clear();
        }

        public void SyncEdges(Rect mainRect, IDictionary<string, Rect> peerRects, IDictionary<string, EdgeTelemetryState> states)
        {
            var stale = new List<string>();
            foreach (string id in visuals.Keys)
                if (!peerRects.ContainsKey(id)) stale.Add(id);
            foreach (string id in stale)
            {
                EdgeVisual removed = visuals[id];
                StopAnimation(removed);
                Children.Remove(removed.GlowPath);
                Children.Remove(removed.MainPath);
                Children.Remove(removed.ArrowHead);
                Children.Remove(removed.StartDot);
                Children.Remove(removed.EndDot);
                Children.Remove(removed.Badge);
                visuals.Remove(id);
            }

            // Group edges by exit side so multiple outgoing edges distribute cleanly along the main card edge
            var sideGroups = new Dictionary<int, List<Tuple<string, Rect>>>();
            foreach (var pair in peerRects)
            {
                int side = ChooseSide(mainRect, pair.Value);
                List<Tuple<string, Rect>> list;
                if (!sideGroups.TryGetValue(side, out list))
                {
                    list = new List<Tuple<string, Rect>>();
                    sideGroups[side] = list;
                }
                list.Add(Tuple.Create(pair.Key, pair.Value));
            }

            foreach (var group in sideGroups)
            {
                int side = group.Key;
                List<Tuple<string, Rect>> items = group.Value;
                if (side == 0 || side == 1)
                    items.Sort((a, b) => (a.Item2.Y + a.Item2.Height * 0.5).CompareTo(b.Item2.Y + b.Item2.Height * 0.5));
                else
                    items.Sort((a, b) => (a.Item2.X + a.Item2.Width * 0.5).CompareTo(b.Item2.X + b.Item2.Width * 0.5));

                int count = items.Count;
                for (int i = 0; i < count; i++)
                {
                    string peerId = items[i].Item1;
                    Rect peerRect = items[i].Item2;
                    double slotRatio = count == 1 ? 0.5 : (0.24 + (0.52 * i) / (count - 1));

                    EdgeVisual visual;
                    if (!visuals.TryGetValue(peerId, out visual))
                    {
                        visual = CreateEdgeVisual(peerId);
                        visuals[peerId] = visual;
                    }
                    EdgeTelemetryState state = null;
                    if (states != null) states.TryGetValue(peerId, out state);
                    UpdateVisualStyle(visual, state);
                    UpdateGeometry(visual, mainRect, peerRect, side, slotRatio);
                }
            }
        }

        private EdgeVisual CreateEdgeVisual(string peerId)
        {
            var glow = new Path
            {
                StrokeThickness = 6.5,
                Opacity = 0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };
            var main = new Path
            {
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };
            var arrowHead = new Path
            {
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            };
            var startDot = new Ellipse { Width = 8, Height = 8, StrokeThickness = 1.6, IsHitTestVisible = false };
            startDot.SetResourceReference(Shape.FillProperty, "PanelBrush");
            startDot.SetResourceReference(Shape.StrokeProperty, "MainOutlineBrush");
            var endDot = new Ellipse { Width = 8, Height = 8, StrokeThickness = 1.6, IsHitTestVisible = false };
            endDot.SetResourceReference(Shape.FillProperty, "PanelBrush");
            endDot.SetResourceReference(Shape.StrokeProperty, "LineBrush");

            var badgeText = new TextBlock
            {
                FontSize = 10.6,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var badge = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 2.5, 8, 2.5),
                Child = badgeText,
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            badge.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
            badge.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            badge.MouseEnter += (s, e) => badge.SetResourceReference(Border.BackgroundProperty, "MenuHoverBrush");
            badge.MouseLeave += (s, e) => badge.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
            string capturedId = peerId;
            badge.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (onBadgeClick != null) onBadgeClick(capturedId);
            };

            Children.Add(glow);
            Children.Add(main);
            Children.Add(arrowHead);
            Children.Add(startDot);
            Children.Add(endDot);
            Children.Add(badge);
            Panel.SetZIndex(badge, 5);

            return new EdgeVisual
            {
                PeerPaneId = peerId,
                GlowPath = glow,
                MainPath = main,
                ArrowHead = arrowHead,
                StartDot = startDot,
                EndDot = endDot,
                Badge = badge,
                BadgeText = badgeText
            };
        }

        private static int ChooseSide(Rect mainRect, Rect peerRect)
        {
            double mainCx = mainRect.X + mainRect.Width * 0.5;
            double mainCy = mainRect.Y + mainRect.Height * 0.5;
            double peerCx = peerRect.X + peerRect.Width * 0.5;
            double peerCy = peerRect.Y + peerRect.Height * 0.5;
            double dxCenter = peerCx - mainCx;
            double dyCenter = peerCy - mainCy;

            bool clearlyBelow = peerRect.Top >= mainRect.Bottom - 24;
            bool clearlyAbove = peerRect.Bottom <= mainRect.Top + 24;
            bool clearlyRight = peerRect.Left >= mainRect.Right - 24;
            bool clearlyLeft = peerRect.Right <= mainRect.Left + 24;

            // 0=Right->Left, 1=Left->Right, 2=Bottom->Top, 3=Top->Bottom
            if ((clearlyBelow || clearlyAbove) && !(clearlyLeft || clearlyRight))
                return clearlyBelow ? 2 : 3;
            if ((clearlyLeft || clearlyRight) && !(clearlyBelow || clearlyAbove))
                return clearlyRight ? 0 : 1;

            double normX = Math.Abs(dxCenter) / Math.Max(1.0, (mainRect.Width + peerRect.Width) * 0.5);
            double normY = Math.Abs(dyCenter) / Math.Max(1.0, (mainRect.Height + peerRect.Height) * 0.5);
            if (normY > normX) return dyCenter >= 0 ? 2 : 3;
            return dxCenter >= 0 ? 0 : 1;
        }

        private static void UpdateGeometry(EdgeVisual visual, Rect mainRect, Rect peerRect, int side, double slotRatio)
        {
            double peerCx = peerRect.X + peerRect.Width * 0.5;
            double peerCy = peerRect.Y + peerRect.Height * 0.5;
            const double portOutset = 3.0;

            Point p0, p1, p2, p3;
            if (side == 2) // Bottom of main -> Top of peer
            {
                p0 = new Point(mainRect.X + mainRect.Width * slotRatio, mainRect.Bottom + portOutset);
                p3 = new Point(peerCx, peerRect.Top - portOutset);
                double pull = Math.Max(64, Math.Abs(p3.Y - p0.Y) * 0.48);
                p1 = new Point(p0.X, p0.Y + pull);
                p2 = new Point(p3.X, p3.Y - pull);
            }
            else if (side == 3) // Top of main -> Bottom of peer
            {
                p0 = new Point(mainRect.X + mainRect.Width * slotRatio, mainRect.Top - portOutset);
                p3 = new Point(peerCx, peerRect.Bottom + portOutset);
                double pull = Math.Max(64, Math.Abs(p3.Y - p0.Y) * 0.48);
                p1 = new Point(p0.X, p0.Y - pull);
                p2 = new Point(p3.X, p3.Y + pull);
            }
            else if (side == 1) // Left of main -> Right of peer
            {
                p0 = new Point(mainRect.Left - portOutset, mainRect.Y + mainRect.Height * slotRatio);
                p3 = new Point(peerRect.Right + portOutset, peerCy);
                double pull = Math.Max(72, Math.Abs(p3.X - p0.X) * 0.45);
                p1 = new Point(p0.X - pull, p0.Y);
                p2 = new Point(p3.X + pull, p3.Y);
            }
            else // Right of main -> Left of peer
            {
                p0 = new Point(mainRect.Right + portOutset, mainRect.Y + mainRect.Height * slotRatio);
                p3 = new Point(peerRect.Left - portOutset, peerCy);
                double pull = Math.Max(72, Math.Abs(p3.X - p0.X) * 0.45);
                p1 = new Point(p0.X + pull, p0.Y);
                p2 = new Point(p3.X - pull, p3.Y);
            }

            visual.P0 = p0;
            visual.P1 = p1;
            visual.P2 = p2;
            visual.P3 = p3;

            var figure = new PathFigure { StartPoint = p0, IsClosed = false };
            figure.Segments.Add(new BezierSegment(p1, p2, p3, true));
            var geom = new PathGeometry();
            geom.Figures.Add(figure);
            geom.Freeze();

            visual.GlowPath.Data = geom;
            visual.MainPath.Data = geom;

            // Directional chevron arrow near target endpoint
            Vector tangent = p3 - p2;
            if (tangent.Length < 0.01) tangent = p3 - p0;
            if (tangent.Length >= 0.01)
            {
                tangent.Normalize();
                Vector perp = new Vector(-tangent.Y, tangent.X);
                Point tip = p3 - tangent * 4.5;
                Point wing1 = tip - tangent * 7.0 + perp * 4.2;
                Point wing2 = tip - tangent * 7.0 - perp * 4.2;
                var arrowFig = new PathFigure { StartPoint = wing1, IsClosed = false };
                arrowFig.Segments.Add(new LineSegment(tip, true));
                arrowFig.Segments.Add(new LineSegment(wing2, true));
                var arrowGeom = new PathGeometry();
                arrowGeom.Figures.Add(arrowFig);
                arrowGeom.Freeze();
                visual.ArrowHead.Data = arrowGeom;
            }

            Canvas.SetLeft(visual.StartDot, p0.X - 4.0);
            Canvas.SetTop(visual.StartDot, p0.Y - 4.0);
            Canvas.SetLeft(visual.EndDot, p3.X - 4.0);
            Canvas.SetTop(visual.EndDot, p3.Y - 4.0);

            // Cubic Bezier midpoint B(0.5)
            double midX = 0.125 * p0.X + 0.375 * p1.X + 0.375 * p2.X + 0.125 * p3.X;
            double midY = 0.125 * p0.Y + 0.375 * p1.Y + 0.375 * p2.Y + 0.125 * p3.Y;
            visual.Badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size sz = visual.Badge.DesiredSize;
            Canvas.SetLeft(visual.Badge, midX - sz.Width * 0.5);
            Canvas.SetTop(visual.Badge, midY - sz.Height * 0.5);
        }

        private static void UpdateVisualStyle(EdgeVisual visual, EdgeTelemetryState state)
        {
            string status = state == null || string.IsNullOrEmpty(state.Status) ? "idle" : state.Status;
            string brushKey = "LineBrush";
            double thickness = 1.8;
            double glowOpacity = 0;
            DoubleCollection dash = null;
            string animMode = "none"; // none | forward | reverse

            if (status == "sending" || status == "running")
            {
                brushKey = "TransferBrush";
                thickness = 2.5;
                glowOpacity = 0.16;
                dash = Dash64;
                animMode = "forward";
            }
            else if (status == "approval")
            {
                brushKey = "AttentionBrush";
                thickness = 2.6;
                glowOpacity = 0.22;
                dash = Dash54;
                animMode = "reverse";
            }
            else if (status == "returning")
            {
                brushKey = "CompleteBrush";
                thickness = 2.5;
                glowOpacity = 0.18;
                dash = Dash64;
                animMode = "reverse";
            }
            else if (status == "completed")
            {
                brushKey = "CompleteBrush";
                thickness = 2.0;
                glowOpacity = 0.08;
            }
            else if (status == "failed")
            {
                brushKey = "ErrorBrush";
                thickness = 2.2;
                glowOpacity = 0.15;
                dash = Dash43;
            }
            else if (status == "cancelled")
            {
                brushKey = "AttentionBrush";
                thickness = 1.8;
                dash = Dash44;
            }
            else if (status == "offline")
            {
                brushKey = "MutedBrush";
                thickness = 1.5;
                dash = Dash44;
            }
            else if (status == "connected")
            {
                brushKey = "MainOutlineBrush";
                thickness = 1.8;
            }

            if (visual.LastStatus != status)
            {
                visual.LastStatus = status;
                visual.MainPath.StrokeThickness = thickness;
                visual.GlowPath.Opacity = glowOpacity;
                visual.MainPath.StrokeDashArray = dash;
            }

            bool brushChanged = visual.LastBrushKey != brushKey;
            if (brushChanged)
            {
                visual.LastBrushKey = brushKey;
                visual.MainPath.SetResourceReference(Shape.StrokeProperty, brushKey);
                visual.GlowPath.SetResourceReference(Shape.StrokeProperty, brushKey);
                visual.ArrowHead.SetResourceReference(Shape.StrokeProperty, brushKey);
                visual.StartDot.SetResourceReference(Shape.StrokeProperty, brushKey);
                visual.EndDot.SetResourceReference(Shape.StrokeProperty, brushKey);
                visual.BadgeText.SetResourceReference(TextBlock.ForegroundProperty, brushKey == "LineBrush" ? "MutedBrush" : brushKey);
                visual.Badge.SetResourceReference(Border.BorderBrushProperty, brushKey);
            }

            if (visual.CurrentAnimMode != animMode)
            {
                StopAnimation(visual);
                visual.CurrentAnimMode = animMode;
                if (animMode == "forward" || animMode == "reverse")
                {
                    double fromVal = animMode == "forward" ? 20 : 0;
                    double toVal = animMode == "forward" ? 0 : 20;
                    var anim = new DoubleAnimation(fromVal, toVal, new Duration(TimeSpan.FromMilliseconds(950)))
                    {
                        RepeatBehavior = RepeatBehavior.Forever
                    };
                    Timeline.SetDesiredFrameRate(anim, 30);
                    visual.MainPath.BeginAnimation(Shape.StrokeDashOffsetProperty, anim);
                }
            }

            string badgeLabel = state != null ? state.Label : null;
            if (string.IsNullOrWhiteSpace(badgeLabel) && state != null && !string.IsNullOrWhiteSpace(state.WorktreeBranch))
                badgeLabel = ShortBranch(state.WorktreeBranch);
            else if (!string.IsNullOrWhiteSpace(badgeLabel) && state != null && !string.IsNullOrWhiteSpace(state.WorktreeBranch))
                badgeLabel = badgeLabel + " · " + ShortBranch(state.WorktreeBranch);

            string normalizedBadge = string.IsNullOrWhiteSpace(badgeLabel) ? "" : badgeLabel;
            string tooltip = !string.IsNullOrWhiteSpace(normalizedBadge)
                ? (state != null && !string.IsNullOrWhiteSpace(state.Detail)
                    ? state.Detail
                    : "点击聚焦此副窗格或查看 Worktree Diff")
                : "";

            if (visual.LastBadgeLabel != normalizedBadge)
            {
                visual.LastBadgeLabel = normalizedBadge;
                if (normalizedBadge.Length > 0)
                {
                    visual.BadgeText.Text = normalizedBadge;
                    visual.Badge.Visibility = Visibility.Visible;
                }
                else
                {
                    visual.Badge.Visibility = Visibility.Collapsed;
                }
            }

            if (visual.LastTooltip != tooltip)
            {
                visual.LastTooltip = tooltip;
                visual.Badge.ToolTip = tooltip.Length > 0 ? tooltip : null;
            }
        }

        private static string ShortBranch(string branch)
        {
            if (string.IsNullOrWhiteSpace(branch)) return "";
            if (branch.StartsWith("baton/", StringComparison.Ordinal)) branch = branch.Substring("baton/".Length);
            else if (branch.StartsWith("relaypane/", StringComparison.Ordinal)) branch = branch.Substring("relaypane/".Length);
            return branch.Length > 18 ? branch.Substring(0, 17) + "…" : branch;
        }

        private static void StopAnimation(EdgeVisual visual)
        {
            visual.MainPath.BeginAnimation(Shape.StrokeDashOffsetProperty, null);
            visual.MainPath.StrokeDashOffset = 0;
            visual.CurrentAnimMode = "none";
        }

        public void PlayMessageFlight(string peerPaneId, bool reverse = false)
        {
            EdgeVisual visual;
            if (string.IsNullOrEmpty(peerPaneId) || !visuals.TryGetValue(peerPaneId, out visual)) return;

            Point a0 = reverse ? visual.P3 : visual.P0;
            Point a1 = reverse ? visual.P2 : visual.P1;
            Point a2 = reverse ? visual.P1 : visual.P2;
            Point a3 = reverse ? visual.P0 : visual.P3;
            if (a0 == a3) return;

            string brushKey = reverse ? "CompleteBrush" : "TransferBrush";
            string iconName = reverse ? "mail" : "send";

            var rot = new RotateTransform(0);
            var scale = new ScaleTransform(0.75, 0.75);
            var tg = new TransformGroup();
            tg.Children.Add(scale);
            tg.Children.Add(rot);

            var flyer = new Border
            {
                Width = 28,
                Height = 28,
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1.4),
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = tg,
                Opacity = 0,
                Child = UiIcons.Icon(iconName, 14, brushKey, 1.95),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = 0.45, Color = Colors.Black }
            };
            flyer.SetResourceReference(Border.BackgroundProperty, "MenuBrush");
            flyer.SetResourceReference(Border.BorderBrushProperty, brushKey);
            Panel.SetZIndex(flyer, 12);
            Children.Add(flyer);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            const double durationMs = 920.0;
            var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            timer.Tick += (s, e) =>
            {
                double rawT = sw.Elapsed.TotalMilliseconds / durationMs;
                if (rawT >= 1.0)
                {
                    timer.Stop();
                    Children.Remove(flyer);
                    return;
                }
                // Cubic ease-in-out
                double t = rawT < 0.5 ? 4 * rawT * rawT * rawT : 1 - Math.Pow(-2 * rawT + 2, 3) / 2.0;
                double u = 1.0 - t;
                double x = u * u * u * a0.X + 3 * u * u * t * a1.X + 3 * u * t * t * a2.X + t * t * t * a3.X;
                double y = u * u * u * a0.Y + 3 * u * u * t * a1.Y + 3 * u * t * t * a2.Y + t * t * t * a3.Y;
                Canvas.SetLeft(flyer, x - 14);
                Canvas.SetTop(flyer, y - 14);

                if (!reverse)
                {
                    // Align paper-plane nose along cubic Bezier tangent B'(t)
                    double dx = 3 * u * u * (a1.X - a0.X) + 6 * u * t * (a2.X - a1.X) + 3 * t * t * (a3.X - a2.X);
                    double dy = 3 * u * u * (a1.Y - a0.Y) + 6 * u * t * (a2.Y - a1.Y) + 3 * t * t * (a3.Y - a2.Y);
                    if (dx * dx + dy * dy > 0.01)
                    {
                        double angleDeg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                        rot.Angle = angleDeg + 45.0; // send icon points up-right (-45 deg)
                    }
                }

                double alpha = rawT < 0.14 ? rawT / 0.14 : (rawT > 0.82 ? (1.0 - rawT) / 0.18 : 1.0);
                double sc = rawT < 0.16 ? (0.72 + 0.34 * (rawT / 0.16)) : (rawT > 0.82 ? (1.06 - 0.25 * ((rawT - 0.82) / 0.18)) : 1.04);
                flyer.Opacity = Math.Max(0, Math.Min(1, alpha));
                scale.ScaleX = sc;
                scale.ScaleY = sc;
            };
            Canvas.SetLeft(flyer, a0.X - 14);
            Canvas.SetTop(flyer, a0.Y - 14);
            timer.Start();
        }
    }
}
