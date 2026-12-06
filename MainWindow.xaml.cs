using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;

namespace KomariWidget;

public partial class MainWindow : Window
{
    private readonly WidgetSettings _settings;
    private readonly KomariClient _client;
    private readonly DispatcherTimer _timer;
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly Forms.ToolStripMenuItem _menuTopmost;
    private readonly Forms.ToolStripMenuItem _menuCompact;
    private readonly Forms.ToolStripMenuItem _menuStartup;
    private readonly Forms.ToolStripMenuItem _menuPauseWhenHidden;

    private CancellationTokenSource? _fetchCts;
    private bool _isFetching;
    private List<NodeSnapshot> _lastSnapshots = new();
    private System.Drawing.Icon? _currentTrayIcon;
    private IntPtr _currentTrayHIcon = IntPtr.Zero;
    private TrayState? _currentTrayState;

    private static readonly MediaBrush BrushGreen = Freeze(MediaColor.FromRgb(52, 211, 153));
    private static readonly MediaBrush BrushBlue = Freeze(MediaColor.FromRgb(56, 189, 248));
    private static readonly MediaBrush BrushPurple = Freeze(MediaColor.FromRgb(167, 139, 250));
    private static readonly MediaBrush BrushAmber = Freeze(MediaColor.FromRgb(251, 191, 36));
    private static readonly MediaBrush BrushRed = Freeze(MediaColor.FromRgb(248, 113, 113));
    private static readonly MediaBrush BrushMuted = Freeze(MediaColor.FromRgb(156, 163, 175));
    private static readonly MediaBrush BrushSubtle = Freeze(MediaColor.FromRgb(107, 114, 128));
    private static readonly MediaBrush BrushText = Freeze(MediaColor.FromRgb(243, 244, 246));
    private static readonly MediaBrush BrushCardBg = Freeze(MediaColor.FromArgb(95, 28, 34, 48));
    private static readonly MediaBrush BrushCardBorder = Freeze(MediaColor.FromArgb(30, 255, 255, 255));
    private static readonly MediaBrush BrushTrack = Freeze(MediaColor.FromArgb(46, 255, 255, 255));
    private static readonly MediaBrush BrushBadgeBg = Freeze(MediaColor.FromArgb(26, 255, 255, 255));
    private static readonly System.Windows.Media.FontFamily MonoFont = new("Cascadia Mono, Consolas, Segoe UI");

