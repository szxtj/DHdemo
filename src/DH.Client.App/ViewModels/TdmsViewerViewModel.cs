using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DH.Client.App.Services.Storage;
using DH.Display.Realtime;
using DH.Contracts.Models;
using Avalonia.Media;
using Avalonia.Threading;
using System.Collections.Specialized;

namespace DH.Client.App.ViewModels;

public class TdmsViewerViewModel : ObservableObject
{
    // 当前曲线数据（单通道）
    public IReadOnlyList<CurvePoint> CurrentCurveData { get; private set; } = Array.Empty<CurvePoint>();
    // 当前多通道数据（可扩展）
    public Dictionary<int, IReadOnlyList<CurvePoint>> CurrentMultiChannelData { get; private set; } = new();
    // 数据更新事件（供视图刷新）
    public event Action? CurveDataUpdated;

    // 图例与颜色映射
    public ObservableCollection<ChannelLegendItem> LegendItems { get; } = new();
    // 过滤后的图例集合（UI 使用）
    public ObservableCollection<ChannelLegendItem> FilteredLegendItems { get; } = new();
    private string _legendFilterText = string.Empty;
    public string LegendFilterText
    {
        get => _legendFilterText;
        set
        {
            if (SetProperty(ref _legendFilterText, value))
                RebuildFilteredLegend();
        }
    }
    public Dictionary<int, Color> ChannelColorsMap { get; private set; } = new();
    private Dictionary<int, IReadOnlyList<CurvePoint>> _rawMulti = new();

    // 记录用户最后一次视图状态（缩放与窗口）
    public class ViewState
    {
        public float ZoomX { get; set; }
        public int ViewLeft { get; set; }
        public int ViewCount { get; set; }
    }
    public ViewState? LastView { get; set; }

    private string? _selectedFile;
    public string? SelectedFile
    {
        get => _selectedFile;
        set
        {
            SetProperty(ref _selectedFile, value);
            OnSelectedFileChanged();
        }
    }

    // 跳转状态与进度（供 UI 绑定进度条）
    private bool _isJumping;
    public bool IsJumping
    {
        get => _isJumping;
        set => SetProperty(ref _isJumping, value);
    }
    private int _jumpProgress;
    public int JumpProgress
    {
        get => _jumpProgress;
        set => SetProperty(ref _jumpProgress, value);
    }

    public ObservableCollection<string> Channels { get; } = new();
    private string? _selectedChannel;
    public string? SelectedChannel
    {
        get => _selectedChannel;
        set
        {
            if (SetProperty(ref _selectedChannel, value))
                (PlotSelectedChannelCommand as RelayCommand)?.NotifyCanExecuteChanged();
        }
    }

    public IRelayCommand PlotSelectedChannelCommand { get; }
    public IRelayCommand PlotOverlayChannelsCommand { get; }
    public IRelayCommand SelectAllChannelsCommand { get; }
    public IRelayCommand DeselectAllChannelsCommand { get; }
    public IRelayCommand InvertSelectionCommand { get; }

    public TdmsViewerViewModel()
    {
        PlotSelectedChannelCommand = new RelayCommand(PlotSelectedChannel, CanPlotSelectedChannel);
        PlotOverlayChannelsCommand = new RelayCommand(PlotOverlayChannels, CanPlotOverlay);

        // 批量选择命令
        SelectAllChannelsCommand = new RelayCommand(() =>
        {
            foreach (var it in LegendItems) it.IsVisible = true;
        }, () => LegendItems.Count > 0);

        DeselectAllChannelsCommand = new RelayCommand(() =>
        {
            foreach (var it in LegendItems) it.IsVisible = false;
        }, () => LegendItems.Count > 0);

        InvertSelectionCommand = new RelayCommand(() =>
        {
            foreach (var it in LegendItems) it.IsVisible = !it.IsVisible;
        }, () => LegendItems.Count > 0);

        // 响应图例勾选变化
        LegendItems.CollectionChanged += OnLegendCollectionChanged;
    }

