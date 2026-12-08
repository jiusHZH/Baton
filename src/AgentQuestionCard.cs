using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CollaborationChatPreview
{
    internal sealed class AgentQuestionCard : Border
    {
        private readonly List<QuestionField> fields = new List<QuestionField>();
        private readonly StackPanel body = new StackPanel();
        private readonly Button submit;
        private readonly Button decline;
        private readonly TextBlock error;
        private bool submitting;
        public const double PreferredWidth = 410;

        public string RequestId { get; private set; }
        public string RunId { get; private set; }

        public AgentQuestionCard(string id, string run, string prompt, IEnumerable<IDictionary<string, object>> items,
            Action<string, Dictionary<string, string[]>> respond)
        {
            RequestId = id;
            RunId = run;
            MaxWidth = PreferredWidth;
            HorizontalAlignment = HorizontalAlignment.Left;
            Margin = new Thickness(0, 5, 0, 9);
            Padding = new Thickness(14, 11, 14, 12);
            CornerRadius = new CornerRadius(10);
            BorderThickness = new Thickness(2, 1, 1, 1);
            SetResourceReference(BackgroundProperty, "InputBrush");
            SetResourceReference(BorderBrushProperty, "MainOutlineBrush");
            AutomationProperties.SetName(this, "Agent 提问");
            AutomationProperties.SetAutomationId(this, "AgentQuestionCard");
            Child = body;

            var heading = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var icon = UiIcons.Icon("question", 14, "TransferBrush", 1.9);
            icon.Margin = new Thickness(0, 0, 7, 0);
            heading.Children.Add(icon);
            heading.Children.Add(Label("Agent 提问", "TransferBrush", 11.5, true));
            body.Children.Add(heading);

            if (!string.IsNullOrWhiteSpace(prompt))
                body.Children.Add(Label(prompt, "TextBrush", 13, true));

            foreach (var item in items)
            {
                var field = new QuestionField(item, RefreshSubmit);
                fields.Add(field);
                body.Children.Add(field.Container);
            }

            error = Label("", "ErrorBrush", 11.5);
            error.Visibility = Visibility.Collapsed;
            error.Margin = new Thickness(0, 7, 0, 0);
            error.SetValue(AutomationProperties.LiveSettingProperty, AutomationLiveSetting.Polite);
            body.Children.Add(error);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 11, 0, 0)
            };
            decline = ButtonFor("跳过", "QuietButton");
            submit = ButtonFor("提交答案", "AccentButton");
            submit.Margin = new Thickness(6, 0, 0, 0);
            decline.Click += (sender, args) => Send("decline", respond);
            submit.Click += (sender, args) => Send("submit", respond);
            actions.Children.Add(decline);
            actions.Children.Add(submit);
            body.Children.Add(actions);
            RefreshSubmit();
        }

        private static Button ButtonFor(string label, string style)
        {
            var button = new Button { Content = label, MinHeight = 29, Padding = new Thickness(10, 4, 10, 4) };
            button.SetResourceReference(StyleProperty, style);
            return button;
        }

        private static TextBlock Label(string text, string brush, double size, bool emphasis = false)
        {
            var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
            if (emphasis) label.FontWeight = FontWeights.SemiBold;
            label.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return label;
        }

        private void RefreshSubmit()
        {
            if (submit != null) submit.IsEnabled = !submitting && fields.All(field => field.IsValid);
        }

        public void ShowError(string message)
        {
            submitting = false;
            foreach (QuestionField field in fields) field.Container.IsEnabled = true;
            decline.IsEnabled = true;
            submit.Content = "提交答案";
            error.Text = message ?? "无法提交答案，请重试。";
            error.Visibility = Visibility.Visible;
            RefreshSubmit();
        }

        private void Send(string action, Action<string, Dictionary<string, string[]>> respond)
        {
            if (submitting || (action == "submit" && !submit.IsEnabled)) return;
            var answers = new Dictionary<string, string[]>(StringComparer.Ordinal);
            if (action == "submit")
                foreach (QuestionField field in fields)
                {
                    string[] values = field.Values();
                    if (values.Length != 0 || field.IncludeEmpty) answers[field.Id] = values;
                }
            submitting = true;
            foreach (QuestionField field in fields) field.Container.IsEnabled = false;
            error.Visibility = Visibility.Collapsed;
            decline.IsEnabled = false;
            submit.Content = action == "submit" ? "提交中…" : "跳过中…";
            RefreshSubmit();
            respond(action, answers);
        }

        private static object Get(IDictionary<string, object> bag, string key)
        {
            object value;
            return bag.TryGetValue(key, out value) ? value : null;
        }

        private static string ToValue(object value)
        {
            if (value is bool) return (bool)value ? "true" : "false";
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private sealed class QuestionField
        {
            private readonly string kind;
            private readonly bool required;
            private readonly Action onChange;
            private readonly string group = Guid.NewGuid().ToString("N");
            private readonly List<KeyValuePair<ToggleButton, string>> choices = new List<KeyValuePair<ToggleButton, string>>();
            private FrameworkElement otherInput;
            private Func<string> readInput;
            private Func<string> readOtherInput;
            private ToggleButton other;
            private readonly bool secret;

            public string Id { get; private set; }
            public StackPanel Container { get; private set; }
            public bool IncludeEmpty { get; private set; }
            public bool IsValid
            {
                get
                {
                    string[] values = Values();
                    return (!required || IncludeEmpty || values.Length != 0)
                        && (other == null || other.IsChecked != true || !string.IsNullOrWhiteSpace(readOtherInput()))
                        && (readInput == null || string.IsNullOrWhiteSpace(readInput()) || values.Length != 0);
                }
            }

            public QuestionField(IDictionary<string, object> item, Action onChange)
            {
                Id = Get(item, "id") as string;
                kind = Get(item, "kind") as string;
                required = Equals(Get(item, "required"), true);
                IncludeEmpty = required && kind == "multichoice"
                    && Convert.ToDouble(Get(item, "minItems") ?? 0, CultureInfo.InvariantCulture) <= 0;
                secret = Equals(Get(item, "secret"), true);
                this.onChange = onChange;
                Container = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
                string label = Get(item, "label") as string ?? Id;
                Container.Children.Add(Label(label + (required ? " *" : ""), "TextBrush", 12.5, true));
                string description = Get(item, "description") as string;
                if (!string.IsNullOrWhiteSpace(description))
                {
                    var detail = Label(description, "MutedBrush", 11.5);
                    detail.Margin = new Thickness(0, 2, 0, 0);
                    Container.Children.Add(detail);
                }

                object initial = Get(item, "defaultValue");
                var list = initial as IEnumerable;
                var defaults = new HashSet<string>(list != null && !(initial is string)
                    ? list.Cast<object>().Select(ToValue)
                    : initial == null ? Enumerable.Empty<string>() : new[] { ToValue(initial) }, StringComparer.Ordinal);
                if (kind == "boolean")
                {
                    AddChoice("true", "是", null, defaults.Contains("true"));
                    AddChoice("false", "否", null, defaults.Contains("false"));
                }
                else if (kind == "choice" || kind == "multichoice")
                {
                    var options = Get(item, "options") as IEnumerable;
                    if (options != null)
                        foreach (var option in options.OfType<IDictionary<string, object>>())
                        {
                            string value = Get(option, "value") as string;
                            if (value != null)
                                AddChoice(value, Get(option, "label") as string ?? value,
                                    Get(option, "description") as string, defaults.Contains(value));
                        }
                    if (Equals(Get(item, "allowOther"), true))
                    {
                        other = AddChoice(null, "其他", null, false);
                        otherInput = NewInput(label + " · 其他", "", out readOtherInput);
                        otherInput.Visibility = Visibility.Collapsed;
                        Container.Children.Add(otherInput);
                    }
                }
                else
                {
                    Container.Children.Add(NewInput(label, defaults.FirstOrDefault(), out readInput));
                }
            }

            private Control NewInput(string label, string text, out Func<string> read)
            {
                Control editor;
                if (secret)
                {
                    var password = new PasswordBox { MaxLength = 4000 };
                    password.PasswordChanged += (sender, args) => onChange();
                    read = () => password.Password;
                    editor = password;
                }
                else
                {
                    var box = new TextBox
                    {
                        Text = text ?? "", MaxLength = 4000, TextWrapping = TextWrapping.Wrap, MaxHeight = 104,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, AcceptsReturn = kind == "text"
                    };
                    box.SetResourceReference(StyleProperty, "EditorTextBox");
                    box.TextChanged += (sender, args) => onChange();
                    read = () => box.Text;
                    editor = box;
                }
                editor.MinHeight = 30;
                editor.Margin = new Thickness(0, 5, 0, 0);
                editor.Padding = new Thickness(7, 4, 7, 4);
                editor.BorderThickness = new Thickness(1);
                editor.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
                editor.SetResourceReference(Control.BorderBrushProperty, "LineBrush");
                editor.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                AutomationProperties.SetName(editor, label);
                return editor;
            }

            private ToggleButton AddChoice(string value, string caption, string description, bool selected)
            {
                ToggleButton option = kind == "multichoice"
                    ? (ToggleButton)new CheckBox()
                    : new RadioButton { GroupName = group };
                option.SetResourceReference(StyleProperty, "AgentQuestionChoice");
                if (kind == "multichoice") option.Tag = "multiple";
                var rowText = new StackPanel();
                rowText.Children.Add(Label(caption, "TextBrush", 12));
                if (!string.IsNullOrWhiteSpace(description))
                {
                    var detail = Label(description, "MutedBrush", 11.3);
                    detail.Margin = new Thickness(0, 2, 0, 0);
                    rowText.Children.Add(detail);
                }
                option.Content = rowText;
                option.Padding = new Thickness(7, 5, 7, 5);
                option.IsChecked = selected;
                option.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                option.VerticalContentAlignment = VerticalAlignment.Center;
                AutomationProperties.SetName(option, caption);
                var row = new Border
                {
                    Child = option, MinHeight = 30, Margin = new Thickness(0, 4, 0, 0),
                    CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1)
                };
                EventHandler sync = (sender, args) =>
                {
                    row.SetResourceReference(BackgroundProperty, option.IsChecked == true ? "AccentSubtleBrush" : "PanelBrush");
                    row.SetResourceReference(BorderBrushProperty, option.IsChecked == true ? "MainOutlineBrush" : "LineBrush");
                };
                sync(null, EventArgs.Empty);
                option.Checked += (sender, args) => { sync(sender, args); ChoiceChanged(); };
                option.Unchecked += (sender, args) => { sync(sender, args); ChoiceChanged(); };
                Container.Children.Add(row);
                if (value != null) choices.Add(new KeyValuePair<ToggleButton, string>(option, value));
                return option;
            }

            private void ChoiceChanged()
            {
                if (otherInput != null) otherInput.Visibility = other.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                onChange();
            }

            public string[] Values()
            {
                if (readInput == null)
                {
                    var values = choices.Where(pair => pair.Key.IsChecked == true).Select(pair => pair.Value).ToList();
                    if (other != null && other.IsChecked == true && !string.IsNullOrWhiteSpace(readOtherInput()))
                        values.Add(readOtherInput().Trim());
                    return values.ToArray();
                }
                string text = readInput();
                if (string.IsNullOrWhiteSpace(text)) return new string[0];
                if (kind == "integer" || kind == "number")
                {
                    double number;
                    if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out number)
                         && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                        || double.IsNaN(number) || double.IsInfinity(number) || (kind == "integer" && Math.Truncate(number) != number))
                        return new string[0];
                    text = number.ToString("R", CultureInfo.InvariantCulture);
                }
                return new[] { text };
            }
        }
    }
}
