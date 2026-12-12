using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace CollaborationChatPreview
{
    // TextBoxView can return the same line end forever when an IME underline spans
    // a newline. FlowDocument represents paragraph boundaries as elements that
    // CompositionAdorner can advance past. Keep the public input plain text.
    internal sealed class MessageComposer : RichTextBox
    {
        public MessageComposer()
        {
            AutomationProperties.SetName(this, "写消息");
            MinHeight = 36;
            MaxHeight = 116;
            FontSize = 13;
            Padding = new Thickness(9, 8, 4, 8);
            BorderThickness = new Thickness(0);
            Background = Brushes.Transparent;
            SetResourceReference(ForegroundProperty, "TextBrush");
            SetResourceReference(CaretBrushProperty, "TextBrush");
            SetResourceReference(SelectionBrushProperty, "SelectionBrush");
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            AcceptsReturn = true;
            var paragraph = new Style(typeof(Paragraph));
            paragraph.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
            Resources[typeof(Paragraph)] = paragraph;
            CommandManager.AddPreviewExecutedHandler(this, (sender, args) =>
            {
                var command = args.Command as RoutedCommand;
                if (command != null && command.OwnerType == typeof(EditingCommands) &&
                    (command.Name.StartsWith("Toggle", StringComparison.Ordinal) ||
                     command.Name.StartsWith("Align", StringComparison.Ordinal) ||
                     command.Name.StartsWith("Increase", StringComparison.Ordinal) ||
                     command.Name.StartsWith("Decrease", StringComparison.Ordinal)))
                    args.Handled = true;
            });
        }

        public string Text
        {
            get
            {
                // Exclude only the implicit final paragraph break, including when
                // the user intentionally left one or more empty lines at the end.
                var last = Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
                return new TextRange(Document.ContentStart, last).Text;
            }
            set
            {
                // Replacing the entire document consumes its last paragraph marker.
                string text = (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
                new TextRange(Document.ContentStart, Document.ContentEnd).Text = text + "\r\n";
            }
        }

        public int CaretIndex
        {
            get { return new TextRange(Document.ContentStart, CaretPosition).Text.Length; }
        }

        public void MoveToEnd()
        {
            CaretPosition = Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        }

        public void ReplaceMention(int prefixLength, string replacement)
        {
            // A mention is always at the beginning of the first paragraph.
            var start = Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            var range = new TextRange(start, CaretPosition);
            if (range.Text.Length != prefixLength) return;
            range.Text = replacement;
            CaretPosition = range.End;
        }
    }
}
