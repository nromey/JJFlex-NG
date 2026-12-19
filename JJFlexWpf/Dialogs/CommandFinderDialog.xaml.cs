using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace JJFlexWpf.Dialogs
{
    /// <summary>
    /// Represents a command entry for the command finder.
    /// </summary>
    public class CommandFinderItem
    {
        public string Description { get; set; } = "";
        public string KeyDisplay { get; set; } = "";
        public string Scope { get; set; } = "";
        public string Group { get; set; } = "";
        public string? MenuText { get; set; }
        public string[]? Keywords { get; set; }
        /// <summary>Opaque reference back to the original command for execution.</summary>
        public object? Tag { get; set; }

        /// <summary>Screen reader reads this — must be meaningful, not the class name.</summary>
        public override string ToString() =>
            string.IsNullOrEmpty(KeyDisplay) ? Description : $"{Description}, {KeyDisplay}";
    }

    public partial class CommandFinderDialog : JJFlexDialog
    {
        /// <summary>
        /// Returns all available commands. Set before showing.
        /// </summary>
        public Func<List<CommandFinderItem>>? GetCommands { get; set; }

        /// <summary>
        /// Called to execute a command. Receives the Tag from CommandFinderItem.
        /// </summary>
        public Action<object>? ExecuteCommand { get; set; }

        /// <summary>
        /// Optional delegate to speak text for screen readers.
        /// </summary>
        public Action<string>? SpeakText { get; set; }

        /// <summary>
        /// Current UI mode name ("Classic", "Modern", or "Logging").
        /// Used for scope filtering — only shows commands relevant to the current mode.
        /// </summary>
        public string CurrentMode { get; set; } = "Modern";

        private List<CommandFinderItem> _allCommands = new();

        public CommandFinderDialog()
        {
            InitializeComponent();
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Loaded += OnLoaded;

            // F1 inside the Command Finder opens the Command Finder's own help
            // page. Without this, F1 fell through to the global handler and
            // opened the help book at its cover — the one dialog whose whole
            // job is discoverability had no discoverable help of its own (#40).
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.F1)
                {
                    HelpLauncher.ShowHelp("CommandFinder");
                    e.Handled = true;
                }
            };
        }

        private const string AllCategories = "All";

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _allCommands = GetCommands?.Invoke() ?? new();

            // Populate category combo from distinct Group values
            var groups = _allCommands
                .Select(c => c.Group)
                .Where(g => !string.IsNullOrEmpty(g))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
                .ToList();
            groups.Insert(0, AllCategories);

            // Selecting the first category fires SelectionChanged, which would
            // filter and speak the count; the explicit pass below speaks it
            // again. Opening the finder said "320 results" twice. Populating
            // is not a choice the operator made, so it filters nothing: the
            // one pass below is the only count said on open.
            _populatingCategories = true;
            try
            {
                CategoryCombo.ItemsSource = groups;
                CategoryCombo.SelectedIndex = 0;
            }
            finally
            {
                _populatingCategories = false;
            }

            FilterResults("");
            SearchBox.Focus();
        }

        private bool _populatingCategories;

        /// <summary>
        /// Focus starts in the search box, as the help page promises: the
        /// finder is opened to type into. The base class moves focus to the
        /// first control in tab order, once at Loaded and again at
        /// ContentRendered, and the Category combo comes first, so without
        /// this the ContentRendered pass undid <see cref="OnLoaded"/>'s
        /// <c>SearchBox.Focus()</c> and the operator arrived on the combo.
        /// </summary>
        protected override void FocusFirstControl()
        {
            SearchBox.Focus();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterResults(SearchBox.Text.Trim());
        }

        private void FilterResults(string query)
        {
            bool showAll = ShowAllScopesCheckBox.IsChecked == true;
            var selectedCategory = CategoryCombo.SelectedItem as string ?? AllCategories;
            var filtered = _allCommands
                .Where(c => (showAll || ScopeVisible(c.Scope))
                         && (selectedCategory == AllCategories ||
                             string.Equals(c.Group, selectedCategory, StringComparison.OrdinalIgnoreCase))
                         && (string.IsNullOrEmpty(query) || MatchesQuery(c, query)))
                .ToList();
            filtered = PhraseMatchesFirst(filtered, query);

            ResultsListView.ItemsSource = filtered;
            ResultCountLabel.Text = $"{filtered.Count} commands";
            SpeakText?.Invoke($"{filtered.Count} results");
        }

        /// <summary>
        /// Filter when dropdown closes (selection committed via dropdown).
        /// </summary>
        private void CategoryCombo_SelectionCommitted(object? sender, EventArgs e)
        {
            if (_allCommands.Count > 0)
                FilterResults(SearchBox.Text.Trim());
        }

        /// <summary>
        /// Also filter when selection changes on a closed combo (arrow keys without opening dropdown).
        /// Skip if dropdown is open — DropDownClosed handles that case.
        /// </summary>
        private void CategoryCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_allCommands.Count > 0 && !CategoryCombo.IsDropDownOpen && !_populatingCategories)
                FilterResults(SearchBox.Text.Trim());
        }

        private bool ScopeVisible(string scope)
        {
            return CurrentMode switch
            {
                "Classic" => scope is "Global" or "Radio" or "Classic",
                "Modern" => scope is "Global" or "Radio" or "Modern",
                "Logging" => scope is "Global" or "Logging",
                _ => true
            };
        }

        private void OnScopeFilterChanged(object sender, RoutedEventArgs e)
        {
            // Only filter if already loaded (checkbox fires during init too)
            if (_allCommands.Count > 0)
            {
                // #128 sweep audit (2026-08-21): operator-facing boolean
                // answers back. Inside the loaded guard so the init-time
                // firing this comment already knew about stays silent.
                EarconPlayer.ToggleTone(ShowAllScopesCheckBox.IsChecked == true);
                FilterResults(SearchBox.Text.Trim());
            }
        }

        /// <summary>
        /// A row is found when EVERY word of the query is in one of its fields
        /// (the description, the group, the menu text or a keyword); each word
        /// may be in a different field. So "go home" finds the row whose
        /// keywords are "go" and "home", which a whole-phrase match missed. A
        /// one-word query is the whole phrase, so it is matched as it always was.
        /// </summary>
        private static bool MatchesQuery(CommandFinderItem item, string query)
        {
            var words = QueryWords(query);
            if (words.Length <= 1) return MatchesPhrase(item, query);
            foreach (var word in words)
            {
                if (!MatchesPhrase(item, word)) return false;
            }
            return true;
        }

        private static string[] QueryWords(string query) =>
            (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>
        /// The rows whose fields hold the whole query as typed come first, in
        /// their own order, then the rows that hold its words separately. A
        /// one-word query changes nothing: every row it finds holds the phrase.
        /// </summary>
        private static List<CommandFinderItem> PhraseMatchesFirst(List<CommandFinderItem> rows, string query)
        {
            if (QueryWords(query).Length <= 1) return rows;
            return rows.OrderBy(r => MatchesPhrase(r, query) ? 0 : 1).ToList();   // a stable sort
        }

        /// <summary>The whole query as one substring of any one field.</summary>
        private static bool MatchesPhrase(CommandFinderItem item, string query)
        {
            var q = query.ToLowerInvariant();
            if (item.Description.ToLowerInvariant().Contains(q)) return true;
            if (item.Group.ToLowerInvariant().Contains(q)) return true;
            if (item.MenuText?.ToLowerInvariant().Contains(q) == true) return true;
            if (item.Keywords != null)
            {
                foreach (var kw in item.Keywords)
                {
                    if (kw.ToLowerInvariant().Contains(q)) return true;
                }
            }
            return false;
        }

        private void ResultsListView_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ExecuteSelectedCommand();
                e.Handled = true;
            }
        }

        /// <summary>
        /// Allow Enter from the SearchBox to activate the first / selected
        /// result without making the user Tab into the ListView. Focus lands
        /// on SearchBox by default at OnLoaded, so without this Enter on the
        /// SearchBox does nothing — surprising and frustrating.
        /// </summary>
        private void SearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                // If no row is selected, pick the first row before activating.
                if (ResultsListView.SelectedItem == null && ResultsListView.Items.Count > 0)
                    ResultsListView.SelectedIndex = 0;
                ExecuteSelectedCommand();
                e.Handled = true;
            }
        }

        private void ResultsListView_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            ExecuteSelectedCommand();
        }

        private void ExecuteSelectedCommand()
        {
            if (ResultsListView.SelectedItem is not CommandFinderItem item) return;
            if (item.Tag == null) return;
            // Capture the tag and execute callback before Close — those refs
            // need to survive past the dialog's destruction.
            var tag = item.Tag;
            var execute = ExecuteCommand;
            Close();
            // Defer the actual command invocation until after the dialog has
            // fully closed and focus has returned to the main window. Without
            // this deferral, ExecuteCommand fires while the dialog is still
            // mid-shutdown, which can race UI state and (per Noel's report
            // 2026-04-24) leave the application in a state where subsequent
            // Enter or Escape don't dismiss anything and the app must be
            // killed via Task Manager. ApplicationIdle priority guarantees we
            // run after every other queued WPF work, including the dialog's
            // own teardown messages.
            if (execute != null)
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                    new Action(() => execute(tag)));
            }
        }
    }
}
