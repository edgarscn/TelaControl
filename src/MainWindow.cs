using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TelaControl
{
    public class MainWindow : Window
    {
        private readonly DisplayController _controller;
        private readonly AppSettings _settings;
        private readonly TrayManager _tray;

        private List<MonitorInfo> _monitors = new List<MonitorInfo>();
        private MonitorInfo _selectedMonitor;
        private bool _updatingUi = false;

        // Debounce timers for hardware DDC/CI / WMI calls and display hot-plug events
        private readonly DispatcherTimer _hwBrightnessTimer;
        private readonly DispatcherTimer _hwContrastTimer;
        private readonly DispatcherTimer _hotPlugDebounceTimer;
        private HwndSource _hwndSource;
        private int _pendingHwBrightness = -1;
        private int _pendingHwContrast = -1;
        private bool _suppressHotPlugRefresh = false;

        // UI references
        private Canvas _monitorMapCanvas;
        private StackPanel _monitorTabsPanel;
        private TextBlock _monitorCountBadge;
        private readonly Dictionary<string, TextBlock> _monitorKelvinTags = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        private CheckBox _syncAllCheck;
        private CheckBox _restoreOnExitCheck;
        private TextBlock _statusText;

        // Selected monitor info labels & power controls
        private TextBlock _selectedTitleText;
        private TextBlock _selectedMetaText;
        private Button _btnPowerToggle;
        private Button _btnBlackoutToggle;
        private Button _btnDdcStandbyToggle;
        private Border _colorCardBorder;
        private Border _resolutionCardBorder;

        // Color & Brightness controls
        private Slider _kelvinSlider;
        private TextBlock _kelvinValueText;
        private Border _kelvinPreviewSwatch;

        private StackPanel _hwBrightnessPanel;
        private Slider _hwBrightnessSlider;
        private TextBlock _hwBrightnessValueText;
        private TextBlock _hwBrightnessLabel;
        private TextBlock _hwBrightnessHint;

        private StackPanel _hwContrastPanel;
        private Slider _hwContrastSlider;
        private TextBlock _hwContrastValueText;

        private Slider _softBrightnessSlider;
        private TextBlock _softBrightnessValueText;

        private Slider _gammaSlider;
        private TextBlock _gammaValueText;

        private Slider _redSlider;
        private TextBlock _redValueText;
        private Slider _greenSlider;
        private TextBlock _greenValueText;
        private Slider _blueSlider;
        private TextBlock _blueValueText;

        // Resolution & Display controls
        private ComboBox _resolutionCombo;
        private ComboBox _refreshCombo;
        private ComboBox _orientationCombo;
        private CheckBox _showNonNativeCheck;
        private TextBlock _monitorDetailsText;
        private readonly List<string> _resolutionKeys = new List<string>();

        public MainWindow()
        {
            _controller = new DisplayController();
            _settings = SettingsManager.Load();
            _tray = new TrayManager();

            _tray.OpenRequested += RestoreFromTray;
            _tray.PresetRequested += delegate(ColorPreset preset)
            {
                Dispatcher.Invoke(new Action(delegate
                {
                    ApplyPreset(preset, true);
                }));
            };
            _tray.ResetAllRequested += delegate
            {
                Dispatcher.Invoke(new Action(delegate
                {
                    ResetAllMonitors();
                }));
            };
            _tray.MonitorsProvider = delegate { return _monitors; };
            _tray.ToggleMonitorPowerRequested += delegate(MonitorInfo target)
            {
                Dispatcher.Invoke(new Action(delegate
                {
                    ToggleMonitorPower(target);
                }));
            };
            _tray.TurnOnAllRequested += delegate
            {
                Dispatcher.Invoke(new Action(delegate
                {
                    TurnOnAndWakeAllScreens();
                }));
            };
            _tray.BlackoutAllRequested += delegate
            {
                Dispatcher.Invoke(new Action(delegate
                {
                    BlackoutAllActiveScreens();
                }));
            };
            _tray.StandbyAllRequested += delegate
            {
                Dispatcher.Invoke(new Action(delegate
                {
                    TriggerSystemStandby();
                }));
            };
            _tray.ExitRequested += delegate
            {
                Dispatcher.Invoke(new Action(delegate
                {
                    Close();
                }));
            };

            _hwBrightnessTimer = new DispatcherTimer();
            _hwBrightnessTimer.Interval = TimeSpan.FromMilliseconds(90);
            _hwBrightnessTimer.Tick += OnHwBrightnessTimerTick;

            _hwContrastTimer = new DispatcherTimer();
            _hwContrastTimer.Interval = TimeSpan.FromMilliseconds(90);
            _hwContrastTimer.Tick += OnHwContrastTimerTick;

            _hotPlugDebounceTimer = new DispatcherTimer();
            _hotPlugDebounceTimer.Interval = TimeSpan.FromMilliseconds(650);
            _hotPlugDebounceTimer.Tick += OnHotPlugDebounceTick;

            Resources.MergedDictionaries.Add(ThemeResources.BuildDarkTheme());

            Title = "TelaControl — Controle Universal de Telas & Monitores";
            Width = 1040;
            Height = 760;
            MinWidth = 860;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(11, 17, 32));
            FontFamily = new FontFamily("Segoe UI");

            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                NativeDisplayApi.TryEnableDarkTitleBar(hwnd);
                _hwndSource = HwndSource.FromHwnd(hwnd);
                if (_hwndSource != null)
                {
                    _hwndSource.AddHook(WndProcHook);
                }
            };

            SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
            Closing += OnWindowClosing;

            BuildLayout();
            RefreshMonitors(true);
        }

        private void BuildLayout()
        {
            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            root.Children.Add(BuildHeader());

            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Padding = new Thickness(20, 14, 20, 18);
            Grid.SetRow(scroll, 1);

            StackPanel body = new StackPanel();
            body.Children.Add(BuildMonitorsOverviewCard());

            Grid columns = new Grid();
            columns.Margin = new Thickness(0, 14, 0, 0);
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            StackPanel leftCol = new StackPanel();
            leftCol.Children.Add(BuildColorAndBrightnessCard());
            Grid.SetColumn(leftCol, 0);
            columns.Children.Add(leftCol);

            StackPanel rightCol = new StackPanel();
            rightCol.Children.Add(BuildPresetsCard());
            rightCol.Children.Add(BuildResolutionCard());
            rightCol.Children.Add(BuildMonitorDetailsCard());
            Grid.SetColumn(rightCol, 2);
            columns.Children.Add(rightCol);

            body.Children.Add(columns);
            scroll.Content = body;
            root.Children.Add(scroll);

            root.Children.Add(BuildFooter());
            Content = root;
        }

        private UIElement BuildHeader()
        {
            Border bar = new Border();
            bar.Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            bar.BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            bar.BorderThickness = new Thickness(0, 0, 0, 1);
            bar.Padding = new Thickness(20, 14, 20, 14);
            Grid.SetRow(bar, 0);

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titleStack = new StackPanel();
            titleStack.Orientation = Orientation.Horizontal;
            titleStack.VerticalAlignment = VerticalAlignment.Center;

            // Gradient icon badge
            Border iconBadge = new Border();
            iconBadge.Width = 36;
            iconBadge.Height = 36;
            iconBadge.CornerRadius = new CornerRadius(10);
            iconBadge.Margin = new Thickness(0, 0, 12, 0);
            LinearGradientBrush badgeGrad = new LinearGradientBrush(
                Color.FromRgb(255, 152, 56),
                Color.FromRgb(56, 189, 248),
                new Point(0, 0),
                new Point(1, 1));
            iconBadge.Background = badgeGrad;

            TextBlock iconText = new TextBlock();
            iconText.Text = "TC";
            iconText.FontWeight = FontWeights.Bold;
            iconText.FontSize = 14;
            iconText.Foreground = new SolidColorBrush(Color.FromRgb(11, 17, 32));
            iconText.HorizontalAlignment = HorizontalAlignment.Center;
            iconText.VerticalAlignment = VerticalAlignment.Center;
            iconBadge.Child = iconText;
            titleStack.Children.Add(iconBadge);

            StackPanel textCol = new StackPanel();
            TextBlock title = new TextBlock();
            title.Text = "TelaControl";
            title.FontSize = 19;
            title.FontWeight = FontWeights.Bold;
            title.Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252));

            TextBlock subtitle = new TextBlock();
            subtitle.Text = "Controle universal automático para quantas telas estiverem conectadas";
            subtitle.FontSize = 12;
            subtitle.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));

            textCol.Children.Add(title);
            textCol.Children.Add(subtitle);
            titleStack.Children.Add(textCol);

            grid.Children.Add(titleStack);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(actions, 1);

            Button btnIdentify = CreateButton("Identificar Telas", "SecondaryButton");
            btnIdentify.Margin = new Thickness(0, 0, 8, 0);
            btnIdentify.Click += delegate
            {
                _controller.IdentifyMonitors(_monitors);
                SetStatus("Exibindo números de identificação nas telas conectadas.");
            };
            actions.Children.Add(btnIdentify);

            Button btnRefresh = CreateButton("Atualizar Telas", "SecondaryButton");
            btnRefresh.Margin = new Thickness(0, 0, 8, 0);
            btnRefresh.Click += delegate
            {
                RefreshMonitors(false);
                SetStatus("Lista de monitores atualizada.");
            };
            actions.Children.Add(btnRefresh);

            Button btnStandbyAll = CreateButton("Desligar Todas", "DangerButton");
            btnStandbyAll.ToolTip = "Coloca todas as telas em suspensão real (mova o mouse ou aperte uma tecla para acordar)";
            btnStandbyAll.Margin = new Thickness(0, 0, 8, 0);
            btnStandbyAll.Click += delegate { TriggerSystemStandby(); };
            actions.Children.Add(btnStandbyAll);

            Button btnTray = CreateButton("Bandeja", "SecondaryButton");
            btnTray.Click += delegate
            {
                MinimizeToTray();
            };
            actions.Children.Add(btnTray);

            grid.Children.Add(actions);
            bar.Child = grid;
            return bar;
        }

        private UIElement BuildMonitorsOverviewCard()
        {
            Border card = CreateCard();
            StackPanel stack = new StackPanel();

            Grid topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel leftInfo = new StackPanel();
            StackPanel headingRow = new StackPanel();
            headingRow.Orientation = Orientation.Horizontal;
            headingRow.Children.Add(CreateSectionTitle("TELAS DETECTADAS AUTOMATICAMENTE"));

            _monitorCountBadge = new TextBlock();
            _monitorCountBadge.FontSize = 11;
            _monitorCountBadge.FontWeight = FontWeights.SemiBold;
            _monitorCountBadge.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
            _monitorCountBadge.Margin = new Thickness(10, 0, 0, 0);
            headingRow.Children.Add(_monitorCountBadge);
            leftInfo.Children.Add(headingRow);

            _selectedTitleText = new TextBlock();
            _selectedTitleText.FontSize = 16;
            _selectedTitleText.FontWeight = FontWeights.SemiBold;
            _selectedTitleText.Foreground = Brushes.White;
            _selectedTitleText.Margin = new Thickness(0, 2, 0, 0);
            leftInfo.Children.Add(_selectedTitleText);

            _selectedMetaText = new TextBlock();
            _selectedMetaText.FontSize = 12;
            _selectedMetaText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            leftInfo.Children.Add(_selectedMetaText);

            topRow.Children.Add(leftInfo);

            // Projection mode buttons
            StackPanel projPanel = new StackPanel();
            projPanel.Orientation = Orientation.Horizontal;
            projPanel.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(projPanel, 1);

            TextBlock projLabel = new TextBlock();
            projLabel.Text = "Projeção:";
            projLabel.FontSize = 12;
            projLabel.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            projLabel.VerticalAlignment = VerticalAlignment.Center;
            projLabel.Margin = new Thickness(0, 0, 8, 0);
            projPanel.Children.Add(projLabel);

            projPanel.Children.Add(CreateProjectionButton("Estender", ProjectionMode.Extend));
            projPanel.Children.Add(CreateProjectionButton("Duplicar", ProjectionMode.Clone));
            projPanel.Children.Add(CreateProjectionButton("Só Tela 1", ProjectionMode.InternalOnly));
            projPanel.Children.Add(CreateProjectionButton("Só Tela 2", ProjectionMode.ExternalOnly));

            topRow.Children.Add(projPanel);
            stack.Children.Add(topRow);

            // Visual layout map + selectable monitor cards
            Grid mapRow = new Grid();
            mapRow.Margin = new Thickness(0, 12, 0, 0);
            mapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            mapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            mapRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            Border mapBorder = new Border();
            mapBorder.Background = new SolidColorBrush(Color.FromRgb(11, 17, 32));
            mapBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            mapBorder.BorderThickness = new Thickness(1);
            mapBorder.CornerRadius = new CornerRadius(10);
            mapBorder.Height = 112;
            mapBorder.Padding = new Thickness(8);

            _monitorMapCanvas = new Canvas();
            _monitorMapCanvas.ClipToBounds = true;
            _monitorMapCanvas.SizeChanged += delegate { RenderMonitorMap(); };
            mapBorder.Child = _monitorMapCanvas;
            Grid.SetColumn(mapBorder, 0);
            mapRow.Children.Add(mapBorder);

            StackPanel rightControls = new StackPanel();
            rightControls.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(rightControls, 2);

            ScrollViewer tabsScroll = new ScrollViewer();
            tabsScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            tabsScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            tabsScroll.MaxHeight = 156;
            _monitorTabsPanel = new StackPanel();
            _monitorTabsPanel.Orientation = Orientation.Vertical;
            tabsScroll.Content = _monitorTabsPanel;
            rightControls.Children.Add(tabsScroll);

            _syncAllCheck = new CheckBox();
            _syncAllCheck.Content = "Sincronizar temperatura e cor em todas as telas";
            _syncAllCheck.IsChecked = _settings.SyncAllMonitors;
            _syncAllCheck.Margin = new Thickness(0, 8, 0, 0);
            _syncAllCheck.Checked += delegate
            {
                _settings.SyncAllMonitors = true;
                SettingsManager.Save(_settings);
                SetStatus("Sincronização ativada: ajustes de cor aplicam em todas as telas.");
            };
            _syncAllCheck.Unchecked += delegate
            {
                _settings.SyncAllMonitors = false;
                SettingsManager.Save(_settings);
                SetStatus("Controle individual ativado: ajustes aplicam apenas à tela selecionada.");
            };
            rightControls.Children.Add(_syncAllCheck);

            mapRow.Children.Add(rightControls);
            stack.Children.Add(mapRow);

            // Power controls bar for selected monitor + all monitors
            Border powerDivider = new Border();
            powerDivider.Height = 1;
            powerDivider.Background = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            powerDivider.Margin = new Thickness(0, 12, 0, 10);
            stack.Children.Add(powerDivider);

            Grid powerBar = new Grid();
            powerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            powerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel leftPower = new StackPanel();
            leftPower.Orientation = Orientation.Horizontal;
            leftPower.VerticalAlignment = VerticalAlignment.Center;

            TextBlock powerLbl = new TextBlock();
            powerLbl.Text = "Energia da tela selecionada:";
            powerLbl.FontSize = 12;
            powerLbl.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            powerLbl.VerticalAlignment = VerticalAlignment.Center;
            powerLbl.Margin = new Thickness(0, 0, 10, 0);
            leftPower.Children.Add(powerLbl);

            _btnPowerToggle = CreateButton("Desligar Esta Tela", "DangerButton");
            _btnPowerToggle.Padding = new Thickness(11, 6, 11, 6);
            _btnPowerToggle.FontSize = 12;
            _btnPowerToggle.Margin = new Thickness(0, 0, 8, 0);
            _btnPowerToggle.ToolTip = "Corta o sinal de vídeo desta tela no Windows (desliga de verdade). Clique novamente em 'Ligar Esta Tela' para reativar.";
            _btnPowerToggle.Click += delegate
            {
                if (_selectedMonitor != null) ToggleMonitorPower(_selectedMonitor);
            };
            leftPower.Children.Add(_btnPowerToggle);

            _btnBlackoutToggle = CreateButton("Apagar (Tela Preta)", "SecondaryButton");
            _btnBlackoutToggle.Padding = new Thickness(10, 6, 10, 6);
            _btnBlackoutToggle.FontSize = 12;
            _btnBlackoutToggle.Margin = new Thickness(0, 0, 8, 0);
            _btnBlackoutToggle.ToolTip = "Escurece esta tela com preto total e brilho mínimo sem mover janelas (clique duplo ou ESC na tela para acender).";
            _btnBlackoutToggle.Click += delegate
            {
                if (_selectedMonitor != null) ToggleBlackout(_selectedMonitor);
            };
            leftPower.Children.Add(_btnBlackoutToggle);

            _btnDdcStandbyToggle = CreateButton("Standby DDC", "SecondaryButton");
            _btnDdcStandbyToggle.Padding = new Thickness(10, 6, 10, 6);
            _btnDdcStandbyToggle.FontSize = 12;
            _btnDdcStandbyToggle.Visibility = Visibility.Collapsed;
            _btnDdcStandbyToggle.ToolTip = "Envia comando de suspensão DDC/CI (VCP 0xD6) direto ao hardware deste monitor.";
            _btnDdcStandbyToggle.Click += delegate
            {
                if (_selectedMonitor != null) ToggleDdcStandby(_selectedMonitor);
            };
            leftPower.Children.Add(_btnDdcStandbyToggle);

            powerBar.Children.Add(leftPower);

            StackPanel rightPower = new StackPanel();
            rightPower.Orientation = Orientation.Horizontal;
            rightPower.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(rightPower, 1);

            Button btnBlackoutAll = CreateButton("Apagar Todas", "SecondaryButton");
            btnBlackoutAll.Padding = new Thickness(10, 6, 10, 6);
            btnBlackoutAll.FontSize = 12;
            btnBlackoutAll.Margin = new Thickness(0, 0, 8, 0);
            btnBlackoutAll.ToolTip = "Apaga todas as telas ativas com tela preta instantânea (clique duplo ou ESC para acender).";
            btnBlackoutAll.Click += delegate { BlackoutAllActiveScreens(); };
            rightPower.Children.Add(btnBlackoutAll);

            Button btnTurnOnAll = CreateButton("Ligar / Acender Todas", "SuccessButton");
            btnTurnOnAll.Padding = new Thickness(10, 6, 10, 6);
            btnTurnOnAll.FontSize = 12;
            btnTurnOnAll.ToolTip = "Religa qualquer tela desligada no Windows e acorda todas as telas apagadas ou em standby DDC.";
            btnTurnOnAll.Click += delegate { TurnOnAndWakeAllScreens(); };
            rightPower.Children.Add(btnTurnOnAll);

            powerBar.Children.Add(rightPower);
            stack.Children.Add(powerBar);

            card.Child = stack;
            return card;
        }

        private Button CreateProjectionButton(string label, ProjectionMode mode)
        {
            Button btn = CreateButton(label, "SecondaryButton");
            btn.Padding = new Thickness(9, 5, 9, 5);
            btn.FontSize = 11.5;
            btn.Margin = new Thickness(0, 0, 6, 0);
            btn.Click += delegate
            {
                bool ok = _controller.SetProjectionMode(mode);
                if (ok)
                {
                    SetStatus("Modo de projeção alterado para: " + label);
                    DispatcherTimer t = new DispatcherTimer();
                    t.Interval = TimeSpan.FromMilliseconds(900);
                    t.Tick += delegate
                    {
                        t.Stop();
                        RefreshMonitors(false);
                    };
                    t.Start();
                }
                else
                {
                    SetStatus("Não foi possível alterar o modo de projeção (verifique se há um monitor externo conectado).");
                }
            };
            return btn;
        }

        private UIElement BuildColorAndBrightnessCard()
        {
            Border card = CreateCard();
            _colorCardBorder = card;
            StackPanel stack = new StackPanel();

            stack.Children.Add(CreateSectionTitle("TEMPERATURA DE COR & BRILHO"));

            // Kelvin header + preview swatch
            Grid kHeader = new Grid();
            kHeader.Margin = new Thickness(0, 10, 0, 4);
            kHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock kLabel = CreateControlLabel("Temperatura de Cor (Luz Azul / Quente ↔ Fria)");
            kHeader.Children.Add(kLabel);

            StackPanel kRight = new StackPanel();
            kRight.Orientation = Orientation.Horizontal;
            kRight.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(kRight, 1);

            _kelvinPreviewSwatch = new Border();
            _kelvinPreviewSwatch.Width = 14;
            _kelvinPreviewSwatch.Height = 14;
            _kelvinPreviewSwatch.CornerRadius = new CornerRadius(7);
            _kelvinPreviewSwatch.Margin = new Thickness(0, 0, 8, 0);
            _kelvinPreviewSwatch.BorderBrush = new SolidColorBrush(Color.FromRgb(71, 85, 105));
            _kelvinPreviewSwatch.BorderThickness = new Thickness(1);
            kRight.Children.Add(_kelvinPreviewSwatch);

            _kelvinValueText = CreateValueBadge("6500 K");
            kRight.Children.Add(_kelvinValueText);
            kHeader.Children.Add(kRight);
            stack.Children.Add(kHeader);

            _kelvinSlider = new Slider();
            _kelvinSlider.Minimum = 2000;
            _kelvinSlider.Maximum = 10000;
            _kelvinSlider.TickFrequency = 100;
            _kelvinSlider.IsSnapToTickEnabled = true;
            _kelvinSlider.Value = 6500;
            _kelvinSlider.Foreground = new SolidColorBrush(Color.FromRgb(251, 146, 60));
            _kelvinSlider.ValueChanged += OnColorSliderChanged;
            stack.Children.Add(_kelvinSlider);

            // Gradient reference bar under Kelvin slider
            Border gradBar = new Border();
            gradBar.Height = 5;
            gradBar.CornerRadius = new CornerRadius(3);
            gradBar.Margin = new Thickness(2, 2, 2, 2);
            LinearGradientBrush kelvinGrad = new LinearGradientBrush();
            kelvinGrad.StartPoint = new Point(0, 0.5);
            kelvinGrad.EndPoint = new Point(1, 0.5);
            kelvinGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 120, 30), 0.0));
            kelvinGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 198, 125), 0.35));
            kelvinGrad.GradientStops.Add(new GradientStop(Color.FromRgb(255, 250, 244), 0.56));
            kelvinGrad.GradientStops.Add(new GradientStop(Color.FromRgb(147, 197, 253), 1.0));
            gradBar.Background = kelvinGrad;
            stack.Children.Add(gradBar);

            Grid kTicks = new Grid();
            kTicks.Margin = new Thickness(0, 2, 0, 12);
            kTicks.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kTicks.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            kTicks.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock t1 = CreateTinyHint("2000K Quente");
            TextBlock t2 = CreateTinyHint("6500K Neutro");
            t2.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(t2, 1);
            TextBlock t3 = CreateTinyHint("10000K Frio");
            t3.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t3, 2);
            kTicks.Children.Add(t1);
            kTicks.Children.Add(t2);
            kTicks.Children.Add(t3);
            stack.Children.Add(kTicks);

            // Hardware Brightness (WMI or DDC/CI)
            _hwBrightnessPanel = new StackPanel();
            _hwBrightnessPanel.Margin = new Thickness(0, 4, 0, 10);

            Grid hbHeader = new Grid();
            hbHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hbHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _hwBrightnessLabel = CreateControlLabel("Brilho da Tela (Hardware)");
            _hwBrightnessValueText = CreateValueBadge("75%");
            Grid.SetColumn(_hwBrightnessValueText, 1);
            hbHeader.Children.Add(_hwBrightnessLabel);
            hbHeader.Children.Add(_hwBrightnessValueText);
            _hwBrightnessPanel.Children.Add(hbHeader);

            _hwBrightnessSlider = new Slider();
            _hwBrightnessSlider.Minimum = 0;
            _hwBrightnessSlider.Maximum = 100;
            _hwBrightnessSlider.TickFrequency = 1;
            _hwBrightnessSlider.IsSnapToTickEnabled = true;
            _hwBrightnessSlider.Foreground = new SolidColorBrush(Color.FromRgb(250, 204, 21));
            _hwBrightnessSlider.ValueChanged += OnHwBrightnessSliderChanged;
            _hwBrightnessPanel.Children.Add(_hwBrightnessSlider);

            _hwBrightnessHint = CreateTinyHint("");
            _hwBrightnessHint.Margin = new Thickness(0, 2, 0, 0);
            _hwBrightnessPanel.Children.Add(_hwBrightnessHint);
            stack.Children.Add(_hwBrightnessPanel);

            // Hardware Contrast (DDC/CI external monitors)
            _hwContrastPanel = new StackPanel();
            _hwContrastPanel.Margin = new Thickness(0, 2, 0, 10);
            Grid hcHeader = new Grid();
            hcHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hcHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hcHeader.Children.Add(CreateControlLabel("Contraste do Monitor (DDC/CI)"));
            _hwContrastValueText = CreateValueBadge("50%");
            Grid.SetColumn(_hwContrastValueText, 1);
            hcHeader.Children.Add(_hwContrastValueText);
            _hwContrastPanel.Children.Add(hcHeader);

            _hwContrastSlider = new Slider();
            _hwContrastSlider.Minimum = 0;
            _hwContrastSlider.Maximum = 100;
            _hwContrastSlider.TickFrequency = 1;
            _hwContrastSlider.IsSnapToTickEnabled = true;
            _hwContrastSlider.Foreground = new SolidColorBrush(Color.FromRgb(167, 139, 250));
            _hwContrastSlider.ValueChanged += OnHwContrastSliderChanged;
            _hwContrastPanel.Children.Add(_hwContrastSlider);
            stack.Children.Add(_hwContrastPanel);

            // Software Brightness / Dimming (works on ALL monitors)
            stack.Children.Add(BuildSliderRow("Brilho por Software / Atenuação Noturna", "100%", 20, 100, 1, Color.FromRgb(56, 189, 248), out _softBrightnessSlider, out _softBrightnessValueText));
            _softBrightnessSlider.ValueChanged += OnColorSliderChanged;

            // Gamma
            stack.Children.Add(BuildSliderRow("Gama (Contraste de Tons Médios)", "1.00", 0.60, 1.80, 0.05, Color.FromRgb(52, 211, 153), out _gammaSlider, out _gammaValueText));
            _gammaSlider.ValueChanged += OnColorSliderChanged;

            // RGB Fine Tuning
            Border sep = new Border();
            sep.Height = 1;
            sep.Background = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            sep.Margin = new Thickness(0, 10, 0, 10);
            stack.Children.Add(sep);

            TextBlock rgbTitle = CreateSectionTitle("EQUILÍBRIO RGB (AJUSTE FINO)");
            rgbTitle.Margin = new Thickness(0, 0, 0, 6);
            stack.Children.Add(rgbTitle);

            stack.Children.Add(BuildSliderRow("Vermelho (R)", "100%", 50, 100, 1, Color.FromRgb(248, 113, 113), out _redSlider, out _redValueText));
            _redSlider.ValueChanged += OnColorSliderChanged;

            stack.Children.Add(BuildSliderRow("Verde (G)", "100%", 50, 100, 1, Color.FromRgb(74, 222, 128), out _greenSlider, out _greenValueText));
            _greenSlider.ValueChanged += OnColorSliderChanged;

            stack.Children.Add(BuildSliderRow("Azul (B)", "100%", 50, 100, 1, Color.FromRgb(96, 165, 250), out _blueSlider, out _blueValueText));
            _blueSlider.ValueChanged += OnColorSliderChanged;

            // Reset buttons
            StackPanel resetRow = new StackPanel();
            resetRow.Orientation = Orientation.Horizontal;
            resetRow.Margin = new Thickness(0, 10, 0, 0);

            Button btnResetSelected = CreateButton("Restaurar Esta Tela", "SecondaryButton");
            btnResetSelected.Margin = new Thickness(0, 0, 8, 0);
            btnResetSelected.Click += delegate
            {
                if (_selectedMonitor == null) return;
                _controller.ResetColorSettings(_selectedMonitor);
                SettingsManager.SaveMonitorState(_settings, _selectedMonitor);
                LoadSelectedMonitorIntoUi();
                SetStatus("Cores restauradas para: " + _selectedMonitor.DisplayTitle);
            };
            resetRow.Children.Add(btnResetSelected);

            Button btnResetAll = CreateButton("Restaurar Todas", "DangerButton");
            btnResetAll.Click += delegate { ResetAllMonitors(); };
            resetRow.Children.Add(btnResetAll);

            stack.Children.Add(resetRow);

            card.Child = stack;
            return card;
        }

        private UIElement BuildPresetsCard()
        {
            Border card = CreateCard();
            StackPanel stack = new StackPanel();
            stack.Children.Add(CreateSectionTitle("PERFIS RÁPIDOS DE COR"));

            Grid grid = new Grid();
            grid.Margin = new Thickness(0, 10, 0, 0);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            List<ColorPreset> presets = ColorPreset.GetDefaults();
            int rows = (presets.Count + 1) / 2;
            for (int r = 0; r < rows; r++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            for (int i = 0; i < presets.Count; i++)
            {
                ColorPreset p = presets[i];
                int row = i / 2;
                int col = (i % 2) == 0 ? 0 : 2;

                Button btn = CreatePresetTile(p);
                btn.Margin = new Thickness(0, 0, 0, 8);
                Grid.SetRow(btn, row);
                Grid.SetColumn(btn, col);
                grid.Children.Add(btn);
            }

            stack.Children.Add(grid);
            card.Child = stack;
            return card;
        }

        private Button CreatePresetTile(ColorPreset preset)
        {
            Button btn = new Button();
            btn.Style = (Style)Resources["SecondaryButton"];
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Padding = new Thickness(10, 8, 10, 8);

            StackPanel inner = new StackPanel();
            inner.Orientation = Orientation.Horizontal;
            inner.HorizontalAlignment = HorizontalAlignment.Left;

            Ellipse dot = new Ellipse();
            dot.Width = 10;
            dot.Height = 10;
            dot.Margin = new Thickness(0, 0, 9, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            try
            {
                dot.Fill = (Brush)new BrushConverter().ConvertFromString(preset.AccentHex);
            }
            catch
            {
                dot.Fill = Brushes.SkyBlue;
            }
            inner.Children.Add(dot);

            StackPanel texts = new StackPanel();
            TextBlock name = new TextBlock();
            name.Text = preset.Name;
            name.FontSize = 12.5;
            name.FontWeight = FontWeights.SemiBold;
            name.Foreground = Brushes.White;

            TextBlock sub = new TextBlock();
            sub.Text = preset.Subtitle;
            sub.FontSize = 11;
            sub.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));

            texts.Children.Add(name);
            texts.Children.Add(sub);
            inner.Children.Add(texts);

            btn.Content = inner;
            btn.Click += delegate
            {
                ApplyPreset(preset, _settings.SyncAllMonitors);
            };
            return btn;
        }

        private UIElement BuildResolutionCard()
        {
            Border card = CreateCard();
            _resolutionCardBorder = card;
            card.Margin = new Thickness(0, 14, 0, 0);
            StackPanel stack = new StackPanel();

            stack.Children.Add(CreateSectionTitle("RESOLUÇÃO, TAXA DE ATUALIZAÇÃO & ORIENTAÇÃO"));

            TextBlock resLabel = CreateControlLabel("Resolução da Tela");
            resLabel.Margin = new Thickness(0, 10, 0, 4);
            stack.Children.Add(resLabel);

            _resolutionCombo = new ComboBox();
            _resolutionCombo.SelectionChanged += OnResolutionSelectionChanged;
            stack.Children.Add(_resolutionCombo);

            Grid subRow = new Grid();
            subRow.Margin = new Thickness(0, 10, 0, 0);
            subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });

            StackPanel hzCol = new StackPanel();
            TextBlock hzLabel = CreateControlLabel("Taxa de Atualização");
            hzLabel.Margin = new Thickness(0, 0, 0, 4);
            hzCol.Children.Add(hzLabel);
            _refreshCombo = new ComboBox();
            hzCol.Children.Add(_refreshCombo);
            Grid.SetColumn(hzCol, 0);
            subRow.Children.Add(hzCol);

            StackPanel rotCol = new StackPanel();
            TextBlock rotLabel = CreateControlLabel("Orientação");
            rotLabel.Margin = new Thickness(0, 0, 0, 4);
            rotCol.Children.Add(rotLabel);
            _orientationCombo = new ComboBox();
            _orientationCombo.Items.Add("Paisagem (0°)");
            _orientationCombo.Items.Add("Retrato (90°)");
            _orientationCombo.Items.Add("Paisagem invertida (180°)");
            _orientationCombo.Items.Add("Retrato invertido (270°)");
            rotCol.Children.Add(_orientationCombo);
            Grid.SetColumn(rotCol, 2);
            subRow.Children.Add(rotCol);

            stack.Children.Add(subRow);

            _showNonNativeCheck = new CheckBox();
            _showNonNativeCheck.Content = "Mostrar modos acima da resolução nativa (avançado — pode perder sinal)";
            _showNonNativeCheck.IsChecked = false;
            _showNonNativeCheck.Margin = new Thickness(0, 10, 0, 0);
            _showNonNativeCheck.FontSize = 11.5;
            _showNonNativeCheck.Checked += delegate { PopulateResolutionsForSelectedMonitor(); };
            _showNonNativeCheck.Unchecked += delegate { PopulateResolutionsForSelectedMonitor(); };
            stack.Children.Add(_showNonNativeCheck);

            Button btnApplyMode = CreateButton("Aplicar Resolução e Orientação", "PrimaryButton");
            btnApplyMode.Margin = new Thickness(0, 12, 0, 0);
            btnApplyMode.Click += OnApplyResolutionClicked;
            stack.Children.Add(btnApplyMode);

            TextBlock safetyHint = CreateTinyHint("Proteção automática: apenas resoluções seguras (até a nativa do monitor) são listadas por padrão, com reversão automática em 15s (ou imediata se o sinal cair).");
            safetyHint.TextWrapping = TextWrapping.Wrap;
            safetyHint.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(safetyHint);

            card.Child = stack;
            return card;
        }

        private UIElement BuildMonitorDetailsCard()
        {
            Border card = CreateCard();
            card.Margin = new Thickness(0, 14, 0, 0);
            StackPanel stack = new StackPanel();

            stack.Children.Add(CreateSectionTitle("DETALHES DO MONITOR SELECIONADO"));

            _monitorDetailsText = new TextBlock();
            _monitorDetailsText.Margin = new Thickness(0, 8, 0, 0);
            _monitorDetailsText.FontSize = 12;
            _monitorDetailsText.LineHeight = 20;
            _monitorDetailsText.Foreground = new SolidColorBrush(Color.FromRgb(203, 213, 225));
            _monitorDetailsText.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(_monitorDetailsText);

            card.Child = stack;
            return card;
        }

        private UIElement BuildFooter()
        {
            Border footer = new Border();
            footer.Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            footer.BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            footer.BorderThickness = new Thickness(0, 1, 0, 0);
            footer.Padding = new Thickness(20, 9, 20, 9);
            Grid.SetRow(footer, 2);

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _statusText = new TextBlock();
            _statusText.FontSize = 12;
            _statusText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            _statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            grid.Children.Add(_statusText);

            _restoreOnExitCheck = new CheckBox();
            _restoreOnExitCheck.Content = "Restaurar cores ao sair";
            _restoreOnExitCheck.IsChecked = _settings.RestoreColorsOnExit;
            _restoreOnExitCheck.Margin = new Thickness(12, 0, 0, 0);
            _restoreOnExitCheck.Checked += delegate
            {
                _settings.RestoreColorsOnExit = true;
                SettingsManager.Save(_settings);
            };
            _restoreOnExitCheck.Unchecked += delegate
            {
                _settings.RestoreColorsOnExit = false;
                SettingsManager.Save(_settings);
            };
            Grid.SetColumn(_restoreOnExitCheck, 1);
            grid.Children.Add(_restoreOnExitCheck);

            footer.Child = grid;
            return footer;
        }

        private StackPanel BuildSliderRow(string label, string initialValue, double min, double max, double tick, Color accent, out Slider slider, out TextBlock valueText)
        {
            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(0, 4, 0, 8);

            Grid hdr = new Grid();
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            hdr.Children.Add(CreateControlLabel(label));
            valueText = CreateValueBadge(initialValue);
            Grid.SetColumn(valueText, 1);
            hdr.Children.Add(valueText);
            sp.Children.Add(hdr);

            slider = new Slider();
            slider.Minimum = min;
            slider.Maximum = max;
            slider.TickFrequency = tick;
            slider.IsSnapToTickEnabled = true;
            slider.Foreground = new SolidColorBrush(accent);
            sp.Children.Add(slider);

            return sp;
        }

        private void OnSystemDisplaySettingsChanged(object sender, EventArgs e)
        {
            TriggerHotPlugRefresh();
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeDisplayApi.WM_DISPLAYCHANGE)
            {
                TriggerHotPlugRefresh();
            }
            return IntPtr.Zero;
        }

        private void TriggerHotPlugRefresh()
        {
            if (_suppressHotPlugRefresh) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _hotPlugDebounceTimer.Stop();
                _hotPlugDebounceTimer.Start();
            }));
        }

        private void OnHotPlugDebounceTick(object sender, EventArgs e)
        {
            _hotPlugDebounceTimer.Stop();
            RefreshMonitors(true);
            SetStatus(string.Format("Alteração de telas detectada automaticamente ({0} tela(s) ativa(s)).", _monitors.Count));
        }

        public void RefreshMonitors(bool applySavedSettings)
        {
            string previousKey = _selectedMonitor != null ? SettingsManager.BuildDeviceKey(_selectedMonitor) : null;
            _monitors = _controller.GetMonitors(false);

            int activeCount = 0;
            for (int i = 0; i < _monitors.Count; i++)
            {
                if (_monitors[i].IsActive) activeCount++;
            }
            int offCount = _monitors.Count - activeCount;

            if (_monitorCountBadge != null)
            {
                if (offCount > 0)
                {
                    _monitorCountBadge.Text = string.Format("• {0} telas ({1} ativa(s), {2} desligada(s))",
                        _monitors.Count, activeCount, offCount);
                }
                else
                {
                    _monitorCountBadge.Text = string.Format("• {0} {1} ativa(s) (detecção automática)",
                        _monitors.Count,
                        _monitors.Count == 1 ? "tela" : "telas");
                }
            }

            if (_monitors.Count == 0)
            {
                SetStatus("Nenhum monitor detectado.");
                return;
            }

            if (applySavedSettings && _settings.ApplySavedOnStartup)
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (!_monitors[i].IsActive) continue;
                    if (SettingsManager.TryRestoreMonitorState(_settings, _monitors[i]))
                    {
                        if (!_monitors[i].ColorState.IsDefault())
                        {
                            _controller.ApplyColorSettings(_monitors[i]);
                        }
                    }
                }
            }

            _selectedMonitor = _monitors[0];
            if (!string.IsNullOrEmpty(previousKey))
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (string.Equals(SettingsManager.BuildDeviceKey(_monitors[i]), previousKey, StringComparison.OrdinalIgnoreCase))
                    {
                        _selectedMonitor = _monitors[i];
                        break;
                    }
                }
            }

            RebuildMonitorSelectorButtons();
            RenderMonitorMap();
            LoadSelectedMonitorIntoUi();
            SetStatus(string.Format("{0} tela(s) detectada(s). Consultando brilho de hardware...", _monitors.Count));

            // Probe WMI / DDC-CI asynchronously so N monitors never freeze the UI
            _controller.ProbeAllHardwareAsync(_monitors, delegate(MonitorInfo probed)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_selectedMonitor != null &&
                        string.Equals(_selectedMonitor.DeviceName, probed.DeviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        LoadSelectedMonitorIntoUi();
                    }
                }));
            });
        }

        private void RebuildMonitorSelectorButtons()
        {
            _monitorTabsPanel.Children.Clear();
            _monitorKelvinTags.Clear();
            for (int i = 0; i < _monitors.Count; i++)
            {
                MonitorInfo m = _monitors[i];
                bool isSel = (_selectedMonitor != null && SettingsManager.BuildDeviceKey(m) == SettingsManager.BuildDeviceKey(_selectedMonitor));

                Button btn = new Button();
                btn.Style = (Style)Resources["SecondaryButton"];
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                btn.Margin = new Thickness(0, 0, 0, 6);
                btn.Padding = new Thickness(12, 8, 12, 8);
                if (isSel)
                {
                    btn.Background = m.IsActive
                        ? new SolidColorBrush(Color.FromRgb(14, 52, 92))
                        : new SolidColorBrush(Color.FromRgb(54, 21, 33));
                    btn.BorderBrush = m.IsActive
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(251, 113, 133));
                }
                else if (!m.IsActive)
                {
                    btn.Background = new SolidColorBrush(Color.FromRgb(32, 17, 25));
                    btn.BorderBrush = new SolidColorBrush(Color.FromRgb(102, 27, 46));
                }

                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                Border numBadge = new Border();
                numBadge.Width = 24;
                numBadge.Height = 24;
                numBadge.CornerRadius = new CornerRadius(12);
                numBadge.Margin = new Thickness(0, 0, 10, 0);
                numBadge.Background = !m.IsActive
                    ? new SolidColorBrush(Color.FromRgb(136, 19, 55))
                    : (isSel
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(30, 41, 59)));

                TextBlock numTxt = new TextBlock();
                numTxt.Text = m.Index.ToString();
                numTxt.FontWeight = FontWeights.Bold;
                numTxt.FontSize = 12;
                numTxt.Foreground = (isSel && m.IsActive) ? new SolidColorBrush(Color.FromRgb(11, 17, 32)) : Brushes.White;
                numTxt.HorizontalAlignment = HorizontalAlignment.Center;
                numTxt.VerticalAlignment = VerticalAlignment.Center;
                numBadge.Child = numTxt;
                g.Children.Add(numBadge);

                StackPanel info = new StackPanel();
                Grid.SetColumn(info, 1);
                TextBlock title = new TextBlock();
                title.Text = m.DisplayTitle;
                title.FontSize = 12.5;
                title.FontWeight = FontWeights.SemiBold;
                title.Foreground = m.IsActive ? Brushes.White : new SolidColorBrush(Color.FromRgb(253, 164, 175));
                title.TextTrimming = TextTrimming.CharacterEllipsis;

                TextBlock sub = new TextBlock();
                sub.Text = string.Format("{0} • {1}", m.ShortBadge, m.ResolutionSummary);
                sub.FontSize = 11;
                sub.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));

                info.Children.Add(title);
                info.Children.Add(sub);
                g.Children.Add(info);

                TextBlock kelvinTag = new TextBlock();
                if (!m.IsActive)
                {
                    kelvinTag.Text = "Desligada";
                    kelvinTag.Foreground = new SolidColorBrush(Color.FromRgb(253, 164, 175));
                }
                else if (m.IsBlackout)
                {
                    kelvinTag.Text = "Apagada";
                    kelvinTag.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                }
                else if (m.IsDdcStandby)
                {
                    kelvinTag.Text = "Standby";
                    kelvinTag.Foreground = new SolidColorBrush(Color.FromRgb(251, 113, 133));
                }
                else
                {
                    kelvinTag.Text = string.Format("{0}K", m.ColorState.TemperatureKelvin);
                    kelvinTag.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                }
                kelvinTag.FontSize = 11.5;
                kelvinTag.FontWeight = FontWeights.SemiBold;
                kelvinTag.VerticalAlignment = VerticalAlignment.Center;
                kelvinTag.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(kelvinTag, 2);
                g.Children.Add(kelvinTag);
                if (!string.IsNullOrEmpty(m.DeviceName))
                {
                    _monitorKelvinTags[m.DeviceName] = kelvinTag;
                }

                btn.Content = g;
                btn.Click += delegate
                {
                    SelectMonitor(m);
                };

                _monitorTabsPanel.Children.Add(btn);
            }
        }

        private void RenderMonitorMap()
        {
            if (_monitorMapCanvas == null || _monitors.Count == 0) return;
            _monitorMapCanvas.Children.Clear();

            double canvasW = _monitorMapCanvas.ActualWidth;
            double canvasH = _monitorMapCanvas.ActualHeight;
            if (canvasW < 40 || canvasH < 30) return;

            int minX = int.MaxValue, minY = int.MaxValue;
            int maxX = int.MinValue, maxY = int.MinValue;
            for (int i = 0; i < _monitors.Count; i++)
            {
                MonitorInfo m = _monitors[i];
                if (m.BoundsX < minX) minX = m.BoundsX;
                if (m.BoundsY < minY) minY = m.BoundsY;
                if (m.BoundsX + m.Width > maxX) maxX = m.BoundsX + m.Width;
                if (m.BoundsY + m.Height > maxY) maxY = m.BoundsY + m.Height;
            }

            double totalW = Math.Max(1, maxX - minX);
            double totalH = Math.Max(1, maxY - minY);

            double pad = 10;
            double scale = Math.Min((canvasW - pad * 2) / totalW, (canvasH - pad * 2) / totalH);
            double offsetX = (canvasW - totalW * scale) / 2.0;
            double offsetY = (canvasH - totalH * scale) / 2.0;

            for (int i = 0; i < _monitors.Count; i++)
            {
                MonitorInfo m = _monitors[i];
                bool isSel = (_selectedMonitor != null && SettingsManager.BuildDeviceKey(m) == SettingsManager.BuildDeviceKey(_selectedMonitor));

                double x = offsetX + (m.BoundsX - minX) * scale;
                double y = offsetY + (m.BoundsY - minY) * scale;
                double w = Math.Max(46, m.Width * scale - 4);
                double h = Math.Max(34, m.Height * scale - 4);

                Border box = new Border();
                box.Width = w;
                box.Height = h;
                box.CornerRadius = new CornerRadius(7);
                box.Cursor = Cursors.Hand;
                if (!m.IsActive)
                {
                    box.Background = isSel
                        ? new SolidColorBrush(Color.FromRgb(68, 22, 36))
                        : new SolidColorBrush(Color.FromRgb(38, 17, 25));
                    box.BorderBrush = isSel
                        ? new SolidColorBrush(Color.FromRgb(251, 113, 133))
                        : new SolidColorBrush(Color.FromRgb(136, 19, 55));
                }
                else if (m.IsBlackout)
                {
                    box.Background = new SolidColorBrush(Color.FromRgb(16, 18, 24));
                    box.BorderBrush = isSel
                        ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
                        : new SolidColorBrush(Color.FromRgb(180, 83, 9));
                }
                else
                {
                    box.Background = isSel
                        ? new SolidColorBrush(Color.FromRgb(14, 58, 102))
                        : new SolidColorBrush(Color.FromRgb(23, 34, 59));
                    box.BorderBrush = isSel
                        ? new SolidColorBrush(Color.FromRgb(56, 189, 248))
                        : new SolidColorBrush(Color.FromRgb(51, 65, 85));
                }
                box.BorderThickness = new Thickness(isSel ? 2 : 1);

                StackPanel sp = new StackPanel();
                sp.VerticalAlignment = VerticalAlignment.Center;
                sp.HorizontalAlignment = HorizontalAlignment.Center;

                TextBlock num = new TextBlock();
                num.Text = m.MapShortLabel;
                num.FontSize = 11;
                num.FontWeight = FontWeights.Bold;
                num.Foreground = m.IsActive ? Brushes.White : new SolidColorBrush(Color.FromRgb(253, 164, 175));
                num.HorizontalAlignment = HorizontalAlignment.Center;
                num.TextTrimming = TextTrimming.CharacterEllipsis;
                num.MaxWidth = Math.Max(36, w - 8);

                TextBlock res = new TextBlock();
                res.Text = !m.IsActive ? "Desligada" : (m.IsBlackout ? "Apagada" : string.Format("{0}×{1}", m.Width, m.Height));
                res.FontSize = 10;
                res.Foreground = !m.IsActive
                    ? new SolidColorBrush(Color.FromRgb(251, 113, 133))
                    : (m.IsBlackout
                        ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
                        : new SolidColorBrush(Color.FromRgb(148, 163, 184)));
                res.HorizontalAlignment = HorizontalAlignment.Center;

                sp.Children.Add(num);
                sp.Children.Add(res);
                box.Child = sp;

                box.MouseLeftButtonDown += delegate
                {
                    SelectMonitor(m);
                };

                Canvas.SetLeft(box, x + 2);
                Canvas.SetTop(box, y + 2);
                _monitorMapCanvas.Children.Add(box);
            }
        }

        private void SelectMonitor(MonitorInfo monitor)
        {
            _selectedMonitor = monitor;
            RebuildMonitorSelectorButtons();
            RenderMonitorMap();
            LoadSelectedMonitorIntoUi();
            SetStatus("Tela selecionada: " + monitor.DisplayTitle);
        }

        private void LoadSelectedMonitorIntoUi()
        {
            if (_selectedMonitor == null) return;
            _updatingUi = true;
            try
            {
                MonitorInfo m = _selectedMonitor;
                _selectedTitleText.Text = string.Format("Tela {0} — {1}", m.Index, m.DisplayTitle);
                _selectedMetaText.Text = string.Format("{0} • Conexão: {1} • {2}", m.ShortBadge, m.ConnectionType, m.ResolutionSummary);

                // Power buttons for selected monitor
                if (_btnPowerToggle != null)
                {
                    _btnPowerToggle.Content = m.IsActive ? "Desligar Esta Tela" : "Ligar Esta Tela";
                    _btnPowerToggle.Style = (Style)Resources[m.IsActive ? "DangerButton" : "SuccessButton"];
                }
                if (_btnBlackoutToggle != null)
                {
                    _btnBlackoutToggle.IsEnabled = m.IsActive;
                    _btnBlackoutToggle.Content = m.IsBlackout ? "Acender Tela" : "Apagar (Tela Preta)";
                    _btnBlackoutToggle.Style = (Style)Resources[m.IsBlackout ? "SuccessButton" : "SecondaryButton"];
                }
                if (_btnDdcStandbyToggle != null)
                {
                    if (m.IsActive && m.SupportsDdcPower)
                    {
                        _btnDdcStandbyToggle.Visibility = Visibility.Visible;
                        _btnDdcStandbyToggle.Content = m.IsDdcStandby ? "Acordar DDC" : "Standby DDC";
                        _btnDdcStandbyToggle.Style = (Style)Resources[m.IsDdcStandby ? "SuccessButton" : "SecondaryButton"];
                    }
                    else
                    {
                        _btnDdcStandbyToggle.Visibility = Visibility.Collapsed;
                    }
                }
                if (_colorCardBorder != null)
                {
                    _colorCardBorder.IsEnabled = m.IsActive;
                    _colorCardBorder.Opacity = m.IsActive ? 1.0 : 0.45;
                }
                if (_resolutionCardBorder != null)
                {
                    _resolutionCardBorder.IsEnabled = m.IsActive;
                    _resolutionCardBorder.Opacity = m.IsActive ? 1.0 : 0.45;
                }

                // Color controls
                _kelvinSlider.Value = m.ColorState.TemperatureKelvin;
                _softBrightnessSlider.Value = m.ColorState.SoftwareBrightness;
                _gammaSlider.Value = m.ColorState.Gamma;
                _redSlider.Value = m.ColorState.RedGain;
                _greenSlider.Value = m.ColorState.GreenGain;
                _blueSlider.Value = m.ColorState.BlueGain;

                UpdateColorReadouts();

                // Hardware brightness
                if (!m.HardwareProbeCompleted)
                {
                    _hwBrightnessSlider.IsEnabled = false;
                    _hwBrightnessSlider.Value = 100;
                    _hwBrightnessValueText.Text = "...";
                    _hwBrightnessLabel.Text = "Brilho de Hardware (Detectando...)";
                    _hwBrightnessHint.Text = "Verificando suporte WMI / DDC-CI desta tela em segundo plano...";
                }
                else if (m.SupportsWmiBrightness || m.SupportsDdcBrightness)
                {
                    _hwBrightnessSlider.IsEnabled = true;
                    _hwBrightnessSlider.Minimum = m.HardwareBrightnessMin;
                    _hwBrightnessSlider.Maximum = m.HardwareBrightnessMax;
                    _hwBrightnessSlider.Value = m.HardwareBrightness;
                    _hwBrightnessValueText.Text = string.Format("{0}%", m.HardwareBrightness);
                    _hwBrightnessLabel.Text = m.SupportsWmiBrightness
                        ? "Brilho da Tela Integrada (Backlight WMI)"
                        : "Brilho do Monitor (Hardware DDC/CI)";
                    _hwBrightnessHint.Text = m.SupportsWmiBrightness
                        ? "Controla diretamente a luz de fundo física do painel integrado."
                        : "Controla diretamente o brilho físico do monitor via protocolo DDC/CI.";
                }
                else
                {
                    _hwBrightnessSlider.IsEnabled = false;
                    _hwBrightnessSlider.Value = 100;
                    _hwBrightnessValueText.Text = "N/D";
                    _hwBrightnessLabel.Text = "Brilho de Hardware (Indisponível neste monitor)";
                    _hwBrightnessHint.Text = "DDC/CI não suportado ou desativado no menu do monitor. Use o 'Brilho por Software' abaixo.";
                }

                // Hardware contrast (only shown if supported via DDC/CI)
                if (m.SupportsDdcContrast)
                {
                    _hwContrastPanel.Visibility = Visibility.Visible;
                    _hwContrastSlider.Minimum = m.HardwareContrastMin;
                    _hwContrastSlider.Maximum = m.HardwareContrastMax;
                    _hwContrastSlider.Value = m.HardwareContrast;
                    _hwContrastValueText.Text = string.Format("{0}%", m.HardwareContrast);
                }
                else
                {
                    _hwContrastPanel.Visibility = Visibility.Collapsed;
                }

                // Resolutions dropdown (filtered safely to <= native EDID resolution unless advanced checkbox is enabled)
                PopulateResolutionsForSelectedMonitor();

                _orientationCombo.SelectedIndex = (m.Orientation >= 0 && m.Orientation <= 3) ? m.Orientation : 0;

                // Details block
                string hwCaps = m.SupportsWmiBrightness ? "Brilho WMI (Notebook)" :
                                (m.SupportsDdcBrightness ? "Brilho DDC/CI" + (m.SupportsDdcContrast ? " + Contraste DDC/CI" : "") : "Apenas controle por software/GPU");

                string nativeText = (m.NativeWidth > 0 && m.NativeHeight > 0)
                    ? string.Format("{0} x {1}{2}", m.NativeWidth, m.NativeHeight, m.NativeRefreshRate > 0 ? string.Format(" @ {0} Hz", m.NativeRefreshRate) : "")
                    : "Não informada pelo EDID";

                _monitorDetailsText.Text = string.Format(
                    "Dispositivo Windows: {0}\nPlaca de Vídeo: {1}\nResolução Nativa (EDID): {2}\nModo Atual: {3} x {4} @ {5} Hz (Posição X={6}, Y={7})\nControle de Hardware: {8}",
                    m.DeviceName,
                    string.IsNullOrEmpty(m.AdapterName) ? "Padrão" : m.AdapterName,
                    nativeText,
                    m.Width, m.Height, m.RefreshRate,
                    m.BoundsX, m.BoundsY,
                    hwCaps
                );
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private void PopulateResolutionsForSelectedMonitor()
        {
            if (_selectedMonitor == null) return;
            bool prevUpdating = _updatingUi;
            _updatingUi = true;
            try
            {
                MonitorInfo m = _selectedMonitor;
                bool includeNonNative = (_showNonNativeCheck != null && _showNonNativeCheck.IsChecked == true);

                _resolutionCombo.Items.Clear();
                _resolutionKeys.Clear();

                for (int i = 0; i < m.SupportedModes.Count; i++)
                {
                    DisplayModeInfo mode = m.SupportedModes[i];
                    if (mode.ExceedsNative && !includeNonNative)
                    {
                        continue;
                    }

                    string key = mode.ResolutionText;
                    if (!_resolutionKeys.Contains(key))
                    {
                        _resolutionKeys.Add(key);
                        _resolutionCombo.Items.Add(mode.ResolutionDisplayText);
                    }
                }

                // Fallback if driver didn't list any <= native mode
                if (_resolutionKeys.Count == 0)
                {
                    for (int i = 0; i < m.SupportedModes.Count; i++)
                    {
                        DisplayModeInfo mode = m.SupportedModes[i];
                        string key = mode.ResolutionText;
                        if (!_resolutionKeys.Contains(key))
                        {
                            _resolutionKeys.Add(key);
                            _resolutionCombo.Items.Add(mode.ResolutionDisplayText);
                        }
                    }
                }

                string currentResKey = string.Format("{0} x {1}", m.Width, m.Height);
                if (m.Orientation == 1 || m.Orientation == 3)
                {
                    string swappedKey = string.Format("{0} x {1}", m.Height, m.Width);
                    if (_resolutionKeys.Contains(swappedKey)) currentResKey = swappedKey;
                }

                int resIndex = _resolutionKeys.IndexOf(currentResKey);
                if (resIndex >= 0)
                {
                    _resolutionCombo.SelectedIndex = resIndex;
                }
                else if (_resolutionCombo.Items.Count > 0)
                {
                    _resolutionCombo.SelectedIndex = 0;
                }

                PopulateRefreshRatesForSelectedResolution(m.RefreshRate);
            }
            finally
            {
                _updatingUi = prevUpdating;
            }
        }

        private void PopulateRefreshRatesForSelectedResolution(int preferredHz)
        {
            _refreshCombo.Items.Clear();
            if (_selectedMonitor == null || _resolutionCombo.SelectedIndex < 0 || _resolutionCombo.SelectedIndex >= _resolutionKeys.Count) return;

            string selectedRes = _resolutionKeys[_resolutionCombo.SelectedIndex];
            List<int> rates = new List<int>();
            for (int i = 0; i < _selectedMonitor.SupportedModes.Count; i++)
            {
                DisplayModeInfo mode = _selectedMonitor.SupportedModes[i];
                if (mode.ResolutionText == selectedRes && !rates.Contains(mode.RefreshRate))
                {
                    rates.Add(mode.RefreshRate);
                    _refreshCombo.Items.Add(mode.RefreshText);
                }
            }

            int idx = rates.IndexOf(preferredHz);
            if (idx >= 0)
            {
                _refreshCombo.SelectedIndex = idx;
            }
            else if (_refreshCombo.Items.Count > 0)
            {
                _refreshCombo.SelectedIndex = 0;
            }
        }

        private void OnResolutionSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingUi || _selectedMonitor == null) return;
            PopulateRefreshRatesForSelectedResolution(_selectedMonitor.RefreshRate);
        }

        private void UpdateColorReadouts()
        {
            int k = (int)Math.Round(_kelvinSlider.Value);
            _kelvinValueText.Text = string.Format("{0} K", k);

            double r, g, b;
            DisplayController.KelvinToRgbMultipliers(k, out r, out g, out b);
            _kelvinPreviewSwatch.Background = new SolidColorBrush(Color.FromRgb(
                (byte)Math.Round(r * 255),
                (byte)Math.Round(g * 255),
                (byte)Math.Round(b * 255)));

            _softBrightnessValueText.Text = string.Format("{0}%", (int)Math.Round(_softBrightnessSlider.Value));
            _gammaValueText.Text = string.Format("{0:0.00}", _gammaSlider.Value);
            _redValueText.Text = string.Format("{0}%", (int)Math.Round(_redSlider.Value));
            _greenValueText.Text = string.Format("{0}%", (int)Math.Round(_greenSlider.Value));
            _blueValueText.Text = string.Format("{0}%", (int)Math.Round(_blueSlider.Value));
        }

        private void OnColorSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_updatingUi || _selectedMonitor == null) return;

            UpdateColorReadouts();

            MonitorColorState newState = new MonitorColorState();
            newState.TemperatureKelvin = (int)Math.Round(_kelvinSlider.Value);
            newState.SoftwareBrightness = (int)Math.Round(_softBrightnessSlider.Value);
            newState.Gamma = Math.Round(_gammaSlider.Value, 2);
            newState.RedGain = (int)Math.Round(_redSlider.Value);
            newState.GreenGain = (int)Math.Round(_greenSlider.Value);
            newState.BlueGain = (int)Math.Round(_blueSlider.Value);

            if (_settings.SyncAllMonitors)
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (!_monitors[i].IsActive) continue;
                    _monitors[i].ColorState = newState.Clone();
                    _controller.ApplyColorSettings(_monitors[i]);
                    SettingsManager.SaveMonitorState(_settings, _monitors[i]);
                }
            }
            else if (_selectedMonitor.IsActive)
            {
                _selectedMonitor.ColorState = newState;
                _controller.ApplyColorSettings(_selectedMonitor);
                SettingsManager.SaveMonitorState(_settings, _selectedMonitor);
            }

            UpdateMonitorKelvinTags();
            SetStatus(string.Format("Cor aplicada ({0}K • Brilho soft {1}% • Gama {2:0.00}){3}",
                newState.TemperatureKelvin,
                newState.SoftwareBrightness,
                newState.Gamma,
                _selectedMonitor.LastGammaUsedOverlay ? " • Filtro estendido ativo" : ""));
        }

        private void UpdateMonitorKelvinTags()
        {
            for (int i = 0; i < _monitors.Count; i++)
            {
                MonitorInfo m = _monitors[i];
                TextBlock tag;
                if (!string.IsNullOrEmpty(m.DeviceName) && _monitorKelvinTags.TryGetValue(m.DeviceName, out tag))
                {
                    if (!m.IsActive) tag.Text = "Desligada";
                    else if (m.IsBlackout) tag.Text = "Apagada";
                    else if (m.IsDdcStandby) tag.Text = "Standby";
                    else tag.Text = string.Format("{0}K", m.ColorState.TemperatureKelvin);
                }
            }
        }

        // ==================== POWER ACTIONS ====================

        public void ToggleMonitorPower(MonitorInfo target)
        {
            if (target == null) return;
            bool turnOn = !target.IsActive;

            string msg;
            bool ok = _controller.SetMonitorPower(target, turnOn, out msg);
            SetStatus(msg);

            if (ok)
            {
                DispatcherTimer t = new DispatcherTimer();
                t.Interval = TimeSpan.FromMilliseconds(550);
                t.Tick += delegate
                {
                    t.Stop();
                    RefreshMonitors(false);
                };
                t.Start();
            }
            else
            {
                MessageBox.Show(this, msg, "TelaControl — Energia das Telas", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void ToggleBlackout(MonitorInfo target)
        {
            if (target == null || !target.IsActive) return;
            bool enable = !target.IsBlackout;
            _controller.SetBlackout(target, enable, delegate(MonitorInfo woken)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    RebuildMonitorSelectorButtons();
                    RenderMonitorMap();
                    LoadSelectedMonitorIntoUi();
                    SetStatus(string.Format("{0} acesa.", woken.DisplayTitle));
                }));
            });

            RebuildMonitorSelectorButtons();
            RenderMonitorMap();
            LoadSelectedMonitorIntoUi();
            SetStatus(enable
                ? string.Format("{0} apagada (clique duplo ou ESC na tela para acender).", target.DisplayTitle)
                : string.Format("{0} acesa.", target.DisplayTitle));
        }

        private void ToggleDdcStandby(MonitorInfo target)
        {
            if (target == null || !target.IsActive || !target.SupportsDdcPower) return;
            bool nextStandby = !target.IsDdcStandby;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = _controller.SetDdcPowerStandby(target, nextStandby);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    RebuildMonitorSelectorButtons();
                    LoadSelectedMonitorIntoUi();
                    if (ok)
                    {
                        SetStatus(nextStandby
                            ? string.Format("{0} colocada em Standby DDC/CI.", target.DisplayTitle)
                            : string.Format("Comando para acordar enviado para {0}.", target.DisplayTitle));
                    }
                    else
                    {
                        SetStatus(string.Format("O monitor {0} não respondeu ao comando Standby DDC/CI.", target.DisplayTitle));
                    }
                }));
            });
        }

        public void BlackoutAllActiveScreens()
        {
            int count = 0;
            for (int i = 0; i < _monitors.Count; i++)
            {
                MonitorInfo m = _monitors[i];
                if (m.IsActive && !m.IsBlackout)
                {
                    _controller.SetBlackout(m, true, delegate(MonitorInfo woken)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            RebuildMonitorSelectorButtons();
                            RenderMonitorMap();
                            LoadSelectedMonitorIntoUi();
                            SetStatus(string.Format("{0} acesa.", woken.DisplayTitle));
                        }));
                    });
                    count++;
                }
            }
            RebuildMonitorSelectorButtons();
            RenderMonitorMap();
            LoadSelectedMonitorIntoUi();
            if (count > 0)
            {
                SetStatus(string.Format("{0} tela(s) apagada(s) (clique duplo ou ESC em qualquer tela para acender).", count));
            }
        }

        public void TurnOnAndWakeAllScreens()
        {
            bool anyOff = false;
            for (int i = 0; i < _monitors.Count; i++)
            {
                MonitorInfo m = _monitors[i];
                if (!m.IsActive) anyOff = true;
                if (m.IsBlackout)
                {
                    _controller.SetBlackout(m, false, null);
                }
                if (m.IsActive && m.SupportsDdcPower && m.IsDdcStandby)
                {
                    MonitorInfo captured = m;
                    ThreadPool.QueueUserWorkItem(delegate { _controller.SetDdcPowerStandby(captured, false); });
                }
            }

            if (anyOff)
            {
                string msg;
                _controller.TurnOnAllMonitors(out msg);
                SetStatus(msg);
                DispatcherTimer t = new DispatcherTimer();
                t.Interval = TimeSpan.FromMilliseconds(600);
                t.Tick += delegate
                {
                    t.Stop();
                    RefreshMonitors(false);
                };
                t.Start();
            }
            else
            {
                RebuildMonitorSelectorButtons();
                RenderMonitorMap();
                LoadSelectedMonitorIntoUi();
                SetStatus("Todas as telas estão ligadas e acesas.");
            }
        }

        public void TriggerSystemStandby()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _controller.TurnOffAllDisplaysStandby(hwnd);
            SetStatus("Colocando todas as telas em standby... mova o mouse ou pressione qualquer tecla para acordar.");
        }

        private void OnHwBrightnessSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_updatingUi || _selectedMonitor == null) return;
            int val = (int)Math.Round(_hwBrightnessSlider.Value);
            _hwBrightnessValueText.Text = string.Format("{0}%", val);
            _pendingHwBrightness = val;
            _hwBrightnessTimer.Stop();
            _hwBrightnessTimer.Start();
        }

        private void OnHwBrightnessTimerTick(object sender, EventArgs e)
        {
            _hwBrightnessTimer.Stop();
            if (_selectedMonitor == null || _pendingHwBrightness < 0) return;

            MonitorInfo target = _selectedMonitor;
            int value = _pendingHwBrightness;
            _pendingHwBrightness = -1;

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = _controller.SetHardwareBrightness(target, value);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (ok)
                    {
                        SetStatus(string.Format("Brilho de hardware de {0} ajustado para {1}%.", target.DisplayTitle, value));
                    }
                    else
                    {
                        SetStatus("Não foi possível alterar o brilho de hardware desta tela.");
                    }
                }));
            });
        }

        private void OnHwContrastSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_updatingUi || _selectedMonitor == null) return;
            int val = (int)Math.Round(_hwContrastSlider.Value);
            _hwContrastValueText.Text = string.Format("{0}%", val);
            _pendingHwContrast = val;
            _hwContrastTimer.Stop();
            _hwContrastTimer.Start();
        }

        private void OnHwContrastTimerTick(object sender, EventArgs e)
        {
            _hwContrastTimer.Stop();
            if (_selectedMonitor == null || _pendingHwContrast < 0) return;

            MonitorInfo target = _selectedMonitor;
            int value = _pendingHwContrast;
            _pendingHwContrast = -1;

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = _controller.SetHardwareContrast(target, value);
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (ok)
                    {
                        SetStatus(string.Format("Contraste de {0} ajustado para {1}%.", target.DisplayTitle, value));
                    }
                }));
            });
        }

        private void ApplyPreset(ColorPreset preset, bool allMonitors)
        {
            if (_monitors.Count == 0) return;

            List<MonitorInfo> targets = new List<MonitorInfo>();
            if (allMonitors)
            {
                targets.AddRange(_monitors);
            }
            else if (_selectedMonitor != null)
            {
                targets.Add(_selectedMonitor);
            }

            for (int i = 0; i < targets.Count; i++)
            {
                MonitorInfo m = targets[i];
                if (!m.IsActive) continue;
                m.ColorState.TemperatureKelvin = preset.TemperatureKelvin;
                m.ColorState.SoftwareBrightness = preset.SoftwareBrightness;
                m.ColorState.Gamma = preset.Gamma;
                m.ColorState.RedGain = preset.RedGain;
                m.ColorState.GreenGain = preset.GreenGain;
                m.ColorState.BlueGain = preset.BlueGain;

                _controller.ApplyColorSettings(m);
                SettingsManager.SaveMonitorState(_settings, m);
            }

            RebuildMonitorSelectorButtons();
            LoadSelectedMonitorIntoUi();
            SetStatus(string.Format("Perfil '{0}' aplicado em {1}.", preset.Name, allMonitors ? "todas as telas" : _selectedMonitor.DisplayTitle));
        }

        private void ResetAllMonitors()
        {
            for (int i = 0; i < _monitors.Count; i++)
            {
                _controller.ResetColorSettings(_monitors[i]);
                SettingsManager.SaveMonitorState(_settings, _monitors[i]);
            }

            RebuildMonitorSelectorButtons();
            LoadSelectedMonitorIntoUi();
            SetStatus("Cores restauradas para o padrão em todas as telas.");
        }

        private void OnApplyResolutionClicked(object sender, RoutedEventArgs e)
        {
            if (_selectedMonitor == null || _resolutionCombo.SelectedIndex < 0 || _resolutionCombo.SelectedIndex >= _resolutionKeys.Count || _refreshCombo.SelectedItem == null)
            {
                return;
            }

            string resText = _resolutionKeys[_resolutionCombo.SelectedIndex];
            string[] parts = resText.Split(new char[] { 'x' }, StringSplitOptions.RemoveEmptyEntries);
            int width, height;
            if (parts.Length != 2 || !int.TryParse(parts[0].Trim(), out width) || !int.TryParse(parts[1].Trim(), out height))
            {
                SetStatus("Resolução selecionada inválida.");
                return;
            }

            string hzText = _refreshCombo.SelectedItem.ToString().Replace("Hz", "").Trim();
            int hz;
            if (!int.TryParse(hzText, out hz))
            {
                hz = _selectedMonitor.RefreshRate;
            }

            int orientation = _orientationCombo.SelectedIndex >= 0 ? _orientationCombo.SelectedIndex : 0;

            bool exceedsNative = (_selectedMonitor.NativeWidth > 0 && _selectedMonitor.NativeHeight > 0 &&
                                  (width > _selectedMonitor.NativeWidth || height > _selectedMonitor.NativeHeight));
            if (exceedsNative)
            {
                MessageBoxResult warn = MessageBox.Show(
                    this,
                    string.Format(
                        "Atenção: {0} x {1} está acima da resolução nativa física deste monitor ({2} x {3}).\n\nO monitor pode perder o sinal ou ficar sem imagem (se isso ocorrer, o TelaControl reverterá automaticamente).\n\nDeseja tentar mesmo assim?",
                        width, height, _selectedMonitor.NativeWidth, _selectedMonitor.NativeHeight),
                    "Resolução acima da nativa",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (warn != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            NativeDisplayApi.DEVMODE prevMode;
            _suppressHotPlugRefresh = true;
            int result;
            try
            {
                result = _controller.ApplyDisplayMode(_selectedMonitor, width, height, hz, orientation, out prevMode);
            }
            finally
            {
                _suppressHotPlugRefresh = false;
            }

            if (result != NativeDisplayApi.DISP_CHANGE_SUCCESSFUL)
            {
                MessageBox.Show(
                    this,
                    string.Format("O Windows rejeitou a configuração selecionada ({0} x {1} @ {2} Hz). Nenhuma alteração foi feita. Código: {3}", width, height, hz, result),
                    "TelaControl",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            bool signalLost;
            bool keep = ShowRevertConfirmationDialog(_selectedMonitor, width, height, hz, out signalLost);
            if (!keep)
            {
                _suppressHotPlugRefresh = true;
                try
                {
                    _controller.RevertDisplayMode(_selectedMonitor, prevMode);
                }
                finally
                {
                    _suppressHotPlugRefresh = false;
                }

                if (signalLost)
                {
                    SetStatus(string.Format("Sinal perdido em {0} com {1}x{2} — resolução anterior restaurada automaticamente.", _selectedMonitor.DisplayTitle, width, height));
                }
                else
                {
                    SetStatus("Configuração anterior de resolução restaurada.");
                }
            }
            else
            {
                SetStatus(string.Format("Resolução de {0} alterada para {1} x {2} @ {3} Hz.", _selectedMonitor.DisplayTitle, width, height, hz));
            }

            RefreshMonitors(false);
        }

        private bool ShowRevertConfirmationDialog(MonitorInfo monitor, int width, int height, int hz, out bool signalLost)
        {
            signalLost = false;
            bool detectedDisconnect = false;

            Window dlg = new Window();
            dlg.Title = "Confirmar Configurações de Tela";
            dlg.Width = 440;
            dlg.Height = 210;
            // Always center on the primary screen so it is never hidden on a blacked-out secondary monitor
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dlg.Topmost = true;
            dlg.ResizeMode = ResizeMode.NoResize;
            dlg.Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            dlg.Resources.MergedDictionaries.Add(ThemeResources.BuildDarkTheme());

            dlg.SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(dlg).Handle;
                NativeDisplayApi.TryEnableDarkTitleBar(hwnd);
            };

            bool accepted = false;
            int secondsLeft = 15;
            int ticksElapsed = 0;

            dlg.KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.Key == Key.Escape)
                {
                    accepted = false;
                    dlg.Close();
                }
            };

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(22);

            TextBlock title = new TextBlock();
            title.Text = "Manter estas configurações de tela?";
            title.FontSize = 16;
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = Brushes.White;
            sp.Children.Add(title);

            TextBlock desc = new TextBlock();
            desc.Text = string.Format("{0}: {1} x {2} @ {3} Hz\nRevertendo automaticamente em {4} segundos... (ESC para reverter agora)", monitor.DisplayTitle, width, height, hz, secondsLeft);
            desc.FontSize = 12.5;
            desc.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            desc.Margin = new Thickness(0, 8, 0, 18);
            desc.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(desc);

            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;

            Button btnRevert = CreateButton("Reverter Agora", "SecondaryButton");
            btnRevert.Margin = new Thickness(0, 0, 10, 0);
            btnRevert.Click += delegate
            {
                accepted = false;
                dlg.Close();
            };

            Button btnKeep = CreateButton("Manter Alterações", "PrimaryButton");
            btnKeep.Click += delegate
            {
                accepted = true;
                dlg.Close();
            };

            btns.Children.Add(btnRevert);
            btns.Children.Add(btnKeep);
            sp.Children.Add(btns);
            dlg.Content = sp;

            DispatcherTimer timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += delegate
            {
                ticksElapsed++;
                secondsLeft--;

                // Detect if the monitor dropped off the bus (lost connection) and auto-revert immediately
                if (ticksElapsed >= 2 && !_controller.IsMonitorActive(monitor.DeviceName))
                {
                    detectedDisconnect = true;
                    accepted = false;
                    timer.Stop();
                    dlg.Close();
                    return;
                }

                if (secondsLeft <= 0)
                {
                    timer.Stop();
                    accepted = false;
                    dlg.Close();
                }
                else
                {
                    desc.Text = string.Format("{0}: {1} x {2} @ {3} Hz\nRevertendo automaticamente em {4} segundos... (ESC para reverter agora)", monitor.DisplayTitle, width, height, hz, secondsLeft);
                }
            };
            timer.Start();

            dlg.Closed += delegate { timer.Stop(); };
            dlg.ShowDialog();
            signalLost = detectedDisconnect;
            return accepted;
        }

        private void MinimizeToTray()
        {
            Hide();
            _tray.ShowBalloon("TelaControl na bandeja", "Clique duas vezes no ícone para abrir novamente ou use o menu rápido.");
        }

        public void RestoreFromTray()
        {
            Dispatcher.Invoke(new Action(delegate
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
            }));
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProcHook);
            }

            if (_settings.RestoreColorsOnExit)
            {
                for (int i = 0; i < _monitors.Count; i++)
                {
                    if (_monitors[i].IsActive)
                    {
                        _controller.ResetColorSettings(_monitors[i]);
                    }
                }
            }

            for (int i = 0; i < _monitors.Count; i++)
            {
                if (_monitors[i].IsBlackout)
                {
                    _controller.SetBlackout(_monitors[i], false, null);
                }
            }

            _controller.CloseAllOverlays();
            _tray.Dispose();
        }

        private void SetStatus(string message)
        {
            if (_statusText != null)
            {
                _statusText.Text = message;
            }
        }

        private Border CreateCard()
        {
            Border card = new Border();
            card.Background = new SolidColorBrush(Color.FromRgb(17, 26, 46));
            card.BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(12);
            card.Padding = new Thickness(16);
            return card;
        }

        private TextBlock CreateSectionTitle(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 11;
            tb.FontWeight = FontWeights.Bold;
            tb.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            return tb;
        }

        private TextBlock CreateControlLabel(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 12.5;
            tb.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            tb.VerticalAlignment = VerticalAlignment.Center;
            return tb;
        }

        private TextBlock CreateValueBadge(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 12.5;
            tb.FontWeight = FontWeights.SemiBold;
            tb.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            tb.VerticalAlignment = VerticalAlignment.Center;
            return tb;
        }

        private TextBlock CreateTinyHint(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontSize = 11;
            tb.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            return tb;
        }

        private Button CreateButton(string text, string styleKey)
        {
            Button btn = new Button();
            btn.Content = text;
            btn.Style = (Style)Resources[styleKey];
            return btn;
        }
    }
}