    public MainWindow()
    {
        InitializeComponent();

        _settings = WidgetSettings.Load();
        _client = new KomariClient(_settings.Endpoint);

        Title = $"{_settings.Title} Monitor";
        HeaderTitleText.Text = _settings.Title;
        FooterLeftText.Text = FormatEndpointLabel(_settings.Endpoint);

        ApplyInitialPlacement();
        ApplyTopmostState(_settings.Topmost);
        UpdateCompactButtonVisual();

        // System Tray Setup
        _trayIcon = new Forms.NotifyIcon
        {
            Text = $"{_settings.Title} 服务器监控",
            Visible = true
        };
        UpdateTrayIcon(TrayState.Connecting);
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(ToggleVisibility);
            }
        };

        var menu = new Forms.ContextMenuStrip();
        var menuToggle = new Forms.ToolStripMenuItem("显示 / 隐藏小组件", null, (_, _) => Dispatcher.Invoke(ToggleVisibility));
        var menuResetPos = new Forms.ToolStripMenuItem("重置位置到右上角", null, (_, _) => Dispatcher.Invoke(ResetToTopRight));
        var menuRefresh = new Forms.ToolStripMenuItem("立即刷新", null, (_, _) => Dispatcher.Invoke(() => _ = RefreshAsync()));
        var menuOpenWeb = new Forms.ToolStripMenuItem("打开 Komari 面板", null, (_, _) => OpenKomariPanel());

        _menuTopmost = new Forms.ToolStripMenuItem("始终置顶") { CheckOnClick = true, Checked = _settings.Topmost };
        _menuTopmost.Click += (_, _) => Dispatcher.Invoke(() => SetTopmost(_menuTopmost.Checked));

        _menuCompact = new Forms.ToolStripMenuItem("紧凑模式") { CheckOnClick = true, Checked = _settings.CompactMode };
        _menuCompact.Click += (_, _) => Dispatcher.Invoke(() => SetCompactMode(_menuCompact.Checked));

        _menuPauseWhenHidden = new Forms.ToolStripMenuItem("收起时暂停刷新（省资源）") { CheckOnClick = true, Checked = _settings.PauseWhenHidden };
        _menuPauseWhenHidden.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            _settings.PauseWhenHidden = _menuPauseWhenHidden.Checked;
            _settings.Save();
            UpdateTimerRunningState();
        });

        _menuStartup = new Forms.ToolStripMenuItem("开机自动启动") { CheckOnClick = true, Checked = StartupHelper.IsEnabled() };
        _menuStartup.Click += (_, _) => StartupHelper.SetEnabled(_menuStartup.Checked);

        var menuExit = new Forms.ToolStripMenuItem("退出", null, (_, _) => Dispatcher.Invoke(ExitApplication));

        menu.Items.Add(menuToggle);
        menu.Items.Add(menuResetPos);
        menu.Items.Add(menuRefresh);
        menu.Items.Add(menuOpenWeb);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_menuTopmost);
        menu.Items.Add(_menuCompact);
        menu.Items.Add(_menuPauseWhenHidden);
        menu.Items.Add(_menuStartup);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(menuExit);

        _trayIcon.ContextMenuStrip = menu;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(_settings.RefreshSeconds)
        };
        _timer.Tick += async (_, _) => await RefreshAsync();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.ApplyToolWindowStyle(hwnd);
        };

        Loaded += async (_, _) =>
        {
            await RefreshAsync();
            UpdateTimerRunningState();
        };
    }

    private void ApplyInitialPlacement()
    {
        var wa = SystemParameters.WorkArea;
        if (!double.IsNaN(_settings.Left) && !double.IsNaN(_settings.Top) &&
            _settings.Left >= wa.Left - 100 && _settings.Left <= wa.Right - 60 &&
            _settings.Top >= wa.Top - 20 && _settings.Top <= wa.Bottom - 60)
        {
            Left = _settings.Left;
            Top = _settings.Top;
        }
        else
        {
            // Default to top-right corner of work area with breathing margin
            Left = wa.Right - Width - 20;
            Top = wa.Top + 20;
        }
    }

    private void ResetToTopRight()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - Width - 20;
        Top = wa.Top + 20;
        _settings.Left = Left;
        _settings.Top = Top;
        _settings.Save();
        ShowAndRefresh();
    }

    public void ShowAndRefresh()
    {
        var wa = SystemParameters.WorkArea;
        if (double.IsNaN(Left) || double.IsNaN(Top) ||
            Left < wa.Left - 40 || Left > wa.Right - 80 ||
            Top < wa.Top - 20 || Top > wa.Bottom - 80)
        {
            Left = wa.Right - Width - 20;
            Top = wa.Top + 20;
        }

        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        // Force to front reliably even when waking from background
        bool desiredTopmost = _settings.Topmost;
        Topmost = false;
        Topmost = true;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
            NativeMethods.SetForegroundWindow(hwnd);
        }
        Activate();
        if (!desiredTopmost)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Topmost = false);
        }

        UpdateTimerRunningState();
        _ = RefreshAsync();
    }

    private void ToggleVisibility()
    {
        if (IsVisible)
        {
            Hide();
            UpdateTimerRunningState();
        }
        else
        {
            ShowAndRefresh();
        }
    }

    private void UpdateTimerRunningState()
    {
        bool shouldRun = IsVisible || !_settings.PauseWhenHidden;
        if (shouldRun && !_timer.IsEnabled)
        {
            _timer.Start();
        }
        else if (!shouldRun && _timer.IsEnabled)
        {
            _timer.Stop();
        }
    }

    private void SetTopmost(bool topmost)
    {
        _settings.Topmost = topmost;
        _settings.Save();
        ApplyTopmostState(topmost);
        _menuTopmost.Checked = topmost;
    }

    private void ApplyTopmostState(bool topmost)
    {
        Topmost = topmost;
        PinButton.Foreground = topmost ? BrushBlue : BrushMuted;
        PinButton.ToolTip = topmost ? "已置顶（点击取消置顶）" : "未置顶（点击始终置顶）";
    }

    private void SetCompactMode(bool compact)
    {
        _settings.CompactMode = compact;
        _settings.Save();
        _menuCompact.Checked = compact;
        UpdateCompactButtonVisual();
        RenderNodes(_lastSnapshots);
    }

    private void UpdateCompactButtonVisual()
    {
        CompactButton.Content = _settings.CompactMode ? "\uE740" : "\uE73F";
        CompactButton.ToolTip = _settings.CompactMode ? "展开详细卡片" : "切换紧凑模式";
    }

    private async Task RefreshAsync()
    {
        if (_isFetching) return;
        _isFetching = true;

        _fetchCts?.Cancel();
        _fetchCts?.Dispose();
        _fetchCts = new CancellationTokenSource();

        try
        {
            var snapshots = await _client.FetchSnapshotsAsync(_fetchCts.Token);
            _lastSnapshots = snapshots;

            MessageBanner.Visibility = Visibility.Collapsed;
            RenderNodes(snapshots);

            int total = snapshots.Count;
            int online = snapshots.Count(s => s.IsOnline);

            if (total == 0)
            {
                GlobalStatusDot.Fill = BrushAmber;
                StatusBadgeText.Text = "无节点";
                StatusBadgeText.Foreground = BrushAmber;
                UpdateTrayIcon(TrayState.Warning);
            }
            else if (online == total)
            {
                GlobalStatusDot.Fill = BrushGreen;
                StatusBadgeText.Text = $"{online}/{total} 在线";
                StatusBadgeText.Foreground = BrushGreen;
                UpdateTrayIcon(TrayState.Online);
            }
            else if (online > 0)
            {
                GlobalStatusDot.Fill = BrushAmber;
                StatusBadgeText.Text = $"{online}/{total} 在线";
                StatusBadgeText.Foreground = BrushAmber;
                UpdateTrayIcon(TrayState.Warning);
            }
            else
            {
                GlobalStatusDot.Fill = BrushRed;
                StatusBadgeText.Text = "全部离线";
                StatusBadgeText.Foreground = BrushRed;
                UpdateTrayIcon(TrayState.Offline);
            }

            FooterRightText.Text = DateTime.Now.ToString("HH:mm:ss");

            var tipLines = snapshots.Take(2).Select(s =>
                $"{ShortName(s.Name)}: {(s.IsOnline ? $"CPU {s.CpuPercent:0}% RAM {s.MemPercent:0}%" : "离线")}");
            var tip = $"{_settings.Title}\n" + string.Join("\n", tipLines);
            _trayIcon.Text = tip.Length > 63 ? tip[..63] : tip;
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer fetch
        }
        catch (Exception)
        {
            GlobalStatusDot.Fill = BrushRed;
            StatusBadgeText.Text = "连接失败";
            StatusBadgeText.Foreground = BrushRed;
            MessageBannerText.Text = $"无法连接 Komari ({_settings.Endpoint})，稍后自动重试…";
            MessageBanner.Visibility = Visibility.Visible;
            UpdateTrayIcon(TrayState.Offline);
        }
        finally
        {
            _isFetching = false;
        }
    }

    private void RenderNodes(List<NodeSnapshot> snapshots)
    {
        NodesPanel.Children.Clear();
        if (snapshots.Count == 0)
        {
            NodesPanel.Children.Add(new TextBlock
            {
                Text = "暂未发现监控节点",
                Foreground = BrushMuted,
                FontSize = 12,
                Margin = new Thickness(4, 6, 4, 6)
            });
            return;
        }

        for (int i = 0; i < snapshots.Count; i++)
        {
            var node = snapshots[i];
            var margin = i < snapshots.Count - 1 ? new Thickness(0, 0, 0, 8) : new Thickness(0);
            NodesPanel.Children.Add(_settings.CompactMode
                ? BuildCompactCard(node, margin)
                : BuildDetailedCard(node, margin));
        }
    }

    private UIElement BuildCompactCard(NodeSnapshot node, Thickness margin)
    {
        var border = new Border
        {
            Background = BrushCardBg,
            BorderBrush = BrushCardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = margin
        };

        var root = new StackPanel();

        // Row 1: status dot + node name + network speed / offline badge
        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = node.IsOnline ? BrushGreen : BrushRed,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        left.Children.Add(new TextBlock
        {
            Text = ShortName(node.Name),
            Foreground = BrushText,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        topRow.Children.Add(left);

        var right = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (node.IsOnline)
        {
            right.Children.Add(new TextBlock
            {
                Text = $"▲{KomariClient.FormatSpeed(node.NetUpBps)}",
                Foreground = BrushGreen,
                FontFamily = MonoFont,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 6, 0)
            });
            right.Children.Add(new TextBlock
            {
                Text = $"▼{KomariClient.FormatSpeed(node.NetDownBps)}",
                Foreground = BrushBlue,
                FontFamily = MonoFont,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        else
        {
            right.Children.Add(new TextBlock
            {
                Text = "离线",
                Foreground = BrushRed,
                FontSize = 11,
                FontWeight = FontWeights.Medium
            });
        }
        Grid.SetColumn(right, 1);
        topRow.Children.Add(right);
        root.Children.Add(topRow);

        // Row 2: CPU / RAM / DISK compact metrics with mini progress bars
        if (node.IsOnline)
        {
            var metricsGrid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            metricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            metricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            metricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var cpuCell = MakeCompactMetricCell("CPU", node.CpuPercent, UsageBrush(node.CpuPercent, BrushGreen));
            Grid.SetColumn(cpuCell, 0);
            metricsGrid.Children.Add(cpuCell);

            var ramCell = MakeCompactMetricCell("RAM", node.MemPercent, UsageBrush(node.MemPercent, BrushBlue));
            Grid.SetColumn(ramCell, 2);
            metricsGrid.Children.Add(ramCell);

            var diskCell = MakeCompactMetricCell("DISK", node.DiskPercent, UsageBrush(node.DiskPercent, BrushPurple));
            Grid.SetColumn(diskCell, 4);
            metricsGrid.Children.Add(diskCell);

            root.Children.Add(metricsGrid);
        }

        border.Child = root;
        return border;
    }

    private UIElement MakeCompactMetricCell(string label, double percent, MediaBrush fillBrush)
    {
        var panel = new StackPanel();
        var header = new Grid { Margin = new Thickness(0, 0, 0, 3) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        header.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = BrushSubtle,
            FontSize = 9.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        });
        var val = new TextBlock
        {
            Text = $"{percent:0}%",
            Foreground = fillBrush,
            FontFamily = MonoFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(val, 1);
        header.Children.Add(val);
        panel.Children.Add(header);

        double clamped = Math.Clamp(percent, 0, 100);
        var bar = new Grid { Height = 3 };
        bar.Children.Add(new Border
        {
            Background = BrushTrack,
            CornerRadius = new CornerRadius(1.5)
        });
        if (clamped > 0.2)
        {
            var inner = new Grid();
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(clamped, GridUnitType.Star) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - clamped, GridUnitType.Star) });
            var fill = new Border
            {
                Background = fillBrush,
                CornerRadius = new CornerRadius(1.5)
            };
            Grid.SetColumn(fill, 0);
            inner.Children.Add(fill);
            bar.Children.Add(inner);
        }
        panel.Children.Add(bar);
        return panel;
    }

    private UIElement BuildDetailedCard(NodeSnapshot node, Thickness margin)
    {
        var border = new Border
        {
            Background = BrushCardBg,
            BorderBrush = BrushCardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(11, 9, 11, 9),
            Margin = margin
        };

        var root = new StackPanel();

        // Card header: dot + name + spec badge + uptime
        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = node.IsOnline ? BrushGreen : BrushRed,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        titleStack.Children.Add(new TextBlock
        {
            Text = node.Name,
            Foreground = BrushText,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        titleStack.Children.Add(new Border
        {
            Background = BrushBadgeBg,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = node.SpecLabel,
                Foreground = BrushMuted,
                FontFamily = MonoFont,
                FontSize = 10
            }
        });
        header.Children.Add(titleStack);

        var uptimeText = new TextBlock
        {
            Text = node.IsOnline ? $"↑ {KomariClient.FormatUptime(node.UptimeSeconds)}" : "离线",
            Foreground = node.IsOnline ? BrushSubtle : BrushRed,
            FontFamily = MonoFont,
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(uptimeText, 1);
        header.Children.Add(uptimeText);
        root.Children.Add(header);

        if (!node.IsOnline)
        {
            root.Children.Add(new TextBlock
            {
                Text = "节点当前未上报实时指标",
                Foreground = BrushSubtle,
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 2)
            });
            border.Child = root;
            return border;
        }

        // Metric rows
        root.Children.Add(BuildMetricRow(
            "CPU",
            $"{node.CpuPercent:0.0}%",
            $"Load {node.Load1:0.00}",
            node.CpuPercent,
            UsageBrush(node.CpuPercent, BrushGreen)));

        root.Children.Add(BuildMetricRow(
            "RAM",
            $"{node.MemPercent:0.0}%",
            $"{KomariClient.FormatBytes(node.MemUsed)} / {KomariClient.FormatBytes(node.MemTotal)}",
            node.MemPercent,
            UsageBrush(node.MemPercent, BrushBlue)));

        root.Children.Add(BuildMetricRow(
            "DISK",
            $"{node.DiskPercent:0.0}%",
            $"{KomariClient.FormatBytes(node.DiskUsed)} / {KomariClient.FormatBytes(node.DiskTotal)}",
            node.DiskPercent,
            UsageBrush(node.DiskPercent, BrushPurple),
            bottomMargin: 7));

        // Network & Connections footer line
        var netGrid = new Grid();
        netGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        netGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var netLeft = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        netLeft.Children.Add(new TextBlock
        {
            Text = $"▲ {KomariClient.FormatSpeed(node.NetUpBps)}",
            Foreground = BrushGreen,
            FontFamily = MonoFont,
            FontSize = 10.5,
            Margin = new Thickness(0, 0, 10, 0)
        });
        netLeft.Children.Add(new TextBlock
        {
            Text = $"▼ {KomariClient.FormatSpeed(node.NetDownBps)}",
            Foreground = BrushBlue,
            FontFamily = MonoFont,
            FontSize = 10.5
        });
        netGrid.Children.Add(netLeft);

        var connText = new TextBlock
        {
            Text = $"TCP {node.TcpConns}",
            Foreground = BrushSubtle,
            FontFamily = MonoFont,
            FontSize = 10.5
        };
        Grid.SetColumn(connText, 1);
        netGrid.Children.Add(connText);

        root.Children.Add(netGrid);

        border.Child = root;
        return border;
    }

    private UIElement BuildMetricRow(
        string label,
        string pctText,
        string detailText,
        double percent,
        MediaBrush fillBrush,
        double bottomMargin = 6)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, bottomMargin) };

        var top = new Grid { Margin = new Thickness(0, 0, 0, 3) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        top.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = BrushMuted,
            FontSize = 10.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        });

        var detail = new TextBlock
        {
            Text = detailText,
            Foreground = BrushSubtle,
            FontFamily = MonoFont,
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(detail, 1);
        top.Children.Add(detail);

        var pct = new TextBlock
        {
            Text = pctText,
            Foreground = fillBrush,
            FontFamily = MonoFont,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(pct, 2);
        top.Children.Add(pct);

        panel.Children.Add(top);

        // Rounded progress bar
        double clamped = Math.Clamp(percent, 0, 100);
        var barGrid = new Grid { Height = 5 };
        barGrid.Children.Add(new Border
        {
            Background = BrushTrack,
            CornerRadius = new CornerRadius(2.5)
        });

        if (clamped > 0.2)
        {
            var innerGrid = new Grid();
            innerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(clamped, GridUnitType.Star) });
            innerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - clamped, GridUnitType.Star) });
            var fillBar = new Border
            {
                Background = fillBrush,
                CornerRadius = new CornerRadius(2.5)
            };
            Grid.SetColumn(fillBar, 0);
            innerGrid.Children.Add(fillBar);
            barGrid.Children.Add(innerGrid);
        }

        panel.Children.Add(barGrid);
        return panel;
    }

    private string ShortName(string name)
    {
        if (!string.IsNullOrEmpty(_settings.NamePrefixToTrim) &&
            name.StartsWith(_settings.NamePrefixToTrim, StringComparison.OrdinalIgnoreCase))
        {
            return name[_settings.NamePrefixToTrim.Length..];
        }
        return name;
    }

    private static string FormatEndpointLabel(string endpoint)
    {
        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            return $"Komari · {uri.Host}";
        }
        return "Komari";
    }

    private static MediaBrush UsageBrush(double percent, MediaBrush normal) =>
        percent >= 85 ? BrushRed : percent >= 65 ? BrushAmber : normal;

    private static MediaBrush Freeze(MediaColor color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private enum TrayState { Connecting, Online, Warning, Offline }

    private void UpdateTrayIcon(TrayState state)
    {
        if (_currentTrayState == state) return;
        _currentTrayState = state;

        var dotColor = state switch
        {
            TrayState.Online => System.Drawing.Color.FromArgb(52, 211, 153),
            TrayState.Warning => System.Drawing.Color.FromArgb(251, 191, 36),
            TrayState.Offline => System.Drawing.Color.FromArgb(248, 113, 113),
            _ => System.Drawing.Color.FromArgb(56, 189, 248)
        };

        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(System.Drawing.Color.Transparent);

        using (var bgBrush = new SolidBrush(System.Drawing.Color.FromArgb(245, 22, 27, 38)))
        using (var borderPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(140, 255, 255, 255), 1.5f))
        {
            g.FillEllipse(bgBrush, 2, 2, 28, 28);
            g.DrawEllipse(borderPen, 2, 2, 28, 28);
        }

        using (var dotBrush = new SolidBrush(dotColor))
        {
            g.FillEllipse(dotBrush, 9, 9, 14, 14);
        }

        var hIcon = bmp.GetHicon();
        var oldIcon = _currentTrayIcon;
        var oldHIcon = _currentTrayHIcon;
        _currentTrayHIcon = hIcon;
        _currentTrayIcon = System.Drawing.Icon.FromHandle(hIcon);
        _trayIcon.Icon = _currentTrayIcon;
        oldIcon?.Dispose();
        if (oldHIcon != IntPtr.Zero) NativeMethods.DestroyIcon(oldHIcon);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            try
            {
                DragMove();
                _settings.Left = Left;
                _settings.Top = Top;
                _settings.Save();
            }
            catch
            {
                // Ignore drag interruptions
            }
        }
    }

    private void Window_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pos = Forms.Cursor.Position;
        _trayIcon.ContextMenuStrip?.Show(pos);
    }

    private void PinButton_Click(object sender, RoutedEventArgs e) => SetTopmost(!_settings.Topmost);

    private void CompactButton_Click(object sender, RoutedEventArgs e) => SetCompactMode(!_settings.CompactMode);

    private void OpenWebButton_Click(object sender, RoutedEventArgs e) => OpenKomariPanel();

    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        UpdateTimerRunningState();
    }

    private void OpenKomariPanel()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _settings.Endpoint,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell open error
        }
    }

    private void ExitApplication()
    {
        _timer.Stop();
        _fetchCts?.Cancel();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _currentTrayIcon?.Dispose();
        if (_currentTrayHIcon != IntPtr.Zero) NativeMethods.DestroyIcon(_currentTrayHIcon);
        _client.Dispose();
        System.Windows.Application.Current.Shutdown();
    }
}
