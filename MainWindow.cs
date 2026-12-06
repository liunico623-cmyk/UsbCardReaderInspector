using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace UsbCardReaderInspector
{
    public class MainWindow : Window
    {
        private readonly UsbEnumerator _enumerator = new UsbEnumerator();

        private TreeView _usbTreeView;
        private StackPanel _detailStack;
        private ScrollViewer _detailScroller;
        private CheckBox _chkShowEmptyPorts;
        private CheckBox _chkOnlyStorage;
        private Button _btnRefresh;
        private Button _btnCopyAll;
        private TextBlock _txtTreeStats;
        private TextBlock _txtStatusEvent;
        private TextBlock _txtPrivilegeInfo;

        private UsbTreeNode _currentRoot;
        private UsbTreeNode _selectedNode;
        private HashSet<string> _knownConnectedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _highlightedNewKey = string.Empty;

        private IntPtr _usbNotifyHandle = IntPtr.Zero;
        private IntPtr _diskNotifyHandle = IntPtr.Zero;
        private HwndSource _hwndSource;
        private DispatcherTimer _debounceTimer;
        private DispatcherTimer _copyToastTimer;

        // Clean modern palette
        private static readonly SolidColorBrush BgCanvas = MakeBrush(244, 246, 250);
        private static readonly SolidColorBrush BgCard = MakeBrush(255, 255, 255);
        private static readonly SolidColorBrush BorderSoft = MakeBrush(226, 232, 240);
        private static readonly SolidColorBrush TextPrimary = MakeBrush(15, 23, 42);
        private static readonly SolidColorBrush TextSecondary = MakeBrush(71, 85, 105);
        private static readonly SolidColorBrush TextMuted = MakeBrush(148, 163, 184);
        private static readonly SolidColorBrush AccentBlue = MakeBrush(37, 99, 235);
        private static readonly SolidColorBrush AccentBlueSoft = MakeBrush(239, 246, 255);
        private static readonly SolidColorBrush AccentGreen = MakeBrush(22, 163, 74);
        private static readonly SolidColorBrush AccentGreenBg = MakeBrush(220, 252, 231);
        private static readonly SolidColorBrush AccentGreenDark = MakeBrush(20, 83, 45);
        private static readonly SolidColorBrush AccentAmber = MakeBrush(217, 119, 6);
        private static readonly SolidColorBrush AccentAmberBg = MakeBrush(254, 243, 199);
        private static readonly SolidColorBrush AccentIndigo = MakeBrush(79, 70, 229);
        private static readonly SolidColorBrush AccentIndigoBg = MakeBrush(238, 242, 255);
        private static readonly SolidColorBrush AccentRed = MakeBrush(220, 38, 38);
        private static readonly SolidColorBrush AccentRedBg = MakeBrush(254, 226, 226);

        public MainWindow()
        {
            Title = "USB 读卡器主控识别与拓扑分析工具 (USBCardReaderInspector)";
            Width = 1220;
            Height = 780;
            MinWidth = 920;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BgCanvas;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI, SimSun");
            FontSize = 13;

            BuildLayout();

            _debounceTimer = new DispatcherTimer();
            _debounceTimer.Interval = TimeSpan.FromMilliseconds(500);
            _debounceTimer.Tick += OnDeviceChangeDebounceTick;

            _copyToastTimer = new DispatcherTimer();
            _copyToastTimer.Interval = TimeSpan.FromSeconds(2);
            _copyToastTimer.Tick += delegate
            {
                _copyToastTimer.Stop();
                _btnCopyAll.Content = "一键复制全部信息";
                _btnCopyAll.Background = AccentBlue;
            };

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.F5)
                {
                    RefreshTopology(false);
                }
            };

            SourceInitialized += OnWindowSourceInitialized;
            Loaded += delegate { RefreshTopology(false); };
            Closed += OnWindowClosed;
        }

        private void BuildLayout()
        {
            Grid rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Top Header
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Main Split
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Status Bar

            // 1. Top Toolbar
            Border topBar = new Border();
            topBar.Background = BgCard;
            topBar.BorderBrush = BorderSoft;
            topBar.BorderThickness = new Thickness(0, 0, 0, 1);
            topBar.Padding = new Thickness(16, 12, 16, 12);

            DockPanel topDock = new DockPanel();
            topDock.LastChildFill = false;

            // Left title block
            StackPanel titleStack = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
            TextBlock lblTitle = new TextBlock
            {
                Text = "USB 读卡器主控分析工具",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = TextPrimary
            };
            TextBlock lblSub = new TextBlock
            {
                Text = "实时 USB 拓扑 · 底层描述符 · SCSI INQUIRY 空槽主控识别",
                FontSize = 12,
                Foreground = TextSecondary,
                Margin = new Thickness(0, 2, 0, 0)
            };
            titleStack.Children.Add(lblTitle);
            titleStack.Children.Add(lblSub);
            DockPanel.SetDock(titleStack, Dock.Left);
            topDock.Children.Add(titleStack);

            // Right action controls
            StackPanel rightActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _chkOnlyStorage = new CheckBox
            {
                Content = "仅显示读卡器/存储",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0),
                Foreground = TextPrimary
            };
            _chkOnlyStorage.Checked += delegate { RebuildTreeVisuals(false); };
            _chkOnlyStorage.Unchecked += delegate { RebuildTreeVisuals(false); };
            rightActions.Children.Add(_chkOnlyStorage);

            _chkShowEmptyPorts = new CheckBox
            {
                Content = "显示空端口",
                IsChecked = true,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0),
                Foreground = TextPrimary
            };
            _chkShowEmptyPorts.Checked += delegate { RebuildTreeVisuals(false); };
            _chkShowEmptyPorts.Unchecked += delegate { RebuildTreeVisuals(false); };
            rightActions.Children.Add(_chkShowEmptyPorts);

            _btnRefresh = CreateStyledButton("刷新 (F5)", BgCanvas, TextPrimary, BorderSoft);
            _btnRefresh.Margin = new Thickness(0, 0, 8, 0);
            _btnRefresh.Click += delegate { RefreshTopology(false); };
            rightActions.Children.Add(_btnRefresh);

            if (!IsRunningAsAdministrator())
            {
                Button btnAdmin = CreateStyledButton("以管理员重启", AccentAmberBg, AccentAmber, MakeBrush(252, 211, 77));
                btnAdmin.Margin = new Thickness(0, 0, 8, 0);
                btnAdmin.ToolTip = "以管理员权限重新启动，解锁 SAT S.M.A.R.T. 健康度、温度与 Raw SCSI INQUIRY 深度透传";
                btnAdmin.Click += OnRestartAsAdminClicked;
                rightActions.Children.Add(btnAdmin);
            }

            _btnCopyAll = CreateStyledButton("一键复制全部信息", AccentBlue, Brushes.White, AccentBlue);
            _btnCopyAll.FontWeight = FontWeights.SemiBold;
            _btnCopyAll.Click += OnCopyAllClicked;
            rightActions.Children.Add(_btnCopyAll);

            DockPanel.SetDock(rightActions, Dock.Right);
            topDock.Children.Add(rightActions);

            topBar.Child = topDock;
            Grid.SetRow(topBar, 0);
            rootGrid.Children.Add(topBar);

            // 2. Main Split Content
            Grid mainGrid = new Grid { Margin = new Thickness(12) };
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(410), MinWidth = 280 });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 420 });

            // Left Card: USB Topology Tree
            Border leftCard = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSoft,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10)
            };

            Grid leftCardGrid = new Grid();
            leftCardGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            leftCardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Border treeHeader = new Border
            {
                Background = MakeBrush(248, 250, 252),
                BorderBrush = BorderSoft,
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(10, 10, 0, 0),
                Padding = new Thickness(12, 9, 12, 9)
            };

            DockPanel treeHeaderDock = new DockPanel();
            TextBlock treeTitle = new TextBlock
            {
                Text = "USB 拓扑树状图",
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(treeTitle, Dock.Left);
            treeHeaderDock.Children.Add(treeTitle);

            _txtTreeStats = new TextBlock
            {
                Text = "正在扫描...",
                FontSize = 11.5,
                Foreground = TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(_txtTreeStats, Dock.Right);
            treeHeaderDock.Children.Add(_txtTreeStats);

            treeHeader.Child = treeHeaderDock;
            Grid.SetRow(treeHeader, 0);
            leftCardGrid.Children.Add(treeHeader);

            _usbTreeView = new TreeView
            {
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(6, 8, 6, 8)
            };
            _usbTreeView.SelectedItemChanged += OnTreeSelectionChanged;
            Grid.SetRow(_usbTreeView, 1);
            leftCardGrid.Children.Add(_usbTreeView);

            leftCard.Child = leftCardGrid;
            Grid.SetColumn(leftCard, 0);
            mainGrid.Children.Add(leftCard);

            // GridSplitter
            GridSplitter splitter = new GridSplitter
            {
                Width = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext
            };
            Grid.SetColumn(splitter, 1);
            mainGrid.Children.Add(splitter);

            // Right Panel: Scrollable Details Cards
            _detailScroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _detailStack = new StackPanel { Orientation = Orientation.Vertical };
            _detailScroller.Content = _detailStack;

            Grid.SetColumn(_detailScroller, 2);
            mainGrid.Children.Add(_detailScroller);

            Grid.SetRow(mainGrid, 1);
            rootGrid.Children.Add(mainGrid);

            // 3. Bottom Status Bar
            Border statusBar = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSoft,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(14, 7, 14, 7)
            };

            DockPanel statusDock = new DockPanel();
            _txtStatusEvent = new TextBlock
            {
                Text = "热插拔监听就绪 (WM_DEVICECHANGE) — 插入 USB 读卡器将自动展开并绿色高亮",
                FontSize = 12,
                Foreground = TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_txtStatusEvent, Dock.Left);
            statusDock.Children.Add(_txtStatusEvent);

            bool isAdmin = IsRunningAsAdministrator();
            _txtPrivilegeInfo = new TextBlock
            {
                Text = (isAdmin ? "管理员模式" : "普通用户模式 (免提权)") + "  |  编码: UTF-8",
                FontSize = 11.5,
                Foreground = isAdmin ? AccentBlue : AccentGreen,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            DockPanel.SetDock(_txtPrivilegeInfo, Dock.Right);
            statusDock.Children.Add(_txtPrivilegeInfo);

            statusBar.Child = statusDock;
            Grid.SetRow(statusBar, 2);
            rootGrid.Children.Add(statusBar);

            Content = rootGrid;
        }

        private void OnWindowSourceInitialized(object sender, EventArgs e)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                _hwndSource = HwndSource.FromHwnd(hwnd);
                if (_hwndSource != null)
                {
                    _hwndSource.AddHook(WndProcHook);
                }

                _usbNotifyHandle = RegisterDeviceInterfaceNotification(hwnd, NativeMethods.GUID_DEVINTERFACE_USB_DEVICE);
                _diskNotifyHandle = RegisterDeviceInterfaceNotification(hwnd, NativeMethods.GUID_DEVINTERFACE_DISK);
            }
            catch (Exception ex)
            {
                _txtStatusEvent.Text = "热插拔监听注册提示: " + ex.Message;
            }
        }

        private void OnWindowClosed(object sender, EventArgs e)
        {
            if (_usbNotifyHandle != IntPtr.Zero)
            {
                NativeMethods.UnregisterDeviceNotification(_usbNotifyHandle);
                _usbNotifyHandle = IntPtr.Zero;
            }
            if (_diskNotifyHandle != IntPtr.Zero)
            {
                NativeMethods.UnregisterDeviceNotification(_diskNotifyHandle);
                _diskNotifyHandle = IntPtr.Zero;
            }
        }

        private IntPtr RegisterDeviceInterfaceNotification(IntPtr hwnd, Guid interfaceGuid)
        {
            NativeMethods.DEV_BROADCAST_DEVICEINTERFACE dbi = new NativeMethods.DEV_BROADCAST_DEVICEINTERFACE();
            dbi.dbcc_size = Marshal.SizeOf(typeof(NativeMethods.DEV_BROADCAST_DEVICEINTERFACE));
            dbi.dbcc_devicetype = NativeMethods.DBT_DEVTYP_DEVICEINTERFACE;
            dbi.dbcc_reserved = 0;
            dbi.dbcc_classguid = interfaceGuid;

            IntPtr buffer = Marshal.AllocHGlobal(dbi.dbcc_size);
            try
            {
                Marshal.StructureToPtr(dbi, buffer, true);
                return NativeMethods.RegisterDeviceNotification(hwnd, buffer, NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_DEVICECHANGE)
            {
                int evt = wParam.ToInt32();
                if (evt == NativeMethods.DBT_DEVICEARRIVAL ||
                    evt == NativeMethods.DBT_DEVICEREMOVECOMPLETE ||
                    evt == NativeMethods.DBT_DEVNODES_CHANGED)
                {
                    // Debounce so Windows finishes mounting USBSTOR LUNs before we query SCSI INQUIRY
                    _debounceTimer.Stop();
                    _debounceTimer.Start();
                }
            }
            return IntPtr.Zero;
        }

        private void OnDeviceChangeDebounceTick(object sender, EventArgs e)
        {
            _debounceTimer.Stop();
            RefreshTopology(true);
        }

        private void RefreshTopology(bool isHotPlugEvent)
        {
            try
            {
                string previousSelectedKey = _selectedNode != null ? _selectedNode.UniqueKey : string.Empty;
                UsbTreeNode newRoot = _enumerator.EnumerateAll();

                // Collect all currently connected device keys
                List<UsbTreeNode> connectedDevices = new List<UsbTreeNode>();
                CollectConnectedNodes(newRoot, connectedDevices);

                HashSet<string> newKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                UsbTreeNode newlyArrivedNode = null;

                foreach (UsbTreeNode dev in connectedDevices)
                {
                    newKeys.Add(dev.UniqueKey);
                    if (isHotPlugEvent && _knownConnectedKeys.Count > 0 && !_knownConnectedKeys.Contains(dev.UniqueKey))
                    {
                        dev.IsNewlyArrived = true;
                        // Prefer selecting a card reader / non-hub device if both a hub and a reader arrived together
                        if (newlyArrivedNode == null ||
                            (dev.IsMassStorageOrReader && !newlyArrivedNode.IsMassStorageOrReader) ||
                            (dev.Kind == UsbNodeKind.Device && newlyArrivedNode.Kind == UsbNodeKind.ExternalHub))
                        {
                            newlyArrivedNode = dev;
                        }
                    }
                }

                if (isHotPlugEvent)
                {
                    if (newlyArrivedNode != null)
                    {
                        _highlightedNewKey = newlyArrivedNode.UniqueKey;
                        _txtStatusEvent.Text = string.Format("[{0}] 检测到新设备插入: {1}  ({2})",
                            DateTime.Now.ToString("HH:mm:ss"),
                            newlyArrivedNode.DisplayName,
                            newlyArrivedNode.ChipGuess != null ? newlyArrivedNode.ChipGuess.BrandName : "");
                    }
                    else if (newKeys.Count < _knownConnectedKeys.Count)
                    {
                        _highlightedNewKey = string.Empty;
                        _txtStatusEvent.Text = string.Format("[{0}] 检测到 USB 设备移除，拓扑已更新",
                            DateTime.Now.ToString("HH:mm:ss"));
                    }
                }
                else
                {
                    // Manual refresh clears old highlight if node is no longer present
                    if (!string.IsNullOrEmpty(_highlightedNewKey) && !newKeys.Contains(_highlightedNewKey))
                    {
                        _highlightedNewKey = string.Empty;
                    }
                    else if (!string.IsNullOrEmpty(_highlightedNewKey))
                    {
                        foreach (UsbTreeNode dev in connectedDevices)
                        {
                            if (string.Equals(dev.UniqueKey, _highlightedNewKey, StringComparison.OrdinalIgnoreCase))
                            {
                                dev.IsNewlyArrived = true;
                            }
                        }
                    }
                }

                _knownConnectedKeys = newKeys;
                _currentRoot = newRoot;

                // Stats
                int storageCount = 0;
                foreach (UsbTreeNode dev in connectedDevices)
                {
                    if (dev.IsMassStorageOrReader) storageCount++;
                }
                _txtTreeStats.Text = string.Format("已连接 {0} 台 · 读卡器/存储 {1} 台", connectedDevices.Count, storageCount);

                string targetSelectKey = newlyArrivedNode != null ? newlyArrivedNode.UniqueKey : previousSelectedKey;

                // If initial load and nothing selected yet, auto-select the first card reader/storage if any, else first device
                if (string.IsNullOrEmpty(targetSelectKey) && connectedDevices.Count > 0)
                {
                    UsbTreeNode preferred = null;
                    foreach (UsbTreeNode dev in connectedDevices)
                    {
                        if (dev.IsMassStorageOrReader)
                        {
                            preferred = dev;
                            break;
                        }
                    }
                    targetSelectKey = (preferred ?? connectedDevices[0]).UniqueKey;
                }

                RebuildTreeVisuals(newlyArrivedNode != null, targetSelectKey);
            }
            catch (Exception ex)
            {
                _txtStatusEvent.Text = "枚举 USB 拓扑时发生异常: " + ex.Message;
            }
        }

        private void RebuildTreeVisuals(bool autoExpandNew, string preferredSelectKey = null)
        {
            _usbTreeView.Items.Clear();
            if (_currentRoot == null) return;

            bool showEmpty = _chkShowEmptyPorts.IsChecked == true;
            bool onlyStorage = _chkOnlyStorage.IsChecked == true;

            TreeViewItem itemToSelect = null;
            TreeViewItem rootItem = BuildTreeViewItem(_currentRoot, showEmpty, onlyStorage, preferredSelectKey, ref itemToSelect);
            if (rootItem != null)
            {
                rootItem.IsExpanded = true;
                _usbTreeView.Items.Add(rootItem);
            }

            if (itemToSelect != null)
            {
                ExpandAncestors(itemToSelect);
                itemToSelect.IsSelected = true;
                itemToSelect.BringIntoView();
                UsbTreeNode data = itemToSelect.Tag as UsbTreeNode;
                if (data != null)
                {
                    _selectedNode = data;
                    RenderDetails(data);
                }
            }
            else if (_currentRoot != null)
            {
                _selectedNode = _currentRoot;
                RenderDetails(_currentRoot);
            }
        }

        private TreeViewItem BuildTreeViewItem(
            UsbTreeNode node,
            bool showEmpty,
            bool onlyStorage,
            string preferredSelectKey,
            ref TreeViewItem itemToSelect)
        {
            if (node.Kind == UsbNodeKind.EmptyPort && (!showEmpty || onlyStorage))
            {
                return null;
            }

            if (onlyStorage && node.Kind == UsbNodeKind.Device && !node.IsMassStorageOrReader && !node.IsNewlyArrived)
            {
                return null;
            }

            List<TreeViewItem> childItems = new List<TreeViewItem>();
            foreach (UsbTreeNode child in node.Children)
            {
                TreeViewItem childTvi = BuildTreeViewItem(child, showEmpty, onlyStorage, preferredSelectKey, ref itemToSelect);
                if (childTvi != null)
                {
                    childItems.Add(childTvi);
                }
            }

            // When filtering storage-only, prune empty hubs/controllers that have no matching descendants
            if (onlyStorage && (node.Kind == UsbNodeKind.HostController || node.Kind == UsbNodeKind.RootHub || node.Kind == UsbNodeKind.ExternalHub))
            {
                if (childItems.Count == 0 && !node.IsMassStorageOrReader)
                {
                    return null;
                }
            }

            TreeViewItem tvi = new TreeViewItem();
            tvi.Tag = node;
            tvi.Header = CreateTreeNodeHeader(node);
            tvi.Padding = new Thickness(2, 3, 4, 3);

            // Auto-expand controllers, root hubs, external hubs with connected devices
            if (node.Kind == UsbNodeKind.Computer || node.Kind == UsbNodeKind.HostController || node.Kind == UsbNodeKind.RootHub)
            {
                tvi.IsExpanded = true;
            }
            else if (node.Kind == UsbNodeKind.ExternalHub && childItems.Count > 0)
            {
                tvi.IsExpanded = true;
            }

            foreach (TreeViewItem c in childItems)
            {
                tvi.Items.Add(c);
            }

            if (!string.IsNullOrEmpty(preferredSelectKey) &&
                string.Equals(node.UniqueKey, preferredSelectKey, StringComparison.OrdinalIgnoreCase))
            {
                itemToSelect = tvi;
            }

            return tvi;
        }

        private UIElement CreateTreeNodeHeader(UsbTreeNode node)
        {
            bool isNew = node.IsNewlyArrived || (!string.IsNullOrEmpty(_highlightedNewKey) &&
                string.Equals(node.UniqueKey, _highlightedNewKey, StringComparison.OrdinalIgnoreCase));

            Border container = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 2, 7, 2),
                Background = isNew ? AccentGreenBg : Brushes.Transparent,
                BorderBrush = isNew ? AccentGreen : Brushes.Transparent,
                BorderThickness = isNew ? new Thickness(1.2) : new Thickness(0)
            };

            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Tag badge
            string tagText;
            Brush tagBg;
            Brush tagFg;

            if (isNew)
            {
                tagText = "新插入";
                tagBg = AccentGreen;
                tagFg = Brushes.White;
            }
            else if (node.Kind == UsbNodeKind.Computer)
            {
                tagText = "PC";
                tagBg = TextPrimary;
                tagFg = Brushes.White;
            }
            else if (node.Kind == UsbNodeKind.HostController)
            {
                tagText = "HC";
                tagBg = AccentBlueSoft;
                tagFg = AccentBlue;
            }
            else if (node.Kind == UsbNodeKind.RootHub || node.Kind == UsbNodeKind.ExternalHub)
            {
                tagText = "HUB";
                tagBg = AccentIndigoBg;
                tagFg = AccentIndigo;
            }
            else if (node.IsMassStorageOrReader)
            {
                tagText = "读卡器/存储";
                tagBg = AccentAmberBg;
                tagFg = AccentAmber;
            }
            else if (node.Kind == UsbNodeKind.EmptyPort)
            {
                tagText = "空";
                tagBg = MakeBrush(241, 245, 249);
                tagFg = TextMuted;
            }
            else
            {
                tagText = "USB";
                tagBg = MakeBrush(241, 245, 249);
                tagFg = TextSecondary;
            }

            Border badge = new Border
            {
                Background = tagBg,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.Child = new TextBlock
            {
                Text = tagText,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = tagFg
            };
            sp.Children.Add(badge);

            TextBlock txtName = new TextBlock
            {
                Text = node.DisplayName,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = isNew ? AccentGreenDark : (node.Kind == UsbNodeKind.EmptyPort ? TextMuted : TextPrimary),
                FontWeight = (isNew || node.IsMassStorageOrReader || node.Kind == UsbNodeKind.HostController)
                    ? FontWeights.SemiBold
                    : FontWeights.Normal
            };
            sp.Children.Add(txtName);

            if (!string.IsNullOrEmpty(node.SubLabel) && node.Kind == UsbNodeKind.Device)
            {
                TextBlock txtSub = new TextBlock
                {
                    Text = "  ·  " + node.SubLabel,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = isNew ? AccentGreen : AccentBlue
                };
                sp.Children.Add(txtSub);
            }

            container.Child = sp;
            return container;
        }

        private void ExpandAncestors(TreeViewItem item)
        {
            DependencyObject current = ItemsControl.ItemsControlFromItemContainer(item);
            while (current != null && current is TreeViewItem)
            {
                TreeViewItem parentTvi = (TreeViewItem)current;
                parentTvi.IsExpanded = true;
                current = ItemsControl.ItemsControlFromItemContainer(parentTvi);
            }
        }

        private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            TreeViewItem tvi = e.NewValue as TreeViewItem;
            if (tvi == null) return;
            UsbTreeNode node = tvi.Tag as UsbTreeNode;
            if (node == null) return;

            _selectedNode = node;
            RenderDetails(node);
            _detailScroller.ScrollToTop();
        }

        private void RenderDetails(UsbTreeNode node)
        {
            _detailStack.Children.Clear();
            if (node == null) return;

            // ============================================================
            // CARD 1: Top Controller Chip Recognition Banner
            // ============================================================
            ChipGuessResult guess = node.ChipGuess ?? new ChipGuessResult();
            bool highlightCard = guess.IsCardReaderLikely || guess.IsKnownControllerVendor;
            bool isNew = node.IsNewlyArrived || (!string.IsNullOrEmpty(_highlightedNewKey) &&
                string.Equals(node.UniqueKey, _highlightedNewKey, StringComparison.OrdinalIgnoreCase));

            Border heroCard = new Border
            {
                Background = isNew ? AccentGreenBg : (highlightCard ? AccentBlueSoft : BgCard),
                BorderBrush = isNew ? AccentGreen : (highlightCard ? MakeBrush(147, 197, 253) : BorderSoft),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(18, 15, 18, 15),
                Margin = new Thickness(0, 0, 0, 12)
            };

            StackPanel heroStack = new StackPanel();

            // Pills row
            WrapPanel pillRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            if (isNew)
            {
                pillRow.Children.Add(CreatePill("新插入设备", AccentGreen, Brushes.White));
            }
            pillRow.Children.Add(CreatePill(guess.CategoryBadge, highlightCard ? AccentBlue : TextSecondary, Brushes.White));

            if (node.Descriptor != null && node.Descriptor.HasDescriptor)
            {
                pillRow.Children.Add(CreatePill("VID: " + node.Descriptor.VidHex, BgCard, TextPrimary, BorderSoft));
                pillRow.Children.Add(CreatePill("PID: " + node.Descriptor.PidHex, BgCard, TextPrimary, BorderSoft));
                if (!string.IsNullOrEmpty(node.Descriptor.ConnectionSpeedText))
                {
                    pillRow.Children.Add(CreatePill(node.Descriptor.ConnectionSpeedText, BgCard, AccentIndigo, BorderSoft));
                }
            }
            heroStack.Children.Add(pillRow);

            TextBlock lblChipCaption = new TextBlock
            {
                Text = "主控芯片品牌推测",
                FontSize = 11.5,
                Foreground = isNew ? AccentGreenDark : TextSecondary
            };
            heroStack.Children.Add(lblChipCaption);

            TextBox txtBrand = CreateSelectableText(guess.BrandName, 22, FontWeights.Bold, isNew ? AccentGreenDark : TextPrimary);
            txtBrand.Margin = new Thickness(0, 2, 0, 4);
            heroStack.Children.Add(txtBrand);

            TextBox txtModel = CreateSelectableText("推测型号 / 标识: " + guess.SuspectedModel, 14, FontWeights.SemiBold, isNew ? AccentGreen : AccentBlue);
            txtModel.Margin = new Thickness(0, 0, 0, 6);
            heroStack.Children.Add(txtModel);

            if (!string.IsNullOrEmpty(guess.Evidence))
            {
                TextBlock txtEvidence = new TextBlock
                {
                    Text = "识别依据: " + guess.Evidence,
                    FontSize = 12,
                    Foreground = TextSecondary,
                    TextWrapping = TextWrapping.Wrap
                };
                heroStack.Children.Add(txtEvidence);
            }

            if (!string.IsNullOrEmpty(node.AccessWarning))
            {
                TextBlock txtWarn = new TextBlock
                {
                    Text = "提示: " + node.AccessWarning,
                    FontSize = 12,
                    Foreground = AccentAmber,
                    Margin = new Thickness(0, 6, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                };
                heroStack.Children.Add(txtWarn);
            }

            heroCard.Child = heroStack;
            _detailStack.Children.Add(heroCard);

            // ============================================================
            // CARD 2: SCSI INQUIRY & Storage / Card Reader Slots
            // ============================================================
            if (node.Kind == UsbNodeKind.Device || node.Kind == UsbNodeKind.ExternalHub)
            {
                StackPanel scsiBody = new StackPanel();
                if (node.ScsiDevices != null && node.ScsiDevices.Count > 0)
                {
                    for (int i = 0; i < node.ScsiDevices.Count; i++)
                    {
                        ScsiInquiryInfo scsi = node.ScsiDevices[i];
                        Border slotBox = new Border
                        {
                            Background = MakeBrush(248, 250, 252),
                            BorderBrush = BorderSoft,
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(7),
                            Padding = new Thickness(12, 10, 12, 10),
                            Margin = new Thickness(0, i == 0 ? 0 : 10, 0, 0)
                        };

                        StackPanel slotStack = new StackPanel();
                        string slotTitle = string.Format("存储通道 / 读卡器槽位 #{0}   ({1})",
                            i + 1,
                            scsi.PhysicalDriveNumber >= 0 ? ("PhysicalDrive" + scsi.PhysicalDriveNumber) : "无物理盘号");
                        slotStack.Children.Add(new TextBlock
                        {
                            Text = slotTitle,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = AccentBlue,
                            Margin = new Thickness(0, 0, 0, 8)
                        });

                        // Visual 3-card dashboard for Capacity/Free, Health/SMART, and Flash/NAND
                        if (scsi.HealthAndCapacity != null)
                        {
                            slotStack.Children.Add(BuildStorageMetricsPanel(scsi.HealthAndCapacity, scsi.DriveLetters));
                        }

                        Grid kv = CreateKvGrid();
                        AddKvRow(kv, "SCSI Vendor ID (原始厂商)", EmptyDash(scsi.VendorId), true, true);
                        AddKvRow(kv, "SCSI Product ID (原始产品/主控)", EmptyDash(scsi.ProductId), true, true);
                        AddKvRow(kv, "SCSI Product Revision (固件版本)", EmptyDash(scsi.ProductRevision), true, false);
                        AddKvRow(kv, "SCSI Serial Number", EmptyDash(scsi.SerialNumber), true, false);
                        AddKvRow(kv, "介质与盘符状态", (scsi.RemovableMedia ? "可移动介质 (Removable)" : "固定介质 (Fixed)") + "  |  " + EmptyDash(scsi.DriveLetters), false, false);
                        AddKvRow(kv, "总线类型 / 查询方式", EmptyDash(scsi.BusType) + "  ·  " + EmptyDash(scsi.QueryMethod), false, false);

                        if (!string.IsNullOrEmpty(scsi.UsbstorVen) || !string.IsNullOrEmpty(scsi.UsbstorProd))
                        {
                            AddKvRow(kv, "USBSTOR PnP 标识",
                                string.Format("VEN={0}  |  PROD={1}  |  REV={2}",
                                    EmptyDash(scsi.UsbstorVen), EmptyDash(scsi.UsbstorProd), EmptyDash(scsi.UsbstorRev)),
                                true, false);
                        }
                        if (!string.IsNullOrEmpty(scsi.RawInquiryAscii))
                        {
                            AddKvRow(kv, "Raw SCSI INQUIRY ASCII", scsi.RawInquiryAscii, true, false);
                        }
                        if (!string.IsNullOrEmpty(scsi.ErrorMessage))
                        {
                            AddKvRow(kv, "查询提示", scsi.ErrorMessage, false, false);
                        }
                        slotStack.Children.Add(kv);

                        if (!string.IsNullOrEmpty(scsi.RawInquiryHex))
                        {
                            TextBox hexBox = new TextBox
                            {
                                Text = scsi.RawInquiryHex,
                                IsReadOnly = true,
                                FontFamily = new FontFamily("Consolas"),
                                FontSize = 11.5,
                                Background = BgCard,
                                BorderBrush = BorderSoft,
                                BorderThickness = new Thickness(1),
                                Padding = new Thickness(8, 6, 8, 6),
                                Margin = new Thickness(0, 8, 0, 0),
                                TextWrapping = TextWrapping.Wrap
                            };
                            slotStack.Children.Add(hexBox);
                        }

                        slotBox.Child = slotStack;
                        scsiBody.Children.Add(slotBox);
                    }
                }
                else
                {
                    scsiBody.Children.Add(new TextBlock
                    {
                        Text = "当前设备未关联 USB 大容量存储 (USBSTOR / UASP) 磁盘通道。如果您插入了 USB 读卡器（即使未插 SD/TF 卡），请选中对应的读卡器节点查看 SCSI INQUIRY 数据。",
                        Foreground = TextSecondary,
                        TextWrapping = TextWrapping.Wrap
                    });
                }

                _detailStack.Children.Add(CreateSectionCard(
                    "存储容量、健康度、闪存颗粒与 SCSI INQUIRY",
                    scsiBody));
            }

            // ============================================================
            // CARD 3: USB Device Descriptor
            // ============================================================
            UsbDeviceDescriptorInfo d = node.Descriptor;
            if (d != null && d.HasDescriptor)
            {
                Grid descKv = CreateKvGrid();
                bool isCtrl;
                string vidVendor = ChipDatabase.LookupVendorName(d.VidHex, out isCtrl);

                AddKvRow(descKv, "厂商 ID (idVendor / VID)", "0x" + d.VidHex + (string.IsNullOrEmpty(vidVendor) ? "" : ("  (" + vidVendor + ")")), true, true);
                AddKvRow(descKv, "产品 ID (idProduct / PID)", "0x" + d.PidHex, true, true);
                AddKvRow(descKv, "设备版本号 (bcdDevice)", d.BcdDeviceFormatted, true, false);
                AddKvRow(descKv, "USB 协议规范 (bcdUSB)", d.BcdUsbFormatted, true, false);
                AddKvRow(descKv, "厂商字符串 (iManufacturer)", FormatDescString(d.ManufacturerIndex, d.ManufacturerString), false, false);
                AddKvRow(descKv, "产品名称 (iProduct)", FormatDescString(d.ProductIndex, d.ProductString), false, true);
                AddKvRow(descKv, "序列号 (iSerialNumber)", FormatDescString(d.SerialNumberIndex, d.SerialNumberString), true, false);
                AddKvRow(descKv, "连接速率 / 状态", EmptyDash(d.ConnectionSpeedText) + "  |  " + EmptyDash(d.ConnectionStatusText), false, false);
                AddKvRow(descKv, "设备类 (Class/Sub/Proto)", string.Format("{0}  |  SubClass=0x{1:X2}, Protocol=0x{2:X2}",
                    ChipDatabase.DescribeUsbClass(d.DeviceClass), d.DeviceSubClass, d.DeviceProtocol), false, false);
                AddKvRow(descKv, "端口 / 地址 / 管道", string.Format("Port {0}  |  DeviceAddress={1}  |  OpenPipes={2}  |  MaxPacket0={3}",
                    node.PortNumber, d.DeviceAddress, d.NumberOfOpenPipes, d.MaxPacketSize0), true, false);
                AddKvRow(descKv, "配置数 / 最大供电", string.Format("Configurations={0} (当前={1})  |  MaxPower={2}",
                    d.NumConfigurations, d.CurrentConfigurationValue, d.MaxPowerMa > 0 ? (d.MaxPowerMa + " mA") : "-"), false, false);

                _detailStack.Children.Add(CreateSectionCard("USB 设备描述符 (USB Device Descriptor)", descKv));
            }

            // ============================================================
            // CARD 4: Interfaces & Windows PnP Info
            // ============================================================
            StackPanel pnpAndIface = new StackPanel();
            if (d != null && d.Interfaces != null && d.Interfaces.Count > 0)
            {
                foreach (UsbInterfaceInfo iface in d.Interfaces)
                {
                    string transport = string.IsNullOrEmpty(iface.TransportDescription) ? "" : ("  ★ " + iface.TransportDescription);
                    Border ifBox = new Border
                    {
                        Background = iface.IsMassStorage ? AccentAmberBg : MakeBrush(248, 250, 252),
                        BorderBrush = iface.IsMassStorage ? MakeBrush(252, 211, 77) : BorderSoft,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(10, 7, 10, 7),
                        Margin = new Thickness(0, 0, 0, 8)
                    };

                    StackPanel ifStack = new StackPanel();
                    ifStack.Children.Add(new TextBlock
                    {
                        Text = string.Format("Interface #{0} (Alt {1}): {2} | SubClass 0x{3:X2} | Proto 0x{4:X2}{5}",
                            iface.InterfaceNumber,
                            iface.AlternateSetting,
                            ChipDatabase.DescribeUsbClass(iface.InterfaceClass),
                            iface.InterfaceSubClass,
                            iface.InterfaceProtocol,
                            transport),
                        FontWeight = iface.IsMassStorage ? FontWeights.SemiBold : FontWeights.Normal,
                        Foreground = TextPrimary,
                        TextWrapping = TextWrapping.Wrap
                    });

                    if (iface.Endpoints.Count > 0)
                    {
                        List<string> eps = new List<string>();
                        foreach (UsbEndpointInfo ep in iface.Endpoints)
                        {
                            eps.Add(string.Format("EP 0x{0:X2} {1} {2} ({3}B)",
                                ep.EndpointAddress, ep.Direction, ep.TransferType, ep.MaxPacketSize));
                        }
                        ifStack.Children.Add(new TextBlock
                        {
                            Text = string.Join("   |   ", eps.ToArray()),
                            FontFamily = new FontFamily("Consolas"),
                            FontSize = 11.5,
                            Foreground = TextSecondary,
                            Margin = new Thickness(0, 3, 0, 0),
                            TextWrapping = TextWrapping.Wrap
                        });
                    }

                    ifBox.Child = ifStack;
                    pnpAndIface.Children.Add(ifBox);
                }
            }

            Grid pnpKv = CreateKvGrid();
            AddKvRow(pnpKv, "DeviceInstanceId", EmptyDash(node.PnpInstanceId), true, false);
            AddKvRow(pnpKv, "DriverKeyName", EmptyDash(node.DriverKeyName), true, false);
            AddKvRow(pnpKv, "FriendlyName / Desc", EmptyDash(!string.IsNullOrEmpty(node.PnpFriendlyName) ? node.PnpFriendlyName : node.PnpDeviceDesc), false, false);
            AddKvRow(pnpKv, "Windows 驱动服务", EmptyDash(node.PnpService), true, false);
            AddKvRow(pnpKv, "物理位置 (Location)", EmptyDash(node.PnpLocation), false, false);
            pnpAndIface.Children.Add(pnpKv);

            _detailStack.Children.Add(CreateSectionCard("USB 接口描述符与 Windows PnP 信息", pnpAndIface));

            // ============================================================
            // CARD 5: Clean UTF-8 Full Text Report Preview
            // ============================================================
            TextBox rawPreview = new TextBox
            {
                Text = ReportFormatter.BuildFullTextReport(node),
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 12,
                Background = MakeBrush(248, 250, 252),
                Foreground = TextPrimary,
                BorderBrush = BorderSoft,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
                TextWrapping = TextWrapping.NoWrap,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 260
            };
            _detailStack.Children.Add(CreateSectionCard("完整 UTF-8 文本报告预览 (点击右上角按钮一键复制)", rawPreview));
        }

        private void OnRestartAsAdminClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string exePath = Assembly.GetExecutingAssembly().Location;
                ProcessStartInfo psi = new ProcessStartInfo(exePath);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                Process.Start(psi);
                Close();
            }
            catch (Exception ex)
            {
                _txtStatusEvent.Text = "取消或无法以管理员身份重启: " + ex.Message;
            }
        }

        private UIElement BuildStorageMetricsPanel(StorageHealthAndCapacityInfo hc, string driveLetters)
        {
            StackPanel container = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

            // Row 1: Capacity & Free Space Card with Progress Bar
            Border capBox = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSoft,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 8)
            };

            StackPanel capStack = new StackPanel();
            DockPanel capHeader = new DockPanel();
            TextBlock capTitle = new TextBlock
            {
                Text = "容量与剩余空间",
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                Foreground = TextPrimary
            };
            DockPanel.SetDock(capTitle, Dock.Left);
            capHeader.Children.Add(capTitle);

            string capRightBadge = hc.MediaPresent
                ? (string.IsNullOrEmpty(hc.NominalCapacityHint) ? "已插卡" : hc.NominalCapacityHint)
                : "空卡槽 (未插卡)";
            Border capPill = CreatePill(
                capRightBadge,
                hc.MediaPresent ? AccentBlueSoft : MakeBrush(241, 245, 249),
                hc.MediaPresent ? AccentBlue : TextMuted,
                hc.MediaPresent ? MakeBrush(191, 219, 254) : BorderSoft);
            capPill.Margin = new Thickness(0);
            DockPanel.SetDock(capPill, Dock.Right);
            capHeader.Children.Add(capPill);
            capStack.Children.Add(capHeader);

            if (hc.MediaPresent && hc.PartitionTotalBytes > 0)
            {
                TextBlock capNums = new TextBlock
                {
                    Text = string.Format("剩余可用: {0}    /    总计: {1}    (已用 {2} · {3:0.#}%)",
                        ChipDatabase.FormatBytes(hc.FreeBytes),
                        ChipDatabase.FormatBytes(hc.PartitionTotalBytes),
                        ChipDatabase.FormatBytes(hc.UsedBytes),
                        hc.UsedPercent),
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = TextPrimary,
                    Margin = new Thickness(0, 6, 0, 6),
                    TextWrapping = TextWrapping.Wrap
                };
                capStack.Children.Add(capNums);

                // Sleek Usage Progress Bar
                Border barTrack = new Border
                {
                    Height = 8,
                    Background = MakeBrush(226, 232, 240),
                    CornerRadius = new CornerRadius(4),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                Grid barGrid = new Grid();
                double ratio = Math.Max(0.0, Math.Min(1.0, hc.UsedPercent / 100.0));
                barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, ratio), GridUnitType.Star) });
                barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.01, 1.0 - ratio), GridUnitType.Star) });

                Brush fillBrush = hc.UsedPercent >= 90 ? AccentRed : (hc.UsedPercent >= 75 ? AccentAmber : AccentBlue);
                Border barFill = new Border
                {
                    Background = fillBrush,
                    CornerRadius = new CornerRadius(4)
                };
                Grid.SetColumn(barFill, 0);
                barGrid.Children.Add(barFill);
                barTrack.Child = barGrid;
                capStack.Children.Add(barTrack);

                string meta = string.Format("盘符: {0}   |   卷标: {1}   |   文件系统: {2}",
                    EmptyDash(driveLetters), EmptyDash(hc.VolumeLabel), EmptyDash(hc.FileSystem));
                if (hc.PhysicalBytes > 0)
                {
                    meta += string.Format("   |   物理原始大小: {0}", ChipDatabase.FormatBytes(hc.PhysicalBytes));
                }
                capStack.Children.Add(new TextBlock
                {
                    Text = meta,
                    FontSize = 11.5,
                    Foreground = TextSecondary,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else if (hc.MediaPresent && hc.PhysicalBytes > 0)
            {
                capStack.Children.Add(new TextBlock
                {
                    Text = string.Format("已检测到存储介质，物理总容量: {0} ({1:N0} 字节) — 当前未分配分区或无盘符",
                        ChipDatabase.FormatBytes(hc.PhysicalBytes), hc.PhysicalBytes),
                    FontSize = 12.5,
                    Foreground = TextPrimary,
                    Margin = new Thickness(0, 5, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else
            {
                capStack.Children.Add(new TextBlock
                {
                    Text = "当前读卡器槽位未插入存储卡（插入 SD/TF 卡后按 F5 刷新即可显示总容量与剩余空间）。",
                    FontSize = 12,
                    Foreground = TextSecondary,
                    Margin = new Thickness(0, 5, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            capBox.Child = capStack;
            container.Children.Add(capBox);

            // Row 2: Two side-by-side cards -> Health (Left) & Flash/NAND (Right)
            Grid twoCol = new Grid();
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            twoCol.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left: Health / S.M.A.R.T.
            Brush hBg = BgCard;
            Brush hFg = TextPrimary;
            Brush hBorder = BorderSoft;
            if (hc.HealthLevel == "Good") { hBg = AccentGreenBg; hFg = AccentGreenDark; hBorder = AccentGreen; }
            else if (hc.HealthLevel == "Warning") { hBg = AccentAmberBg; hFg = AccentAmber; hBorder = MakeBrush(252, 211, 77); }
            else if (hc.HealthLevel == "Bad") { hBg = AccentRedBg; hFg = AccentRed; hBorder = AccentRed; }

            Border healthCard = new Border
            {
                Background = hBg,
                BorderBrush = hBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(11, 9, 11, 9)
            };
            StackPanel healthStack = new StackPanel();
            healthStack.Children.Add(new TextBlock
            {
                Text = "健康度 (Health / S.M.A.R.T.)",
                FontSize = 11.5,
                Foreground = TextSecondary
            });
            healthStack.Children.Add(new TextBlock
            {
                Text = EmptyDash(hc.HealthSummary),
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = hFg,
                Margin = new Thickness(0, 3, 0, 4),
                TextWrapping = TextWrapping.Wrap
            });

            List<string> smartItems = new List<string>();
            if (hc.TemperatureC > -100) smartItems.Add("温度 " + hc.TemperatureC + "°C");
            if (hc.PowerOnHours >= 0) smartItems.Add("通电 " + hc.PowerOnHours + "h");
            if (hc.PowerCycleCount >= 0) smartItems.Add("通电 " + hc.PowerCycleCount + "次");
            if (hc.ReallocatedSectors >= 0) smartItems.Add("重映射 " + hc.ReallocatedSectors);
            if (hc.PendingSectors >= 0) smartItems.Add("待映射 " + hc.PendingSectors);
            if (smartItems.Count > 0)
            {
                healthStack.Children.Add(new TextBlock
                {
                    Text = string.Join("  ·  ", smartItems.ToArray()),
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = hFg,
                    Margin = new Thickness(0, 0, 0, 3),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            if (!string.IsNullOrEmpty(hc.HealthSourceNote))
            {
                healthStack.Children.Add(new TextBlock
                {
                    Text = hc.HealthSourceNote,
                    FontSize = 11,
                    Foreground = TextSecondary,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            healthCard.Child = healthStack;
            Grid.SetColumn(healthCard, 0);
            twoCol.Children.Add(healthCard);

            // Right: Flash / NAND Die Info
            Border flashCard = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSoft,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(11, 9, 11, 9)
            };
            StackPanel flashStack = new StackPanel();
            flashStack.Children.Add(new TextBlock
            {
                Text = "闪存颗粒 / 介质识别",
                FontSize = 11.5,
                Foreground = TextSecondary
            });
            flashStack.Children.Add(new TextBlock
            {
                Text = EmptyDash(hc.FlashSummary),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimary,
                Margin = new Thickness(0, 3, 0, 4),
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrEmpty(hc.FlashDetailNote))
            {
                flashStack.Children.Add(new TextBlock
                {
                    Text = hc.FlashDetailNote,
                    FontSize = 11,
                    Foreground = TextSecondary,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            flashCard.Child = flashStack;
            Grid.SetColumn(flashCard, 2);
            twoCol.Children.Add(flashCard);

            container.Children.Add(twoCol);
            return container;
        }

        private void OnCopyAllClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string report = ReportFormatter.BuildFullTextReport(_selectedNode);
                Clipboard.SetText(report, TextDataFormat.UnicodeText);
                _btnCopyAll.Content = "已复制到剪贴板 ✓";
                _btnCopyAll.Background = AccentGreen;
                _copyToastTimer.Stop();
                _copyToastTimer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制到剪贴板失败: " + ex.Message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static void CollectConnectedNodes(UsbTreeNode node, List<UsbTreeNode> result)
        {
            if (node == null) return;
            if (node.Kind == UsbNodeKind.Device || node.Kind == UsbNodeKind.ExternalHub)
            {
                result.Add(node);
            }
            foreach (UsbTreeNode c in node.Children)
            {
                CollectConnectedNodes(c, result);
            }
        }

        private static Border CreateSectionCard(string headerTitle, UIElement bodyContent)
        {
            Border card = new Border
            {
                Background = BgCard,
                BorderBrush = BorderSoft,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 0, 12)
            };

            StackPanel sp = new StackPanel();
            Border header = new Border
            {
                Background = MakeBrush(248, 250, 252),
                BorderBrush = BorderSoft,
                BorderThickness = new Thickness(0, 0, 0, 1),
                CornerRadius = new CornerRadius(10, 10, 0, 0),
                Padding = new Thickness(14, 8, 14, 8)
            };
            header.Child = new TextBlock
            {
                Text = headerTitle,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                Foreground = TextPrimary
            };
            sp.Children.Add(header);

            Border bodyWrap = new Border { Padding = new Thickness(14, 12, 14, 12) };
            bodyWrap.Child = bodyContent;
            sp.Children.Add(bodyWrap);

            card.Child = sp;
            return card;
        }

        private static Grid CreateKvGrid()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static void AddKvRow(Grid grid, string label, string value, bool monoValue, bool emphasize)
        {
            int row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock lbl = new TextBlock
            {
                Text = label,
                Foreground = TextSecondary,
                FontSize = 12.5,
                Margin = new Thickness(0, 4, 12, 4),
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetRow(lbl, row);
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            TextBox val = CreateSelectableText(
                value,
                12.5,
                emphasize ? FontWeights.SemiBold : FontWeights.Normal,
                emphasize ? AccentBlue : TextPrimary);
            if (monoValue)
            {
                val.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            }
            val.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetRow(val, row);
            Grid.SetColumn(val, 1);
            grid.Children.Add(val);
        }

        private static TextBox CreateSelectableText(string text, double fontSize, FontWeight weight, Brush fg)
        {
            return new TextBox
            {
                Text = text ?? string.Empty,
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0),
                FontSize = fontSize,
                FontWeight = weight,
                Foreground = fg,
                TextWrapping = TextWrapping.Wrap
            };
        }

        private static Border CreatePill(string text, Brush bg, Brush fg, Brush border = null)
        {
            Border b = new Border
            {
                Background = bg,
                BorderBrush = border ?? bg,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(9, 2, 9, 2),
                Margin = new Thickness(0, 0, 6, 4)
            };
            b.Child = new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = fg
            };
            return b;
        }

        private static Button CreateStyledButton(string text, Brush bg, Brush fg, Brush border)
        {
            Button btn = new Button
            {
                Content = text,
                Background = bg,
                Foreground = fg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 7, 14, 7),
                Cursor = Cursors.Hand
            };
            return btn;
        }

        private static string FormatDescString(byte index, string value)
        {
            if (index == 0) return "(无 / Index=0)";
            if (string.IsNullOrEmpty(value)) return string.Format("(Index={0}, 设备未返回字符串)", index);
            return string.Format("{0}   [Index={1}]", value, index);
        }

        private static string EmptyDash(string s)
        {
            return string.IsNullOrEmpty(s) ? "-" : s;
        }

        private static bool IsRunningAsAdministrator()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        private static SolidColorBrush MakeBrush(byte r, byte g, byte b)
        {
            SolidColorBrush br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }
    }
}