    // 设备过滤（默认仅叠加当前设备的通道）
    public int DeviceFilterId { get; set; } = 0;
    // 在线通道管理器（仅显示已连接通道的图例标签）
    public DH.Client.App.Data.OnlineChannelManager? OnlineChannelManager { get; set; }

    private void OnSelectedFileChanged()
    {
        Channels.Clear();
        LegendItems.Clear();
        FilteredLegendItems.Clear();
        ChannelColorsMap.Clear();
        _rawMulti.Clear();
        if (string.IsNullOrWhiteSpace(_selectedFile) || !File.Exists(_selectedFile))
        {
            (PlotSelectedChannelCommand as RelayCommand)?.NotifyCanExecuteChanged();
            (PlotOverlayChannelsCommand as RelayCommand)?.NotifyCanExecuteChanged();
            return;
        }
        // 直接加载所有组的所有通道
        var dict = TdmsReaderUtil.ListGroupsAndChannels(_selectedFile);
        foreach (var kv in dict)
        {
            foreach (var channelName in kv.Value)
            {
                // 添加格式: "组名/通道名"
                Channels.Add($"{kv.Key}/{channelName}");
            }
        }
        SelectedChannel = Channels.FirstOrDefault();
        (PlotSelectedChannelCommand as RelayCommand)?.NotifyCanExecuteChanged();
        (PlotOverlayChannelsCommand as RelayCommand)?.NotifyCanExecuteChanged();
    }

    private bool CanPlotSelectedChannel()
        => !string.IsNullOrWhiteSpace(_selectedFile) && SelectedChannel is not null;
    private bool CanPlotOverlay()
        => !string.IsNullOrWhiteSpace(_selectedFile) && Channels.Count > 0;

    private void PlotSelectedChannel()
    {
        if (!CanPlotSelectedChannel()) return;
        // 后台线程读取与计算，保证 UI 响应
        var file = _selectedFile!;
        var fullChannelName = SelectedChannel!;
        
        // 解析 "组名/通道名" 格式
        var parts = fullChannelName.Split('/');
        if (parts.Length != 2) return;
        var group = parts[0];
        var channel = parts[1];

        Task.Run(() =>
        {
            try
            {
                var y = TdmsReaderUtil.ReadChannelData(file, group, channel);
                var props = TdmsReaderUtil.ReadChannelProperties(file, group, channel);

                double increment = TryGetDouble(props, "wf_increment") ?? 1.0;
                double offset = TryGetDouble(props, "wf_start_offset") ?? 0.0;
                // 生成 X 坐标（Skia 视图使用等距步长，X仅用于记录）

                const int MaxPoints = 100_000;
                double[] x;
                if (y.Length > MaxPoints)
                {
                    int stride = (int)Math.Ceiling((double)y.Length / MaxPoints);
                    int n = (int)Math.Ceiling((double)y.Length / stride);
                    var y2 = new double[n];
                    x = new double[n];
                    for (int i = 0, j = 0; i < y.Length; i += stride, j++)
                    {
                        y2[j] = y[i];
                        x[j] = offset + i * increment;
                    }
                    y = y2;
                }
                else
                {
                    x = new double[y.Length];
                    for (int i = 0; i < y.Length; i++) x[i] = offset + i * increment;
                }

                // 转换为 CurvePoint 列表
                var list = new List<CurvePoint>(y.Length);
                for (int i = 0; i < y.Length; i++) list.Add(new CurvePoint(x[i], y[i]));
                CurrentCurveData = list;
                CurrentMultiChannelData = new();
                CurveDataUpdated?.Invoke();
            }
            catch (Exception ex)
            {
                // 出错时清空数据并通知刷新
                CurrentCurveData = Array.Empty<CurvePoint>();
                CurrentMultiChannelData = new();
                CurveDataUpdated?.Invoke();
                Console.WriteLine($"TDMS 读取失败: {ex.Message}");
            }
        });
    }

