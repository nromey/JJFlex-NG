using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// A navigable list of keys and what they do: one row per key, the list
    /// announces its count and position, and a letter jumps to the next row
    /// that starts with it. Serves the per-field Home help
    /// (<c>MainWindow.DisplayHelp</c>) and, since Sprint 44 Track K, the JJ
    /// key layer lists (<see cref="KeyLayerHelp"/>).
    /// </summary>
    public partial class ShowHelpDialog : JJFlexDialog
    {
        /// <summary>
        /// Legacy: pre-formatted help text. If set, each line becomes a ListBox item.
        /// </summary>
        public string HelpText { get; set; } = "";

        /// <summary>
        /// Structured help items: list of (key, description) pairs.
        /// If set, these are used instead of HelpText.
        /// </summary>
        public List<(string key, string description)>? HelpItems { get; set; }

        /// <summary>
        /// Title line shown as the first (non-selectable) item.
        /// </summary>
        public string HelpTitle { get; set; } = "";

        /// <summary>
        /// A sentence shown as the list's LAST row, after the keys: where a
        /// layer names the keys this radio cannot use (#741). Null, no row.
        /// </summary>
        public string? ClosingLine { get; set; }

        /// <summary>
        /// An optional second button beside Close — the door from a narrow
        /// surface to a wider one ("Explore the JJ key" from a layer's list).
        /// Underscore marks the access key. No label, no button.
        /// </summary>
        public string? SecondaryActionLabel { get; set; }

        /// <summary>
        /// What the second button does. Runs AFTER this dialog has closed and
        /// the queue has drained, the Command Finder's own deferral, so the
        /// next surface opens on a settled focus rather than mid-teardown.
        /// </summary>
        public Action? SecondaryAction { get; set; }

        /// <summary>
        /// A layer's key list (#158), in place of <see cref="HelpItems"/>: it
        /// brings its own rows and answers every key, so this window's letter
        /// jump, which the per-field Home help keeps, is not used.
        /// </summary>
        public LayerKeyList? KeyList { get; set; }

        public ShowHelpDialog()
        {
            InitializeComponent();
            ResizeMode = ResizeMode.CanResizeWithGrip;
            KeyHelpSurfaces.Attach(this);
            // Tab can leave the list on one of its buttons. Ctrl+J still
            // hands off there, and the window class handles Tune first.
            PreviewKeyDown += (_, e) =>
            {
                if (e.Handled || KeyList is not { RunsKeys: true } list || HelpListBox.IsKeyboardFocusWithin) return;
                var chord = WpfKeyConverter.ToWinFormsKeys(e);
                if (chord == (System.Windows.Forms.Keys.J | System.Windows.Forms.Keys.Control)) KeyListKey(list, e);
            };
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (KeyList != null) ShowKeyList(KeyList);
            if (HelpListBox.Items.Count == 0)
            {
                if (HelpItems != null && HelpItems.Count > 0)
                {
                    // Structured mode: title + key-description pairs
                    if (!string.IsNullOrEmpty(HelpTitle))
                        HelpListBox.Items.Add(HelpTitle);

                    foreach (var (key, desc) in HelpItems)
                    {
                        string item = $"{key,-16} {desc}";
                        HelpListBox.Items.Add(item);
                    }

                    if (!string.IsNullOrWhiteSpace(ClosingLine))
                        HelpListBox.Items.Add(ClosingLine);
                }
                else if (!string.IsNullOrEmpty(HelpText))
                {
                    // Legacy mode: split pre-formatted text into lines
                    var lines = HelpText.Split('\n');
                    foreach (var line in lines)
                    {
                        string trimmed = line.TrimEnd('\r');
                        if (!string.IsNullOrEmpty(trimmed))
                            HelpListBox.Items.Add(trimmed);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(SecondaryActionLabel))
            {
                SecondaryButton.Content = SecondaryActionLabel;
                string plain = SecondaryActionLabel.Replace("_", "");
                AutomationProperties.SetName(SecondaryButton, plain);
                int idx = SecondaryActionLabel.IndexOf('_');
                if (idx >= 0 && idx < SecondaryActionLabel.Length - 1)
                {
                    string combo = "Alt+" + char.ToUpperInvariant(SecondaryActionLabel[idx + 1]);
                    AutomationProperties.SetAccessKey(SecondaryButton, combo);
                    AutomationProperties.SetAcceleratorKey(SecondaryButton, combo);
                }
                SecondaryButton.Visibility = Visibility.Visible;
            }

            // Focus and select first actionable item
            if (HelpListBox.Items.Count > 0)
            {
                int startIndex = string.IsNullOrEmpty(HelpTitle) ? 0 : (HelpListBox.Items.Count > 1 ? 1 : 0);
                HelpListBox.SelectedIndex = startIndex;
                // On the selected row, not the list itself, so the reader
                // lands on the first key; the same place FocusFirstControl
                // puts it once the window has rendered.
                ListNaming.FocusRow(HelpListBox, startIndex);
            }

            // Set accessible name to include item count. A key list counts its
            // keys, so this agrees with the title when a closing sentence is
            // the last row.
            AutomationProperties.SetName(HelpListBox,
                $"Key commands, {KeyList?.KeyCount ?? HelpListBox.Items.Count} items");
        }

        private void ShowKeyList(LayerKeyList list)
        {
            var view = new ListCollectionView(list.Rows.ToList());
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(LayerKeyRow.GroupName)));
            HelpListBox.ItemTemplate = (DataTemplate)Resources["KeyRowTemplate"];
            HelpListBox.ItemContainerStyle = (Style)Resources["KeyRowContainer"];
            HelpListBox.GroupStyle.Add((GroupStyle)Resources["KeyGroupStyle"]);
            // A letter belongs to the layer. The JJ key's own list has no layer
            // behind it, so there a letter finds a row by its name.
            HelpListBox.IsTextSearchEnabled = !list.RunsKeys;
            TextSearch.SetTextPath(HelpListBox, nameof(LayerKeyRow.Name));
            HelpListBox.ItemsSource = view;
            HelpListBox.SelectionChanged += (_, _) =>
            {
                if (HelpListBox.SelectedIndex >= 0 && HelpListBox.SelectedIndex != list.Index)
                    list.Index = HelpListBox.SelectedIndex;
            };
            // How the list works, where a reader finds it on arriving in the
            // list. H says it again.
            AutomationProperties.SetHelpText(HelpListBox, list.HowItWorks);
        }

        private void KeyListKey(LayerKeyList list, KeyEventArgs e)
        {
            switch (list.Press(WpfKeyConverter.ToWinFormsKeys(e), e.IsRepeat))
            {
                case LayerKeyList.Answer.LeaveAlone:
                    return;
                case LayerKeyList.Answer.Move:
                    HelpListBox.SelectedIndex = list.Index;
                    HelpListBox.ScrollIntoView(HelpListBox.SelectedItem);
                    ListNaming.FocusRow(HelpListBox, list.Index);
                    break;
                case LayerKeyList.Answer.Close:
                    Close();
                    break;
                case LayerKeyList.Answer.CloseToExplorer:
                    CloseThenSecondaryAction();
                    break;
            }
            e.Handled = true;
        }

        /// <summary>
        /// Focus starts on the list's selected row, the first key, when the
        /// list has rows, as <see cref="OnLoaded"/> puts it (#1018 item 3,
        /// ruled 2026-11-09: focus on the first key, Tab still reaches the
        /// buttons). The base class moves focus to the first control in tab
        /// order again once the window has rendered, and the buttons come
        /// first, so without this the operator arrived on the secondary button
        /// ("Explore the JJ key") on a layer's list, or on Close where there is
        /// no secondary button, the per-field Home help (#996, as #935 fixed
        /// the Command Finder). An empty list leaves the base's choice.
        /// </summary>
        protected override void FocusFirstControl()
        {
            if (HelpListBox.Items.Count > 0) ListNaming.FocusRow(HelpListBox, HelpListBox.SelectedIndex);
            else base.FocusFirstControl();
        }

        /// <summary>
        /// A plain letter or digit jumps to the next row that starts with it,
        /// wrapping — the way a Windows list answers a keypress, and every row
        /// here starts with its key. The per-field Home help only: a layer's
        /// key list answers its own keys (<see cref="LayerKeyList"/>).
        /// </summary>
        private void HelpListBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (KeyList != null) { KeyListKey(KeyList, e); return; }
            if (Keyboard.Modifiers != ModifierKeys.None && Keyboard.Modifiers != ModifierKeys.Shift) return;
            var raw = e.Key == Key.System ? e.SystemKey : e.Key;
            char letter;
            if (raw >= Key.A && raw <= Key.Z) letter = (char)('A' + (raw - Key.A));
            else if (raw >= Key.D0 && raw <= Key.D9) letter = (char)('0' + (raw - Key.D0));
            else return;

            int count = HelpListBox.Items.Count;
            if (count == 0) { e.Handled = true; return; }
            int start = HelpListBox.SelectedIndex;
            for (int step = 1; step <= count; step++)
            {
                int i = ((start < 0 ? -1 : start) + step) % count;
                string text = HelpListBox.Items[i]?.ToString() ?? "";
                if (text.Length > 0 && char.ToUpperInvariant(text[0]) == letter)
                {
                    HelpListBox.SelectedIndex = i;
                    HelpListBox.ScrollIntoView(HelpListBox.Items[i]);
                    if (HelpListBox.ItemContainerGenerator.ContainerFromIndex(i) is UIElement row)
                        row.Focus();
                    break;
                }
            }
            e.Handled = true;
        }

        private void SecondaryButton_Click(object sender, RoutedEventArgs e) => CloseThenSecondaryAction();

        private void CloseThenSecondaryAction()
        {
            var action = SecondaryAction;
            Close();
            if (action != null)
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, action);
        }
    }
}
