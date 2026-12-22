using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BlueForge.Models;
using BlueForge.Services;

namespace BlueForge.Views
{
    public sealed class DeviceInspectorView : Border
    {
        private readonly Grid _emptyPanel;
        private readonly ScrollViewer _detailScroll;
        private readonly Border _iconHolder;
        private readonly TextBlock _titleText;
        private readonly Border _protocolChip;
        private readonly TextBlock _protocolText;
        private readonly Border _statusPill;
        private readonly TextBlock _statusText;
        private readonly TextBlock _macValue;
        private readonly Button _copyMacBtn;
        private readonly Grid _batteryRow;
        private readonly Border _batteryHolder;
        private readonly TextBlock _protocolValue;

        private readonly Button _connectBtn;
        private readonly TextBlock _connectBtnText;
        private readonly Button _removeBtn;

        // Soundcore ANC / Transparency / Normal card
        private readonly Border _soundcoreCard;
        private readonly TextBlock _lblSoundcoreTitle;
        private readonly TextBlock _soundcoreStatusText;
        private readonly Button _scAncBtn;
        private readonly Button _scTransBtn;
        private readonly Button _scNormalBtn;
        private readonly TextBlock _soundcoreHint;
        private SoundcoreAmbientMode? _currentSoundcoreMode;
        private bool _soundcoreBusy;

        private readonly TextBox _nameBox;
        private readonly TextBlock _originalHint;
        private readonly TextBlock _reapplyHint;
        private readonly TextBlock _pendingHint;
        private readonly TextBlock _bleLockHint;
        private readonly ComboBox _categoryBox;
        private readonly ComboBox _brandBox;
        private readonly CheckBox _advancedBrandToggle;
        private readonly TextBox _noteBox;
        private readonly Button _saveBtn;
        private readonly Button _restoreBtn;

        private readonly Border _feedbackBox;
        private readonly TextBlock _feedbackText;

        private readonly TextBlock _emptyTitle;
        private readonly TextBlock _emptyHint;
        private readonly TextBlock _lblMac;
        private readonly TextBlock _lblBattery;
        private readonly TextBlock _lblProtocol;
        private readonly TextBlock _lblDisplayName;
        private readonly TextBlock _lblCategory;
        private readonly TextBlock _lblBrand;
        private readonly TextBlock _lblNote;

        private BluetoothDeviceInfo _device;
        private readonly DispatcherTimer _copyTimer;
        private bool _suppressBinding;

        public event Action<BluetoothDeviceInfo, string, DeviceCategory, DeviceBrand?, string> SaveRequested;
        public event Action<BluetoothDeviceInfo> RestoreRequested;
        public event Action<BluetoothDeviceInfo, bool> ToggleConnectRequested;
        public event Action<BluetoothDeviceInfo> RemoveRequested;
        public event Action<BluetoothDeviceInfo, SoundcoreAmbientMode> SoundcoreModeRequested;
        public event Action<bool> AdvancedBrandToggled;

        public DeviceInspectorView()
        {
            Width = 328;
            BorderThickness = new Thickness(1, 0, 0, 0);
            SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            SetResourceReference(Border.BackgroundProperty, "RaisedBrush");

            _copyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
            _copyTimer.Tick += (s, e) =>
            {
                _copyTimer.Stop();
                _copyMacBtn.Content = Icons.Create(Icons.Copy, 13, "TextSecondaryBrush");
            };

            var root = new Grid();

            // Empty state
            _emptyPanel = new Grid { Margin = new Thickness(28) };
            var emptyStack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var emptyIcon = Icons.Create(Icons.Bluetooth, 26, "TextMutedBrush", 1.3);
            emptyIcon.Margin = new Thickness(0, 0, 0, 12);
            _emptyTitle = new TextBlock
            {
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _emptyTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            _emptyHint = new TextBlock
            {
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                LineHeight = 18
            };
            _emptyHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            emptyStack.Children.Add(emptyIcon);
            emptyStack.Children.Add(_emptyTitle);
            emptyStack.Children.Add(_emptyHint);
            _emptyPanel.Children.Add(emptyStack);

            // Detail scroll view
            _detailScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Visibility = Visibility.Collapsed
            };

            var content = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };

            // Header
            var headerRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _iconHolder = new Border
            {
                Width = 24,
                Height = 24,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 10, 0)
            };
            Grid.SetColumn(_iconHolder, 0);

