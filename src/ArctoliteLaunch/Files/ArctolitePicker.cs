using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Arctolite.Core.Files;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Arctolite's own Open, Save and Choose-folder dialogs: Arctolite Files' folder view (<see cref="FilePane"/>) in a
/// modal window, made for fingers — sort chips, type chips, tap to pick (or tap several, then Open), a name box for Save, places
/// and drives on the side. Every Arctolite app asks through here; with "Use Arctolite Files to pick files" off
/// (Settings › General), or if the picker can't open, Windows' own dialogs are used instead.
/// <para>The nested <see cref="OpenFileDialog"/>, <see cref="SaveFileDialog"/> and <see cref="OpenFolderDialog"/> take
/// the same properties as Microsoft.Win32's, so a call site only changes the type it creates.</para>
/// </summary>
public static class ArctolitePicker
{
    /// <summary>Settings › General › "Use Arctolite Files to pick files" (on by default).</summary>
    public static bool Enabled => Theme.Last?.General.UseArctolitePicker ?? true;

    /// <summary>Saves settings (the remembered sort); set by the launcher.</summary>
    public static Action? SaveSettings { get; set; }

    /// <summary>The folder the last pick happened in (this session), where the next one starts.</summary>
    static string? _lastFolder;

    // ───────── the service ─────────

    /// <summary>Asks for one file (or several with <paramref name="multi"/>); null when cancelled.</summary>
    public static string[]? OpenFiles(Window? owner, string? filter, bool multi = false, string? title = null, string? initialDirectory = null, int filterIndex = 1)
    {
        var d = new OpenFileDialog { Filter = filter ?? "", Multiselect = multi, Title = title ?? "", InitialDirectory = initialDirectory ?? "", FilterIndex = filterIndex };
        return d.ShowDialog(owner) == true ? d.FileNames : null;
    }

    /// <summary>Asks for a folder; null when cancelled.</summary>
    public static string? OpenFolder(Window? owner, string? title = null, string? initialDirectory = null)
    {
        var d = new OpenFolderDialog { Title = title ?? "", InitialDirectory = initialDirectory ?? "" };
        return d.ShowDialog(owner) == true ? d.FolderName : null;
    }

    /// <summary>Asks where to save; null when cancelled.</summary>
    public static string? SaveFile(Window? owner, string? filter, string? fileName = null, string? title = null, string? initialDirectory = null, string? defaultExt = null)
    {
        var d = new SaveFileDialog { Filter = filter ?? "", FileName = fileName ?? "", Title = title ?? "", InitialDirectory = initialDirectory ?? "", DefaultExt = defaultExt ?? "" };
        return d.ShowDialog(owner) == true ? d.FileName : null;
    }

    // ───────── drop-in dialogs ─────────

    public abstract class Dialog
    {
        [System.Diagnostics.CodeAnalysis.AllowNull] public string Title { get => _title; set => _title = value ?? ""; }
        string _title = "";
        [System.Diagnostics.CodeAnalysis.AllowNull] public string InitialDirectory { get => _initialDirectory; set => _initialDirectory = value ?? ""; }
        string _initialDirectory = "";
        [System.Diagnostics.CodeAnalysis.AllowNull] public string DefaultDirectory { get => _defaultDirectory; set => _defaultDirectory = value ?? ""; }
        string _defaultDirectory = "";
        public bool AddToRecent { get; set; } = true;
        public bool ValidateNames { get; set; } = true;
        public bool ShowHiddenItems { get; set; }

        public bool? ShowDialog() => ShowDialog(null);

        public bool? ShowDialog(Window? owner)
        {
            owner ??= ActiveWindow();
            if (Enabled && Application.Current is { } app && app.Dispatcher.CheckAccess())
            {
                try
                {
                    var r = ShowArctolite(owner);
                    if (r is not null) return r;
                }
                catch (Exception ex) { Log.Warn("Arctolite picker (using Windows' dialog instead): " + ex); }
            }
            return ShowWindows(owner);
        }

