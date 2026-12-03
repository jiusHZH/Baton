using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace CollaborationChatPreview
{
    internal static class SplitWorkspace
    {
        private const double SplitterSize = 9;

        public static void Render(Grid host, IList<PaneView> panes, PaneView main, PaneView focused, string layoutMode, Style splitterStyle)
        {
            DetachAll(panes);
            host.Children.Clear();
            host.RowDefinitions.Clear();
            host.ColumnDefinitions.Clear();
            if (panes == null || panes.Count == 0) return;

            foreach (PaneView pane in panes)
            {
                pane.SetCanvasInteraction(false, false, false);
                if (pane.IsCollapsed) pane.SetCollapsedView(false);
                ResetPaneLayoutProperties(pane);
            }

            if (focused != null && panes.Contains(focused))
            {
                focused.SetSinglePaneMode(true);
                host.Children.Add(focused.Container);
                return;
            }

            if (panes.Count == 1)
            {
                PaneView single = panes[0];
                single.SetSinglePaneMode(true);
                host.Children.Add(single.Container);
                return;
            }

            foreach (PaneView pane in panes) pane.SetSinglePaneMode(false);

            if (panes.Count == 2)
            {
                AddHorizontalSplit(host, panes[0].Container, panes[1].Container, 1.12, 1.0);
                return;
            }

            PaneView leftMain = main != null && panes.Contains(main) ? main : panes[0];
            var peers = panes.Where(p => p != leftMain).ToList();
            UIElement rightRegion;
            if (peers.Count >= 4)
            {
                int firstColCount = (peers.Count + 1) / 2;
                var col1 = BuildVerticalStack(peers.Take(firstColCount).Select(p => (UIElement)p.Container).ToList(), 120);
                var col2 = BuildVerticalStack(peers.Skip(firstColCount).Select(p => (UIElement)p.Container).ToList(), 120);
                var twoColGrid = new Grid();
                AddHorizontalSplit(twoColGrid, col1, col2, 1.0, 1.0);
                rightRegion = ScrollablePeers(twoColGrid, 440 + SplitterSize,
                    firstColCount * 120 + (firstColCount - 1) * SplitterSize);
                AddHorizontalSplit(host, leftMain.Container, rightRegion, 0.95, 1.35);
                return;
            }
            var stack = BuildVerticalStack(peers.Select(p => (UIElement)p.Container).ToList(), 150);
            rightRegion = peers.Count >= 3
                ? ScrollablePeers(stack, 220, peers.Count * 150 + (peers.Count - 1) * SplitterSize)
                : (UIElement)stack;
            AddHorizontalSplit(host, leftMain.Container, rightRegion, 1.15, 1.0);
        }

        private static ScrollViewer ScrollablePeers(Grid peers, double minWidth, double minHeight)
        {
            var scroll = new ScrollViewer
            {
                Content = peers,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            peers.MinWidth = minWidth;
            peers.MinHeight = minHeight;
            peers.SetBinding(FrameworkElement.WidthProperty, new Binding("ViewportWidth") { Source = scroll });
            peers.SetBinding(FrameworkElement.HeightProperty, new Binding("ViewportHeight") { Source = scroll });
            return scroll;
        }

        internal static void ResetPaneLayoutProperties(PaneView pane)
        {
            pane.Container.Margin = new Thickness(0);
            pane.Container.Width = double.NaN;
            pane.Container.Height = double.NaN;
            pane.Container.MinWidth = 0;
            pane.Container.MinHeight = 0;
            pane.Container.MaxWidth = double.PositiveInfinity;
            pane.Container.MaxHeight = double.PositiveInfinity;
            pane.Container.HorizontalAlignment = HorizontalAlignment.Stretch;
            pane.Container.VerticalAlignment = VerticalAlignment.Stretch;
            pane.Container.RenderTransform = null;
            pane.Container.CacheMode = null;
            pane.Container.Effect = null;
            pane.Container.ClearValue(Canvas.LeftProperty);
            pane.Container.ClearValue(Canvas.TopProperty);
            pane.Container.ClearValue(Panel.ZIndexProperty);
            pane.Container.ClearValue(Grid.RowProperty);
            pane.Container.ClearValue(Grid.ColumnProperty);
        }

        private static Thumb CreateResizeBar(bool verticalBar)
        {
            var thumb = new Thumb
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Cursor = verticalBar ? Cursors.SizeWE : Cursors.SizeNS,
                Focusable = false,
                ToolTip = verticalBar ? "左右拖动调整宽度" : "上下拖动调整高度"
            };
            var tpl = new ControlTemplate(typeof(Thumb));
            var gridFactory = new FrameworkElementFactory(typeof(Grid));
            gridFactory.SetValue(Panel.BackgroundProperty, Brushes.Transparent);

            var lineFactory = new FrameworkElementFactory(typeof(Border));
            lineFactory.Name = "TrackLine";
            lineFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            lineFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            lineFactory.SetValue(FrameworkElement.MarginProperty, verticalBar ? new Thickness(3, 4, 3, 4) : new Thickness(4, 3, 4, 3));
            gridFactory.AppendChild(lineFactory);

            var pillFactory = new FrameworkElementFactory(typeof(Border));
            pillFactory.Name = "HandlePill";
            pillFactory.SetResourceReference(Border.BackgroundProperty, "MutedBrush");
            pillFactory.SetValue(UIElement.OpacityProperty, 0.28);
            pillFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
            pillFactory.SetValue(FrameworkElement.WidthProperty, verticalBar ? 3.0 : 34.0);
            pillFactory.SetValue(FrameworkElement.HeightProperty, verticalBar ? 34.0 : 3.0);
            pillFactory.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            pillFactory.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            gridFactory.AppendChild(pillFactory);

            tpl.VisualTree = gridFactory;

            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBrush"), "TrackLine"));
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.55, "TrackLine"));
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBrush"), "HandlePill"));
            hoverTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 1.0, "HandlePill"));
            tpl.Triggers.Add(hoverTrigger);

            var dragTrigger = new Trigger { Property = Thumb.IsDraggingProperty, Value = true };
            dragTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBrush"), "TrackLine"));
            dragTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85, "TrackLine"));
            dragTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentBrush"), "HandlePill"));
            dragTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 1.0, "HandlePill"));
            tpl.Triggers.Add(dragTrigger);

            thumb.Template = tpl;
            Panel.SetZIndex(thumb, 20);
            return thumb;
        }

        private static void AddHorizontalSplit(Grid host, UIElement left, UIElement right, double leftStar, double rightStar)
        {
            var colLeft = new ColumnDefinition { Width = new GridLength(leftStar, GridUnitType.Star), MinWidth = 220 };
            var colMid = new ColumnDefinition { Width = new GridLength(SplitterSize) };
            var colRight = new ColumnDefinition { Width = new GridLength(rightStar, GridUnitType.Star), MinWidth = 220 };
            host.ColumnDefinitions.Add(colLeft);
            host.ColumnDefinitions.Add(colMid);
            host.ColumnDefinitions.Add(colRight);

            Grid.SetColumn(left, 0);
            host.Children.Add(left);

            Thumb bar = CreateResizeBar(true);
            double dragStartX = 0, startL = 0, startR = 0;
            bar.DragStarted += (s, e) =>
            {
                dragStartX = Mouse.GetPosition(host).X;
                startL = colLeft.ActualWidth;
                startR = colRight.ActualWidth;
            };
            bar.DragDelta += (s, e) =>
            {
                double total = startL + startR;
                if (total <= 1) return;
                double delta = Mouse.GetPosition(host).X - dragStartX;
                double minL = colLeft.MinWidth;
                double minR = colRight.MinWidth;
                double maxL = Math.Max(minL, total - minR);
                double nextL = Math.Max(minL, Math.Min(maxL, startL + delta));
                double nextR = Math.Max(minR, total - nextL);
                colLeft.Width = new GridLength(nextL, GridUnitType.Star);
                colRight.Width = new GridLength(nextR, GridUnitType.Star);
            };
            Grid.SetColumn(bar, 1);
            host.Children.Add(bar);

            Grid.SetColumn(right, 2);
            host.Children.Add(right);
        }

        private static Grid BuildVerticalStack(IList<UIElement> items, double minRowHeight)
        {
            var stack = new Grid();
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0)
                {
                    int prevRowIndex = stack.RowDefinitions.Count - 1;
                    int splitterRowIndex = stack.RowDefinitions.Count;
                    int nextRowIndex = splitterRowIndex + 1;
                    stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SplitterSize) });

                    Thumb bar = CreateResizeBar(false);
                    double dragStartY = 0, startP = 0, startN = 0, startStarSum = 2.0;
                    bar.DragStarted += (s, e) =>
                    {
                        if (prevRowIndex < 0 || nextRowIndex >= stack.RowDefinitions.Count) return;
                        RowDefinition prev = stack.RowDefinitions[prevRowIndex];
                        RowDefinition next = stack.RowDefinitions[nextRowIndex];
                        dragStartY = Mouse.GetPosition(stack).Y;
                        startP = prev.ActualHeight;
                        startN = next.ActualHeight;
                        startStarSum = (prev.Height.IsStar ? prev.Height.Value : prev.ActualHeight)
                            + (next.Height.IsStar ? next.Height.Value : next.ActualHeight);
                        if (startStarSum <= 0.001) startStarSum = 2.0;
                    };
                    bar.DragDelta += (s, e) =>
                    {
                        if (prevRowIndex < 0 || nextRowIndex >= stack.RowDefinitions.Count) return;
                        double total = startP + startN;
                        if (total <= 1) return;
                        RowDefinition prev = stack.RowDefinitions[prevRowIndex];
                        RowDefinition next = stack.RowDefinitions[nextRowIndex];
                        double delta = Mouse.GetPosition(stack).Y - dragStartY;
                        double minP = prev.MinHeight;
                        double minN = next.MinHeight;
                        double maxP = Math.Max(minP, total - minN);
                        double nextP = Math.Max(minP, Math.Min(maxP, startP + delta));
                        double nextN = Math.Max(minN, total - nextP);
                        prev.Height = new GridLength(startStarSum * (nextP / total), GridUnitType.Star);
                        next.Height = new GridLength(startStarSum * (nextN / total), GridUnitType.Star);
                    };
                    Grid.SetRow(bar, splitterRowIndex);
                    stack.Children.Add(bar);
                }
                stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = minRowHeight });
                Grid.SetRow(items[i], stack.RowDefinitions.Count - 1);
                stack.Children.Add(items[i]);
            }
            return stack;
        }

        internal static void DetachAll(IList<PaneView> panes)
        {
            if (panes == null) return;
            foreach (PaneView pane in panes)
            {
                DependencyObject parent = pane.Container.Parent;
                var panel = parent as Panel;
                if (panel != null) panel.Children.Remove(pane.Container);
                else
                {
                    var decorator = parent as Decorator;
                    if (decorator != null) decorator.Child = null;
                    else
                    {
                        var content = parent as ContentControl;
                        if (content != null) content.Content = null;
                    }
                }
            }
        }
    }
}
