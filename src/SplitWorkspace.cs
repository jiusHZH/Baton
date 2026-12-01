using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CollaborationChatPreview
{
    internal static class SplitWorkspace
    {
        private const double SplitterSize = 7;

        public static void Render(Grid host, IList<PaneView> panes, PaneView main, PaneView focused, string layoutMode, Style splitterStyle)
        {
            DetachAll(host, panes);
            host.Children.Clear();
            host.RowDefinitions.Clear();
            host.ColumnDefinitions.Clear();
            if (panes == null || panes.Count == 0) return;

            if (focused != null && panes.Contains(focused))
            {
                focused.Container.Margin = new Thickness(0);
                focused.Container.MaxWidth = double.PositiveInfinity;
                focused.Container.HorizontalAlignment = HorizontalAlignment.Stretch;
                focused.Container.VerticalAlignment = VerticalAlignment.Stretch;
                host.Children.Add(focused.Container);
                return;
            }

            foreach (PaneView pane in panes)
            {
                pane.Container.Margin = new Thickness(0);
                pane.Container.MaxWidth = double.PositiveInfinity;
                pane.Container.HorizontalAlignment = HorizontalAlignment.Stretch;
                pane.Container.VerticalAlignment = VerticalAlignment.Stretch;
            }

            if (panes.Count == 1)
            {
                PaneView single = panes[0];
                single.Container.MaxWidth = 980;
                host.Children.Add(single.Container);
                return;
            }

            if (panes.Count == 2)
            {
                AddHorizontalSplit(host, panes[0].Container, panes[1].Container, 1.12, 1.0, splitterStyle);
                return;
            }

            bool useGrid = string.Equals(layoutMode, "grid", StringComparison.OrdinalIgnoreCase);
            if (!useGrid)
            {
                // Main pane on the left (~52%), peers stacked on the right with draggable horizontal splitters
                PaneView leftMain = main != null && panes.Contains(main) ? main : panes[0];
                var peers = panes.Where(p => p != leftMain).ToList();
                var rightStack = BuildVerticalStack(peers.Select(p => (UIElement)p.Container).ToList(), splitterStyle);
                AddHorizontalSplit(host, leftMain.Container, rightStack, 1.15, 1.0, splitterStyle);
                return;
            }

            // Resizable 2-column grid (left column + right column, each column internally vertically resizable)
            var leftItems = new List<UIElement>();
            var rightItems = new List<UIElement>();
            for (int i = 0; i < panes.Count; i++)
            {
                if (i % 2 == 0) leftItems.Add(panes[i].Container);
                else rightItems.Add(panes[i].Container);
            }
            UIElement leftCol = leftItems.Count == 1 ? leftItems[0] : BuildVerticalStack(leftItems, splitterStyle);
            UIElement rightCol = rightItems.Count == 1 ? rightItems[0] : BuildVerticalStack(rightItems, splitterStyle);
            AddHorizontalSplit(host, leftCol, rightCol, 1.0, 1.0, splitterStyle);
        }

        private static void AddHorizontalSplit(Grid host, UIElement left, UIElement right, double leftStar, double rightStar, Style splitterStyle)
        {
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftStar, GridUnitType.Star), MinWidth = 220 });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SplitterSize) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightStar, GridUnitType.Star), MinWidth = 220 });

            Grid.SetColumn(left, 0);
            host.Children.Add(left);

            var splitter = new GridSplitter
            {
                Width = SplitterSize,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                ResizeDirection = GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext
            };
            if (splitterStyle != null) splitter.Style = splitterStyle;
            Grid.SetColumn(splitter, 1);
            host.Children.Add(splitter);

            Grid.SetColumn(right, 2);
            host.Children.Add(right);
        }

        private static Grid BuildVerticalStack(IList<UIElement> items, Style splitterStyle)
        {
            var stack = new Grid();
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0)
                {
                    stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SplitterSize) });
                    var splitter = new GridSplitter
                    {
                        Height = SplitterSize,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        VerticalAlignment = VerticalAlignment.Center,
                        ResizeDirection = GridResizeDirection.Rows,
                        ResizeBehavior = GridResizeBehavior.PreviousAndNext
                    };
                    if (splitterStyle != null) splitter.Style = splitterStyle;
                    Grid.SetRow(splitter, stack.RowDefinitions.Count - 1);
                    stack.Children.Add(splitter);
                }
                stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 160 });
                Grid.SetRow(items[i], stack.RowDefinitions.Count - 1);
                stack.Children.Add(items[i]);
            }
            return stack;
        }

        private static void DetachAll(Grid host, IList<PaneView> panes)
        {
            if (panes == null) return;
            foreach (PaneView pane in panes)
            {
                var parent = pane.Container.Parent as Panel;
                if (parent != null) parent.Children.Remove(pane.Container);
            }
        }
    }
}
