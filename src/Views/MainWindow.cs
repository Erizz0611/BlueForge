using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BlueForge.Models;
using BlueForge.Services;
using Microsoft.Win32;

namespace BlueForge.Views
{
    public enum DeviceFilterTab
    {
        All = 0,
        Connected = 1,
        Renamed = 2,
        Ghost = 3
    }

    public sealed class MainWindow : Window
    {
        private readonly ConfigService _configService;
        private readonly BluetoothService _btService;
        private readonly SoundcoreService _soundcoreService;
        private readonly ThemeService _themeService;
        private readonly LocalizationService _locService;
        private readonly UpdateService _updateService;
        private readonly AppConfig _config;
        private readonly string _appVersion;
        private CancellationTokenSource _soundcoreStateCts;
        private string _lastSyncedSoundcoreMac;

        private const int WM_DEVICECHANGE = 0x0219;

        private readonly HashSet<string> _pendingRestartMacs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<BluetoothDeviceInfo> _allDevices = new List<BluetoothDeviceInfo>();
        private ScanResult _lastScan = new ScanResult();
        private string _lastScanFingerprint = string.Empty;
        private DeviceFilterTab _activeTab = DeviceFilterTab.All;
        private DeviceCategory _categoryFilter = DeviceCategory.Auto; // Auto means "All categories" in filter bar
        private bool _rebuildingCategoryFilter;
        private bool _suppressSelectionChanged;
        private UpdateManifest _availableUpdate;
        private bool _isBusy;
        private bool _isScanning;
        private HwndSource _hwndSource;
        private DispatcherTimer _autoRefreshTimer;
        private DispatcherTimer _deviceChangeDebounceTimer;

        // UI references
        private Button _navAllBtn, _navConnBtn, _navRenamedBtn, _navGhostBtn;
        private TextBlock _navAllTxt, _navConnTxt, _navRenamedTxt, _navGhostTxt;
        private TextBlock _cntAll, _cntConn, _cntRenamed, _cntGhost;
        private TextBlock _lblNavViews, _lblNavTools, _lblNavShortcuts;
        private TextBlock _lblToolReapply, _lblToolCleanGhost, _lblToolExportImport;
        private TextBlock _lblShortBt, _lblShortSound, _lblShortPrinters;
        private TextBlock _updateStatusText;
        private Button _checkUpdateBtn;
        private Ellipse _updateDot;

        private TextBox _searchBox;
        private TextBlock _searchPlaceholder;
        private Button _searchClearBtn;
        private Button _refreshBtn;
        private TextBlock _refreshBtnText;
        private Button _langViBtn, _langEnBtn;
        private Button _themeToggleBtn;

        private Border _updateBanner;
        private TextBlock _updateBannerText;
        private ProgressBar _updateProgress;
        private Button _changelogBtn, _updateNowBtn;

        private Border _systemNoticeBar;
        private TextBlock _systemNoticeText;

        private TextBlock _pageTitleText;
        private TextBlock _summaryText;
        private CheckBox _hideGhostsToggle;
        private ComboBox _categoryFilterBox;
        private Button _restoreAllBtn;

        private TextBlock _colDevice, _colType, _colMac, _colBattery, _colStatus;
        private ListBox _deviceList;
        private StackPanel _emptyStatePanel;
        private TextBlock _emptyStateTitle, _emptyStateHint;

        private DeviceInspectorView _inspector;

        private Border _pendingBar;
        private TextBlock _pendingBarText;
        private Button _applyRestartBtn;

        public MainWindow(
            ConfigService configService,
            BluetoothService btService,
            ThemeService themeService,
            LocalizationService locService,
            UpdateService updateService,
            AppConfig config)
        {
            _configService = configService;
            _btService = btService;
            _soundcoreService = new SoundcoreService();
            _themeService = themeService;
            _locService = locService;
            _updateService = updateService;
            _config = config;
            _appVersion = UpdateService.GetCurrentVersionString();

            Title = "BlueForge";
            Width = 1180;
            Height = 740;
            MinWidth = 920;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            SetResourceReference(Window.BackgroundProperty, "GroundBrush");

            BuildVisualTree();
            RefreshLocalizedTexts();
            UpdateThemeIcon();
            UpdateLanguageToggleVisual();

            _locService.LanguageChanged += (s, e) => RefreshLocalizedTexts();
            _themeService.ThemeChanged += (s, e) => UpdateThemeIcon();

            _deviceChangeDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _deviceChangeDebounceTimer.Tick += (s, e) =>
            {
                _deviceChangeDebounceTimer.Stop();
                TriggerBackgroundScanAsync();
            };

            _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _autoRefreshTimer.Tick += (s, e) =>
            {
                if (IsVisible && WindowState != WindowState.Minimized && !_isBusy && !_isScanning)
                    TriggerBackgroundScanAsync();
            };

            SourceInitialized += (s, e) =>
            {
                ThemeService.ApplyWindowTitleBarTheme(this, _themeService.IsDark);
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                _hwndSource = HwndSource.FromHwnd(hwnd);
                if (_hwndSource != null)
                    _hwndSource.AddHook(WndProc);
            };

            Closed += (s, e) =>
            {
                _autoRefreshTimer.Stop();
                _deviceChangeDebounceTimer.Stop();
                if (_soundcoreStateCts != null)
                {
                    _soundcoreStateCts.Cancel();
                    _soundcoreStateCts = null;
                }
                if (_hwndSource != null)
                {
                    _hwndSource.RemoveHook(WndProc);
                    _hwndSource = null;
                }
            };

            RefreshDevices();
            Loaded += (s, e) =>
            {
                _autoRefreshTimer.Start();
                CheckUpdatesInBackgroundAsync(true);
            };
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DEVICECHANGE && !_isBusy)
            {
                _deviceChangeDebounceTimer.Stop();
                _deviceChangeDebounceTimer.Start();
            }
            return IntPtr.Zero;
        }

        public void SetTheme(bool isDark, bool saveConfig = true)
        {
            _themeService.SetTheme(isDark);
            UpdateThemeIcon();
            if (saveConfig)
            {
                _config.Theme = isDark ? "dark" : "light";
                _configService.Save(_config);
            }
        }

        public void SetLanguage(string lang, bool saveConfig = true)
        {
            _locService.SetLanguage(lang, true);
            UpdateLanguageToggleVisual();
            if (saveConfig)
            {
                _config.Language = _locService.CurrentLanguage;
                _configService.Save(_config);
            }
        }

        public void SelectFirstDevice()
        {
            if (_deviceList.Items.Count > 0)
                _deviceList.SelectedIndex = 0;
        }

