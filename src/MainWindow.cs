using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace QuickDrop
{
    public class MainWindow : Window
    {
        private readonly string _instanceId = Guid.NewGuid().ToString("N").Substring(0, 12);
        private readonly AppConfig _config;
        private readonly TransferEngine _engine;
        private readonly LanDiscovery _discovery;
        private readonly DispatcherTimer _housekeepingTimer;

        public ObservableCollection<PeerDevice> Peers { get; private set; }
        public ObservableCollection<TransferTaskItem> Tasks { get; private set; }
        public ObservableCollection<SharedFileEntry> SharedFiles { get; private set; }

        private ComboBox _ipCombo;
        private TextBox _deviceNameBox;
        private TextBox _manualIpBox;
        private ListBox _peerListBox;
        private TextBlock _peerEmptyHint;
        private TextBlock _sharedEmptyHint;
        private TextBlock _taskEmptyHint;
        private TextBlock _saveDirText;
        private TextBlock _targetBannerText;
        private Border _dropZoneBorder;
        private TextBlock _statusFooterText;

        public MainWindow()
        {
            _config = AppConfig.Load();
            Peers = new ObservableCollection<PeerDevice>();
            Tasks = new ObservableCollection<TransferTaskItem>();
            SharedFiles = new ObservableCollection<SharedFileEntry>();

            Peers.CollectionChanged += (s, e) => { UpdateEmptyStates(); UpdateTargetBanner(); };
            Tasks.CollectionChanged += (s, e) => UpdateEmptyStates();
            SharedFiles.CollectionChanged += (s, e) => UpdateEmptyStates();

            _engine = new TransferEngine(
                _instanceId,
                () => _config.DeviceName,
                () => _config.SaveDirectory,
                () => SharedFiles.ToList(),
                () => Tasks.Where(t => t.IsText).ToList());

            _engine.TaskCreated += OnEngineTaskCreated;
            _engine.TaskUpdated += OnEngineTaskUpdated;
            _engine.Start(5888);

            _discovery = new LanDiscovery(
                _instanceId,
                () => _config.DeviceName,
                () => _engine.Port);
            _discovery.PeerDiscovered += OnPeerDiscovered;

            InitializeWindowProps();
            BuildLayout();
            RefreshLocalIps();
            UpdateEmptyStates();
            UpdateTargetBanner();

            _discovery.Start();

            _housekeepingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _housekeepingTimer.Tick += OnHousekeepingTick;
            _housekeepingTimer.Start();

            this.Closing += (s, e) =>
            {
                _config.Save();
                try { _housekeepingTimer.Stop(); } catch { }
                try { _discovery.Dispose(); } catch { }
                try { _engine.Dispose(); } catch { }
            };
        }

        private void InitializeWindowProps()
        {
            Title = "快传 QuickDrop — 局域网高速文件互传";
            Width = 1020;
            Height = 700;
            MinWidth = 860;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BrushFromHex("#F3F6FB");
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            AllowDrop = true;
            Icon = CreateAppIcon();

            this.PreviewDragOver += OnWindowPreviewDragOver;
            this.PreviewDragLeave += OnWindowPreviewDragLeave;
            this.Drop += OnWindowDrop;
        }

        private static ImageSource CreateAppIcon()
        {
            var vis = new DrawingVisual();
            using (DrawingContext dc = vis.RenderOpen())
            {
                var grad = new LinearGradientBrush(
                    Color.FromRgb(30, 64, 175),
                    Color.FromRgb(59, 130, 246),
                    new Point(0, 0),
                    new Point(1, 1));
                dc.DrawRoundedRectangle(grad, null, new Rect(2, 2, 60, 60), 14, 14);

                var bolt = Geometry.Parse("M 36,10 L 18,35 L 31,35 L 27,54 L 46,28 L 33,28 Z");
                dc.DrawGeometry(Brushes.White, null, bolt);
            }
            var rtb = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(vis);
            rtb.Freeze();
            return rtb;
        }

        private void BuildLayout()
        {
            LoadGlobalTemplates();

            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // ==================== 1. HEADER ====================
            var headerCard = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(18, 14, 18, 14),
                Margin = new Thickness(0, 0, 0, 14),
                Background = new LinearGradientBrush(
                    Color.FromRgb(30, 58, 138),
                    Color.FromRgb(37, 99, 235),
                    new Point(0, 0),
                    new Point(1, 0.5)),
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.16, Color = Color.FromRgb(30, 58, 138) }
            };

            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Brand + Device Name
            var brandStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var logoBadge = new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)),
                Margin = new Thickness(0, 0, 12, 0),
                Child = new TextBlock
                {
                    Text = "⚡",
                    FontSize = 20,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            brandStack.Children.Add(logoBadge);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = "快传 QuickDrop",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White
            });

            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            nameRow.Children.Add(new TextBlock
            {
                Text = "本机名称：",
                FontSize = 12,
                Foreground = BrushFromHex("#DBEAFE"),
                VerticalAlignment = VerticalAlignment.Center
            });
            _deviceNameBox = new TextBox
            {
                Text = _config.DeviceName,
                Width = 135,
                FontSize = 12,
                Padding = new Thickness(6, 2, 6, 2),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                ToolTip = "修改本机显示名称，另一台电脑将看到此名称"
            };
            _deviceNameBox.TextChanged += (s, e) =>
            {
                string val = (_deviceNameBox.Text ?? "").Trim();
                if (!string.IsNullOrEmpty(val))
                {
                    _config.DeviceName = val;
                    _config.Save();
                }
            };
            nameRow.Children.Add(_deviceNameBox);
            titleStack.Children.Add(nameRow);
            brandStack.Children.Add(titleStack);
            Grid.SetColumn(brandStack, 0);
            headerGrid.Children.Add(brandStack);

            // Right tools: IP Combo + Copy URL + QR/Web Modal + Firewall Helper
            var headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _ipCombo = new ComboBox
            {
                MinWidth = 195,
                Height = 32,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                ToolTip = "当前局域网访问地址（若有多张网卡可在此切换）"
            };
            headerActions.Children.Add(_ipCombo);

            var btnCopyUrl = CreateButton("复制网页地址", "#FFFFFF", "#1E40AF", "#EFF6FF", new Thickness(11, 6, 11, 6));
            btnCopyUrl.Margin = new Thickness(0, 0, 8, 0);
            btnCopyUrl.Click += (s, e) =>
            {
                string url = GetCurrentWebUrl();
                try
                {
                    Clipboard.SetText(url);
                    SetStatus("已复制网页快传地址：" + url + "（在另一台电脑浏览器打开即可收发文件或下载本软件）");
                }
                catch { }
            };
            headerActions.Children.Add(btnCopyUrl);

            var btnQr = CreateButton("📱 网页直传 / 二维码", "#FDE047", "#1E3A8A", "#FEF08A", new Thickness(12, 6, 12, 6));
            btnQr.Margin = new Thickness(0, 0, 8, 0);
            btnQr.Click += (s, e) => ShowQrAndWebDialog();
            headerActions.Children.Add(btnQr);

            var btnFw = CreateButton("🛡 放行防火墙", "#3B82F6", "#FFFFFF", "#60A5FA", new Thickness(10, 6, 10, 6));
            btnFw.ToolTip = "若两台电脑在同一 Wi-Fi 但搜不到彼此（常见于公用网络防火墙拦截），点此一键添加防火墙放行规则";
            btnFw.Click += (s, e) => AddFirewallRule();
            headerActions.Children.Add(btnFw);

            Grid.SetColumn(headerActions, 2);
            headerGrid.Children.Add(headerActions);
            headerCard.Child = headerGrid;
            Grid.SetRow(headerCard, 0);
            root.Children.Add(headerCard);

            // ==================== 2. BODY (2 COLUMNS) ====================
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // ---------- LEFT SIDEBAR ----------
            var leftGrid = new Grid();
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.25, GridUnitType.Star) });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Left Top Card: Discovered Peers + Manual IP
            var peersCard = CreateCard();
            var peersLayout = new Grid();
            peersLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            peersLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            peersLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var peersHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var btnRefreshPeers = CreateButton("🔄 扫描", "#EFF6FF", "#1D4ED8", "#DBEAFE", new Thickness(10, 4, 10, 4));
            btnRefreshPeers.FontSize = 12;
            btnRefreshPeers.Click += (s, e) =>
            {
                RefreshLocalIps();
                _discovery.BroadcastNow();
                SetStatus("已重新发送局域网设备发现广播...");
            };
            DockPanel.SetDock(btnRefreshPeers, Dock.Right);
            peersHeader.Children.Add(btnRefreshPeers);
            peersHeader.Children.Add(new TextBlock
            {
                Text = "🖥 局域网在线电脑",
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#111827"),
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetRow(peersHeader, 0);
            peersLayout.Children.Add(peersHeader);

            var peersListContainer = new Grid();
            _peerListBox = new ListBox
            {
                ItemsSource = Peers,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ItemTemplate = (DataTemplate)Resources["PeerItemTemplate"]
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_peerListBox, ScrollBarVisibility.Disabled);
            _peerListBox.SelectionChanged += (s, e) => UpdateTargetBanner();
            peersListContainer.Children.Add(_peerListBox);

            _peerEmptyHint = new TextBlock
            {
                Text = "正在自动搜索打开 QuickDrop 的电脑...\n\n• 另一台电脑还没本软件？点击右上角「网页直传」在浏览器打开即可一键下载本软件或直接收发文件。\n• 若路由器开启了隔离，可在下方输入对方 IP 直连。",
                Foreground = BrushFromHex("#6B7280"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 12, 6, 6),
                IsHitTestVisible = false
            };
            peersListContainer.Children.Add(_peerEmptyHint);
            Grid.SetRow(peersListContainer, 1);
            peersLayout.Children.Add(peersListContainer);

            // Manual IP connect bar
            var manualBox = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            manualBox.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            manualBox.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            manualBox.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _manualIpBox = new TextBox
            {
                Text = _config.LastManualIp ?? "",
                Height = 32,
                FontSize = 12.5,
                Padding = new Thickness(8, 5, 8, 5),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderBrush = BrushFromHex("#D1D5DB"),
                BorderThickness = new Thickness(1),
                ToolTip = "输入另一台电脑的局域网 IP（例如 192.168.1.105 或 192.168.1.105:5888）"
            };
            _manualIpBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) ConnectManualIp(); };
            // Placeholder overlay using Tag
            var ipInputGrid = new Grid();
            ipInputGrid.Children.Add(_manualIpBox);
            var ipPlaceholder = new TextBlock
            {
                Text = "手动输入对方 IP (如 192.168.x.x)",
                Foreground = BrushFromHex("#9CA3AF"),
                FontSize = 12,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Visibility = string.IsNullOrEmpty(_manualIpBox.Text) ? Visibility.Visible : Visibility.Collapsed
            };
            _manualIpBox.TextChanged += (s, e) =>
            {
                ipPlaceholder.Visibility = string.IsNullOrEmpty(_manualIpBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            ipInputGrid.Children.Add(ipPlaceholder);
            Grid.SetColumn(ipInputGrid, 0);
            manualBox.Children.Add(ipInputGrid);

            var btnConnectIp = CreateButton("连接", "#2563EB", "#FFFFFF", "#1D4ED8", new Thickness(14, 6, 14, 6));
            btnConnectIp.Click += (s, e) => ConnectManualIp();
            Grid.SetColumn(btnConnectIp, 2);
            manualBox.Children.Add(btnConnectIp);

            Grid.SetRow(manualBox, 2);
            peersLayout.Children.Add(manualBox);
            peersCard.Child = peersLayout;
            Grid.SetRow(peersCard, 0);
            leftGrid.Children.Add(peersCard);

            // Left Bottom Card: Web Shared Files
            var sharedCard = CreateCard();
            sharedCard.AllowDrop = true;
            sharedCard.Drop += OnSharedCardDrop;
            var sharedLayout = new Grid();
            sharedLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            sharedLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var sharedHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var sharedBtnStack = new StackPanel { Orientation = Orientation.Horizontal };
            var btnAddShared = CreateButton("+ 添加", "#EFF6FF", "#1D4ED8", "#DBEAFE", new Thickness(9, 4, 9, 4));
            btnAddShared.FontSize = 12;
            btnAddShared.Margin = new Thickness(0, 0, 6, 0);
            btnAddShared.Click += (s, e) => PickFilesForWebShare();
            var btnClearShared = CreateButton("清空", "#F3F4F6", "#4B5563", "#E5E7EB", new Thickness(9, 4, 9, 4));
            btnClearShared.FontSize = 12;
            btnClearShared.Click += (s, e) => { SharedFiles.Clear(); UpdateEmptyStates(); };
            sharedBtnStack.Children.Add(btnAddShared);
            sharedBtnStack.Children.Add(btnClearShared);
            DockPanel.SetDock(sharedBtnStack, Dock.Right);
            sharedHeader.Children.Add(sharedBtnStack);
            sharedHeader.Children.Add(new TextBlock
            {
                Text = "🌐 网页共享文件",
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#111827"),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "供未打开桌面软件的设备通过浏览器网页直接下载"
            });
            Grid.SetRow(sharedHeader, 0);
            sharedLayout.Children.Add(sharedHeader);

            var sharedListContainer = new Grid();
            var sharedListBox = new ListBox
            {
                ItemsSource = SharedFiles,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ItemTemplate = (DataTemplate)Resources["SharedFileTemplate"]
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(sharedListBox, ScrollBarVisibility.Disabled);
            sharedListBox.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnSharedItemButtonClick));
            sharedListContainer.Children.Add(sharedListBox);

            _sharedEmptyHint = new TextBlock
            {
                Text = "若对方电脑只用浏览器打开网页端，把文件拖到这里或点「+ 添加」，对方即可在网页上一键下载。",
                Foreground = BrushFromHex("#6B7280"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 10, 6, 6),
                IsHitTestVisible = false
            };
            sharedListContainer.Children.Add(_sharedEmptyHint);
            Grid.SetRow(sharedListContainer, 1);
            sharedLayout.Children.Add(sharedListContainer);

            sharedCard.Child = sharedLayout;
            Grid.SetRow(sharedCard, 2);
            leftGrid.Children.Add(sharedCard);

            Grid.SetColumn(leftGrid, 0);
            bodyGrid.Children.Add(leftGrid);

            // ---------- RIGHT MAIN WORKSPACE ----------
            var rightGrid = new Grid();
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Save dir bar
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Hero drop zone
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Transfer list

            // Save Dir Card
            var saveCard = CreateCard();
            saveCard.Padding = new Thickness(14, 10, 14, 10);
            saveCard.Margin = new Thickness(0, 0, 0, 12);
            var saveDock = new DockPanel();
            var saveBtns = new StackPanel { Orientation = Orientation.Horizontal };
            var btnOpenDir = CreateButton("📂 打开目录", "#ECFDF5", "#047857", "#D1FAE5", new Thickness(10, 5, 10, 5));
            btnOpenDir.FontSize = 12;
            btnOpenDir.Margin = new Thickness(0, 0, 6, 0);
            btnOpenDir.Click += (s, e) =>
            {
                try
                {
                    if (!Directory.Exists(_config.SaveDirectory))
                        Directory.CreateDirectory(_config.SaveDirectory);
                    Process.Start("explorer.exe", "\"" + _config.SaveDirectory + "\"");
                }
                catch { }
            };
            var btnChangeDir = CreateButton("更改目录", "#F3F4F6", "#374151", "#E5E7EB", new Thickness(10, 5, 10, 5));
            btnChangeDir.FontSize = 12;
            btnChangeDir.Click += (s, e) =>
            {
                string picked = FolderPicker.PickFolder(this, "选择接收文件的保存文件夹", _config.SaveDirectory);
                if (!string.IsNullOrEmpty(picked))
                {
                    _config.SaveDirectory = picked;
                    _config.Save();
                    _saveDirText.Text = picked;
                    SetStatus("已更新接收保存目录：" + picked);
                }
            };
            saveBtns.Children.Add(btnOpenDir);
            saveBtns.Children.Add(btnChangeDir);
            DockPanel.SetDock(saveBtns, Dock.Right);
            saveDock.Children.Add(saveBtns);

            var saveInfoStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            saveInfoStack.Children.Add(new TextBlock
            {
                Text = "📥 接收保存位置：",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = BrushFromHex("#374151")
            });
            _saveDirText = new TextBlock
            {
                Text = _config.SaveDirectory,
                FontSize = 12.5,
                Foreground = BrushFromHex("#2563EB"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 360,
                ToolTip = _config.SaveDirectory
            };
            saveInfoStack.Children.Add(_saveDirText);
            saveDock.Children.Add(saveInfoStack);
            saveCard.Child = saveDock;
            Grid.SetRow(saveCard, 0);
            rightGrid.Children.Add(saveCard);

            // Hero Drop & Send Zone
            _dropZoneBorder = new Border
            {
                CornerRadius = new CornerRadius(14),
                BorderBrush = BrushFromHex("#93C5FD"),
                BorderThickness = new Thickness(2),
                Background = BrushFromHex("#EFF6FF"),
                Padding = new Thickness(20, 18, 20, 18),
                Margin = new Thickness(0, 0, 0, 12)
            };

            var dropStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            _targetBannerText = new TextBlock
            {
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#1E3A8A"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };
            dropStack.Children.Add(_targetBannerText);

            dropStack.Children.Add(new TextBlock
            {
                Text = "支持直接把多个文件或整个文件夹拖入窗口，局域网满速流式直传（不限 10GB+ 大文件）",
                FontSize = 12,
                Foreground = BrushFromHex("#3B82F6"),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 5, 0, 14)
            });

            var sendActionRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var btnSendFiles = CreateButton("📄 选择文件发送", "#2563EB", "#FFFFFF", "#1D4ED8", new Thickness(18, 9, 18, 9));
            btnSendFiles.FontSize = 13.5;
            btnSendFiles.Margin = new Thickness(0, 0, 10, 0);
            btnSendFiles.Click += (s, e) => PickAndSendFiles();

            var btnSendFolder = CreateButton("📁 选择文件夹发送", "#1D4ED8", "#FFFFFF", "#1E40AF", new Thickness(18, 9, 18, 9));
            btnSendFolder.FontSize = 13.5;
            btnSendFolder.Margin = new Thickness(0, 0, 10, 0);
            btnSendFolder.Click += (s, e) => PickAndSendFolder();

            var btnSendText = CreateButton("📋 发送文字 / 剪贴板", "#FFFFFF", "#1E40AF", "#DBEAFE", new Thickness(16, 9, 16, 9));
            btnSendText.FontSize = 13.5;
            btnSendText.Click += (s, e) => ShowSendTextDialog();

            sendActionRow.Children.Add(btnSendFiles);
            sendActionRow.Children.Add(btnSendFolder);
            sendActionRow.Children.Add(btnSendText);
            dropStack.Children.Add(sendActionRow);

            _dropZoneBorder.Child = dropStack;
            Grid.SetRow(_dropZoneBorder, 1);
            rightGrid.Children.Add(_dropZoneBorder);

            // Transfer Queue & History Card
            var historyCard = CreateCard();
            var historyLayout = new Grid();
            historyLayout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            historyLayout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var historyHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var btnClearHistory = CreateButton("清空已完成记录", "#F3F4F6", "#4B5563", "#E5E7EB", new Thickness(10, 4, 10, 4));
            btnClearHistory.FontSize = 12;
            btnClearHistory.Click += (s, e) =>
            {
                var done = Tasks.Where(t => !t.IsRunning).ToList();
                foreach (var d in done) Tasks.Remove(d);
                UpdateEmptyStates();
            };
            DockPanel.SetDock(btnClearHistory, Dock.Right);
            historyHeader.Children.Add(btnClearHistory);
            historyHeader.Children.Add(new TextBlock
            {
                Text = "⚡ 实时传输进度与收发记录",
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#111827"),
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetRow(historyHeader, 0);
            historyLayout.Children.Add(historyHeader);

            var taskListContainer = new Grid();
            var taskListBox = new ListBox
            {
                ItemsSource = Tasks,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                ItemTemplate = (DataTemplate)Resources["TaskItemTemplate"]
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(taskListBox, ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(taskListBox, false); // Smooth pixel scrolling
            taskListBox.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnTaskItemButtonClick));
            taskListContainer.Children.Add(taskListBox);

            _taskEmptyHint = new TextBlock
            {
                Text = "暂无传输记录。收到或发出的文件、文件夹及剪贴板文字都会实时显示在这里。",
                Foreground = BrushFromHex("#9CA3AF"),
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            taskListContainer.Children.Add(_taskEmptyHint);
            Grid.SetRow(taskListContainer, 1);
            historyLayout.Children.Add(taskListContainer);

            historyCard.Child = historyLayout;
            Grid.SetRow(historyCard, 2);
            rightGrid.Children.Add(historyCard);

            Grid.SetColumn(rightGrid, 2);
            bodyGrid.Children.Add(rightGrid);

            Grid.SetRow(bodyGrid, 1);
            root.Children.Add(bodyGrid);

            // ==================== 3. FOOTER ====================
            _statusFooterText = new TextBlock
            {
                Text = string.Format("服务已就绪 · 传输端口 TCP {0} / 发现端口 UDP {1} · 免安装绿色单文件版", _engine.Port, LanDiscovery.DiscoveryPort),
                FontSize = 12,
                Foreground = BrushFromHex("#6B7280"),
                Margin = new Thickness(4, 10, 4, 0)
            };
            Grid.SetRow(_statusFooterText, 2);
            root.Children.Add(_statusFooterText);

            Content = root;
        }

        private void LoadGlobalTemplates()
        {
            string xaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
    <BooleanToVisibilityConverter x:Key=""BoolToVis""/>

    <!-- Clean ListBoxItem container without ugly blue Win7 selection box -->
    <Style TargetType=""ListBoxItem"">
        <Setter Property=""Padding"" Value=""0""/>
        <Setter Property=""Margin"" Value=""0,0,0,7""/>
        <Setter Property=""HorizontalContentAlignment"" Value=""Stretch""/>
        <Setter Property=""Template"">
            <Setter.Value>
                <ControlTemplate TargetType=""ListBoxItem"">
                    <Border x:Name=""Bd"" CornerRadius=""10"" BorderThickness=""1.5"" BorderBrush=""#E5E7EB"" Background=""#FFFFFF"" Padding=""10,8"">
                        <ContentPresenter/>
                    </Border>
                    <ControlTemplate.Triggers>
                        <Trigger Property=""IsMouseOver"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#F8FAFC""/>
                            <Setter TargetName=""Bd"" Property=""BorderBrush"" Value=""#93C5FD""/>
                        </Trigger>
                        <Trigger Property=""IsSelected"" Value=""True"">
                            <Setter TargetName=""Bd"" Property=""Background"" Value=""#EFF6FF""/>
                            <Setter TargetName=""Bd"" Property=""BorderBrush"" Value=""#2563EB""/>
                        </Trigger>
                    </ControlTemplate.Triggers>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

    <DataTemplate x:Key=""PeerItemTemplate"">
        <DockPanel>
            <Border DockPanel.Dock=""Right"" CornerRadius=""6"" Background=""#ECFDF5"" Padding=""6,2"" VerticalAlignment=""Center"">
                <TextBlock Text=""{Binding TagText}"" Foreground=""#047857"" FontSize=""11"" FontWeight=""SemiBold""/>
            </Border>
            <StackPanel Orientation=""Horizontal"">
                <Ellipse Width=""9"" Height=""9"" Fill=""#10B981"" VerticalAlignment=""Center"" Margin=""2,0,10,0""/>
                <StackPanel>
                    <TextBlock Text=""{Binding Name}"" FontWeight=""Bold"" FontSize=""13.5"" Foreground=""#111827""/>
                    <TextBlock Text=""{Binding Subtitle}"" FontSize=""11.5"" Foreground=""#6B7280"" Margin=""0,1,0,0""/>
                </StackPanel>
            </StackPanel>
        </DockPanel>
    </DataTemplate>

    <DataTemplate x:Key=""SharedFileTemplate"">
        <DockPanel>
            <Button DockPanel.Dock=""Right"" Content=""移除"" Tag=""{Binding Id}""
                    Background=""#FEE2E2"" Foreground=""#B91C1C"" BorderThickness=""0""
                    Padding=""8,3"" FontSize=""11.5"" Cursor=""Hand"" VerticalAlignment=""Center""/>
            <StackPanel Margin=""0,0,8,0"">
                <TextBlock Text=""{Binding FileName}"" FontWeight=""SemiBold"" FontSize=""12.5"" Foreground=""#111827"" TextTrimming=""CharacterEllipsis""/>
                <TextBlock Text=""{Binding SizeText}"" FontSize=""11"" Foreground=""#6B7280""/>
            </StackPanel>
        </DockPanel>
    </DataTemplate>

    <DataTemplate x:Key=""TaskItemTemplate"">
        <StackPanel>
            <DockPanel>
                <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
                    <TextBlock Text=""{Binding Status}"" Foreground=""{Binding StatusColor}"" FontWeight=""Bold"" FontSize=""12"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                    <Button Content=""取消"" Tag=""cancel"" Visibility=""{Binding IsRunning, Converter={StaticResource BoolToVis}}""
                            Background=""#FEE2E2"" Foreground=""#B91C1C"" BorderThickness=""0"" Padding=""8,3"" FontSize=""11.5"" Cursor=""Hand"" Margin=""2,0""/>
                    <Button Content=""复制文字"" Tag=""copytext"" Visibility=""{Binding IsText, Converter={StaticResource BoolToVis}}""
                            Background=""#EFF6FF"" Foreground=""#1D4ED8"" BorderThickness=""0"" Padding=""8,3"" FontSize=""11.5"" Cursor=""Hand"" Margin=""2,0""/>
                    <Button Content=""打开"" Tag=""open"" Visibility=""{Binding CanOpenFile, Converter={StaticResource BoolToVis}}""
                            Background=""#ECFDF5"" Foreground=""#047857"" BorderThickness=""0"" Padding=""8,3"" FontSize=""11.5"" Cursor=""Hand"" Margin=""2,0""/>
                    <Button Content=""定位"" Tag=""reveal"" Visibility=""{Binding CanOpenFile, Converter={StaticResource BoolToVis}}""
                            Background=""#F3F4F6"" Foreground=""#374151"" BorderThickness=""0"" Padding=""8,3"" FontSize=""11.5"" Cursor=""Hand"" Margin=""2,0""/>
                </StackPanel>
                <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
                    <Border Background=""{Binding BadgeBackground}"" CornerRadius=""5"" Padding=""6,2"" Margin=""0,0,8,0"">
                        <TextBlock Text=""{Binding DirectionBadge}"" Foreground=""{Binding BadgeForeground}"" FontSize=""11"" FontWeight=""Bold""/>
                    </Border>
                    <TextBlock Text=""{Binding TitleText}"" FontWeight=""SemiBold"" FontSize=""13"" Foreground=""#111827""
                               TextTrimming=""CharacterEllipsis"" MaxWidth=""380"" VerticalAlignment=""Center""/>
                </StackPanel>
            </DockPanel>
            <ProgressBar Minimum=""0"" Maximum=""100"" Value=""{Binding ProgressPercent, Mode=OneWay}""
                         Height=""5"" Margin=""0,7,0,5"" Foreground=""#2563EB"" Background=""#E5E7EB"" BorderThickness=""0""/>
            <TextBlock Text=""{Binding ProgressDetailText}"" FontSize=""11.5"" Foreground=""#6B7280""/>
        </StackPanel>
    </DataTemplate>
</ResourceDictionary>";
            var dict = (ResourceDictionary)XamlReader.Parse(xaml);
            this.Resources.MergedDictionaries.Add(dict);
        }

        // ==================== UI HELPERS ====================

        private static Border CreateCard()
        {
            return new Border
            {
                Background = Brushes.White,
                BorderBrush = BrushFromHex("#E5E7EB"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14),
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.04, Color = Colors.Black }
            };
        }

        private static Button CreateButton(string text, string bgHex, string fgHex, string hoverHex, Thickness pad)
        {
            Brush normalBg = BrushFromHex(bgHex);
            Brush hoverBg = BrushFromHex(hoverHex);
            Brush fg = BrushFromHex(fgHex);

            var btn = new Button
            {
                Content = text,
                Padding = pad,
                Foreground = fg,
                Background = normalBg,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(0)
            };

            var factory = new FrameworkElementFactory(typeof(Border));
            factory.Name = "BtnBorder";
            factory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            factory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            factory.AppendChild(cp);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = factory };
            var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "BtnBorder"));
            template.Triggers.Add(hoverTrigger);

            btn.Template = template;
            return btn;
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private void SetStatus(string msg)
        {
            if (_statusFooterText != null)
                _statusFooterText.Text = msg;
        }

        private void UpdateEmptyStates()
        {
            if (_peerEmptyHint != null)
                _peerEmptyHint.Visibility = Peers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_sharedEmptyHint != null)
                _sharedEmptyHint.Visibility = SharedFiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_taskEmptyHint != null)
                _taskEmptyHint.Visibility = Tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private PeerDevice SelectedPeer
        {
            get { return _peerListBox != null ? _peerListBox.SelectedItem as PeerDevice : null; }
        }

        private void UpdateTargetBanner()
        {
            var p = SelectedPeer;
            if (p != null)
            {
                _targetBannerText.Text = string.Format("📤 当前发送目标：{0} ({1}:{2})", p.Name, p.Ip, p.Port);
            }
            else if (Peers.Count > 0)
            {
                _peerListBox.SelectedIndex = 0;
            }
            else
            {
                _targetBannerText.Text = "📤 将文件或文件夹拖入此处发送（等待连接局域网电脑，或用右上角「网页直传」）";
            }
        }

        private void RefreshLocalIps()
        {
            string prev = _ipCombo.SelectedItem as string;
            _ipCombo.Items.Clear();
            var eps = NetworkHelper.GetActiveLanEndpoints();
            if (eps.Count == 0)
            {
                _ipCombo.Items.Add(string.Format("http://127.0.0.1:{0} (未检测到局域网)", _engine.Port));
            }
            else
            {
                foreach (var ep in eps)
                {
                    _ipCombo.Items.Add(string.Format("http://{0}:{1} ({2})", ep.Ip, _engine.Port, ep.InterfaceName));
                }
            }
            if (prev != null && _ipCombo.Items.Contains(prev))
                _ipCombo.SelectedItem = prev;
            else
                _ipCombo.SelectedIndex = 0;
        }

        private string GetCurrentWebUrl()
        {
            string sel = _ipCombo.SelectedItem as string;
            if (string.IsNullOrEmpty(sel))
                return "http://127.0.0.1:" + _engine.Port;
            int sp = sel.IndexOf(' ');
            return sp > 0 ? sel.Substring(0, sp) : sel;
        }

        // ==================== EVENTS & ACTIONS ====================

        private void OnPeerDiscovered(string id, string name, string ip, int port)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var existing = Peers.FirstOrDefault(p => p.Id == id || (p.Ip == ip && p.Port == port));
                if (existing != null)
                {
                    existing.Id = id;
                    existing.Name = name;
                    existing.Ip = ip;
                    existing.Port = port;
                    existing.LastSeen = DateTime.Now;
                }
                else
                {
                    var peer = new PeerDevice
                    {
                        Id = id,
                        Name = name,
                        Ip = ip,
                        Port = port,
                        LastSeen = DateTime.Now,
                        IsManual = false
                    };
                    Peers.Add(peer);
                    if (_peerListBox.SelectedItem == null)
                        _peerListBox.SelectedItem = peer;
                    SetStatus(string.Format("已发现局域网电脑：{0} ({1}:{2})", name, ip, port));
                }
                UpdateEmptyStates();
                UpdateTargetBanner();
            }));
        }

        private void OnHousekeepingTick(object sender, EventArgs e)
        {
            DateTime cutoff = DateTime.Now.AddSeconds(-12);
            var stale = Peers.Where(p => !p.IsManual && p.LastSeen < cutoff).ToList();
            if (stale.Count > 0)
            {
                foreach (var s in stale) Peers.Remove(s);
                UpdateEmptyStates();
                UpdateTargetBanner();
            }
        }

        private async void ConnectManualIp()
        {
            string raw = (_manualIpBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(raw))
            {
                MessageBox.Show(this, "请输入另一台电脑的局域网 IP 地址（如 192.168.1.105）。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetStatus("正在连接 " + raw + " ...");
            try
            {
                PeerDevice peer = await _engine.ProbePeerAsync(raw, 5888);
                _config.LastManualIp = raw;
                _config.Save();

                var existing = Peers.FirstOrDefault(p => p.Id == peer.Id || (p.Ip == peer.Ip && p.Port == peer.Port));
                if (existing != null)
                {
                    existing.Name = peer.Name;
                    existing.Ip = peer.Ip;
                    existing.Port = peer.Port;
                    existing.LastSeen = DateTime.Now;
                    existing.IsManual = true;
                    _peerListBox.SelectedItem = existing;
                }
                else
                {
                    Peers.Add(peer);
                    _peerListBox.SelectedItem = peer;
                }
                UpdateEmptyStates();
                UpdateTargetBanner();
                SetStatus(string.Format("已成功连接电脑：{0} ({1}:{2})", peer.Name, peer.Ip, peer.Port));
            }
            catch (Exception ex)
            {
                SetStatus("连接失败：" + ex.Message);
                MessageBox.Show(this,
                    "无法连接到 " + raw + "：\n" + ex.Message + "\n\n请确认：\n1. 另一台电脑已运行 QuickDrop；\n2. 两台电脑连接在同一局域网；\n3. 若被防火墙拦截，在对方电脑点击右上角「🛡 放行防火墙」。",
                    "连接失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnEngineTaskCreated(TransferTaskItem item)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Tasks.Insert(0, item);
                UpdateEmptyStates();
                SetStatus((item.IsSend ? "正在发送：" : "正在接收：") + item.TitleText);
            }));
        }

        private void OnEngineTaskUpdated(TransferTaskItem item)
        {
            if (item.Status == "已完成" || item.Status == "失败" || item.Status == "已取消")
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    item.NotifyAll();
                    SetStatus(string.Format("{0} {1}：{2}", item.IsSend ? "发送" : "接收", item.Status, item.TitleText));
                }));
            }
        }

        private bool EnsureTargetPeerOrOfferWebShare(IEnumerable<string> droppedPaths)
        {
            if (SelectedPeer != null) return true;

            if (droppedPaths != null)
            {
                var filesOnly = droppedPaths.Where(File.Exists).ToList();
                if (filesOnly.Count > 0)
                {
                    var res = MessageBox.Show(
                        this,
                        "当前尚未连接到另一台运行桌面端的电脑。\n\n是否将这些文件添加到「网页共享列表」并打开网页二维码，让另一台电脑直接通过浏览器下载？",
                        "尚未选择目标电脑",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    if (res == MessageBoxResult.Yes)
                    {
                        AddFilesToWebShare(filesOnly);
                        ShowQrAndWebDialog();
                    }
                    return false;
                }
            }

            MessageBox.Show(
                this,
                "请先在左侧选择要发送到的在线电脑（或在左下角输入对方 IP 点击「连接」）。\n\n如果另一台电脑还没有打开本软件，您也可以点击右上角「📱 网页直传 / 二维码」，在对方浏览器输入地址直接下载本软件或收发文件！",
                "请先连接目标电脑",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        private void PickAndSendFiles()
        {
            if (!EnsureTargetPeerOrOfferWebShare(null)) return;
            var dlg = new OpenFileDialog
            {
                Title = "选择要发送的文件（可多选）",
                Multiselect = true
            };
            if (dlg.ShowDialog(this) == true && dlg.FileNames.Length > 0)
            {
                _engine.SendPathsAsync(SelectedPeer, dlg.FileNames);
            }
        }

        private void PickAndSendFolder()
        {
            if (!EnsureTargetPeerOrOfferWebShare(null)) return;
            string folder = FolderPicker.PickFolder(this, "选择要发送的整个文件夹");
            if (!string.IsNullOrEmpty(folder))
            {
                _engine.SendPathsAsync(SelectedPeer, new[] { folder });
            }
        }

        private void ShowSendTextDialog()
        {
            if (!EnsureTargetPeerOrOfferWebShare(null)) return;
            var peer = SelectedPeer;

            var win = new Window
            {
                Title = "发送文字 / 剪贴板至 " + peer.Name,
                Width = 480,
                Height = 320,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = BrushFromHex("#F9FAFB"),
                FontFamily = this.FontFamily,
                ResizeMode = ResizeMode.NoResize
            };

            var grid = new Grid { Margin = new Thickness(18) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            grid.Children.Add(new TextBlock
            {
                Text = "输入或粘贴要发送到对方电脑的文字、网址或代码：",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            });

            var tb = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontSize = 13,
                Padding = new Thickness(10),
                BorderBrush = BrushFromHex("#D1D5DB")
            };
            try { if (Clipboard.ContainsText()) tb.Text = Clipboard.GetText(); } catch { }
            tb.SelectAll();
            Grid.SetRow(tb, 1);
            grid.Children.Add(tb);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var btnCancel = CreateButton("取消", "#E5E7EB", "#374151", "#D1D5DB", new Thickness(16, 7, 16, 7));
            btnCancel.Margin = new Thickness(0, 0, 8, 0);
            btnCancel.Click += (s, e) => win.Close();

            var btnSend = CreateButton("立即发送", "#2563EB", "#FFFFFF", "#1D4ED8", new Thickness(18, 7, 18, 7));
            btnSend.Click += (s, e) =>
            {
                string txt = tb.Text;
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    _engine.SendTextAsync(peer, txt);
                    win.Close();
                }
            };
            btns.Children.Add(btnCancel);
            btns.Children.Add(btnSend);
            Grid.SetRow(btns, 2);
            grid.Children.Add(btns);

            win.Content = grid;
            win.Loaded += (s, e) => tb.Focus();
            win.ShowDialog();
        }

        private void ShowQrAndWebDialog()
        {
            string url = GetCurrentWebUrl();
            var win = new Window
            {
                Title = "网页端免装直传 & 下载桌面客户端",
                Width = 460,
                Height = 470,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = Brushes.White,
                FontFamily = this.FontFamily,
                ResizeMode = ResizeMode.NoResize
            };

            var stack = new StackPanel { Margin = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = "另一台电脑或手机打开下方地址即可互传",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#111827"),
                TextAlignment = TextAlignment.Center
            });

            var qrBorder = new Border
            {
                Width = 200,
                Height = 200,
                Margin = new Thickness(0, 16, 0, 14),
                Padding = new Thickness(8),
                BorderBrush = BrushFromHex("#E5E7EB"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Child = new Image
                {
                    Source = QrCodeGenerator.CreateQrDrawing(url),
                    Stretch = Stretch.Uniform
                }
            };
            RenderOptions.SetBitmapScalingMode(qrBorder, BitmapScalingMode.NearestNeighbor);
            stack.Children.Add(qrBorder);

            var urlBox = new TextBox
            {
                Text = url,
                IsReadOnly = true,
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFromHex("#1D4ED8"),
                Background = BrushFromHex("#EFF6FF"),
                BorderBrush = BrushFromHex("#93C5FD"),
                Padding = new Thickness(12, 8, 12, 8),
                TextAlignment = TextAlignment.Center
            };
            stack.Children.Add(urlBox);

            stack.Children.Add(new TextBlock
            {
                Text = "💡 技巧：另一台 Windows 电脑用浏览器打开该网址后，点击页面右上角「⬇ 下载 Windows 桌面端 (.exe)」即可把本软件直接传过去，免 U 盘！",
                FontSize = 12,
                Foreground = BrushFromHex("#4B5563"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 16)
            });

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var btnCopy = CreateButton("复制网址", "#2563EB", "#FFFFFF", "#1D4ED8", new Thickness(16, 8, 16, 8));
            btnCopy.Margin = new Thickness(0, 0, 10, 0);
            btnCopy.Click += (s, e) =>
            {
                try { Clipboard.SetText(url); btnCopy.Content = "✓ 已复制"; } catch { }
            };
            var btnOpenLocal = CreateButton("🌐 在本机浏览器预览", "#EFF6FF", "#1D4ED8", "#DBEAFE", new Thickness(16, 8, 16, 8));
            btnOpenLocal.Click += (s, e) =>
            {
                try { Process.Start(url); } catch { }
            };
            row.Children.Add(btnCopy);
            row.Children.Add(btnOpenLocal);
            stack.Children.Add(row);

            win.Content = stack;
            win.ShowDialog();
        }

        private void AddFirewallRule()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                string cmd = string.Format(
                    "/c netsh advfirewall firewall delete rule name=\"QuickDrop\" >nul 2>&1 & " +
                    "netsh advfirewall firewall add rule name=\"QuickDrop\" dir=in action=allow program=\"{0}\" enable=yes & " +
                    "netsh advfirewall firewall add rule name=\"QuickDrop\" dir=in action=allow protocol=TCP localport={1} & " +
                    "netsh advfirewall firewall add rule name=\"QuickDrop\" dir=in action=allow protocol=UDP localport={2}",
                    exe, _engine.Port, LanDiscovery.DiscoveryPort);

                var psi = new ProcessStartInfo("cmd.exe", cmd)
                {
                    Verb = "runas",
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    UseShellExecute = true
                };
                var p = Process.Start(psi);
                if (p != null) p.WaitForExit(5000);
                _discovery.BroadcastNow();
                SetStatus("✓ 已添加 Windows 防火墙局域网放行规则！");
                MessageBox.Show(this, "已成功放行 QuickDrop 局域网发现与传输端口！", "防火墙已放行", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch
            {
                SetStatus("已取消防火墙授权操作。");
            }
        }

        // ==================== DRAG & DROP / LIST BUTTONS ====================

        private void OnWindowPreviewDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                _dropZoneBorder.Background = BrushFromHex("#DBEAFE");
                _dropZoneBorder.BorderBrush = BrushFromHex("#2563EB");
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
        }

        private void OnWindowPreviewDragLeave(object sender, DragEventArgs e)
        {
            _dropZoneBorder.Background = BrushFromHex("#EFF6FF");
            _dropZoneBorder.BorderBrush = BrushFromHex("#93C5FD");
        }

        private void OnWindowDrop(object sender, DragEventArgs e)
        {
            _dropZoneBorder.Background = BrushFromHex("#EFF6FF");
            _dropZoneBorder.BorderBrush = BrushFromHex("#93C5FD");

            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null || paths.Length == 0) return;

            if (EnsureTargetPeerOrOfferWebShare(paths))
            {
                _engine.SendPathsAsync(SelectedPeer, paths);
            }
        }

        private void OnSharedCardDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            e.Handled = true;
            _dropZoneBorder.Background = BrushFromHex("#EFF6FF");
            _dropZoneBorder.BorderBrush = BrushFromHex("#93C5FD");

            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null) AddFilesToWebShare(paths);
        }

        private void PickFilesForWebShare()
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择添加到网页共享列表的文件（可多选）",
                Multiselect = true
            };
            if (dlg.ShowDialog(this) == true && dlg.FileNames.Length > 0)
            {
                AddFilesToWebShare(dlg.FileNames);
            }
        }

        private void AddFilesToWebShare(IEnumerable<string> paths)
        {
            int added = 0;
            foreach (string p in paths)
            {
                if (!File.Exists(p)) continue;
                if (SharedFiles.Any(x => string.Equals(x.FilePath, p, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var fi = new FileInfo(p);
                SharedFiles.Add(new SharedFileEntry
                {
                    Id = Guid.NewGuid().ToString("N").Substring(0, 10),
                    FilePath = p,
                    FileName = fi.Name,
                    SizeBytes = fi.Length
                });
                added++;
            }
            UpdateEmptyStates();
            if (added > 0)
                SetStatus(string.Format("已添加 {0} 个文件到网页共享列表，对方浏览器打开 {1} 即可下载。", added, GetCurrentWebUrl()));
        }

        private void OnSharedItemButtonClick(object sender, RoutedEventArgs e)
        {
            var btn = e.OriginalSource as Button;
            if (btn == null || btn.Tag == null) return;
            string id = btn.Tag.ToString();
            var item = SharedFiles.FirstOrDefault(x => x.Id == id);
            if (item != null)
            {
                SharedFiles.Remove(item);
                UpdateEmptyStates();
            }
        }

        private void OnTaskItemButtonClick(object sender, RoutedEventArgs e)
        {
            var btn = e.OriginalSource as Button;
            if (btn == null || btn.Tag == null) return;
            var task = btn.DataContext as TransferTaskItem;
            if (task == null) return;

            string action = btn.Tag.ToString();
            if (action == "cancel")
            {
                if (task.CancelAction != null) task.CancelAction();
            }
            else if (action == "copytext")
            {
                try
                {
                    Clipboard.SetText(task.TextContent ?? "");
                    SetStatus("✓ 已复制文字内容到剪贴板");
                }
                catch { }
            }
            else if (action == "open")
            {
                if (!string.IsNullOrEmpty(task.SavedPath) && File.Exists(task.SavedPath))
                {
                    try { Process.Start(new ProcessStartInfo(task.SavedPath) { UseShellExecute = true }); }
                    catch (Exception ex) { MessageBox.Show(this, "无法直接打开文件：" + ex.Message); }
                }
            }
            else if (action == "reveal")
            {
                if (!string.IsNullOrEmpty(task.SavedPath) && File.Exists(task.SavedPath))
                {
                    try { Process.Start("explorer.exe", "/select,\"" + task.SavedPath + "\""); }
                    catch { }
                }
            }
        }
    }
}