            var titleStack = new StackPanel();
            Grid.SetColumn(titleStack, 1);

            _titleText = new TextBlock
            {
                FontSize = 15.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            };
            _titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");

            var badgeRow = new WrapPanel { Orientation = Orientation.Horizontal };
            _statusPill = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 6, 0)
            };
            _statusText = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium };
            _statusPill.Child = _statusText;

            _protocolChip = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2)
            };
            _protocolChip.SetResourceReference(Border.BackgroundProperty, "NeutralPillBgBrush");
            _protocolText = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Medium };
            _protocolText.SetResourceReference(TextBlock.ForegroundProperty, "NeutralPillFgBrush");
            _protocolChip.Child = _protocolText;

            badgeRow.Children.Add(_statusPill);
            badgeRow.Children.Add(_protocolChip);
            titleStack.Children.Add(_titleText);
            titleStack.Children.Add(badgeRow);

            headerRow.Children.Add(_iconHolder);
            headerRow.Children.Add(titleStack);
            content.Children.Add(headerRow);

            // Metadata key-value well
            var metaCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 0, 10)
            };
            metaCard.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            metaCard.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

            var metaStack = new StackPanel();

            // MAC row
            var macRow = new Grid { Height = 26 };
            macRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            macRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            macRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _lblMac = CreateMetaLabel();
            _macValue = new TextBlock
            {
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 4, 0)
            };
            _macValue.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            Grid.SetColumn(_macValue, 1);

            _copyMacBtn = new Button
            {
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                Content = Icons.Create(Icons.Copy, 13, "TextSecondaryBrush")
            };
            _copyMacBtn.SetResourceReference(FrameworkElement.StyleProperty, "GhostButtonStyle");
            _copyMacBtn.Click += OnCopyMacClick;
            Grid.SetColumn(_copyMacBtn, 2);

            macRow.Children.Add(_lblMac);
            macRow.Children.Add(_macValue);
            macRow.Children.Add(_copyMacBtn);

            // Battery row (circular ring gauge when battery data is available)
            _batteryRow = new Grid { Height = 26, Margin = new Thickness(0, 2, 0, 2) };
            _batteryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _batteryRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _lblBattery = CreateMetaLabel();
            _batteryHolder = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_batteryHolder, 1);
            _batteryRow.Children.Add(_lblBattery);
            _batteryRow.Children.Add(_batteryHolder);

            // Protocol row
            var protoRow = new Grid { Height = 24 };
            protoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            protoRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _lblProtocol = CreateMetaLabel();
            _protocolValue = new TextBlock
            {
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            _protocolValue.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            Grid.SetColumn(_protocolValue, 1);
            protoRow.Children.Add(_lblProtocol);
            protoRow.Children.Add(_protocolValue);

            metaStack.Children.Add(macRow);
            metaStack.Children.Add(_batteryRow);
            metaStack.Children.Add(protoRow);
            metaCard.Child = metaStack;
            content.Children.Add(metaCard);

            // Quick actions: Connect/Disconnect + Remove
            var actionRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _connectBtn = new Button();
            _connectBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
            var connContent = new StackPanel { Orientation = Orientation.Horizontal };
            connContent.Children.Add(Icons.Create(Icons.Plug, 13, "TextPrimaryBrush"));
            _connectBtnText = new TextBlock { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            connContent.Children.Add(_connectBtnText);
            _connectBtn.Content = connContent;
            _connectBtn.Click += (s, e) =>
            {
                if (_device != null && ToggleConnectRequested != null)
                    ToggleConnectRequested(_device, _device.Status != DeviceConnectionStatus.Connected);
            };
            Grid.SetColumn(_connectBtn, 0);

            _removeBtn = new Button();
            _removeBtn.SetResourceReference(FrameworkElement.StyleProperty, "DangerButtonStyle");
            _removeBtn.Click += (s, e) =>
            {
                if (_device != null && RemoveRequested != null)
                    RemoveRequested(_device);
            };
            Grid.SetColumn(_removeBtn, 2);

            actionRow.Children.Add(_connectBtn);
            actionRow.Children.Add(_removeBtn);
            content.Children.Add(actionRow);

            // Soundcore Controls card (visible only when EffectiveBrand == Soundcore)
            _soundcoreCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 12),
                Visibility = Visibility.Collapsed
            };
            _soundcoreCard.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            _soundcoreCard.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

            var scStack = new StackPanel();
            var scHeader = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            scHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lblSoundcoreTitle = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            _lblSoundcoreTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            _soundcoreStatusText = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            _soundcoreStatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            Grid.SetColumn(_soundcoreStatusText, 1);
            scHeader.Children.Add(_lblSoundcoreTitle);
            scHeader.Children.Add(_soundcoreStatusText);

            var scModes = new Grid();
            scModes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scModes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            scModes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scModes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            scModes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _scAncBtn = CreateSoundcoreModeBtn(SoundcoreAmbientMode.NoiseCanceling);
            _scTransBtn = CreateSoundcoreModeBtn(SoundcoreAmbientMode.Transparency);
            _scNormalBtn = CreateSoundcoreModeBtn(SoundcoreAmbientMode.Normal);
            Grid.SetColumn(_scAncBtn, 0);
            Grid.SetColumn(_scTransBtn, 2);
            Grid.SetColumn(_scNormalBtn, 4);
            scModes.Children.Add(_scAncBtn);
            scModes.Children.Add(_scTransBtn);
            scModes.Children.Add(_scNormalBtn);

            _soundcoreHint = new TextBlock
            {
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
                Visibility = Visibility.Collapsed
            };
            _soundcoreHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

            scStack.Children.Add(scHeader);
            scStack.Children.Add(scModes);
            scStack.Children.Add(_soundcoreHint);
            _soundcoreCard.Child = scStack;
            content.Children.Add(_soundcoreCard);

            // Hairline divider
            var divider = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 12) };
            divider.SetResourceReference(Border.BackgroundProperty, "RuleBrush");
            content.Children.Add(divider);

            // Display name field
            _lblDisplayName = CreateFormLabel();
            _nameBox = new TextBox { Margin = new Thickness(0, 6, 0, 4) };
            _nameBox.SetResourceReference(FrameworkElement.StyleProperty, "FlatTextBoxStyle");
            content.Children.Add(_lblDisplayName);
            content.Children.Add(_nameBox);

            _originalHint = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2), Visibility = Visibility.Collapsed };
            _originalHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            content.Children.Add(_originalHint);

            _reapplyHint = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2), Visibility = Visibility.Collapsed };
            _reapplyHint.SetResourceReference(TextBlock.ForegroundProperty, "WarningFgBrush");
            content.Children.Add(_reapplyHint);

            _pendingHint = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2), Visibility = Visibility.Collapsed };
            _pendingHint.SetResourceReference(TextBlock.ForegroundProperty, "WarningFgBrush");
            content.Children.Add(_pendingHint);

            _bleLockHint = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, LineHeight = 16, Margin = new Thickness(0, 2, 0, 2), Visibility = Visibility.Collapsed };
            _bleLockHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            content.Children.Add(_bleLockHint);

            // Category dropdown (full width so Vietnamese labels never truncate)
            _lblCategory = CreateFormLabel();
            _lblCategory.Margin = new Thickness(0, 8, 0, 0);
            _categoryBox = new ComboBox { Margin = new Thickness(0, 4, 0, 0) };
            _categoryBox.SetResourceReference(FrameworkElement.StyleProperty, "FlatComboBoxStyle");
            content.Children.Add(_lblCategory);
            content.Children.Add(_categoryBox);

            // Brand label row with compact Advanced toggle on the right + full-width Brand ComboBox
            var brandHeader = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            brandHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            brandHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lblBrand = CreateFormLabel();
            _lblBrand.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_lblBrand, 0);

            _advancedBrandToggle = new CheckBox
            {
                IsChecked = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            _advancedBrandToggle.SetResourceReference(FrameworkElement.StyleProperty, "CompactToggleSwitchStyle");
            _advancedBrandToggle.Checked += (s, e) => OnAdvancedBrandToggleChanged(true);
            _advancedBrandToggle.Unchecked += (s, e) => OnAdvancedBrandToggleChanged(false);
            Grid.SetColumn(_advancedBrandToggle, 1);

            brandHeader.Children.Add(_lblBrand);
            brandHeader.Children.Add(_advancedBrandToggle);
            content.Children.Add(brandHeader);

            _brandBox = new ComboBox { Margin = new Thickness(0, 4, 0, 0), IsEnabled = false };
            _brandBox.SetResourceReference(FrameworkElement.StyleProperty, "FlatComboBoxStyle");
            _brandBox.SelectionChanged += (s, e) =>
            {
                if (_suppressBinding || _device == null) return;
                UpdateSoundcoreCardVisibility(GetEffectivePreviewBrand());
            };
            content.Children.Add(_brandBox);

            // Note box
            _lblNote = CreateFormLabel();
            _lblNote.Margin = new Thickness(0, 8, 0, 0);
            _noteBox = new TextBox
            {
                Height = 44,
                Padding = new Thickness(10, 6, 10, 6),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalContentAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 0, 10)
            };
            _noteBox.SetResourceReference(FrameworkElement.StyleProperty, "FlatTextBoxStyle");
            content.Children.Add(_lblNote);
            content.Children.Add(_noteBox);

            // Save & Restore buttons
            var formButtons = new StackPanel { Orientation = Orientation.Vertical };
            _saveBtn = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
            _saveBtn.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButtonStyle");
            _saveBtn.Click += OnSaveClick;

            _restoreBtn = new Button { HorizontalAlignment = HorizontalAlignment.Stretch };
            _restoreBtn.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
            _restoreBtn.Click += (s, e) =>
            {
                if (_device != null && RestoreRequested != null)
                    RestoreRequested(_device);
            };
            formButtons.Children.Add(_saveBtn);
            formButtons.Children.Add(_restoreBtn);
            content.Children.Add(formButtons);

            // Inline feedback banner
            _feedbackBox = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 10, 0, 0),
                Visibility = Visibility.Collapsed
            };
            _feedbackText = new TextBlock
            {
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17
            };
            _feedbackBox.Child = _feedbackText;
            content.Children.Add(_feedbackBox);

            _detailScroll.Content = content;
            root.Children.Add(_emptyPanel);
            root.Children.Add(_detailScroll);
            Child = root;

            RefreshLocalizedTexts();
        }

        public bool HasUnsavedEdits
        {
            get
            {
                if (_device == null) return false;
                if (_nameBox.IsKeyboardFocused || _noteBox.IsKeyboardFocused) return true;
                string nameVal = (_nameBox.Text ?? string.Empty).Trim();
                string noteVal = (_noteBox.Text ?? string.Empty).Trim();
                return !string.Equals(nameVal, _device.CurrentName ?? string.Empty, StringComparison.Ordinal)
                    || !string.Equals(noteVal, _device.Note ?? string.Empty, StringComparison.Ordinal)
                    || GetSelectedCategory() != _device.UserCategory
                    || GetSelectedUserBrand() != _device.UserBrand;
            }
        }

        public void SetAdvancedBrandEnabled(bool enabled)
        {
            _suppressBinding = true;
            try
            {
                _advancedBrandToggle.IsChecked = enabled;
                _brandBox.IsEnabled = enabled;
            }
            finally
            {
                _suppressBinding = false;
            }
        }

        public void SetSoundcoreModeState(SoundcoreAmbientMode? mode, bool busy)
        {
            _currentSoundcoreMode = mode;
            _soundcoreBusy = busy;
            _soundcoreStatusText.Text = busy ? LocalizationService.Get("SoundcoreSyncing") : string.Empty;
            UpdateSoundcoreButtons();
        }

        public void UpdateLiveMetadata(BluetoothDeviceInfo device)
        {
            if (device == null) return;
            _device = device;
            _protocolText.Text = device.Protocol;
            _protocolValue.Text = device.Protocol == "BLE" ? "Bluetooth LE" : "Bluetooth Classic";
            int? liveBat = device.Status == DeviceConnectionStatus.Connected ? device.BatteryPercent : (int?)null;
            _batteryRow.Height = liveBat.HasValue ? 36 : 24;
            _batteryHolder.Child = Icons.CreateBatteryRing(liveBat, 32, HorizontalAlignment.Right);
            ApplyStatusPill(device.Status);
            bool isConnected = device.Status == DeviceConnectionStatus.Connected;
            _connectBtnText.Text = LocalizationService.Get(isConnected ? "BtnDisconnect" : "BtnConnect");
            _connectBtn.IsEnabled = device.Status != DeviceConnectionStatus.Ghost;
            _pendingHint.Text = LocalizationService.Get("HintPendingRestart");
            _pendingHint.Visibility = device.HasPendingRestart ? Visibility.Visible : Visibility.Collapsed;
            bool isBle = string.Equals(device.Protocol, "BLE", StringComparison.OrdinalIgnoreCase);
            _restoreBtn.IsEnabled = !isBle && device.IsRenamed;
            UpdateSoundcoreCardVisibility(device.EffectiveBrand);
        }

        public void SetDevice(BluetoothDeviceInfo device, bool clearFeedback = true)
        {
            string prevMac = _device != null ? _device.MacAddress : null;
            _device = device;
            if (clearFeedback)
                ClearFeedback();

            if (device == null)
            {
                _emptyPanel.Visibility = Visibility.Visible;
                _detailScroll.Visibility = Visibility.Collapsed;
                return;
            }

            if (!string.Equals(prevMac, device.MacAddress, StringComparison.OrdinalIgnoreCase))
                _detailScroll.ScrollToTop();

            _emptyPanel.Visibility = Visibility.Collapsed;
            _detailScroll.Visibility = Visibility.Visible;

            _suppressBinding = true;
            try
            {
                string displayName = string.IsNullOrEmpty(device.CurrentName)
                    ? LocalizationService.Get("UnnamedDevice")
                    : device.CurrentName;

                _titleText.Text = displayName;
                _iconHolder.Child = Icons.CreateForCategory(device.EffectiveCategory, 20, "TextPrimaryBrush");

                _protocolText.Text = device.Protocol;
                _protocolValue.Text = device.Protocol == "BLE" ? "Bluetooth LE" : "Bluetooth Classic";
                _macValue.Text = device.FormattedMac;

                int? liveBat = device.Status == DeviceConnectionStatus.Connected ? device.BatteryPercent : (int?)null;
                _batteryRow.Height = liveBat.HasValue ? 36 : 24;
                _batteryHolder.Child = Icons.CreateBatteryRing(liveBat, 32, HorizontalAlignment.Right);

                ApplyStatusPill(device.Status);

                bool isConnected = device.Status == DeviceConnectionStatus.Connected;
                _connectBtnText.Text = LocalizationService.Get(isConnected ? "BtnDisconnect" : "BtnConnect");
                _connectBtn.IsEnabled = device.Status != DeviceConnectionStatus.Ghost;

                bool isBle = string.Equals(device.Protocol, "BLE", StringComparison.OrdinalIgnoreCase);
                _nameBox.Text = device.CurrentName;
                _nameBox.IsReadOnly = isBle;
                _nameBox.Opacity = isBle ? 0.68 : 1.0;
                _noteBox.Text = device.Note;
                SelectCategoryInCombo(device.UserCategory);
                RebuildBrandItems(device.DetectedBrand, device.UserBrand);
                _brandBox.IsEnabled = _advancedBrandToggle.IsChecked == true;
                UpdateSoundcoreCardVisibility(device.EffectiveBrand);

                _bleLockHint.Text = LocalizationService.Get("HintBleRenameLocked");
                _bleLockHint.Visibility = isBle ? Visibility.Visible : Visibility.Collapsed;

                if (device.IsRenamed && !isBle)
                {
                    _originalHint.Text = LocalizationService.Format("HintOriginalName", device.OriginalName);
                    _originalHint.Visibility = Visibility.Visible;
                }
                else
                {
                    _originalHint.Visibility = Visibility.Collapsed;
                }

                if (device.NeedsReapply && !isBle)
                {
                    _reapplyHint.Text = LocalizationService.Format("HintNeedsReapply", device.CustomName);
                    _reapplyHint.Visibility = Visibility.Visible;
                }
                else
                {
                    _reapplyHint.Visibility = Visibility.Collapsed;
                }

                _pendingHint.Text = LocalizationService.Get("HintPendingRestart");
                _pendingHint.Visibility = device.HasPendingRestart ? Visibility.Visible : Visibility.Collapsed;

                _restoreBtn.IsEnabled = !isBle && device.IsRenamed;
            }
            finally
            {
                _suppressBinding = false;
            }
        }

        public void ShowFeedback(string message, string tone)
        {
            if (string.IsNullOrEmpty(message))
            {
                ClearFeedback();
                return;
            }

            _feedbackText.Text = message;
            if (tone == "positive")
            {
                _feedbackBox.SetResourceReference(Border.BackgroundProperty, "PositiveBgBrush");
                _feedbackBox.SetResourceReference(Border.BorderBrushProperty, "PositiveDotBrush");
                _feedbackText.SetResourceReference(TextBlock.ForegroundProperty, "PositiveFgBrush");
            }
            else if (tone == "warning")
            {
                _feedbackBox.SetResourceReference(Border.BackgroundProperty, "WarningBgBrush");
                _feedbackBox.SetResourceReference(Border.BorderBrushProperty, "WarningBorderBrush");
                _feedbackText.SetResourceReference(TextBlock.ForegroundProperty, "WarningFgBrush");
            }
            else if (tone == "negative")
            {
                _feedbackBox.SetResourceReference(Border.BackgroundProperty, "NegativeBgBrush");
                _feedbackBox.SetResourceReference(Border.BorderBrushProperty, "NegativeBorderBrush");
                _feedbackText.SetResourceReference(TextBlock.ForegroundProperty, "NegativeFgBrush");
            }
            else
            {
                _feedbackBox.SetResourceReference(Border.BackgroundProperty, "UpdateBarBgBrush");
                _feedbackBox.SetResourceReference(Border.BorderBrushProperty, "UpdateBarBorderBrush");
                _feedbackText.SetResourceReference(TextBlock.ForegroundProperty, "UpdateBarFgBrush");
            }
            _feedbackBox.Visibility = Visibility.Visible;
        }

        public void ClearFeedback()
        {
            _feedbackBox.Visibility = Visibility.Collapsed;
        }

        public void RefreshLocalizedTexts()
        {
            _emptyTitle.Text = LocalizationService.Get("InspectorEmptyTitle");
            _emptyHint.Text = LocalizationService.Get("InspectorEmptyHint");
            _lblMac.Text = LocalizationService.Get("LabelMac");
            _lblBattery.Text = LocalizationService.Get("LabelBattery");
            _lblProtocol.Text = LocalizationService.Get("LabelProtocol");
            _copyMacBtn.ToolTip = LocalizationService.Get("TooltipCopyMac");
            _removeBtn.Content = LocalizationService.Get("BtnRemove");
            _lblDisplayName.Text = LocalizationService.Get("LabelDisplayName");
            _lblCategory.Text = LocalizationService.Get("LabelCategory");
            _lblBrand.Text = LocalizationService.Get("LabelBrand");
            _advancedBrandToggle.Content = LocalizationService.Get("ToggleAdvancedBrand");
            _lblNote.Text = LocalizationService.Get("LabelNote");
            _lblSoundcoreTitle.Text = LocalizationService.Get("SoundcoreSectionTitle");
            _scAncBtn.Content = LocalizationService.Get("ModeAnc");
            _scTransBtn.Content = LocalizationService.Get("ModeTransparency");
            _scNormalBtn.Content = LocalizationService.Get("ModeNormal");
            _soundcoreHint.Text = LocalizationService.Get("SoundcoreConnectHint");
            _soundcoreStatusText.Text = _soundcoreBusy ? LocalizationService.Get("SoundcoreSyncing") : string.Empty;
            _saveBtn.Content = LocalizationService.Get("BtnSave");
            _restoreBtn.Content = LocalizationService.Get("BtnRestoreOriginal");
            _bleLockHint.Text = LocalizationService.Get("HintBleRenameLocked");

            var selectedCat = GetSelectedCategory();
            _categoryBox.Items.Clear();
            foreach (DeviceCategory cat in Enum.GetValues(typeof(DeviceCategory)))
            {
                _categoryBox.Items.Add(new ComboBoxItem
                {
                    Tag = cat,
                    Content = GetCategoryDisplayName(cat)
                });
            }
            SelectCategoryInCombo(_device != null ? _device.UserCategory : selectedCat);

            RebuildBrandItems(
                _device != null ? _device.DetectedBrand : DeviceBrand.Unknown,
                _device != null ? _device.UserBrand : GetSelectedUserBrand());

            if (_device != null)
                SetDevice(_device, false);
        }

        public static string GetCategoryDisplayName(DeviceCategory cat)
        {
            switch (cat)
            {
                case DeviceCategory.Auto: return LocalizationService.Get("CatAuto");
                case DeviceCategory.Headphones: return LocalizationService.Get("CatHeadphones");
                case DeviceCategory.Mouse: return LocalizationService.Get("CatMouse");
                case DeviceCategory.Keyboard: return LocalizationService.Get("CatKeyboard");
                case DeviceCategory.Speaker: return LocalizationService.Get("CatSpeaker");
                case DeviceCategory.Gamepad: return LocalizationService.Get("CatGamepad");
                case DeviceCategory.Phone: return LocalizationService.Get("CatPhone");
                default: return LocalizationService.Get("CatOther");
            }
        }

        private void ApplyStatusPill(DeviceConnectionStatus status)
        {
            if (status == DeviceConnectionStatus.Connected)
            {
                _statusPill.SetResourceReference(Border.BackgroundProperty, "PositiveBgBrush");
                _statusText.SetResourceReference(TextBlock.ForegroundProperty, "PositiveFgBrush");
                _statusText.Text = LocalizationService.Get("StatusConnected");
            }
            else if (status == DeviceConnectionStatus.Ghost)
            {
                _statusPill.SetResourceReference(Border.BackgroundProperty, "NegativeBgBrush");
                _statusText.SetResourceReference(TextBlock.ForegroundProperty, "NegativeFgBrush");
                _statusText.Text = LocalizationService.Get("StatusGhost");
            }
            else
            {
                _statusPill.SetResourceReference(Border.BackgroundProperty, "NeutralPillBgBrush");
                _statusText.SetResourceReference(TextBlock.ForegroundProperty, "NeutralPillFgBrush");
                _statusText.Text = LocalizationService.Get("StatusPaired");
            }
        }

        private void OnSaveClick(object sender, RoutedEventArgs e)
        {
            if (_suppressBinding || _device == null) return;
            bool isBle = string.Equals(_device.Protocol, "BLE", StringComparison.OrdinalIgnoreCase);
            string name = isBle ? _device.CurrentName : (_nameBox.Text ?? string.Empty).Trim();
            string note = (_noteBox.Text ?? string.Empty).Trim();
            DeviceCategory cat = GetSelectedCategory();
            DeviceBrand? userBrand = GetSelectedUserBrand();

            if (!isBle && string.IsNullOrEmpty(name) && _device.Status != DeviceConnectionStatus.Ghost)
            {
                ShowFeedback(LocalizationService.Get("MsgEmptyNameError"), "negative");
                return;
            }

            if (SaveRequested != null)
                SaveRequested(_device, name, cat, userBrand, note);
        }

        private void OnAdvancedBrandToggleChanged(bool enabled)
        {
            _brandBox.IsEnabled = enabled;
            if (!_suppressBinding && AdvancedBrandToggled != null)
                AdvancedBrandToggled(enabled);
        }

        private Button CreateSoundcoreModeBtn(SoundcoreAmbientMode mode)
        {
            var btn = new Button();
            btn.SetResourceReference(FrameworkElement.StyleProperty, "ModeSegmentButtonStyle");
            btn.Click += (s, e) =>
            {
                if (_device != null && !_soundcoreBusy && SoundcoreModeRequested != null)
                    SoundcoreModeRequested(_device, mode);
            };
            return btn;
        }

        private void UpdateSoundcoreCardVisibility(DeviceBrand effectiveBrand)
        {
            bool show = effectiveBrand == DeviceBrand.Soundcore;
            _soundcoreCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
                UpdateSoundcoreButtons();
        }

        private void UpdateSoundcoreButtons()
        {
            bool connected = _device != null && _device.Status == DeviceConnectionStatus.Connected;
            bool canClick = connected && !_soundcoreBusy;
            _scAncBtn.IsEnabled = canClick;
            _scTransBtn.IsEnabled = canClick;
            _scNormalBtn.IsEnabled = canClick;

            _scAncBtn.Tag = _currentSoundcoreMode == SoundcoreAmbientMode.NoiseCanceling ? "Active" : "Inactive";
            _scTransBtn.Tag = _currentSoundcoreMode == SoundcoreAmbientMode.Transparency ? "Active" : "Inactive";
            _scNormalBtn.Tag = _currentSoundcoreMode == SoundcoreAmbientMode.Normal ? "Active" : "Inactive";

            _soundcoreHint.Text = LocalizationService.Get("SoundcoreConnectHint");
            _soundcoreHint.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        }

        private void RebuildBrandItems(DeviceBrand detectedBrand, DeviceBrand? userBrand)
        {
            bool prevSuppress = _suppressBinding;
            _suppressBinding = true;
            try
            {
                _brandBox.Items.Clear();
                string autoLabel = LocalizationService.Format("BrandAutoPrefix", GetBrandDisplayName(detectedBrand));
                _brandBox.Items.Add(new ComboBoxItem { Tag = null, Content = autoLabel });

                foreach (DeviceBrand b in Enum.GetValues(typeof(DeviceBrand)))
                {
                    if (b == DeviceBrand.Unknown) continue;
                    _brandBox.Items.Add(new ComboBoxItem { Tag = b, Content = GetBrandDisplayName(b) });
                }
                _brandBox.Items.Add(new ComboBoxItem { Tag = DeviceBrand.Unknown, Content = GetBrandDisplayName(DeviceBrand.Unknown) });

                if (!userBrand.HasValue)
                {
                    _brandBox.SelectedIndex = 0;
                }
                else
                {
                    bool found = false;
                    for (int i = 1; i < _brandBox.Items.Count; i++)
                    {
                        var it = _brandBox.Items[i] as ComboBoxItem;
                        if (it != null && it.Tag is DeviceBrand && (DeviceBrand)it.Tag == userBrand.Value)
                        {
                            _brandBox.SelectedIndex = i;
                            found = true;
                            break;
                        }
                    }
                    if (!found) _brandBox.SelectedIndex = 0;
                }
            }
            finally
            {
                _suppressBinding = prevSuppress;
            }
        }

        private DeviceBrand? GetSelectedUserBrand()
        {
            var item = _brandBox.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag is DeviceBrand)
                return (DeviceBrand)item.Tag;
            return null;
        }

        private DeviceBrand GetEffectivePreviewBrand()
        {
            var user = GetSelectedUserBrand();
            if (user.HasValue) return user.Value;
            return _device != null ? _device.DetectedBrand : DeviceBrand.Unknown;
        }

        public static string GetBrandDisplayName(DeviceBrand brand)
        {
            switch (brand)
            {
                case DeviceBrand.Soundcore: return "Soundcore";
                case DeviceBrand.Apple: return "Apple";
                case DeviceBrand.Sony: return "Sony";
                case DeviceBrand.Samsung: return "Samsung";
                case DeviceBrand.JBL: return "JBL";
                case DeviceBrand.Bose: return "Bose";
                case DeviceBrand.Sennheiser: return "Sennheiser";
                case DeviceBrand.Logitech: return "Logitech";
                case DeviceBrand.UGREEN: return "UGREEN";
                case DeviceBrand.Xiaomi: return "Xiaomi / Redmi";
                default: return LocalizationService.Get("BrandUnknown");
            }
        }

        public static string GetSoundcoreModeDisplayName(SoundcoreAmbientMode mode)
        {
            switch (mode)
            {
                case SoundcoreAmbientMode.NoiseCanceling: return LocalizationService.Get("ModeAnc");
                case SoundcoreAmbientMode.Transparency: return LocalizationService.Get("ModeTransparency");
                default: return LocalizationService.Get("ModeNormal");
            }
        }

        private void OnCopyMacClick(object sender, RoutedEventArgs e)
        {
            if (_device == null) return;
            try
            {
                Clipboard.SetText(_device.FormattedMac);
                _copyMacBtn.Content = Icons.Create(Icons.Check, 13, "PositiveDotBrush");
                _copyTimer.Stop();
                _copyTimer.Start();
            }
            catch
            {
            }
        }

        private DeviceCategory GetSelectedCategory()
        {
            var item = _categoryBox.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag is DeviceCategory)
                return (DeviceCategory)item.Tag;
            return DeviceCategory.Auto;
        }

        private void SelectCategoryInCombo(DeviceCategory cat)
        {
            foreach (var obj in _categoryBox.Items)
            {
                var item = obj as ComboBoxItem;
                if (item != null && item.Tag is DeviceCategory && (DeviceCategory)item.Tag == cat)
                {
                    _categoryBox.SelectedItem = item;
                    return;
                }
            }
            if (_categoryBox.Items.Count > 0)
                _categoryBox.SelectedIndex = 0;
        }

        private static TextBlock CreateMetaLabel()
        {
            var tb = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            return tb;
        }

        private static TextBlock CreateFormLabel()
        {
            var tb = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.Medium };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            return tb;
        }
    }
}
