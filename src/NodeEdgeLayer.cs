using System;
using System.Collections.Generic;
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
        public string Status; // idle | connected | offline | sending | running | approval | returning | completed | failed | cancelled | watchdog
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
            public Ellipse StartDot;
            public Ellipse EndDot;
            public Border Badge;
            public TextBlock BadgeText;
            public string CurrentAnimMode;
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
                Children.Remove(removed.StartDot);
                Children.Remove(removed.EndDot);
                Children.Remove(removed.Badge);
                visuals.Remove(id);
            }

            foreach (var pair in peerRects)
            {
                string peerId = pair.Key;
                Rect peerRect = pair.Value;
                EdgeVisual visual;
                if (!visuals.TryGetValue(peerId, out visual))
                {
                    visual = CreateEdgeVisual(peerId);
                    visuals[peerId] = visual;
                }
                EdgeTelemetryState state = null;
                if (states != null) states.TryGetValue(peerId, out state);
                UpdateGeometry(visual, mainRect, peerRect);
                UpdateVisualStyle(visual, state);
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
            var startDot = new Ellipse { Width = 9, Height = 9, StrokeThickness = 1.5, IsHitTestVisible = false };
            startDot.SetResourceReference(Shape.FillProperty, "PanelBrush");
            startDot.SetResourceReference(Shape.StrokeProperty, "MainOutlineBrush");
            var endDot = new Ellipse { Width = 9, Height = 9, StrokeThickness = 1.5, IsHitTestVisible = false };
            endDot.SetResourceReference(Shape.FillProperty, "PanelBrush");
            endDot.SetResourceReference(Shape.StrokeProperty, "LineBrush");

            var badgeText = new TextBlock
            {
                FontSize = 10.8,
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
            string capturedId = peerId;
            badge.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (onBadgeClick != null) onBadgeClick(capturedId);
            };

            Children.Add(glow);
            Children.Add(main);
            Children.Add(startDot);
            Children.Add(endDot);
            Children.Add(badge);
            Panel.SetZIndex(badge, 5);

            return new EdgeVisual
            {
                PeerPaneId = peerId,
                GlowPath = glow,
                MainPath = main,
                StartDot = startDot,
                EndDot = endDot,
                Badge = badge,
                BadgeText = badgeText
            };
        }

        private static void UpdateGeometry(EdgeVisual visual, Rect mainRect, Rect peerRect)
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

            // Choose best side: 0=Right->Left, 1=Left->Right, 2=Bottom->Top, 3=Top->Bottom
            int side;
            if ((clearlyBelow || clearlyAbove) && !(clearlyLeft || clearlyRight))
            {
                side = clearlyBelow ? 2 : 3;
            }
            else if ((clearlyLeft || clearlyRight) && !(clearlyBelow || clearlyAbove))
            {
                side = clearlyRight ? 0 : 1;
            }
            else
            {
                double normX = Math.Abs(dxCenter) / Math.Max(1.0, (mainRect.Width + peerRect.Width) * 0.5);
                double normY = Math.Abs(dyCenter) / Math.Max(1.0, (mainRect.Height + peerRect.Height) * 0.5);
                if (normY > normX)
                    side = dyCenter >= 0 ? 2 : 3;
                else
                    side = dxCenter >= 0 ? 0 : 1;
            }

            Point p0, p1, p2, p3;
            if (side == 2) // Bottom of main -> Top of peer
            {
                p0 = new Point(mainCx, mainRect.Bottom);
                p3 = new Point(peerCx, peerRect.Top);
                double pull = Math.Max(64, Math.Abs(p3.Y - p0.Y) * 0.48);
                p1 = new Point(p0.X, p0.Y + pull);
                p2 = new Point(p3.X, p3.Y - pull);
            }
            else if (side == 3) // Top of main -> Bottom of peer
            {
                p0 = new Point(mainCx, mainRect.Top);
                p3 = new Point(peerCx, peerRect.Bottom);
                double pull = Math.Max(64, Math.Abs(p3.Y - p0.Y) * 0.48);
                p1 = new Point(p0.X, p0.Y - pull);
                p2 = new Point(p3.X, p3.Y + pull);
            }
            else if (side == 1) // Left of main -> Right of peer
            {
                p0 = new Point(mainRect.Left, mainCy);
                p3 = new Point(peerRect.Right, peerCy);
                double pull = Math.Max(72, Math.Abs(p3.X - p0.X) * 0.45);
                p1 = new Point(p0.X - pull, p0.Y);
                p2 = new Point(p3.X + pull, p3.Y);
            }
            else // Right of main -> Left of peer
            {
                p0 = new Point(mainRect.Right, mainCy);
                p3 = new Point(peerRect.Left, peerCy);
                double pull = Math.Max(72, Math.Abs(p3.X - p0.X) * 0.45);
                p1 = new Point(p0.X + pull, p0.Y);
                p2 = new Point(p3.X - pull, p3.Y);
            }

            var figure = new PathFigure { StartPoint = p0, IsClosed = false };
            figure.Segments.Add(new BezierSegment(p1, p2, p3, true));
            var geom = new PathGeometry();
            geom.Figures.Add(figure);
            geom.Freeze();

            visual.GlowPath.Data = geom;
            visual.MainPath.Data = geom;

            Canvas.SetLeft(visual.StartDot, p0.X - 4.5);
            Canvas.SetTop(visual.StartDot, p0.Y - 4.5);
            Canvas.SetLeft(visual.EndDot, p3.X - 4.5);
            Canvas.SetTop(visual.EndDot, p3.Y - 4.5);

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
                thickness = 2.6;
                glowOpacity = 0.16;
                dash = new DoubleCollection(new double[] { 6, 4 });
                animMode = "forward";
            }
            else if (status == "approval" || status == "watchdog")
            {
                brushKey = "AttentionBrush";
                thickness = 2.8;
                glowOpacity = 0.22;
                dash = new DoubleCollection(new double[] { 5, 4 });
                animMode = "reverse";
            }
            else if (status == "returning")
            {
                brushKey = "CompleteBrush";
                thickness = 2.6;
                glowOpacity = 0.18;
                dash = new DoubleCollection(new double[] { 6, 4 });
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
                dash = new DoubleCollection(new double[] { 4, 3 });
            }
            else if (status == "cancelled")
            {
                brushKey = "AttentionBrush";
                thickness = 1.8;
                dash = new DoubleCollection(new double[] { 4, 4 });
            }
            else if (status == "offline")
            {
                brushKey = "MutedBrush";
                thickness = 1.5;
                dash = new DoubleCollection(new double[] { 4, 4 });
            }
            else if (status == "connected")
            {
                brushKey = "MainOutlineBrush";
                thickness = 1.8;
            }

            visual.MainPath.SetResourceReference(Shape.StrokeProperty, brushKey);
            visual.GlowPath.SetResourceReference(Shape.StrokeProperty, brushKey);
            visual.StartDot.SetResourceReference(Shape.StrokeProperty, brushKey);
            visual.EndDot.SetResourceReference(Shape.StrokeProperty, brushKey);
            visual.MainPath.StrokeThickness = thickness;
            visual.GlowPath.Opacity = glowOpacity;
            visual.MainPath.StrokeDashArray = dash;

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

            if (!string.IsNullOrWhiteSpace(badgeLabel))
            {
                visual.BadgeText.Text = badgeLabel;
                visual.BadgeText.SetResourceReference(TextBlock.ForegroundProperty, brushKey == "LineBrush" ? "MutedBrush" : brushKey);
                visual.Badge.SetResourceReference(Border.BorderBrushProperty, brushKey);
                visual.Badge.ToolTip = state != null && !string.IsNullOrWhiteSpace(state.Detail)
                    ? state.Detail
                    : "点击聚焦此副窗格或查看 Worktree Diff";
                visual.Badge.Visibility = Visibility.Visible;
            }
            else
            {
                visual.Badge.Visibility = Visibility.Collapsed;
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
    }
}