        private void BuildVisualTree()
        {
            var root = new Grid();
            root.SetResourceReference(Grid.BackgroundProperty, "GroundBrush");
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Column 0: Sidebar (shares GroundBrush with top bar — zero border between them!)
            var sidebar = BuildSidebar();
            Grid.SetColumn(sidebar, 0);
            root.Children.Add(sidebar);

            // Column 1: Top bar (48px) + Inset white/surface sheet (8px right & bottom inset, 14px radius, 1px border, zero shadow)
            var rightPane = new Grid();
            rightPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            rightPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(rightPane, 1);

            var topBar = BuildTopBar();
            Grid.SetRow(topBar, 0);
            rightPane.Children.Add(topBar);

            var sheet = new Border
            {
                Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                ClipToBounds = true
            };
            sheet.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            sheet.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            // Keep rounded clip cleanly matched when resized
            sheet.SizeChanged += (s, e) =>
            {
                sheet.Clip = new RectangleGeometry(new Rect(0, 0, sheet.ActualWidth, sheet.ActualHeight), 14, 14);
            };

            var sheetGrid = new Grid();
            sheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Update banner
            sheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // System notice (no radio / bthserv stopped)
            sheetGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Main workspace
            sheetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Pending Restart bar

            _updateBanner = BuildUpdateBanner();
            Grid.SetRow(_updateBanner, 0);
            sheetGrid.Children.Add(_updateBanner);

            _systemNoticeBar = BuildSystemNoticeBar();
            Grid.SetRow(_systemNoticeBar, 1);
            sheetGrid.Children.Add(_systemNoticeBar);

            var workspace = new Grid();
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(workspace, 2);

            var listPane = BuildListPane();
            Grid.SetColumn(listPane, 0);
            workspace.Children.Add(listPane);

            _inspector = new DeviceInspectorView();
            _inspector.SetAdvancedBrandEnabled(_config.AdvancedBrandEdit == true);
            _inspector.SaveRequested += OnInspectorSave;
            _inspector.RestoreRequested += OnInspectorRestore;
            _inspector.ToggleConnectRequested += OnInspectorToggleConnect;
            _inspector.RemoveRequested += OnInspectorRemove;
            _inspector.SoundcoreModeRequested += OnSoundcoreModeRequested;
            _inspector.AdvancedBrandToggled += enabled =>
            {
                _config.AdvancedBrandEdit = enabled;
                _configService.Save(_config);
            };
            Grid.SetColumn(_inspector, 1);
            workspace.Children.Add(_inspector);

            sheetGrid.Children.Add(workspace);

            _pendingBar = BuildPendingApplyBar();
            Grid.SetRow(_pendingBar, 3);
            sheetGrid.Children.Add(_pendingBar);

            sheet.Child = sheetGrid;
            Grid.SetRow(sheet, 1);
            rightPane.Children.Add(sheet);

            root.Children.Add(rightPane);
            Content = root;
        }

        private UIElement BuildSidebar()
        {
            var dock = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };

            // Brand header (48px aligned with top bar)
            var brandRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Height = 48,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            DockPanel.SetDock(brandRow, Dock.Top);
            brandRow.Children.Add(Icons.CreateBrandMark(22));
            var brandName = new TextBlock
            {
                Text = "BlueForge",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(9, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            brandName.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            var verText = new TextBlock
            {
                Text = "v" + _appVersion,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11,
                Margin = new Thickness(6, 2, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            verText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            brandRow.Children.Add(brandName);
            brandRow.Children.Add(verText);
            dock.Children.Add(brandRow);

            // Bottom update row
            var updateFooter = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(6, 10, 2, 2),
                Margin = new Thickness(0, 8, 0, 0)
            };
            updateFooter.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            DockPanel.SetDock(updateFooter, Dock.Bottom);

            var upGrid = new Grid();
            upGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            upGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            upGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _updateDot = new Ellipse
            {
                Width = 6,
                Height = 6,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _updateDot.SetResourceReference(Shape.FillProperty, "TextMutedBrush");

            _updateStatusText = new TextBlock
            {
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _updateStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(_updateStatusText, 1);

            _checkUpdateBtn = new Button { Height = 24, Padding = new Thickness(7, 0, 7, 0), FontSize = 11.5 };
            _checkUpdateBtn.SetResourceReference(FrameworkElement.StyleProperty, "GhostButtonStyle");
            _checkUpdateBtn.Click += (s, e) => CheckUpdatesInBackgroundAsync(false);
            Grid.SetColumn(_checkUpdateBtn, 2);

            upGrid.Children.Add(_updateDot);
            upGrid.Children.Add(_updateStatusText);
            upGrid.Children.Add(_checkUpdateBtn);

            var creditRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 6, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var creditText = new TextBlock
            {
                Text = "Developed by Hminh",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            creditText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            var heart = Icons.CreateSmallHeart(10);
            heart.Margin = new Thickness(5, 1, 0, 0);
            creditRow.Children.Add(creditText);
            creditRow.Children.Add(heart);

            var footerStack = new StackPanel();
            footerStack.Children.Add(upGrid);
            footerStack.Children.Add(creditRow);
            updateFooter.Child = footerStack;
            dock.Children.Add(updateFooter);

            // Nav groups
            var navStack = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };

            _lblNavViews = CreateGroupLabel();
            navStack.Children.Add(_lblNavViews);

            _navAllBtn = CreateNavButton(Icons.ListAll, out _navAllTxt, out _cntAll, () => SwitchTab(DeviceFilterTab.All));
            _navConnBtn = CreateNavButton(Icons.ConnectedDot, out _navConnTxt, out _cntConn, () => SwitchTab(DeviceFilterTab.Connected));
            _navRenamedBtn = CreateNavButton(Icons.Rename, out _navRenamedTxt, out _cntRenamed, () => SwitchTab(DeviceFilterTab.Renamed));
            _navGhostBtn = CreateNavButton(Icons.Ghost, out _navGhostTxt, out _cntGhost, () => SwitchTab(DeviceFilterTab.Ghost));

            navStack.Children.Add(_navAllBtn);
            navStack.Children.Add(_navConnBtn);
            navStack.Children.Add(_navRenamedBtn);
            navStack.Children.Add(_navGhostBtn);

            _lblNavTools = CreateGroupLabel();
            _lblNavTools.Margin = new Thickness(10, 20, 0, 6);
            navStack.Children.Add(_lblNavTools);

            navStack.Children.Add(CreateToolButton(Icons.Reapply, out _lblToolReapply, OnReapplySavedClick));
            navStack.Children.Add(CreateToolButton(Icons.Trash, out _lblToolCleanGhost, OnCleanGhostClick));
            navStack.Children.Add(CreateToolButton(Icons.ExportImport, out _lblToolExportImport, OnExportImportClick));

            _lblNavShortcuts = CreateGroupLabel();
            _lblNavShortcuts.Margin = new Thickness(10, 20, 0, 6);
            navStack.Children.Add(_lblNavShortcuts);

            navStack.Children.Add(CreateToolButton(Icons.Bluetooth, out _lblShortBt, () => OpenShellTarget("ms-settings:bluetooth")));
            navStack.Children.Add(CreateToolButton(Icons.Volume, out _lblShortSound, () => OpenShellTarget("ms-settings:sound")));
            navStack.Children.Add(CreateToolButton(Icons.Devices, out _lblShortPrinters, () => OpenShellTarget("explorer.exe", "shell:::{A8A91A66-3A7D-4424-8D24-04E180695C7A}")));

            dock.Children.Add(navStack);
            return dock;
        }

        private UIElement BuildTopBar()
        {
            var bar = new Grid { Height = 48, Margin = new Thickness(0, 0, 10, 0) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Search box on left
            var searchWrap = new Grid
            {
                Width = 310,
                Height = 32,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };

            _searchBox = new TextBox
            {
                Height = 32,
                Padding = new Thickness(32, 0, 26, 0),
                FontSize = 12.5
            };
            _searchBox.SetResourceReference(FrameworkElement.StyleProperty, "FlatTextBoxStyle");
            _searchBox.TextChanged += (s, e) =>
            {
                bool hasText = !string.IsNullOrEmpty(_searchBox.Text);
                _searchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
                _searchClearBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
                ApplyFilterAndRender();
            };

            var searchIcon = Icons.Create(Icons.Search, 14, "TextMutedBrush");
            searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
            searchIcon.Margin = new Thickness(10, 0, 0, 0);
            searchIcon.IsHitTestVisible = false;

            _searchPlaceholder = new TextBlock
            {
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(33, 0, 0, 0),
                IsHitTestVisible = false
            };
            _searchPlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

            _searchClearBtn = new Button
            {
                Width = 22,
                Height = 22,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 5, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                Content = Icons.Create(Icons.Close, 11, "TextMutedBrush")
            };
            _searchClearBtn.SetResourceReference(FrameworkElement.StyleProperty, "GhostButtonStyle");
            _searchClearBtn.Click += (s, e) => _searchBox.Text = string.Empty;

            searchWrap.Children.Add(_searchBox);
            searchWrap.Children.Add(searchIcon);
            searchWrap.Children.Add(_searchPlaceholder);
            searchWrap.Children.Add(_searchClearBtn);
            Grid.SetColumn(searchWrap, 0);

            // Right utility cluster
            var rightCluster = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(rightCluster, 1);

            _refreshBtn = new Button { Height = 30, Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 8, 0) };
            _refreshBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
            var refStack = new StackPanel { Orientation = Orientation.Horizontal };
            refStack.Children.Add(Icons.Create(Icons.Refresh, 13, "TextPrimaryBrush"));
            _refreshBtnText = new TextBlock { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
            refStack.Children.Add(_refreshBtnText);
            _refreshBtn.Content = refStack;
            _refreshBtn.Click += (s, e) => RefreshDevices();

            // VI | EN segmented switcher
            var langBorder = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                Height = 30,
                Margin = new Thickness(0, 0, 8, 0)
            };
            langBorder.SetResourceReference(Border.BorderBrushProperty, "ControlBorderBrush");
            langBorder.SetResourceReference(Border.BackgroundProperty, "InputBgBrush");
            var langStack = new StackPanel { Orientation = Orientation.Horizontal };
            _langViBtn = CreateLangSegment("VI", () => SetLanguage("vi"));
            _langEnBtn = CreateLangSegment("EN", () => SetLanguage("en"));
            langStack.Children.Add(_langViBtn);
            langStack.Children.Add(_langEnBtn);
            langBorder.Child = langStack;

            // Theme toggle button
            _themeToggleBtn = new Button { Width = 30, Height = 30, Padding = new Thickness(0) };
            _themeToggleBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
            _themeToggleBtn.Click += (s, e) => SetTheme(!_themeService.IsDark);

            rightCluster.Children.Add(_refreshBtn);
            rightCluster.Children.Add(langBorder);
            rightCluster.Children.Add(_themeToggleBtn);

            bar.Children.Add(searchWrap);
            bar.Children.Add(rightCluster);
            return bar;
        }

        private Border BuildUpdateBanner()
        {
            var banner = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(20, 9, 20, 9),
                Visibility = Visibility.Collapsed
            };
            banner.SetResourceReference(Border.BackgroundProperty, "UpdateBarBgBrush");
            banner.SetResourceReference(Border.BorderBrushProperty, "UpdateBarBorderBrush");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = Icons.Create(Icons.Download, 14, "UpdateBarFgBrush");
            icon.Margin = new Thickness(0, 0, 8, 0);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _updateBannerText = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.Medium };
            _updateBannerText.SetResourceReference(TextBlock.ForegroundProperty, "UpdateBarFgBrush");
            _updateProgress = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Margin = new Thickness(0, 5, 16, 0),
                Visibility = Visibility.Collapsed
            };
            _updateProgress.SetResourceReference(FrameworkElement.StyleProperty, "FlatProgressBarStyle");
            textStack.Children.Add(_updateBannerText);
            textStack.Children.Add(_updateProgress);
            Grid.SetColumn(textStack, 1);

            _changelogBtn = new Button { Height = 26, Padding = new Thickness(10, 0, 10, 0), FontSize = 12, Margin = new Thickness(8, 0, 6, 0) };
            _changelogBtn.SetResourceReference(FrameworkElement.StyleProperty, "GhostButtonStyle");
            _changelogBtn.Click += OnChangelogClick;
            Grid.SetColumn(_changelogBtn, 2);

            _updateNowBtn = new Button { Height = 26, Padding = new Thickness(12, 0, 12, 0), FontSize = 12 };
            _updateNowBtn.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
            _updateNowBtn.Click += OnUpdateNowClick;
            Grid.SetColumn(_updateNowBtn, 3);

            grid.Children.Add(icon);
            grid.Children.Add(textStack);
            grid.Children.Add(_changelogBtn);
            grid.Children.Add(_updateNowBtn);
            banner.Child = grid;
            return banner;
        }

        private Border BuildSystemNoticeBar()
        {
            var bar = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(20, 8, 20, 8),
                Visibility = Visibility.Collapsed
            };
            bar.SetResourceReference(Border.BackgroundProperty, "WarningBgBrush");
            bar.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Icons.Create(Icons.Warning, 14, "WarningFgBrush");
            icon.Margin = new Thickness(0, 0, 8, 0);
            _systemNoticeText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            _systemNoticeText.SetResourceReference(TextBlock.ForegroundProperty, "WarningFgBrush");
            row.Children.Add(icon);
            row.Children.Add(_systemNoticeText);
            bar.Child = row;
            return bar;
        }

