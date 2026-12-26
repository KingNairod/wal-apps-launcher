using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Launchpad
{
    public partial class MainWindow : Window
    {
        private const double TileWidth = 140; // 128 tile + 2 x 6 margin

        private List<AppItem> _all;
        private List<AppItem> _shown = new();
        private bool _hidden = true;
        private bool _quitting;
        private bool _refreshing;
        private DateTime _lastHidden = DateTime.MinValue;
        private int _iconSize;
        private bool _dialogOpen;
        private readonly LaunchpadSettings _settings = LaunchpadSettings.Load();

        public const string MostUsed = "Most Used";

        public MainWindow()
        {
            InitializeComponent();
            ApplyBackground();

            _all = AppCatalog.Load();
            foreach (var app in _all) app.Category = Categories.For(app);
            SortAll();
            ApplyFilter();

            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
                NativeWindow.EnableBackdrop(hwnd);
            };

            // Keep the grid a whole number of tiles wide so sections line up and stay centered.
            Root.SizeChanged += (_, _) =>
            {
                int before = Columns();
                AppList.Width = Math.Max(TileWidth, Math.Floor(Root.ActualWidth / TileWidth) * TileWidth) + 4;
                // Most Used fills one row, so rebuild it if the row length changed.
                if (Columns() != before && SearchBox.Text.Length == 0) ApplyFilter();
            };

            Deactivated += (_, _) => HideLauncher();
            Closing += (_, e) =>
            {
                if (_quitting) return;
                e.Cancel = true;      // Alt+F4 just hides it; it keeps running for instant reopening.
                HideLauncher();
            };
            PreviewMouseLeftButtonDown += Window_PreviewMouseLeftButtonDown;
        }

        // ---- Show / hide (the app stays running between opens) -------------------

        public void ShowLauncher()
        {
            _hidden = false;
            Log.Trace("show: background");
            ApplyBackground();                                   // picks up a changed wallpaper
            Log.Trace("show: filter");
            if (SearchBox.Text.Length > 0) SearchBox.Clear();   // also re-filters
            else ApplyFilter();

            Log.Trace("show: handle");
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            NativeWindow.CoverMonitorUnderCursor(hwnd);
            Log.Trace("show: show");
            Show();
            Log.Trace("show: shown");
            Activate();
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
            Shade.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(80)));
            GetScrollViewer()?.ScrollToTop();   // always reopen at the top

            StartIconLoading(_all);
            RefreshCatalogInBackground();
        }

        public void HideLauncher()
        {
            if (_hidden || _quitting || _dialogOpen) return;
            _hidden = true;
            _lastHidden = DateTime.UtcNow;
            Hide();
        }

        /// <summary>Clicking the icon opens it, or closes it if it's already open.</summary>
        public void Toggle()
        {
            if (!_hidden) HideLauncher();
            // Clicking the taskbar icon while open first hides it (focus moves to the taskbar),
            // then the click arrives: don't reopen it straight away.
            else if ((DateTime.UtcNow - _lastHidden).TotalMilliseconds < 600) return;
            else ShowLauncher();
        }

        /// <summary>Started at sign-in: build everything off-screen so the first open is instant.</summary>
        public void Prewarm()
        {
            ShowActivated = false;
            ShowInTaskbar = false;
            Left = -32000;
            Top = -32000;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;
            Show();
            UpdateLayout();
            StartIconLoading(_all);
            Hide();
            _hidden = true;
            ShowActivated = true;
            ShowInTaskbar = true;
        }

        public void Quit()
        {
            _quitting = true;
            Close();
            Application.Current.Shutdown();
        }

        /// <summary>Picks up apps installed or removed since last time, without slowing the open.</summary>
        private void RefreshCatalogInBackground()
        {
            if (_refreshing) return;
            _refreshing = true;
            var thread = new Thread(() =>
            {
                try
                {
                    var fresh = AppCatalog.Load();
                    Dispatcher.BeginInvoke(() => MergeCatalog(fresh));
                }
                catch
                {
                    // Keep the current list.
                }
                finally
                {
                    _refreshing = false;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        private void MergeCatalog(List<AppItem> fresh)
        {
            var current = _all.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
            bool changed = fresh.Count != _all.Count || fresh.Any(f => !current.ContainsKey(f.Id) || current[f.Id].Name != f.Name);
            if (!changed) return;

            // Reuse existing entries so their icons don't reload.
            var merged = fresh.Select(f => current.TryGetValue(f.Id, out var existing) && existing.Name == f.Name ? existing : f).ToList();
            var added = merged.Where(a => a.Category == null).ToList();
            foreach (var app in added) app.Category = Categories.For(app);

            _all = merged;
            SortAll();
            if (SearchBox.Text.Length == 0) ApplyFilter();
            StartIconLoading(added);
        }

        // Category order first, then A-Z, so list order matches what's on screen.
        private void SortAll() =>
            _all = _all.OrderBy(a => Categories.Rank(a.Category))
                       .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                       .ToList();

        // ---- Search ----------------------------------------------------------

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

        private void ApplyFilter()
        {
            string q = SearchBox.Text.Trim();
            bool searching = q.Length > 0;
            Placeholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            _shown = !searching
                ? BuildBrowseList()
                : _all.Select(a => (app: a, score: Score(a, q)))
                      .Where(t => t.score > 0)
                      .OrderByDescending(t => t.score)
                      .ThenByDescending(t => Usage.Score(t.app.Id))   // equal matches: most used first
                      .ThenBy(t => t.app.Name, StringComparer.CurrentCultureIgnoreCase)
                      .Select(t => t.app)
                      .ToList();

            // Browsing shows sections; searching shows one ranked list (best match first).
            var view = new ListCollectionView(_shown);
            if (!searching) view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(AppItem.Category)));
            AppList.ItemsSource = view;

            var sections = Categories.Order.Where(c => _all.Any(a => a.Category == c)).ToList();
            if (!searching && _shown.Count > 0 && _shown[0].Category == MostUsed) sections.Insert(0, MostUsed);
            CategoryBar.ItemsSource = sections;
            CategoryBar.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            NoResults.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_shown.Count > 0)
            {
                AppList.SelectedItem = _shown[0];
                GetScrollViewer()?.ScrollToTop();
            }
        }

        /// <summary>All apps by section, with a "Most Used" row of copies on top.</summary>
        private List<AppItem> BuildBrowseList()
        {
            foreach (var a in _all) a.Mirror = null;
            if (!_settings.ShowMostUsed) return _all;

            var top = Usage.Top(_all, Columns());
            if (top.Count == 0) return _all;

            var copies = top.Select(a =>
            {
                var copy = new AppItem
                {
                    Name = a.Name, Id = a.Id, Initials = a.Initials, Target = a.Target,
                    Category = MostUsed, Original = a, IconRequested = true,
                };
                copy.Icon = a.Icon;
                a.Mirror = copy;     // icon loaded later on the original shows here too
                return copy;
            });
            return copies.Concat(_all).ToList();
        }

        /// <summary>How many tiles fit in one row.</summary>
        private int Columns()
        {
            double w = AppList.Width;
            if (double.IsNaN(w) || w <= TileWidth) return 8;
            return Math.Max(1, (int)((w - 4) / TileWidth));
        }

        private static readonly char[] WordSeparators = { ' ', '-', '_', '.', '(', ')', '&', '+', ':' };

        private static int Score(AppItem app, string query)
        {
            string name = app.Name;
            const StringComparison ic = StringComparison.OrdinalIgnoreCase;

            if (name.Equals(query, ic)) return 100;
            if (name.StartsWith(query, ic)) return 80;
            if (name.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(query, ic))) return 60;
            if (app.Initials.StartsWith(query, ic)) return 50;            // "vsc" -> Visual Studio Code
            if (name.Contains(query, ic)) return 40;

            var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length > 1 && terms.All(t => name.Contains(t, ic))) return 30;
            if (app.Category.StartsWith(query, ic)) return 10;            // "games" lists every game
            return 0;
        }

        // ---- Sections --------------------------------------------------------

        private void Category_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Content: string category }) return;
            var sv = GetScrollViewer();
            var group = FindVisualChildren<GroupItem>(AppList)
                .FirstOrDefault(g => g.DataContext is CollectionViewGroup cvg && Equals(cvg.Name, category));
            if (sv == null || group == null) return;

            double top = group.TranslatePoint(new Point(0, 0), sv).Y + sv.VerticalOffset;
            sv.ScrollToVerticalOffset(top);
            AppList.SelectedItem = _shown.FirstOrDefault(a => a.Category == category);
            SearchBox.Focus();
        }

        private void Item_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ListBoxItem { DataContext: AppItem tile } item) return;
            e.Handled = true;
            var app = tile.Original ?? tile;

            var menu = new ContextMenu { PlacementTarget = item };
            var moveTo = new MenuItem { Header = "Move to section" };
            foreach (var category in Categories.Order)
            {
                var choice = new MenuItem { Header = category, IsCheckable = true, IsChecked = category == app.Category };
                choice.Click += (_, _) => MoveApp(app, category);
                moveTo.Items.Add(choice);
            }
            menu.Items.Add(moveTo);

            if (Usage.Score(app.Id) > 0)
            {
                var forget = new MenuItem { Header = "Remove from Most Used" };
                forget.Click += (_, _) => { Usage.Forget(app.Id); ApplyFilter(); };
                menu.Items.Add(forget);
            }

            if (Categories.HasOverride(app))
            {
                var reset = new MenuItem { Header = "Reset to automatic section" };
                reset.Click += (_, _) => MoveApp(app, null);
                menu.Items.Add(reset);
            }

            if (app.Target != null)
            {
                menu.Items.Add(new Separator());
                var remove = new MenuItem { Header = "Remove from WAL" };
                remove.Click += (_, _) => RemoveCustomApp(app);
                menu.Items.Add(remove);
            }

            menu.Closed += (_, _) => SearchBox.Focus();
            menu.IsOpen = true;
        }

        private void MoveApp(AppItem app, string category)
        {
            Categories.SetOverride(app, category);
            app.Category = Categories.For(app);
            SortAll();
            ApplyFilter();
            AppList.SelectedItem = app;
            AppList.ScrollIntoView(app);
        }

        // ---- Added programs (.exe files Windows doesn't list) ----------------------

        private void ChooseAppToAdd()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Add a program to WAL",
                Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*",
                Multiselect = true,
                DereferenceLinks = false,   // keep a shortcut's own arguments and icon
            };

            bool? ok;
            _dialogOpen = true;      // don't hide when the dialog takes focus
            Topmost = false;
            try { ok = dialog.ShowDialog(this); }
            finally { Topmost = true; _dialogOpen = false; }

            Activate();
            SearchBox.Focus();
            if (ok != true) return;
            AskSectionAndAdd(dialog.FileNames, SettingsButton, PlacementMode.Bottom);
        }

        /// <summary>Asks which section the new program(s) go in, then adds them.</summary>
        private void AskSectionAndAdd(IEnumerable<string> paths, UIElement target, PlacementMode placement)
        {
            var fresh = new List<AppItem>();
            AppItem already = null;
            foreach (var raw in paths)
            {
                if (!CustomApps.IsSupported(raw)) continue;
                string path = Path.GetFullPath(raw);
                string name = Path.GetFileNameWithoutExtension(path);
                // Same file, or a shortcut to an app WAL already lists under that name.
                var existing = _all.FirstOrDefault(a => string.Equals(a.Id, path, StringComparison.OrdinalIgnoreCase)) ??
                               _all.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
                if (existing != null) { already ??= existing; continue; }
                if (fresh.Any(f => string.Equals(f.Id, path, StringComparison.OrdinalIgnoreCase))) continue;
                fresh.Add(CustomApps.ToItem(path));
            }

            if (fresh.Count == 0)
            {
                // Already in WAL (or not a program): just show it.
                if (already != null) ShowApp(already);
                return;
            }

            var menu = new ContextMenu { PlacementTarget = target, Placement = placement };
            string what = fresh.Count == 1 ? "\u201C" + fresh[0].Name + "\u201D" : fresh.Count + " programs";
            menu.Items.Add(new MenuItem { Header = "Add " + what + " to:", IsEnabled = false });
            var auto = new MenuItem { Header = "Let WAL choose" };
            auto.Click += (_, _) => AddCustomApps(fresh, null);
            menu.Items.Add(auto);
            menu.Items.Add(new Separator());
            foreach (var category in Categories.Order)
            {
                var choice = new MenuItem { Header = category };
                choice.Click += (_, _) => AddCustomApps(fresh, category);
                menu.Items.Add(choice);
            }
            menu.Closed += (_, _) => SearchBox.Focus();
            menu.IsOpen = true;
        }

        private void AddCustomApps(List<AppItem> items, string category)
        {
            foreach (var item in items)
            {
                CustomApps.Add(item.Target);
                if (category != null) Categories.SetOverride(item, category);
                item.Category = Categories.For(item);
                _all.Add(item);
            }
            SortAll();
            StartIconLoading(items);
            ShowApp(items[0]);
        }

        private void RemoveCustomApp(AppItem app)
        {
            CustomApps.Remove(app.Target);
            Usage.Forget(app.Id);
            if (Categories.HasOverride(app)) Categories.SetOverride(app, null);
            _all.Remove(app);
            ApplyFilter();
        }

        /// <summary>Clears the search and scrolls to an app.</summary>
        private void ShowApp(AppItem app)
        {
            if (SearchBox.Text.Length > 0) SearchBox.Clear();   // also re-filters
            else ApplyFilter();
            Dispatcher.BeginInvoke(() => Select(app), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>Programs dropped on WAL.exe (or passed to it) while it was already running.</summary>
        public void AddPending()
        {
            var paths = CustomApps.TakePending();
            if (paths.Count == 0) return;
            if (_hidden) ShowLauncher();
            // Wait until the window is on screen so the menu appears in the middle of it.
            Dispatcher.BeginInvoke(() => AskSectionAndAdd(paths, Root, PlacementMode.Center),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        private void Window_PreviewDragOver(object sender, DragEventArgs e)
        {
            e.Effects = DroppedPrograms(e).Any() ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_PreviewDrop(object sender, DragEventArgs e)
        {
            var paths = DroppedPrograms(e).ToList();
            e.Handled = true;
            if (paths.Count == 0) return;
            Activate();
            AskSectionAndAdd(paths, Root, PlacementMode.MousePoint);
        }

        private static IEnumerable<string> DroppedPrograms(DragEventArgs e) =>
            e.Data.GetData(DataFormats.FileDrop) is string[] files
                ? files.Where(CustomApps.IsSupported)
                : Enumerable.Empty<string>();

        // ---- Keyboard ----------------------------------------------------------

        private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    Launch(AppList.SelectedItem as AppItem ?? _shown.FirstOrDefault());
                    e.Handled = true;
                    break;
                case Key.Escape:
                    if (SearchBox.Text.Length > 0) SearchBox.Clear();
                    else HideLauncher();
                    e.Handled = true;
                    break;
                case Key.Q when (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                    Quit();       // fully exit; it starts again next time you click the icon
                    e.Handled = true;
                    break;
                case Key.Right: MoveIndex(1); e.Handled = true; break;
                case Key.Left: MoveIndex(-1); e.Handled = true; break;
                case Key.Down: MoveRow(+1, 1); e.Handled = true; break;
                case Key.Up: MoveRow(-1, 1); e.Handled = true; break;
                case Key.PageDown: MoveRow(+1, 4); e.Handled = true; break;
                case Key.PageUp: MoveRow(-1, 4); e.Handled = true; break;
            }
        }

        private void MoveIndex(int delta)
        {
            if (_shown.Count == 0) return;
            int i = Math.Max(0, _shown.IndexOf(AppList.SelectedItem as AppItem));
            Select(_shown[Math.Clamp(i + delta, 0, _shown.Count - 1)]);
        }

        // Up/down by what's actually on screen, since sections make rows uneven.
        private void MoveRow(int direction, int rows)
        {
            var tiles = FindVisualChildren<ListBoxItem>(AppList)
                .Where(t => t.DataContext is AppItem)
                .Select(t => (app: (AppItem)t.DataContext, pos: t.TranslatePoint(new Point(t.ActualWidth / 2, t.ActualHeight / 2), AppList)))
                .ToList();
            if (tiles.Count == 0) return;

            var current = tiles.FirstOrDefault(t => t.app == AppList.SelectedItem);
            if (current.app == null) { Select(tiles[0].app); return; }

            for (int r = 0; r < rows; r++)
            {
                var cur = current;
                var ahead = tiles.Where(t => direction > 0 ? t.pos.Y > cur.pos.Y + 20 : t.pos.Y < cur.pos.Y - 20).ToList();
                if (ahead.Count == 0) break;
                double rowY = direction > 0 ? ahead.Min(t => t.pos.Y) : ahead.Max(t => t.pos.Y);
                current = ahead.Where(t => Math.Abs(t.pos.Y - rowY) < 20)
                               .OrderBy(t => Math.Abs(t.pos.X - cur.pos.X))
                               .First();
            }
            Select(current.app);
        }

        private void Select(AppItem app)
        {
            AppList.SelectedItem = app;
            AppList.ScrollIntoView(app);
        }

        // ---- Mouse -------------------------------------------------------------

        private void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBoxItem { DataContext: AppItem app }) Launch(app);
        }

        // Clicking empty space closes the launcher, like macOS Launchpad.
        private void Window_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var hit = e.OriginalSource as DependencyObject;
            if (hit == null) return;
            if (FindAncestor<ListBoxItem>(hit) != null) return;
            if (FindAncestor<GroupItem>(hit) != null) return;
            if (FindAncestor<ButtonBase>(hit) != null) return;
            if (FindAncestor<MenuItem>(hit) != null) return;
            if (FindAncestor<ScrollBar>(hit) != null) return;
            if (IsInside(hit, SearchBorder)) return;
            HideLauncher();
        }

        // ---- Tree helpers ------------------------------------------------------

        private ScrollViewer GetScrollViewer() => FindVisualChildren<ScrollViewer>(AppList).FirstOrDefault();

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) yield break;
            int n = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) yield return t;
                foreach (var deeper in FindVisualChildren<T>(child)) yield return deeper;
            }
        }

        private static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null)
            {
                if (d is T t) return t;
                d = d is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(d)
                    : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        private static bool IsInside(DependencyObject d, DependencyObject container)
        {
            while (d != null)
            {
                if (d == container) return true;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return false;
        }

        // ---- Launch / close ------------------------------------------------------

        private void Launch(AppItem app)
        {
            if (app == null) return;
            app = app.Original ?? app;
            HideLauncher();              // hide first so the app's window appears without delay
            AppCatalog.Launch(app);
            Usage.Record(app.Id);
        }

        // ---- Background and settings menu ----------------------------------------

        private static readonly (string Key, string Label, Color Color)[] Solids =
        {
            ("dark", "Dark gray", Color.FromRgb(0x1C, 0x1C, 0x22)),
            ("black", "Black", Colors.Black),
            ("navy", "Midnight blue", Color.FromRgb(0x0B, 0x15, 0x30)),
            ("purple", "Deep purple", Color.FromRgb(0x1E, 0x10, 0x30)),
            ("green", "Forest green", Color.FromRgb(0x0E, 0x1F, 0x17)),
        };

        private static readonly (string Label, double Value)[] DimLevels =
        {
            ("Light", 0.45), ("Medium", 0.69), ("Strong", 0.85),
        };

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = SettingsButton, Placement = PlacementMode.Bottom };

            var add = new MenuItem { Header = "Add app..." };
            add.Click += (_, _) => ChooseAppToAdd();
            menu.Items.Add(add);
            menu.Items.Add(new Separator());

            var bg = new MenuItem { Header = "Background" };
            AddChoice(bg, "Blurred desktop", _settings.Background == "blur", () => SetBackground("blur"));
            AddChoice(bg, "Blurred wallpaper", _settings.Background == "wallpaper", () => SetBackground("wallpaper"));
            AddChoice(bg, "Picture...", _settings.Background == "image", ChoosePicture);
            bg.Items.Add(new Separator());
            foreach (var s in Solids)
            {
                var key = s.Key;
                AddChoice(bg, s.Label, _settings.Background == key, () => SetBackground(key));
            }
            menu.Items.Add(bg);

            var dim = new MenuItem { Header = "Darkness", IsEnabled = !Solids.Any(s => s.Key == _settings.Background) };
            foreach (var d in DimLevels)
            {
                var value = d.Value;
                AddChoice(dim, d.Label, Math.Abs(_settings.Dim - value) < 0.01, () =>
                {
                    _settings.Dim = value;
                    _settings.Save();
                    ApplyBackground();
                });
            }
            menu.Items.Add(dim);
            menu.Items.Add(new Separator());

            AddChoice(menu, "Show Most Used", _settings.ShowMostUsed, () =>
            {
                _settings.ShowMostUsed = !_settings.ShowMostUsed;
                _settings.Save();
                ApplyFilter();
            });
            var clear = new MenuItem { Header = "Clear Most Used history" };
            clear.Click += (_, _) => { Usage.Clear(); ApplyFilter(); };
            menu.Items.Add(clear);

            menu.Closed += (_, _) => SearchBox.Focus();
            menu.IsOpen = true;
        }

        private static void AddChoice(ItemsControl parent, string label, bool isChecked, Action onClick)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = isChecked };
            item.Click += (_, _) => onClick();
            parent.Items.Add(item);
        }

        private void SetBackground(string key)
        {
            _settings.Background = key;
            _settings.Save();
            ApplyBackground();
        }

        private void ChoosePicture()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose a background picture",
                Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp|All files|*.*",
            };
            if (File.Exists(_settings.ImagePath)) dialog.InitialDirectory = Path.GetDirectoryName(_settings.ImagePath);

            bool? ok;
            _dialogOpen = true;      // don't hide when the dialog takes focus
            Topmost = false;
            try { ok = dialog.ShowDialog(this); }
            finally { Topmost = true; _dialogOpen = false; }

            Activate();
            SearchBox.Focus();
            if (ok != true) return;

            _settings.ImagePath = dialog.FileName;
            SetBackground("image");
        }

        private void ApplyBackground()
        {
            BgImage.Visibility = Visibility.Collapsed;
            BgImage.Source = null;
            BgImage.Effect = null;
            BgFill.Background = Brushes.Transparent;
            BgDim.Opacity = _settings.Dim;

            string mode = _settings.Background;
            var solid = Solids.FirstOrDefault(s => s.Key == mode);
            if (solid.Key != null)
            {
                BgFill.Background = new SolidColorBrush(solid.Color);
                BgDim.Opacity = 0;
                return;
            }

            if (mode == "wallpaper" || mode == "image")
            {
                bool blur = mode == "wallpaper";
                var picture = BackgroundPicture.Load(blur ? BackgroundPicture.WallpaperPath() : _settings.ImagePath, blur);
                if (picture != null)
                {
                    BgFill.Background = Brushes.Black;
                    BgImage.Source = picture;
                    if (blur) BgImage.Effect = new BlurEffect { Radius = 48, RenderingBias = RenderingBias.Performance };
                    BgImage.Visibility = Visibility.Visible;
                }
                // Picture missing: falls back to the blurred desktop.
            }
        }

        // ---- Icons ---------------------------------------------------------------

        /// <summary>Loads icons not yet loaded. Runs once at start, then only for newly installed apps.</summary>
        private void StartIconLoading(IEnumerable<AppItem> apps)
        {
            if (_iconSize == 0)
                _iconSize = Math.Max(64, (int)Math.Round(64 * VisualTreeHelper.GetDpi(this).DpiScaleX));
            int size = _iconSize;

            var todo = apps.Where(a => !a.IconRequested).ToList();
            if (todo.Count == 0) return;
            foreach (var app in todo) app.IconRequested = true;

            var dispatcher = Dispatcher;
            int threads = Math.Min(4, todo.Count);

            // Interleave so each thread starts near the top of the list (what's on screen first).
            for (int t = 0; t < threads; t++)
            {
                int slot = t;
                var slice = todo.Where((_, i) => i % threads == slot).ToList();
                var thread = new Thread(() =>
                {
                    foreach (var app in slice)
                    {
                        if (_quitting) return;
                        var icon = IconCache.Get(app, size);
                        if (icon != null) dispatcher.BeginInvoke(() => app.Icon = icon);
                    }
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.IsBackground = true;
                thread.Start();
            }
        }
    }

    public class AppItem : INotifyPropertyChanged
    {
        private ImageSource _icon;

        public string Name { get; init; }
        public string Id { get; init; }
        public string Initials { get; init; }
        public string Category { get; set; }
        /// <summary>For a program the user added by hand: the file to run. Null for listed apps.</summary>
        internal string Target { get; init; }
        internal bool IconRequested { get; set; }

        /// <summary>For a tile in Most Used: the real entry it copies.</summary>
        internal AppItem Original { get; init; }
        /// <summary>For a real entry: its copy in Most Used, if any.</summary>
        internal AppItem Mirror { get; set; }

        public ImageSource Icon
        {
            get => _icon;
            set
            {
                _icon = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
                if (Mirror != null) Mirror.Icon = value;
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