        /// <summary>The Arctolite picker: true / false, or null when it couldn't be shown (Windows' dialog then).</summary>
        private protected abstract bool? ShowArctolite(Window? owner);
        private protected abstract bool? ShowWindows(Window? owner);

        private protected string StartFolder()
        {
            foreach (var d in new[] { InitialDirectory, _lastFolder, DefaultDirectory })
                if (!string.IsNullOrWhiteSpace(d))
                {
                    try { if (Directory.Exists(d)) return d; } catch { }
                }
            return FilePane.HomePath;
        }
    }

    public sealed class OpenFileDialog : Dialog
    {
        [System.Diagnostics.CodeAnalysis.AllowNull] public string Filter { get => _filter; set => _filter = value ?? ""; }
        string _filter = "";
        public int FilterIndex { get; set; } = 1;
        public bool Multiselect { get; set; }
        public bool CheckFileExists { get; set; } = true;
        public bool CheckPathExists { get; set; } = true;
        public bool DereferenceLinks { get; set; } = true;
        public bool RestoreDirectory { get; set; }
        public bool ReadOnlyChecked { get; set; }
        public bool ShowReadOnly { get; set; }
        [System.Diagnostics.CodeAnalysis.AllowNull] public string DefaultExt { get => _defaultExt; set => _defaultExt = value ?? ""; }
        string _defaultExt = "";
        public bool AddExtension { get; set; } = true;
        [System.Diagnostics.CodeAnalysis.AllowNull] public string FileName { get => _fileName; set => _fileName = value ?? ""; }
        string _fileName = "";
        public string[] FileNames { get; private set; } = Array.Empty<string>();
        public string SafeFileName => Path.GetFileName(FileName);
        public string[] SafeFileNames => FileNames.Select(Path.GetFileName).OfType<string>().ToArray();

        private protected override bool? ShowArctolite(Window? owner)
        {
            var w = new PickerWindow(PickerMode.Open, Title, Filter, FilterIndex, Multiselect, StartFolder(), "", "", AddExtension, overwritePrompt: false, owner);
            if (!w.Run()) return false;
            FileNames = w.Result.ToArray();
            FileName = FileNames.FirstOrDefault() ?? "";
            FilterIndex = w.FilterIndex;
            return FileNames.Length > 0;
        }

