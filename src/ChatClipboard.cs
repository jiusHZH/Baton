using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace CollaborationChatPreview
{
    internal static class ChatClipboard
    {
        internal const string OriginalFormat = "CollaborationChat.MarkdownSource";

        public static bool CopyMessage(string source, TextBoxBase reader)
        {
            if (string.IsNullOrEmpty(source)) return false;
            DataObject data = MessageData(source, reader);
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Clipboard.SetDataObject(data, true);
                    return true;
                }
                catch (ExternalException)
                {
                    if (attempt < 4) System.Threading.Thread.Sleep(20);
                }
            }
            return false;
        }

        public static bool CopyText(string text)
        {
            if (text == null) return false;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    Clipboard.SetText(text);
                    return true;
                }
                catch (ExternalException)
                {
                    if (attempt < 4) System.Threading.Thread.Sleep(20);
                }
            }
            return false;
        }

        internal static DataObject MessageData(string source, TextBoxBase reader)
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, source);
            data.SetData(OriginalFormat, source, false);
            var rich = reader as RichTextBox;
            if (rich != null)
            {
                var range = new TextRange(rich.Document.ContentStart, rich.Document.ContentEnd);
                using (var buffer = new MemoryStream())
                {
                    try
                    {
                        range.Save(buffer, DataFormats.Rtf);
                        data.SetData(DataFormats.Rtf, Encoding.ASCII.GetString(buffer.ToArray()));
                    }
                    catch (Exception error)
                    {
                        if (error is OutOfMemoryException || error is StackOverflowException) throw;
                    }
                }
            }
            return data;
        }

        public static bool WholeMessageSelected(TextBoxBase reader)
        {
            var plain = reader as TextBox;
            if (plain != null) return plain.SelectionLength > 0 && plain.SelectionLength == plain.Text.Length;
            var rich = reader as RichTextBox;
            if (rich == null || rich.Selection == null || rich.Selection.IsEmpty) return false;
            if (rich.Selection.Start.CompareTo(rich.Document.ContentStart) == 0
                && rich.Selection.End.CompareTo(rich.Document.ContentEnd) == 0)
                return true;
            var whole = new TextRange(rich.Document.ContentStart, rich.Document.ContentEnd);
            return string.Equals(whole.Text.TrimEnd('\r', '\n'), rich.Selection.Text.TrimEnd('\r', '\n'), StringComparison.Ordinal);
        }

        public static void PasteOriginal(object sender, DataObjectPastingEventArgs args)
        {
            if (args == null || args.IsDragDrop) return;
            var composer = sender as TextBox;
            if (composer == null || composer.IsReadOnly) return;
            string original = null;
            try
            {
                if (!args.DataObject.GetDataPresent(OriginalFormat, false)) return;
                original = args.DataObject.GetData(OriginalFormat, false) as string;
            }
            catch (ExternalException)
            {
                return;
            }
            if (original == null) return;
            args.CancelCommand();
            composer.SelectedText = original;
            composer.CaretIndex = composer.SelectionStart + composer.SelectionLength;
            composer.SelectionLength = 0;
        }
    }
}