        private UIElement BuildListPane()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Title row
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Column header
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Rows

            // Title row + slim filter bar (never overlaps summary even when Restore All is visible)
            var titleWrap = new StackPanel { Margin = new Thickness(20, 16, 20, 10) };
            var topTitleGrid = new Grid();
            topTitleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topTitleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            _pageTitleText = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) };
            _pageTitleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            _summaryText = new TextBlock { FontSize = 12.5 };
            _summaryText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            titleStack.Children.Add(_pageTitleText);
            titleStack.Children.Add(_summaryText);
            Grid.SetColumn(titleStack, 0);

            _restoreAllBtn = new Button { Height = 28, Padding = new Thickness(10, 0, 10, 0), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            _restoreAllBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
            _restoreAllBtn.Click += OnRestoreAllClick;
            Grid.SetColumn(_restoreAllBtn, 1);

            topTitleGrid.Children.Add(titleStack);
            topTitleGrid.Children.Add(_restoreAllBtn);

            var filterBar = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            filterBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _hideGhostsToggle = new CheckBox
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                IsChecked = _config.HideGhosts ?? true
            };
            _hideGhostsToggle.SetResourceReference(FrameworkElement.StyleProperty, "CompactToggleSwitchStyle");
            _hideGhostsToggle.Checked += (s, e) => OnHideGhostsToggled(true);
            _hideGhostsToggle.Unchecked += (s, e) => OnHideGhostsToggled(false);
            Grid.SetColumn(_hideGhostsToggle, 0);

            _categoryFilterBox = new ComboBox { Width = 152, Height = 29 };
            _categoryFilterBox.SetResourceReference(FrameworkElement.StyleProperty, "FlatComboBoxStyle");
            _categoryFilterBox.SelectionChanged += (s, e) =>
            {
                if (_rebuildingCategoryFilter) return;
                var item = _categoryFilterBox.SelectedItem as ComboBoxItem;
                if (item != null && item.Tag is DeviceCategory)
                {
                    _categoryFilter = (DeviceCategory)item.Tag;
                    ApplyFilterAndRender();
                }
            };
            Grid.SetColumn(_categoryFilterBox, 1);

            filterBar.Children.Add(_hideGhostsToggle);
            filterBar.Children.Add(_categoryFilterBox);

            titleWrap.Children.Add(topTitleGrid);
            titleWrap.Children.Add(filterBar);
            Grid.SetRow(titleWrap, 0);

            // Column Header (12px sentence-case, muted, NO fill band, 1px bottom border)
            var headerBorder = new Border
            {
                Height = 32,
                Padding = new Thickness(20, 0, 20, 0),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            headerBorder.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            var hGrid = CreateTableRowColumns();
            _colDevice = CreateHeaderText(HorizontalAlignment.Left);
            _colType = CreateHeaderText(HorizontalAlignment.Left);
            _colMac = CreateHeaderText(HorizontalAlignment.Left);
            _colBattery = CreateHeaderText(HorizontalAlignment.Center);
            _colStatus = CreateHeaderText(HorizontalAlignment.Right);
            Grid.SetColumn(_colDevice, 0);
            Grid.SetColumn(_colType, 1);
            Grid.SetColumn(_colMac, 2);
            Grid.SetColumn(_colBattery, 3);
            Grid.SetColumn(_colStatus, 4);
            hGrid.Children.Add(_colDevice);
            hGrid.Children.Add(_colType);
            hGrid.Children.Add(_colMac);
            hGrid.Children.Add(_colBattery);
            hGrid.Children.Add(_colStatus);
            headerBorder.Child = hGrid;
            Grid.SetRow(headerBorder, 1);

            // Device ListBox + Empty state
            var listHost = new Grid();
            Grid.SetRow(listHost, 2);

            _deviceList = new ListBox
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
                ItemContainerStyle = (Style)FindResource("DeviceListItemStyle")
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_deviceList, ScrollBarVisibility.Disabled);
            _deviceList.SelectionChanged += (s, e) =>
            {
                if (_suppressSelectionChanged) return;
                var item = _deviceList.SelectedItem as ListBoxItem;
                var dev = item != null ? item.Tag as BluetoothDeviceInfo : null;
                _inspector.SetDevice(dev);
                MaybeSyncSoundcoreState(dev);
            };

            _emptyStatePanel = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(24),
                Visibility = Visibility.Collapsed
            };
            _emptyStateTitle = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            _emptyStateTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            _emptyStateHint = new TextBlock { FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
            _emptyStateHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            _emptyStatePanel.Children.Add(_emptyStateTitle);
            _emptyStatePanel.Children.Add(_emptyStateHint);

            listHost.Children.Add(_deviceList);
            listHost.Children.Add(_emptyStatePanel);

            grid.Children.Add(titleWrap);
            grid.Children.Add(headerBorder);
            grid.Children.Add(listHost);
            return grid;
        }

        private Border BuildPendingApplyBar()
        {
            var bar = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(20, 11, 20, 11),
                Visibility = Visibility.Collapsed
            };
            bar.SetResourceReference(Border.BackgroundProperty, "WarningBgBrush");
            bar.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = Icons.Create(Icons.Warning, 15, "WarningFgBrush");
            icon.Margin = new Thickness(0, 0, 10, 0);

            _pendingBarText = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            _pendingBarText.SetResourceReference(TextBlock.ForegroundProperty, "WarningFgBrush");
            Grid.SetColumn(_pendingBarText, 1);

            _applyRestartBtn = new Button { Height = 32, Padding = new Thickness(14, 0, 14, 0) };
            _applyRestartBtn.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButtonStyle");
            _applyRestartBtn.Click += OnApplyRestartClick;
            Grid.SetColumn(_applyRestartBtn, 2);

            grid.Children.Add(icon);
            grid.Children.Add(_pendingBarText);
            grid.Children.Add(_applyRestartBtn);
            bar.Child = grid;
            return bar;
        }

        private void RefreshDevices(string selectMac = null)
        {
            if (selectMac == null)
            {
                var cur = _deviceList.SelectedItem as ListBoxItem;
                var curDev = cur != null ? cur.Tag as BluetoothDeviceInfo : null;
                if (curDev != null) selectMac = curDev.MacAddress;
            }

            _lastScan = _btService.ScanDevices(_config, _pendingRestartMacs);
            _allDevices = _lastScan.Devices;
            _lastScanFingerprint = ComputeScanFingerprint(_lastScan);

            UpdateSystemNotice();
            UpdateCounts();
            UpdatePendingBar();
            ApplyFilterAndRender(selectMac);
        }

        private async void TriggerBackgroundScanAsync()
        {
            if (_isScanning || _isBusy) return;
            _isScanning = true;
            try
            {
                var pendingSnapshot = new HashSet<string>(_pendingRestartMacs, StringComparer.OrdinalIgnoreCase);
                ScanResult scan = await Task.Run(() => _btService.ScanDevices(_config, pendingSnapshot));
                string fp = ComputeScanFingerprint(scan);
                if (string.Equals(fp, _lastScanFingerprint, StringComparison.Ordinal))
                    return;

                _lastScan = scan;
                _allDevices = scan.Devices;
                _lastScanFingerprint = fp;

                var cur = _deviceList.SelectedItem as ListBoxItem;
                var curDev = cur != null ? cur.Tag as BluetoothDeviceInfo : null;
                string selectedMac = curDev != null ? curDev.MacAddress : null;
                bool preserveForm = selectedMac != null && _inspector.HasUnsavedEdits;

                UpdateSystemNotice();
                UpdateCounts();
                UpdatePendingBar();
                ApplyFilterAndRender(selectedMac, preserveForm);
            }
            catch
            {
            }
            finally
            {
                _isScanning = false;
            }
        }

        private static string ComputeScanFingerprint(ScanResult scan)
        {
            var sb = new StringBuilder();
            sb.Append(scan.BluetoothServiceRunning ? '1' : '0');
            sb.Append('|').Append(scan.RadioCount);
            sb.Append('|').Append(scan.Devices.Count);
            foreach (var d in scan.Devices)
            {
                sb.Append(';').Append(d.MacAddress)
                  .Append('|').Append(d.CurrentName)
                  .Append('|').Append(d.Protocol)
                  .Append('|').Append((int)d.Status)
                  .Append('|').Append(d.BatteryPercent.HasValue ? d.BatteryPercent.Value.ToString() : "")
                  .Append('|').Append(d.HasRegistryName ? '1' : '0');
            }
            return sb.ToString();
        }

        private void UpdateSystemNotice()
        {
            if (!_lastScan.BluetoothServiceRunning && _allDevices.Count == 0)
            {
                _systemNoticeText.Text = LocalizationService.Get("BthStoppedNotice");
                _systemNoticeBar.Visibility = Visibility.Visible;
            }
            else if (!_lastScan.HasBluetoothRadio)
            {
                _systemNoticeText.Text = LocalizationService.Get("NoRadioNotice");
                _systemNoticeBar.Visibility = Visibility.Visible;
            }
            else
            {
                _systemNoticeBar.Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateCounts()
        {
            int total = _allDevices.Count;
            int conn = _allDevices.Count(d => d.Status == DeviceConnectionStatus.Connected);
            int renamed = _allDevices.Count(d => d.IsRenamed);
            int ghost = _allDevices.Count(d => d.Status == DeviceConnectionStatus.Ghost);

            _cntAll.Text = total.ToString();
            _cntConn.Text = conn.ToString();
            _cntRenamed.Text = renamed.ToString();
            _cntGhost.Text = ghost.ToString();

            _summaryText.Text = LocalizationService.Format("SummaryPattern", total, conn, ghost);
            _restoreAllBtn.Visibility = renamed > 0 ? Visibility.Visible : Visibility.Collapsed;
            _hideGhostsToggle.Visibility = (ghost > 0 && _activeTab != DeviceFilterTab.Ghost)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void OnHideGhostsToggled(bool hide)
        {
            _config.HideGhosts = hide;
            _configService.Save(_config);
            ApplyFilterAndRender();
        }

        private void UpdatePendingBar()
        {
            int pendingCount = _pendingRestartMacs.Count;
            if (pendingCount == 0)
            {
                _pendingBar.Visibility = Visibility.Collapsed;
                return;
            }

            string text = LocalizationService.Format("PendingBarText", pendingCount);
            int connCount = _allDevices.Count(d => d.Status == DeviceConnectionStatus.Connected);
            if (connCount > 0)
                text += LocalizationService.Format("PendingBarConnectedWarn", connCount);

            _pendingBarText.Text = text;
            _applyRestartBtn.Content = LocalizationService.Get(_isBusy ? "BtnApplying" : "BtnApplyRestart");
            _applyRestartBtn.IsEnabled = !_isBusy;
            _pendingBar.Visibility = Visibility.Visible;
        }

        private void ApplyFilterAndRender(string selectMac = null, bool preserveInspectorForm = false)
        {
            if (selectMac == null)
            {
                var curItem = _deviceList.SelectedItem as ListBoxItem;
                var curDev = curItem != null ? curItem.Tag as BluetoothDeviceInfo : null;
                if (curDev != null) selectMac = curDev.MacAddress;
            }

            string query = (_searchBox.Text ?? string.Empty).Trim().ToLowerInvariant();

            IEnumerable<BluetoothDeviceInfo> filtered = _allDevices;
            switch (_activeTab)
            {
                case DeviceFilterTab.Connected:
                    filtered = filtered.Where(d => d.Status == DeviceConnectionStatus.Connected);
                    break;
                case DeviceFilterTab.Renamed:
                    filtered = filtered.Where(d => d.IsRenamed);
                    break;
                case DeviceFilterTab.Ghost:
                    filtered = filtered.Where(d => d.Status == DeviceConnectionStatus.Ghost);
                    break;
            }

            if (_activeTab != DeviceFilterTab.Ghost && _hideGhostsToggle.IsChecked == true)
                filtered = filtered.Where(d => d.Status != DeviceConnectionStatus.Ghost);

            _hideGhostsToggle.Visibility = (_allDevices.Any(d => d.Status == DeviceConnectionStatus.Ghost) && _activeTab != DeviceFilterTab.Ghost)
                ? Visibility.Visible
                : Visibility.Collapsed;

            if (_categoryFilter != DeviceCategory.Auto)
                filtered = filtered.Where(d => d.EffectiveCategory == _categoryFilter);

            if (!string.IsNullOrEmpty(query))
            {
                string qHex = query.Replace(":", "").Replace("-", "");
                filtered = filtered.Where(d =>
                    (d.CurrentName ?? string.Empty).ToLowerInvariant().Contains(query) ||
                    (d.OriginalName ?? string.Empty).ToLowerInvariant().Contains(query) ||
                    (d.Note ?? string.Empty).ToLowerInvariant().Contains(query) ||
                    (d.FormattedMac ?? string.Empty).ToLowerInvariant().Contains(query) ||
                    (d.MacAddress ?? string.Empty).ToLowerInvariant().Contains(qHex));
            }

            var list = filtered.ToList();
            ListBoxItem toSelect = null;

            _suppressSelectionChanged = true;
            try
            {
                _deviceList.Items.Clear();
                foreach (var dev in list)
                {
                    var item = new ListBoxItem
                    {
                        Tag = dev,
                        Content = BuildDeviceRow(dev)
                    };
                    _deviceList.Items.Add(item);
                    if (selectMac != null && string.Equals(dev.MacAddress, selectMac, StringComparison.OrdinalIgnoreCase))
                        toSelect = item;
                }

                _emptyStatePanel.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateNavActiveStates();

                if (toSelect != null)
                    _deviceList.SelectedItem = toSelect;
            }
            finally
            {
                _suppressSelectionChanged = false;
            }

            if (toSelect != null)
            {
                var selDev = toSelect.Tag as BluetoothDeviceInfo;
                if (preserveInspectorForm)
                    _inspector.UpdateLiveMetadata(selDev);
                else
                    _inspector.SetDevice(selDev, false);
                MaybeSyncSoundcoreState(selDev);
            }
            else if (list.Count == 0 || _deviceList.SelectedItem == null)
            {
                _inspector.SetDevice(null);
            }
        }

        private UIElement BuildDeviceRow(BluetoothDeviceInfo dev)
        {
            var host = new Border { Height = 56, Padding = new Thickness(20, 0, 20, 0) };
            var grid = CreateTableRowColumns();

            // Col 0: Outline category icon + Name + subline
            var idRow = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            idRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            idRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var icon = Icons.CreateForCategory(dev.EffectiveCategory, 15, dev.Status == DeviceConnectionStatus.Ghost ? "TextMutedBrush" : "TextSecondaryBrush");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(icon, 0);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameLine = new Grid();
            nameLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nameLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string displayName = string.IsNullOrEmpty(dev.CurrentName)
                ? LocalizationService.Get("UnnamedDevice")
                : dev.CurrentName;

            var nameTb = new TextBlock
            {
                Text = displayName,
                FontSize = 13.5,
                FontWeight = FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            nameTb.SetResourceReference(TextBlock.ForegroundProperty, dev.Status == DeviceConnectionStatus.Ghost ? "TextMutedBrush" : "TextPrimaryBrush");
            Grid.SetColumn(nameTb, 0);
            nameLine.Children.Add(nameTb);

            if (dev.HasPendingRestart)
            {
                var dot = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.SetResourceReference(Shape.FillProperty, "WarningDotBrush");
                Grid.SetColumn(dot, 1);
                nameLine.Children.Add(dot);
            }
            textStack.Children.Add(nameLine);

            string subline = BuildRowSubline(dev);
            if (!string.IsNullOrEmpty(subline))
            {
                var subTb = new TextBlock
                {
                    Text = subline,
                    FontSize = 11.5,
                    Margin = new Thickness(0, 2, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                subTb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                textStack.Children.Add(subTb);
            }
            Grid.SetColumn(textStack, 1);

            idRow.Children.Add(icon);
            idRow.Children.Add(textStack);
            Grid.SetColumn(idRow, 0);

            // Col 1: Protocol chip (monochrome)
            var typeChip = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            typeChip.SetResourceReference(Border.BackgroundProperty, "NeutralPillBgBrush");
            var typeTb = new TextBlock { Text = dev.Protocol, FontSize = 11, FontWeight = FontWeights.Medium };
            typeTb.SetResourceReference(TextBlock.ForegroundProperty, "NeutralPillFgBrush");
            typeChip.Child = typeTb;
            Grid.SetColumn(typeChip, 1);

            // Col 2: Monospace MAC
            var macTb = new TextBlock
            {
                Text = dev.FormattedMac,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            macTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Grid.SetColumn(macTb, 2);

            // Col 3: Centered circular BatteryRing (only when Connected; muted dash when offline/paired)
            int? liveBattery = dev.Status == DeviceConnectionStatus.Connected ? dev.BatteryPercent : (int?)null;
            var batElem = Icons.CreateBatteryRing(liveBattery, 32, HorizontalAlignment.Center);
            Grid.SetColumn(batElem, 3);

            // Col 4: Single pale status pill
            var statusPill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusTb = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium };
            if (dev.Status == DeviceConnectionStatus.Connected)
            {
                statusPill.SetResourceReference(Border.BackgroundProperty, "PositiveBgBrush");
                statusTb.SetResourceReference(TextBlock.ForegroundProperty, "PositiveFgBrush");
                statusTb.Text = LocalizationService.Get("StatusConnected");
            }
            else if (dev.Status == DeviceConnectionStatus.Ghost)
            {
                statusPill.SetResourceReference(Border.BackgroundProperty, "NegativeBgBrush");
                statusTb.SetResourceReference(TextBlock.ForegroundProperty, "NegativeFgBrush");
                statusTb.Text = LocalizationService.Get("StatusGhost");
            }
            else
            {
                statusPill.SetResourceReference(Border.BackgroundProperty, "NeutralPillBgBrush");
                statusTb.SetResourceReference(TextBlock.ForegroundProperty, "NeutralPillFgBrush");
                statusTb.Text = LocalizationService.Get("StatusPaired");
            }
            statusPill.Child = statusTb;
            Grid.SetColumn(statusPill, 4);

            grid.Children.Add(idRow);
            grid.Children.Add(typeChip);
            grid.Children.Add(macTb);
            grid.Children.Add(batElem);
            grid.Children.Add(statusPill);
            host.Child = grid;
            return host;
        }

        private string BuildRowSubline(BluetoothDeviceInfo dev)
        {
            if (dev.Status == DeviceConnectionStatus.Ghost && string.IsNullOrEmpty(dev.Note))
                return LocalizationService.Get("SubGhostHint");

            if (dev.IsRenamed && !string.IsNullOrEmpty(dev.Note))
                return LocalizationService.Format("SubOriginalPattern", dev.OriginalName) + "  ·  " + dev.Note;

            if (dev.IsRenamed)
                return LocalizationService.Format("SubOriginalPattern", dev.OriginalName);

            return dev.Note;
        }

        private void SwitchTab(DeviceFilterTab tab)
        {
            _activeTab = tab;
            UpdatePageTitle();
            ApplyFilterAndRender();
        }

        private void UpdatePageTitle()
        {
            switch (_activeTab)
            {
                case DeviceFilterTab.Connected: _pageTitleText.Text = LocalizationService.Get("PageTitleConnected"); break;
                case DeviceFilterTab.Renamed: _pageTitleText.Text = LocalizationService.Get("PageTitleRenamed"); break;
                case DeviceFilterTab.Ghost: _pageTitleText.Text = LocalizationService.Get("PageTitleGhost"); break;
                default: _pageTitleText.Text = LocalizationService.Get("PageTitleAll"); break;
            }
        }

        private void UpdateNavActiveStates()
        {
            _navAllBtn.Tag = _activeTab == DeviceFilterTab.All ? "Active" : "Inactive";
            _navConnBtn.Tag = _activeTab == DeviceFilterTab.Connected ? "Active" : "Inactive";
            _navRenamedBtn.Tag = _activeTab == DeviceFilterTab.Renamed ? "Active" : "Inactive";
            _navGhostBtn.Tag = _activeTab == DeviceFilterTab.Ghost ? "Active" : "Inactive";
        }

        // --- Actions ---

        private void OnInspectorSave(BluetoothDeviceInfo device, string newName, DeviceCategory userCategory, DeviceBrand? userBrand, string note)
        {
            try
            {
                bool nameChanged;
                _btService.SaveDeviceChanges(device, newName, userCategory, userBrand, note, _config, _pendingRestartMacs, out nameChanged);
                _configService.Save(_config);
                UpdateCounts();
                UpdatePendingBar();
                ApplyFilterAndRender(device.MacAddress);
                _inspector.ShowFeedback(
                    LocalizationService.Get(nameChanged ? "MsgSavedPending" : "MsgSavedNoteOnly"),
                    nameChanged ? "warning" : "positive");
            }
            catch (Exception ex)
            {
                _inspector.ShowFeedback(LocalizationService.Format("MsgSaveFailed", ex.Message), "negative");
            }
        }

        private async void MaybeSyncSoundcoreState(BluetoothDeviceInfo device)
        {
            if (device == null || device.EffectiveBrand != DeviceBrand.Soundcore || device.Status != DeviceConnectionStatus.Connected)
            {
                _lastSyncedSoundcoreMac = null;
                if (_soundcoreStateCts != null)
                {
                    _soundcoreStateCts.Cancel();
                    _soundcoreStateCts = null;
                }
                _inspector.SetSoundcoreModeState(null, false);
                return;
            }

            if (string.Equals(_lastSyncedSoundcoreMac, device.MacAddress, StringComparison.OrdinalIgnoreCase))
                return;

            _lastSyncedSoundcoreMac = device.MacAddress;
            if (_soundcoreStateCts != null)
                _soundcoreStateCts.Cancel();
            var cts = new CancellationTokenSource();
            _soundcoreStateCts = cts;

            _inspector.SetSoundcoreModeState(null, true);
            try
            {
                var state = await _soundcoreService.ReadStateAsync(device, cts.Token);
                if (cts.IsCancellationRequested) return;
                _inspector.SetSoundcoreModeState(state.CurrentMode, false);
            }
            catch
            {
                if (!cts.IsCancellationRequested)
                    _inspector.SetSoundcoreModeState(null, false);
            }
        }

        private async void OnSoundcoreModeRequested(BluetoothDeviceInfo device, SoundcoreAmbientMode mode)
        {
            if (device == null || _isBusy) return;
            _isBusy = true;
            _inspector.SetSoundcoreModeState(null, true);
            try
            {
                var res = await _soundcoreService.SetAmbientModeAsync(device, mode);
                if (res.Success)
                {
                    _inspector.SetSoundcoreModeState(mode, false);
                    _inspector.ShowFeedback(
                        LocalizationService.Format("MsgSoundcoreApplied", DeviceInspectorView.GetSoundcoreModeDisplayName(mode)),
                        "positive");
                }
                else
                {
                    _inspector.SetSoundcoreModeState(null, false);
                    _inspector.ShowFeedback(
                        LocalizationService.Format(res.MessageKey, res.Detail),
                        "negative");
                }
            }
            finally
            {
                _isBusy = false;
            }
        }

        private void OnInspectorRestore(BluetoothDeviceInfo device)
        {
            try
            {
                if (_btService.RestoreOriginalName(device, _config, _pendingRestartMacs))
                {
                    _configService.Save(_config);
                    UpdateCounts();
                    UpdatePendingBar();
                    ApplyFilterAndRender(device.MacAddress);
                    _inspector.ShowFeedback(LocalizationService.Get("MsgRestored"), "warning");
                }
            }
            catch (Exception ex)
            {
                _inspector.ShowFeedback(LocalizationService.Format("MsgSaveFailed", ex.Message), "negative");
            }
        }

        private async void OnInspectorToggleConnect(BluetoothDeviceInfo device, bool connect)
        {
            if (_isBusy) return;
            _isBusy = true;
            try
            {
                var res = await _btService.SetDeviceConnectionAsync(device, connect);
                if (res.Success)
                {
                    _inspector.ShowFeedback(LocalizationService.Get(res.MessageKey), "positive");
                    RefreshDevices(device.MacAddress);
                }
                else
                {
                    _inspector.ShowFeedback(
                        LocalizationService.Get(res.MessageKey),
                        res.IsBleSleepNotice ? "info" : "warning");
                }
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async void OnInspectorRemove(BluetoothDeviceInfo device)
        {
            string name = string.IsNullOrEmpty(device.CurrentName) ? LocalizationService.Get("UnnamedDevice") : device.CurrentName;
            bool ok = DialogWindows.ShowConfirm(
                this,
                LocalizationService.Get("ConfirmRemoveTitle"),
                LocalizationService.Get("ConfirmRemoveBody"),
                LocalizationService.Get("BtnConfirm"),
                true,
                new[] { name + "  (" + device.FormattedMac + ")" });

            if (!ok) return;

            var res = await _btService.RemoveDeviceAsync(device);
            if (res.Success)
            {
                _pendingRestartMacs.Remove(device.MacAddress);
                RefreshDevices();
            }
            else
            {
                _inspector.ShowFeedback(LocalizationService.Format(res.MessageKey, res.Detail), "negative");
            }
        }

        private async void OnApplyRestartClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            _isBusy = true;
            UpdatePendingBar();

            try
            {
                var res = await _btService.ApplyChangesRestartBluetoothAsync(_allDevices, _pendingRestartMacs, _config);
                if (res.Success)
                {
                    _pendingRestartMacs.Clear();
                    RefreshDevices();
                    _inspector.ShowFeedback(LocalizationService.Get(res.MessageKey), "positive");
                }
                else
                {
                    string msg = string.IsNullOrEmpty(res.Detail)
                        ? LocalizationService.Get(res.MessageKey)
                        : LocalizationService.Format(res.MessageKey, res.Detail);
                    _inspector.ShowFeedback(msg, "negative");
                }
            }
            finally
            {
                _isBusy = false;
                UpdatePendingBar();
            }
        }

        private void OnRestoreAllClick(object sender, RoutedEventArgs e)
        {
            var renamed = _allDevices.Where(d => d.IsRenamed).ToList();
            if (renamed.Count == 0) return;

            bool ok = DialogWindows.ShowConfirm(
                this,
                LocalizationService.Get("ConfirmRestoreAllTitle"),
                LocalizationService.Format("ConfirmRestoreAllBody", renamed.Count),
                LocalizationService.Get("BtnConfirm"),
                false,
                renamed.Select(d => d.CurrentName + "  ->  " + d.OriginalName));

            if (!ok) return;

            _btService.RestoreAllOriginalNames(renamed, _config, _pendingRestartMacs);
            _configService.Save(_config);
            UpdateCounts();
            UpdatePendingBar();
            ApplyFilterAndRender();
        }

        private void OnReapplySavedClick()
        {
            int count = _btService.ReapplySavedNames(_allDevices, _config, _pendingRestartMacs);
            if (count > 0)
            {
                _configService.Save(_config);
                UpdateCounts();
                UpdatePendingBar();
                ApplyFilterAndRender();
                _inspector.ShowFeedback(LocalizationService.Format("MsgReapplied", count), "warning");
            }
            else
            {
                _inspector.ShowFeedback(LocalizationService.Get("MsgNothingToReapply"), "info");
            }
        }

        private void OnCleanGhostClick()
        {
            var ghosts = _allDevices.Where(d => d.Status == DeviceConnectionStatus.Ghost && !d.HasRegistryName).ToList();
            if (ghosts.Count == 0)
            {
                _inspector.ShowFeedback(LocalizationService.Get("MsgNoGhost"), "info");
                return;
            }

            bool ok = DialogWindows.ShowConfirm(
                this,
                LocalizationService.Get("ConfirmCleanGhostTitle"),
                LocalizationService.Format("ConfirmCleanGhostBody", ghosts.Count),
                LocalizationService.Get("BtnConfirm"),
                true,
                ghosts.Select(g => g.FormattedMac));

            if (!ok) return;

            string err;
            int removed = _btService.CleanGhostEntries(ghosts, out err);
            RefreshDevices();
            if (!string.IsNullOrEmpty(err))
                _inspector.ShowFeedback(LocalizationService.Format("MsgSaveFailed", err), "negative");
            else
                _inspector.ShowFeedback(LocalizationService.Format("MsgCleanedGhost", removed), "positive");
        }

        private void OnExportImportClick()
        {
            string action = DialogWindows.ShowExportImportChoice(this);
            if (action == "export")
            {
                var dlg = new SaveFileDialog
                {
                    Filter = "JSON files (*.json)|*.json",
                    FileName = "BlueForge_Backup.json"
                };
                if (dlg.ShowDialog(this) == true)
                {
                    try
                    {
                        _configService.ExportToFile(dlg.FileName, _config, _appVersion);
                        _inspector.ShowFeedback(LocalizationService.Get("MsgExported"), "positive");
                    }
                    catch (Exception ex)
                    {
                        _inspector.ShowFeedback(LocalizationService.Format("MsgSaveFailed", ex.Message), "negative");
                    }
                }
            }
            else if (action == "import")
            {
                var dlg = new OpenFileDialog
                {
                    Filter = "JSON files (*.json)|*.json"
                };
                if (dlg.ShowDialog(this) == true)
                {
                    try
                    {
                        var bundle = _configService.ImportFromFile(dlg.FileName);
                        int total, matched, savedLater;
                        int renamed = _btService.ApplyImportedBundle(
                            bundle, _allDevices, _config, _pendingRestartMacs,
                            out total, out matched, out savedLater);
                        _configService.Save(_config);
                        UpdateCounts();
                        UpdatePendingBar();
                        ApplyFilterAndRender();
                        _inspector.ShowFeedback(
                            LocalizationService.Format("ImportSummary", total, matched, renamed, savedLater),
                            renamed > 0 ? "warning" : "positive");
                    }
                    catch (Exception ex)
                    {
                        _inspector.ShowFeedback(LocalizationService.Format("MsgSaveFailed", ex.Message), "negative");
                    }
                }
            }
        }

        // --- Auto-Update ---

        private async void CheckUpdatesInBackgroundAsync(bool silent)
        {
            if (!silent)
            {
                _updateStatusText.Text = LocalizationService.Get("UpdateChecking");
                _checkUpdateBtn.IsEnabled = false;
            }

            try
            {
                var res = await _updateService.CheckForUpdateAsync(_appVersion, silent);
                if (res.HasUpdate && res.Manifest != null)
                {
                    _availableUpdate = res.Manifest;
                    _updateDot.SetResourceReference(Shape.FillProperty, "AccentBrush");
                    _updateStatusText.Text = LocalizationService.Format("UpdateAvailableShort", res.Manifest.Version);
                    _updateBannerText.Text = LocalizationService.Format("UpdateBannerText", res.Manifest.Version);
                    _updateBanner.Visibility = Visibility.Visible;
                }
                else if (!string.IsNullOrEmpty(res.ErrorMessage) && !silent)
                {
                    _updateDot.SetResourceReference(Shape.FillProperty, "WarningDotBrush");
                    _updateStatusText.Text = LocalizationService.Get("UpdateCheckFailed");
                }
                else
                {
                    _updateDot.SetResourceReference(Shape.FillProperty, "TextMutedBrush");
                    _updateStatusText.Text = LocalizationService.Get("UpdateUpToDate");
                }
            }
            finally
            {
                _checkUpdateBtn.IsEnabled = true;
            }
        }

        private void OnChangelogClick(object sender, RoutedEventArgs e)
        {
            if (_availableUpdate == null) return;
            if (DialogWindows.ShowChangelog(this, _availableUpdate))
                StartUpdateDownload();
        }

        private void OnUpdateNowClick(object sender, RoutedEventArgs e)
        {
            StartUpdateDownload();
        }

        private async void StartUpdateDownload()
        {
            if (_availableUpdate == null || _isBusy) return;
            _isBusy = true;
            _updateNowBtn.IsEnabled = false;
            _changelogBtn.IsEnabled = false;
            _updateProgress.Visibility = Visibility.Visible;
            _updateProgress.Value = 0;

            try
            {
                var progress = new Progress<int>(pct =>
                {
                    _updateProgress.Value = pct;
                    _updateBannerText.Text = LocalizationService.Format("UpdateDownloading", pct);
                });

                await _updateService.DownloadAndApplyUpdateAsync(_availableUpdate, progress, CancellationToken.None);
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                _updateProgress.Visibility = Visibility.Collapsed;
                _updateBannerText.Text = LocalizationService.Format("UpdateError", ex.Message);
                _updateNowBtn.IsEnabled = true;
                _changelogBtn.IsEnabled = true;
                _isBusy = false;
            }
        }

        // --- Localization & Theme ---

        private void RefreshLocalizedTexts()
        {
            _searchPlaceholder.Text = LocalizationService.Get("SearchPlaceholder");
            _refreshBtnText.Text = LocalizationService.Get("BtnRefresh");
            _themeToggleBtn.ToolTip = LocalizationService.Get("BtnToggleTheme");

            _lblNavViews.Text = LocalizationService.Get("NavViews");
            _navAllTxt.Text = LocalizationService.Get("NavAll");
            _navConnTxt.Text = LocalizationService.Get("NavConnected");
            _navRenamedTxt.Text = LocalizationService.Get("NavRenamed");
            _navGhostTxt.Text = LocalizationService.Get("NavGhost");

            _lblNavTools.Text = LocalizationService.Get("NavTools");
            _lblToolReapply.Text = LocalizationService.Get("ToolReapply");
            _lblToolCleanGhost.Text = LocalizationService.Get("ToolCleanGhost");
            _lblToolExportImport.Text = LocalizationService.Get("ToolExportImport");

            _lblNavShortcuts.Text = LocalizationService.Get("NavShortcuts");
            _lblShortBt.Text = LocalizationService.Get("ShortcutBluetooth");
            _lblShortSound.Text = LocalizationService.Get("ShortcutSound");
            _lblShortPrinters.Text = LocalizationService.Get("ShortcutDevicesPrinters");

            _checkUpdateBtn.Content = LocalizationService.Get("BtnCheckUpdate");
            _changelogBtn.Content = LocalizationService.Get("BtnChangelog");
            _updateNowBtn.Content = LocalizationService.Get("BtnUpdateNow");
            _updateStatusText.Text = _availableUpdate != null
                ? LocalizationService.Format("UpdateAvailableShort", _availableUpdate.Version)
                : LocalizationService.Get("UpdateUpToDate");
            if (_availableUpdate != null)
                _updateBannerText.Text = LocalizationService.Format("UpdateBannerText", _availableUpdate.Version);

            _hideGhostsToggle.Content = LocalizationService.Get("ToggleHideGhosts");
            _restoreAllBtn.Content = LocalizationService.Get("BtnRestoreAll");
            _colDevice.Text = LocalizationService.Get("ColDevice");
            _colType.Text = LocalizationService.Get("ColType");
            _colMac.Text = LocalizationService.Get("ColMac");
            _colBattery.Text = LocalizationService.Get("ColBattery");
            _colStatus.Text = LocalizationService.Get("ColStatus");
            _emptyStateTitle.Text = LocalizationService.Get("EmptyListTitle");
            _emptyStateHint.Text = LocalizationService.Get("EmptyListHint");

            // Rebuild category filter ComboBox preserving current filter & selected device
            string preservedMac = null;
            var selItem = _deviceList.SelectedItem as ListBoxItem;
            var selDev = selItem != null ? selItem.Tag as BluetoothDeviceInfo : null;
            if (selDev != null) preservedMac = selDev.MacAddress;

            var curCat = _categoryFilter;
            _rebuildingCategoryFilter = true;
            try
            {
                _categoryFilterBox.Items.Clear();
                foreach (DeviceCategory cat in Enum.GetValues(typeof(DeviceCategory)))
                {
                    _categoryFilterBox.Items.Add(new ComboBoxItem
                    {
                        Tag = cat,
                        Content = cat == DeviceCategory.Auto
                            ? LocalizationService.Get("CatAll")
                            : DeviceInspectorView.GetCategoryDisplayName(cat)
                    });
                }
                for (int i = 0; i < _categoryFilterBox.Items.Count; i++)
                {
                    var item = _categoryFilterBox.Items[i] as ComboBoxItem;
                    if (item != null && item.Tag is DeviceCategory && (DeviceCategory)item.Tag == curCat)
                    {
                        _categoryFilterBox.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                _rebuildingCategoryFilter = false;
            }

            UpdatePageTitle();
            UpdateCounts();
            UpdateSystemNotice();
            UpdatePendingBar();
            ApplyFilterAndRender(preservedMac);
            _inspector.RefreshLocalizedTexts();
        }

        private void UpdateThemeIcon()
        {
            _themeToggleBtn.Content = Icons.Create(_themeService.IsDark ? Icons.Sun : Icons.Moon, 14, "TextPrimaryBrush");
            ThemeService.ApplyWindowTitleBarTheme(this, _themeService.IsDark);
        }

        private void UpdateLanguageToggleVisual()
        {
            bool isEn = string.Equals(_locService.CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);
            ApplyLangStyle(_langViBtn, !isEn);
            ApplyLangStyle(_langEnBtn, isEn);
        }

        private static void ApplyLangStyle(Button btn, bool active)
        {
            if (active)
            {
                btn.SetResourceReference(Button.BackgroundProperty, "ActiveBrush");
                btn.SetResourceReference(Button.ForegroundProperty, "TextPrimaryBrush");
                btn.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                btn.Background = Brushes.Transparent;
                btn.SetResourceReference(Button.ForegroundProperty, "TextMutedBrush");
                btn.FontWeight = FontWeights.Normal;
            }
        }

        // --- Layout Helpers ---

        private static Grid CreateTableRowColumns()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(66) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(142) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            return g;
        }

        private static TextBlock CreateHeaderText(HorizontalAlignment align)
        {
            var tb = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.Normal,
                HorizontalAlignment = align,
                VerticalAlignment = VerticalAlignment.Center
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            return tb;
        }

        private static TextBlock CreateGroupLabel()
        {
            var tb = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Margin = new Thickness(10, 8, 0, 6)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            return tb;
        }

        private static Button CreateNavButton(string iconData, out TextBlock label, out TextBlock count, Action onClick)
        {
            var btn = new Button { Tag = "Inactive" };
            btn.SetResourceReference(FrameworkElement.StyleProperty, "SidebarNavButtonStyle");

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = Icons.Create(iconData, 14, "TextSecondaryBrush");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(icon, 0);

            label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(label, 1);

            count = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            count.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(count, 2);

            g.Children.Add(icon);
            g.Children.Add(label);
            g.Children.Add(count);
            btn.Content = g;
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private static Button CreateToolButton(string iconData, out TextBlock label, Action onClick)
        {
            var btn = new Button { Tag = "Inactive" };
            btn.SetResourceReference(FrameworkElement.StyleProperty, "SidebarNavButtonStyle");

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var icon = Icons.Create(iconData, 14, "TextSecondaryBrush");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(icon, 0);

            label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(label, 1);

            g.Children.Add(icon);
            g.Children.Add(label);
            btn.Content = g;
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private static Button CreateLangSegment(string code, Action onClick)
        {
            var btn = new Button
            {
                Content = code,
                Width = 30,
                Height = 24,
                Padding = new Thickness(0),
                FontSize = 11,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                FocusVisualStyle = null
            };
            var tmpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tmpl.VisualTree = bd;
            btn.Template = tmpl;
            btn.Click += (s, e) => onClick();
            return btn;
        }

        private static void OpenShellTarget(string fileName, string arguments = null)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    UseShellExecute = true
                };
                if (!string.IsNullOrEmpty(arguments))
                    psi.Arguments = arguments;
                Process.Start(psi);
            }
            catch
            {
            }
        }
    }
}