    private void PlotOverlayChannels()
    {
        if (string.IsNullOrWhiteSpace(_selectedFile)) return;
        var file = _selectedFile!;

        Task.Run(() =>
        {
            try
            {
                // 直接读取所有组的所有通道
                var dict = TdmsReaderUtil.ListGroupsAndChannels(file);
                if (dict.Count == 0)
                {
                    CurrentMultiChannelData = new();
                    CurrentCurveData = Array.Empty<CurvePoint>();
                    CurveDataUpdated?.Invoke();
                    return;
                }

                var tmpRaw = new Dictionary<int, IReadOnlyList<CurvePoint>>();
                var nameById = new Dictionary<int, string>();
                int channelIndex = 0;

                const int MaxPoints = 100_000;
                
                // 遍历所有组和通道
                foreach (var groupKv in dict)
                {
                    var groupName = groupKv.Key;
                    var channelNames = groupKv.Value;
                    
                    // 根据设备过滤通道名
                    List<string> picked = channelNames.ToList();
                    if (DeviceFilterId > 0)
                    {
                        var filtered = channelNames.Where(n => ParseDeviceIdFromName(n) == DeviceFilterId).ToList();
                        if (filtered.Count > 0)
                            picked = filtered;
                    }

                    // 根据在线通道过滤：只保留当前在线的通道
                    var onlineSet = new HashSet<int>();
                    if (OnlineChannelManager is not null)
                    {
                        try { onlineSet = new HashSet<int>(OnlineChannelManager.GetOnlineChannels()); } catch { onlineSet = new(); }
                    }
                    if (onlineSet.Count > 0)
                    {
                        picked = picked.Where(n => onlineSet.Contains(ParseChannelId(n))).ToList();
                    }

                    foreach (var name in picked)
                    {
                        try
                        {
                            var y = TdmsReaderUtil.ReadChannelData(file, groupName, name);
                            Console.WriteLine($"[叠加绘制] 读取通道 {groupName}/{name}, 数据长度: {y.Length}");
                            var props = TdmsReaderUtil.ReadChannelProperties(file, groupName, name);
                            double increment = TryGetDouble(props, "wf_increment") ?? 1.0;
                            double offset = TryGetDouble(props, "wf_start_offset") ?? 0.0;

                            double[] x;
                            if (y.Length > MaxPoints)
                            {
                                int stride = (int)Math.Ceiling((double)y.Length / MaxPoints);
                                int n = (int)Math.Ceiling((double)y.Length / stride);
                                var y2 = new double[n];
                                x = new double[n];
                                for (int i = 0, j = 0; i < y.Length; i += stride, j++)
                                {
                                    y2[j] = y[i];
                                    x[j] = offset + i * increment;
                                }
                                y = y2;
                            }
                            else
                            {
                                x = new double[y.Length];
                                for (int i = 0; i < y.Length; i++) x[i] = offset + i * increment;
                            }

                            var list = new List<CurvePoint>(y.Length);
                            for (int i = 0; i < y.Length; i++) list.Add(new CurvePoint(x[i], y[i]));

                            int id = ParseChannelId(name);
                            if (id <= 0) id = ++channelIndex;
                            tmpRaw[id] = list;
                            nameById[id] = $"{groupName}/{name}"; // 使用完整路径
                            
                            Console.WriteLine($"[叠加绘制] 成功添加通道 ID={id}, 名称={nameById[id]}, 数据点={list.Count}");
                        }
                        catch (Exception exOne)
                        {
                            Console.WriteLine($"读取通道 {groupName}/{name} 失败: {exOne.Message}");
                        }
                    }
                }
                
                if (tmpRaw.Count == 0)
                {
                    // 无可用通道则清空并通知刷新
                    Dispatcher.UIThread.Post(() =>
                    {
                        CurrentMultiChannelData = new();
                        CurrentCurveData = Array.Empty<CurvePoint>();
                        LegendItems.Clear();
                        ChannelColorsMap.Clear();
                        CurveDataUpdated?.Invoke();
                    });
                    return;
                }

                // 在后台线程完成数据组装，切回 UI 线程更新绑定集合
                var ordered = tmpRaw.Keys.OrderBy(x => x).ToList();

                Dispatcher.UIThread.Post(() =>
                {
                    _rawMulti = tmpRaw;

                    ChannelColorsMap = new Dictionary<int, Color>();
                    LegendItems.Clear();
                    FilteredLegendItems.Clear();

                    Console.WriteLine($"[叠加绘制] 开始创建图例，总通道数: {ordered.Count}");
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        int id = ordered[i];
                        // 使用基于通道ID的固定颜色映射
                        var color = GetColorByChannelId(id);
                        ChannelColorsMap[id] = color;
                        var name = nameById.TryGetValue(id, out var n) ? n : $"CH{id}";
                        var item = new ChannelLegendItem(id, name, color);
                        // 立即设置为可见（确保默认全选）
                        item.IsVisible = true;
                        LegendItems.Add(item);
                        Console.WriteLine($"[叠加绘制] 添加图例 ID={id}, 名称={name}, 可见={item.IsVisible}");
                    }

                    // 触发过滤列表重建
                    RebuildFilteredLegend();
                    // 触发多通道数据重建，确保所有通道都被显示
                    RebuildFilteredMulti();
                    
                    Console.WriteLine($"[叠加绘制] 图例创建完成，当前显示通道数: {CurrentMultiChannelData.Count}");
                });
            }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    CurrentMultiChannelData = new();
                    CurrentCurveData = Array.Empty<CurvePoint>();
                    LegendItems.Clear();
                    ChannelColorsMap.Clear();
                    CurveDataUpdated?.Invoke();
                });
                Console.WriteLine($"叠加绘制失败: {ex.Message}");
            }
        });
    }

    private void RebuildFilteredMulti()
    {
        var visibleIds = new HashSet<int>(LegendItems.Where(li => li.IsVisible).Select(li => li.ChannelId));
        Console.WriteLine($"[RebuildFilteredMulti] 可见通道数: {visibleIds.Count}/{LegendItems.Count}");
        var filtered = new Dictionary<int, IReadOnlyList<CurvePoint>>();
        foreach (var kv in _rawMulti)
        {
            if (visibleIds.Contains(kv.Key))
            {
                filtered[kv.Key] = kv.Value;
                Console.WriteLine($"[RebuildFilteredMulti] 添加通道 ID={kv.Key}, 数据点={kv.Value.Count}");
            }
        }
        CurrentMultiChannelData = filtered;
        Console.WriteLine($"[RebuildFilteredMulti] 最终多通道数据: {CurrentMultiChannelData.Count} 个通道");
        CurrentCurveData = Array.Empty<CurvePoint>();
        CurveDataUpdated?.Invoke();
    }

    private void RebuildFilteredLegend()
    {
        FilteredLegendItems.Clear();
        var text = _legendFilterText?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            foreach (var it in LegendItems) FilteredLegendItems.Add(it);
        }
        else
        {
            var cmp = StringComparison.OrdinalIgnoreCase;
            foreach (var it in LegendItems)
            {
                if (it.Name?.IndexOf(text, cmp) >= 0)
                    FilteredLegendItems.Add(it);
            }
        }
    }

    private void OnLegendCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null)
        {
            foreach (var it in e.NewItems)
            {
                if (it is ChannelLegendItem item)
                {
                    item.PropertyChanged += (s2, e2) =>
                    {
                        if (e2.PropertyName == nameof(ChannelLegendItem.IsVisible))
                            RebuildFilteredMulti();
                    };
                }
            }
        }

        // 集合变化时，同步过滤列表
        RebuildFilteredLegend();
    }

    private static int ParseChannelId(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0;
        var digits = new string(name.Where(char.IsDigit).ToArray());
        if (int.TryParse(digits, out var id)) return id;
        return 0;
    }

    private static int ParseDeviceIdFromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0;
        try
        {
            // 典型格式：AI01-03(mV) 或 AI01-03
            int ai = name.IndexOf("AI", StringComparison.OrdinalIgnoreCase);
            if (ai >= 0 && ai + 4 <= name.Length)
            {
                string s = name.Substring(ai + 2);
                var digits = new string(s.Take(2).Where(char.IsDigit).ToArray());
                if (digits.Length == 2 && int.TryParse(digits, out var dev)) return dev;
            }
            // 退化：通道ID的百位为设备号（如 103 -> 1）
            int chId = ParseChannelId(name);
            if (chId >= 100) return chId / 100;
            return 0;
        }
        catch { return 0; }
    }

    private static double? TryGetDouble(IReadOnlyDictionary<string, object> props, string key)
    {
        if (!props.TryGetValue(key, out var v) || v is null) return null;
        return v switch
        {
            double d => d,
            float f => (double)f,
            int i => (double)i,
            long l => (double)l,
            string s when double.TryParse(s, out var d2) => d2,
            _ => null
        };
    }

    private static string? TryGetString(IReadOnlyDictionary<string, object> props, string key)
    {
        if (!props.TryGetValue(key, out var v) || v is null) return null;
        return v switch
        {
            string s => s,
            _ => v.ToString()
        };
    }

    // 根据通道ID获取固定颜色（与SkiaMultiChannelView保持一致）
    private static Color GetColorByChannelId(int channelId)
    {
        var palette = new List<Color>
        {
            Color.Parse("#D62728"), // 红
            Color.Parse("#4169E1"), // 蓝
            Color.Parse("#2CA02C"), // 绿
            Color.Parse("#FF8C00"), // 深橙
            Color.Parse("#9467BD"), // 紫色
            Color.Parse("#8B4513"), // 褐色
            Color.Parse("#E377C2"), // 粉色
            Color.Parse("#7F7F7F"), // 灰色
            Color.Parse("#BCBD22"), // 黄绿
            Color.Parse("#17BECF"), // 青色
            Color.Parse("#FF6347"), // 番茄红
            Color.Parse("#4682B4"), // 钢蓝
            Color.Parse("#32CD32"), // 酸橙绿
            Color.Parse("#FF69B4"), // 热粉
            Color.Parse("#CD5C5C"), // 印度红
            Color.Parse("#4169E1"), // 皇家蓝
        };
        
        // 使用通道ID对调色板长度取模，确保固定映射
        int colorIndex = channelId % palette.Count;
        return palette[colorIndex];
    }

    private static Color FromHsl(double h, double s, double l)
    {
        h = (h % 360 + 360) % 360;
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double hh = h / 60.0;
        double x = c * (1 - Math.Abs(hh % 2 - 1));
        double r1 = 0, g1 = 0, b1 = 0;
        if (hh < 1) { r1 = c; g1 = x; b1 = 0; }
        else if (hh < 2) { r1 = x; g1 = c; b1 = 0; }
        else if (hh < 3) { r1 = 0; g1 = c; b1 = x; }
        else if (hh < 4) { r1 = 0; g1 = x; b1 = c; }
        else if (hh < 5) { r1 = x; g1 = 0; b1 = c; }
        else { r1 = c; g1 = 0; b1 = x; }
        double m = l - c / 2.0;
        byte r = (byte)Math.Round((r1 + m) * 255.0);
        byte g = (byte)Math.Round((g1 + m) * 255.0);
        byte b = (byte)Math.Round((b1 + m) * 255.0);
        return Color.FromArgb(255, r, g, b);
    }



}

public class ChannelLegendItem : ObservableObject
{
    public int ChannelId { get; }
    public string Name { get; }

    private bool _isVisible = true;
    public bool IsVisible { get => _isVisible; set => SetProperty(ref _isVisible, value); }

    public Color Color { get; }
    public IBrush Brush { get; }

    public ChannelLegendItem(int id, string name, Color color)
    {
        ChannelId = id;
        Name = name;
        Color = color;
        Brush = new SolidColorBrush(color);
    }
}