        private protected override bool? ShowWindows(Window? owner)
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Filter = Filter, FilterIndex = FilterIndex, Multiselect = Multiselect, Title = Title, CheckFileExists = CheckFileExists, CheckPathExists = CheckPathExists,
                DereferenceLinks = DereferenceLinks, RestoreDirectory = RestoreDirectory, FileName = FileName, DefaultExt = DefaultExt, AddExtension = AddExtension,
                ReadOnlyChecked = ReadOnlyChecked, ShowReadOnly = ShowReadOnly, ValidateNames = ValidateNames, AddToRecent = AddToRecent, ShowHiddenItems = ShowHiddenItems,
            };
            if (InitialDirectory.Length > 0) d.InitialDirectory = InitialDirectory;
            if (DefaultDirectory.Length > 0) d.DefaultDirectory = DefaultDirectory;
            var r = owner is null ? d.ShowDialog() : d.ShowDialog(owner);
            if (r == true) { FileNames = d.FileNames; FileName = d.FileName; FilterIndex = d.FilterIndex; }
            return r;
        }
    }

    public sealed class SaveFileDialog : Dialog
    {
        [System.Diagnostics.CodeAnalysis.AllowNull] public string Filter { get => _filter; set => _filter = value ?? ""; }
        string _filter = "";
        public int FilterIndex { get; set; } = 1;
        [System.Diagnostics.CodeAnalysis.AllowNull] public string FileName { get => _fileName; set => _fileName = value ?? ""; }
        string _fileName = "";
        public string[] FileNames => FileName.Length > 0 ? new[] { FileName } : Array.Empty<string>();
        public string SafeFileName => Path.GetFileName(FileName);
        [System.Diagnostics.CodeAnalysis.AllowNull] public string DefaultExt { get => _defaultExt; set => _defaultExt = value ?? ""; }
        string _defaultExt = "";
        public bool AddExtension { get; set; } = true;
        public bool OverwritePrompt { get; set; } = true;
        public bool CreatePrompt { get; set; }
        public bool CheckPathExists { get; set; } = true;
        public bool CheckFileExists { get; set; }
        public bool RestoreDirectory { get; set; }

        private protected override bool? ShowArctolite(Window? owner)
        {
            // A name with a folder in it ("C:\Notes\a.md") starts in that folder.
            string start = StartFolder(), name = FileName;
            try
            {
                if (Path.GetDirectoryName(FileName) is { Length: > 0 } dir && Directory.Exists(dir) && InitialDirectory.Length == 0) { start = dir; name = Path.GetFileName(FileName); }
                else name = Path.GetFileName(FileName);
            }
            catch { }
            var w = new PickerWindow(PickerMode.Save, Title, Filter, FilterIndex, false, start, name, DefaultExt, AddExtension, OverwritePrompt, owner);
            if (!w.Run()) return false;
            FileName = w.Result.FirstOrDefault() ?? "";
            FilterIndex = w.FilterIndex;
            return FileName.Length > 0;
        }

        private protected override bool? ShowWindows(Window? owner)
        {
            var d = new Microsoft.Win32.SaveFileDialog
            {
                Filter = Filter, FilterIndex = FilterIndex, Title = Title, FileName = FileName, DefaultExt = DefaultExt, AddExtension = AddExtension, OverwritePrompt = OverwritePrompt,
                CreatePrompt = CreatePrompt, CheckPathExists = CheckPathExists, CheckFileExists = CheckFileExists, RestoreDirectory = RestoreDirectory,
                ValidateNames = ValidateNames, AddToRecent = AddToRecent, ShowHiddenItems = ShowHiddenItems,
            };
            if (InitialDirectory.Length > 0) d.InitialDirectory = InitialDirectory;
            if (DefaultDirectory.Length > 0) d.DefaultDirectory = DefaultDirectory;
            var r = owner is null ? d.ShowDialog() : d.ShowDialog(owner);
            if (r == true) { FileName = d.FileName; FilterIndex = d.FilterIndex; }
            return r;
        }
    }

    public sealed class OpenFolderDialog : Dialog
    {
        public bool Multiselect { get; set; }
        [System.Diagnostics.CodeAnalysis.AllowNull] public string FolderName { get => _folderName; set => _folderName = value ?? ""; }
        string _folderName = "";
        public string[] FolderNames { get; private set; } = Array.Empty<string>();
        public string SafeFolderName => Path.GetFileName(FolderName.TrimEnd('\\'));
        [System.Diagnostics.CodeAnalysis.AllowNull] public string RootDirectory { get => _rootDirectory; set => _rootDirectory = value ?? ""; }
        string _rootDirectory = "";

        private protected override bool? ShowArctolite(Window? owner)
        {
            var start = StartFolder();
            if (FolderName.Length > 0) { try { if (Directory.Exists(FolderName)) start = FolderName; } catch { } }
            var w = new PickerWindow(PickerMode.Folder, Title, "", 1, Multiselect, start, "", "", false, false, owner);
            if (!w.Run()) return false;
            FolderNames = w.Result.ToArray();
            FolderName = FolderNames.FirstOrDefault() ?? "";
            return FolderNames.Length > 0;
        }

        private protected override bool? ShowWindows(Window? owner)
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = Title, Multiselect = Multiselect, FolderName = FolderName, ValidateNames = ValidateNames, AddToRecent = AddToRecent, ShowHiddenItems = ShowHiddenItems };
            if (InitialDirectory.Length > 0) d.InitialDirectory = InitialDirectory;
            if (DefaultDirectory.Length > 0) d.DefaultDirectory = DefaultDirectory;
            if (RootDirectory.Length > 0) d.RootDirectory = RootDirectory;
            var r = owner is null ? d.ShowDialog() : d.ShowDialog(owner);
            if (r == true) { FolderNames = d.FolderNames; FolderName = d.FolderName; }
            return r;
        }
    }

    static Window? ActiveWindow()
    {
        if (Application.Current is not { } app || !app.Dispatcher.CheckAccess()) return null;
        return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible) ?? app.Windows.OfType<Window>().FirstOrDefault(w => w.IsVisible && w.WindowState != WindowState.Minimized && w.ShowActivated);
    }

    internal enum PickerMode { Open, Save, Folder }

    /// <summary>The picker window itself: a header, places on the side, the folder view, and the type chips, name box and buttons below.</summary>
    sealed class PickerWindow : Window
    {
        readonly PickerMode _mode;
        readonly bool _multi;
        readonly List<PickerFilter> _filters;
        readonly string _defaultExt;
        readonly bool _addExt, _overwrite;
        readonly FilesSettings _fs;
        readonly Grid _root = new();
        readonly FilePane _pane;
        readonly SheetHost _sheets = new();
        readonly ToastHost _toast = new();
        readonly GlassButton _go;
        readonly TextBlock _status = Ui.Text("", 14, Theme.SubText);
        readonly GlassTextBox? _name;
        readonly Border _bottom = new() { Padding = new Thickness(14, 10, 14, 12) };
        readonly ColumnDefinition _sideCol = new() { Width = new GridLength(230) };
        readonly StackPanel _side = new() { Margin = new Thickness(10, 4, 6, 10) };
        bool _done;
        int _filter;

        public List<string> Result { get; } = new();
        public int FilterIndex => _filters.Count == 0 ? 1 : _filter + 1;

        public PickerWindow(PickerMode mode, string title, string filter, int filterIndex, bool multi, string start, string name, string defaultExt, bool addExt, bool overwritePrompt, Window? owner)
        {
            _mode = mode;
            _multi = multi;
            _filters = PickerFilters.Parse(filter);
            _filter = Math.Clamp(filterIndex - 1, 0, Math.Max(0, _filters.Count - 1));
            _defaultExt = defaultExt;
            _addExt = addExt;
            _overwrite = overwritePrompt;
            _fs = Theme.Last?.Files ?? new FilesSettings();
            SelectionGlow.Files = _fs.SelectionGlow;
            if (title.Length == 0) title = mode switch { PickerMode.Save => "Save as", PickerMode.Folder => multi ? "Choose folders" : "Choose a folder", _ => multi ? "Open files" : "Open a file" };
            Title = title;
            FontFamily = Theme.UiFont;
            ShowInTaskbar = owner is null;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 480; MinHeight = 420;
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 60, GlassFrameThickness = new Thickness(0), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false, CornerRadius = new CornerRadius(0) });
            Stylus.SetIsPressAndHoldEnabled(this, false);
            if (owner is { IsLoaded: true })
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                if (owner.Topmost) Topmost = true;
            }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var wa = SystemParameters.WorkArea;
            Width = Math.Min(1120, wa.Width * 0.9);
            Height = Math.Min(780, wa.Height * 0.9);
            if (AppIcons.Window("Files") is { } icon) Icon = icon;

            _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _root.RowDefinitions.Add(new RowDefinition());
            _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Content = _root;

            _pane = new FilePane(_fs, m => _toast.Show(m), closable: false)
            {
                View = _fs.View == FilesView.Columns ? FilesView.List : _fs.View,
                Owner = () => new WindowInteropHelper(this).Handle,
                TapToggles = multi && mode == PickerMode.Open,
                PromptPath = initial => _sheets.Prompt("Go to a location", "A folder path, like C:\\Users or %USERPROFILE%\\Music", initial, "Go"),
            };
            _pane.PickShows = mode == PickerMode.Folder ? _ => false : item => CurrentFilter is not { } f || f.Matches(item.Name) || f.Matches(Path.GetFileName(item.Path));
            _pane.Picked = OnPicked;
            _pane.SelectionChanged += UpdateState;
            _pane.Navigated += UpdateState;

            // ── header: title, search, view, new folder, close ──
            var bar = new DockPanel { Margin = new Thickness(14, 8, 10, 6), LastChildFill = true };
            GlassButton Tool(string glyph, string label, Action act)
            {
                var b = new GlassButton(glyph, null, circle: true, glyphSize: 16) { Width = 46, Height = 46, MinWidth = 46, MinHeight = 46, Margin = new Thickness(6, 0, 0, 0) };
                AutomationProperties.SetName(b, label);
                b.ToolTip = label;
                b.Click += act;
                WindowChrome.SetIsHitTestVisibleInChrome(b, true);
                DockPanel.SetDock(b, Dock.Right);
                bar.Children.Add(b);
                return b;
            }
            Tool(Glyph.Close, "Cancel", () => Finish(false));
            Tool(Glyph.Grid, "Switch between tiles and list", () => { _pane.View = _pane.View == FilesView.Tiles ? FilesView.List : FilesView.Tiles; _ = _pane.Reload(keepScroll: false); });
            if (mode != PickerMode.Open) Tool(Glyph.Add, "New folder", () => _ = NewFolder());
            var search = new GlassTextBox("Search this folder", "", 15) { Width = 240, Margin = new Thickness(10, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            WindowChrome.SetIsHitTestVisibleInChrome(search, true);
            DockPanel.SetDock(search, Dock.Right);
            bar.Children.Add(search);
            search.Box.TextChanged += (_, _) => _pane.SetFilter(search.Text);
            search.Box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && search.Text.Trim().Length > 0) { e.Handled = true; _ = _pane.SearchDeep(search.Text); }
                if (e.Key == Key.Escape) { e.Handled = true; search.Text = ""; _pane.Focus(); }
            };
            var head = Ui.Text(title, 19, Theme.Text, FontWeights.SemiBold);
            head.FontFamily = Theme.DisplayFont;
            head.VerticalAlignment = VerticalAlignment.Center;
            head.TextTrimming = TextTrimming.CharacterEllipsis;
            bar.Children.Add(head);
            _root.Children.Add(bar);

            // ── sort chips (Name, Date modified, Type, Size; tap again to flip), remembered with Arctolite Files ──
            var sort = new SortChips(_fs) { Margin = new Thickness(14, 0, 14, 6) };
            sort.Changed += () =>
            {
                try { SaveSettings?.Invoke(); } catch (Exception ex) { Log.Warn("Picker sort save: " + ex.Message); }
                _ = _pane.Reload(keepScroll: false);
            };
            var sortRow = new ScrollViewer { Content = sort, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly };
            Grid.SetRow(sortRow, 1);
            _root.Children.Add(sortRow);

            // ── places and drives | the folder ──
            var body = new Grid();
            body.ColumnDefinitions.Add(_sideCol);
            body.ColumnDefinitions.Add(new ColumnDefinition());
            body.Children.Add(new ScrollViewer { Content = _side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
            _pane.Margin = new Thickness(4, 4, 12, 6);
            Grid.SetColumn(_pane, 1);
            body.Children.Add(_pane);
            Grid.SetRow(body, 2);
            _root.Children.Add(body);
            BuildSide();

            // ── bottom: type chips, the name box (Save), status, Cancel / Open ──
            var bottom = new StackPanel();
            if (_filters.Count > 1 || (_filters.Count == 1 && !_filters[0].IsAll && mode != PickerMode.Folder))
            {
                var chips = new ChoiceChips(_filters.Select(f => f.ShortLabel).ToList(), _filter) { Margin = new Thickness(0, 0, 0, 6) };
                AutomationProperties.SetName(chips, "File type");
                chips.SelectionChanged += i => { _filter = i; _ = _pane.Reload(keepScroll: true); FixNameExtension(); };
                bottom.Children.Add(new ScrollViewer { Content = chips, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly });
            }
            var row = new DockPanel { LastChildFill = true };
            _go = new GlassButton(mode switch { PickerMode.Save => Glyph.Download, PickerMode.Folder => Glyph.Check, _ => Glyph.Open }, mode switch { PickerMode.Save => "Save", PickerMode.Folder => multi ? "Use these folders" : "Use this folder", _ => "Open" }, accent: true) { MinHeight = 52, MinWidth = 140, Margin = new Thickness(8, 0, 0, 0) };
            _go.Click += () => _ = Confirm();
            var cancel = new GlassButton(null, "Cancel") { MinHeight = 52, MinWidth = 110, Margin = new Thickness(8, 0, 0, 0) };
            cancel.Click += () => Finish(false);
            DockPanel.SetDock(_go, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            row.Children.Add(_go);
            row.Children.Add(cancel);
            if (mode == PickerMode.Save)
            {
                _name = new GlassTextBox("File name", name, 17) { VerticalAlignment = VerticalAlignment.Center };
                _name.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = Confirm(); } };
                _name.Loaded += (_, _) =>
                {
                    _name.Box.Focus();
                    // Select the name without its extension, ready to type over.
                    var ext = Path.GetExtension(_name.Text);
                    _name.Box.Select(0, Math.Max(0, _name.Text.Length - (ext.Length > 0 && ext.Length < _name.Text.Length ? ext.Length : 0)));
                };
                row.Children.Add(_name);
            }
            else
            {
                _status.VerticalAlignment = VerticalAlignment.Center;
                _status.TextTrimming = TextTrimming.CharacterEllipsis;
                row.Children.Add(_status);
            }
            bottom.Children.Add(row);
            _bottom.Child = bottom;
            Grid.SetRow(_bottom, 3);
            _root.Children.Add(_bottom);

            Grid.SetRowSpan(_sheets, 4);
            Grid.SetRowSpan(_toast, 4);
            _root.Children.Add(_toast);
            _root.Children.Add(_sheets);

            ApplyLook();
            SizeChanged += (_, _) => _sideCol.Width = new GridLength(ActualWidth < 760 ? 0 : 230);
            PreviewKeyDown += OnKey;
            Loaded += (_, _) =>
            {
                if (!_pane.Navigate(start)) _pane.Navigate(FilePane.HomePath);
                if (_name is null) _pane.Focus();
                UpdateState();
            };
            Theme.Changed += ApplyLook;
            Closed += (_, _) => Theme.Changed -= ApplyLook;
        }

        PickerFilter? CurrentFilter => _filters.Count == 0 ? null : _filters[_filter];

        /// <summary>Shows the picker until it's answered; true when something was picked (see <see cref="Result"/>).</summary>
        public bool Run() => ShowDialog() == true && Result.Count > 0;

        void ApplyLook()
        {
            var look = FilesWindow.Effective(_fs.Look);
            Background = _root.Background = new SolidColorBrush(look switch
            {
                FilesLook.Oled => Colors.Black,
                FilesLook.Light => Color.FromRgb(0xF2, 0xF2, 0xF7),
                _ => Color.FromRgb(0x1C, 0x1C, 0x1E),
            });
            _bottom.Background = FilesWindow.MenuBrush(_fs.Look);
            _sheets.Surface = _toast.Surface = FilesWindow.MenuBrush(_fs.Look);
        }

        void BuildSide()
        {
            _side.Children.Clear();
            void Head(string t)
            {
                var l = Ui.Text(t, 13, Theme.SubText, FontWeights.SemiBold);
                l.Margin = new Thickness(8, 12, 0, 6);
                _side.Children.Add(l);
            }
            void Entry(string glyph, string text, string path)
            {
                var b = new GlassButton(glyph, text, glyphSize: 16) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, MinHeight = 48, Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
                b.Click += () => _pane.Navigate(path);
                _side.Children.Add(b);
            }
            Entry(Glyph.Monitor, "This PC", FilePane.HomePath);
            Head("Places");
            foreach (var p in ExplorerLocations.Presets().Where(p => !p.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)))
                Entry(p.Key switch { "documents" => Glyph.Document, "downloads" => Glyph.Download, "pictures" => Glyph.Picture, _ => Glyph.Folder }, p.Name, p.Target);
            foreach (var c in FilePane.Clouds) Entry("\uE753", c.Name, c.Path);
            // Drives: read in the background (a sleeping network drive can take a while).
            _ = Task.Run(() =>
            {
                var list = new List<(string, string)>();
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!d.IsReady) continue;
                        var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.DriveType switch { DriveType.Removable => "USB drive", DriveType.Network => "Network drive", _ => "Local Disk" } : d.VolumeLabel;
                        list.Add(($"{label} ({d.Name.TrimEnd('\\')})", d.RootDirectory.FullName));
                    }
                    catch { }
                }
                return list;
            }).ContinueWith(t =>
            {
                if (!t.IsCompletedSuccessfully || t.Result.Count == 0) return;
                Head("Drives");
                foreach (var (label, root) in t.Result) Entry("\uEDA2", label, root);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>A real folder is open (not This PC, search results or the inside of a zip); the pane checked it's there.</summary>
        bool InRealFolder => !_pane.IsHome && !_pane.IsSearch && !_pane.IsArchive && _pane.Path.Length > 0;

        IReadOnlyList<FileItem> PickedFiles => _pane.SelectedItems.Where(i => !i.Opens && !i.InArchive).ToList();

        void UpdateState()
        {
            switch (_mode)
            {
                case PickerMode.Open:
                {
                    var files = PickedFiles;
                    _status.Text = files.Count switch
                    {
                        0 => _multi ? "Tap files to choose them, then Open." : "Tap a file to open it.",
                        1 => "“" + files[0].Name + "”",
                        _ => $"{files.Count} files chosen",
                    };
                    SetGo(files.Count > 0 || _pane.SelectedItems.Count(i => i.Opens) == 1);
                    break;
                }
                case PickerMode.Folder:
                {
                    var folders = _pane.SelectedItems.Where(i => i.IsFolder && !i.InArchive).ToList();
                    _status.Text = folders.Count > 0 ? (folders.Count == 1 ? "“" + folders[0].Name + "”" : $"{folders.Count} folders") : InRealFolder ? "“" + _pane.DisplayName + "”" : "Open a folder, then choose it.";
                    SetGo(folders.Count > 0 || InRealFolder);
                    break;
                }
                default:
                    SetGo(InRealFolder);
                    break;
            }
        }

        void SetGo(bool on) { _go.IsEnabled = on; _go.Opacity = on ? 1 : 0.45; }

        void OnPicked(FileItem item)
        {
            switch (_mode)
            {
                case PickerMode.Open:
                    var sel = PickedFiles;
                    if (_multi && sel.Count > 1 && sel.Any(i => i.Path.Equals(item.Path, StringComparison.OrdinalIgnoreCase))) Accept(sel.Select(i => i.Path));
                    else Accept(new[] { item.Path });
                    break;
                case PickerMode.Save:
                    if (_name is null) return;
                    _name.Text = Path.GetFileName(item.Path);
                    _name.Box.Focus();
                    _name.Box.SelectAll();
                    break;
            }
        }

        /// <summary>The type chip changed: give the typed name the new type's extension (Save).</summary>
        void FixNameExtension()
        {
            if (_name is null || CurrentFilter is not { IsAll: false } f || f.FirstExtension is not { } ext) return;
            var n = _name.Text.Trim();
            if (n.Length == 0 || f.Matches(n)) return;
            var stem = Path.HasExtension(n) && _filters.Any(x => x.Matches(n)) ? Path.GetFileNameWithoutExtension(n) : n;
            _name.Text = stem + ext;
        }

        async Task Confirm()
        {
            if (_sheets.IsOpen) return;
            switch (_mode)
            {
                case PickerMode.Open:
                {
                    var files = PickedFiles;
                    if (files.Count > 0) { Accept((_multi ? files : files.Take(1)).Select(i => i.Path)); return; }
                    if (_pane.SelectedItems.Where(i => i.Opens).ToList() is { Count: 1 } one) { _pane.Open(one[0]); return; }
                    _toast.Show(_multi ? "Tap the files you want first." : "Tap a file first.");
                    return;
                }
                case PickerMode.Folder:
                {
                    var folders = _pane.SelectedItems.Where(i => i.IsFolder && !i.InArchive).Select(i => i.Path).ToList();
                    if (folders.Count > 0) { Accept(_multi ? folders : folders.Take(1)); return; }
                    if (InRealFolder) { Accept(new[] { _pane.Path }); return; }
                    _toast.Show("Open a folder first.");
                    return;
                }
                default:
                    await Save();
                    return;
            }
        }

        async Task Save()
        {
            if (_name is null) return;
            var typed = _name.Text.Trim().Trim('"');
            if (typed.Length == 0) { _toast.Show("Type a name for the file."); _name.Box.Focus(); return; }
            string folder = _pane.Path;
            // A typed path: a folder goes there; a full file path saves there.
            if (typed.IndexOfAny(new[] { '\\', '/' }) >= 0)
            {
                string full;
                try { full = Path.GetFullPath(Path.IsPathRooted(typed) ? typed : Path.Combine(InRealFolder ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), typed)); }
                catch { _toast.Show("That name isn't valid."); return; }
                if (Directory.Exists(full)) { _pane.Navigate(full); _name.Text = ""; return; }
                folder = Path.GetDirectoryName(full) ?? "";
                typed = Path.GetFileName(full);
                if (!Directory.Exists(folder)) { _toast.Show("That folder isn't there."); return; }
            }
            else if (!InRealFolder) { _toast.Show("Open the folder to save in first."); return; }
            var clean = PickerFilters.CleanFileName(typed);
            if (clean.Length == 0) { _toast.Show("That name isn't valid."); return; }
            if (_addExt) clean = PickerFilters.EnsureExtension(clean, CurrentFilter, _defaultExt);
            var path = Path.Combine(folder, clean);
            var (exists, isFolder) = await Task.Run(() => (File.Exists(path), Directory.Exists(path)));
            if (isFolder) { _toast.Show("There's a folder with that name here."); return; }
            if (exists && _overwrite && !await _sheets.Confirm("Replace “" + clean + "”?", "A file with that name is already in this folder. Replacing it overwrites it.", "Replace", danger: true)) return;
            Accept(new[] { path });
        }

        async Task NewFolder()
        {
            if (!InRealFolder) { _toast.Show("Open a folder first."); return; }
            var name = await _sheets.Prompt("New folder", "Folder name", "New folder", "Create");
            name = PickerFilters.CleanFileName(name ?? "");
            if (name.Length == 0) return;
            var path = Path.Combine(_pane.Path, name);
            try { await Task.Run(() => Directory.CreateDirectory(path)); }
            catch (Exception ex) { _toast.Show("Couldn't make the folder: " + ex.Message); return; }
            _pane.Navigate(path);
        }

        void Accept(IEnumerable<string> paths)
        {
            Result.Clear();
            Result.AddRange(paths);
            if (Result.Count == 0) return;
            try { _lastFolder = _mode == PickerMode.Folder ? Result[0] : Path.GetDirectoryName(Result[0]); } catch { }
            Finish(true);
        }

        void Finish(bool ok)
        {
            if (_done) return;
            _done = true;
            try { DialogResult = ok; } catch (InvalidOperationException) { Close(); }
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            bool inText = Keyboard.FocusedElement is TextBox;
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (_sheets.IsOpen) _sheets.CancelTop();
                else if (_pane.IsSearch) _pane.ExitSearch();
                else Finish(false);
                return;
            }
            if (_sheets.IsOpen) return;
            if (e.Key == Key.Enter && !inText) { e.Handled = true; _ = Confirm(); }
            else if (e.Key == Key.Back && !inText) { e.Handled = true; _pane.GoUp(); }
            else if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt || e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) { e.Handled = true; _pane.GoBack(); }
            else if (e.Key == Key.Right && Keyboard.Modifiers == ModifierKeys.Alt || e.SystemKey == Key.Right && Keyboard.Modifiers == ModifierKeys.Alt) { e.Handled = true; _pane.GoForward(); }
            else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control && !inText && _multi) { e.Handled = true; _pane.SelectAll(); }
        }
    }
}
