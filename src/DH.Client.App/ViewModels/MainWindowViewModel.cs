using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DH.Contracts.Models;
using DH.Driver;
 
using DH.Datamanage.Realtime;
using DH.Algorithms.Builtins;
using DH.Client.App.Data;
using DH.Client.App.Services.Storage;
using DH.Client.App.Controls;

namespace DH.Client.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public ObservableCollection<ChannelInfo> Channels { get; } = new();
    public ObservableCollection<DeviceInfo> Devices { get; } = new();
    public ObservableCollection<ChannelStatus> DeviceChannels { get; } = new();
    public ObservableCollection<ChannelStatus> OnlineChannels { get; } = new();
    
    // 在线通道统计
    public string OnlineChannelStatus => $"在线通道: {Channels.Count(c => c.Online)}/{Channels.Count}";
    [ObservableProperty] private int _selectedTab = 3;
    [ObservableProperty] private string _storagePath = "./data";
    // 新增：存储控制与模式
    public enum StorageModeOption { SingleFile, PerChannel }
    [ObservableProperty] private StorageModeOption _storageMode = StorageModeOption.SingleFile;
    [ObservableProperty] private bool _storageEnabled;
    [ObservableProperty] private string _storageSessionName = "session";
    [ObservableProperty] private int _storageModeIndex = 0; // 0: 单文件, 1: 多文件
    [ObservableProperty] private bool _enableLZ4Compression = false; // LZ4压缩选项
    // 新增：存储状态与最近文件列表
    [ObservableProperty] private string _storageStatusMessage = "未开始写入";
    public ObservableCollection<string> RecentTdmsFiles { get; } = new();
    [ObservableProperty] private string? _selectedTdmsFile;
    [ObservableProperty] private string _tdmsReadPreview = string.Empty;

    // 命令：存储控制
    public IRelayCommand StartStorageCommand { get; }
    public IRelayCommand StopStorageCommand { get; }
    // 新增：最近文件与读取相关命令
    public IRelayCommand RefreshRecentFilesCommand { get; }
    public IRelayCommand OpenOutputFolderCommand { get; }
    public IRelayCommand TestReadSelectedFileCommand { get; }
    private ITdmsStorage? _storage;
    [ObservableProperty] private int _maWindow = 16;
    [ObservableProperty] private bool _isRunning;
    
    [ObservableProperty] private string _tcpServerIp = "127.0.0.1";
    [ObservableProperty] private string _tcpServerPort = "4008";
    [ObservableProperty] private string _tcpConnectionStatus = "未连接";
    [ObservableProperty] private bool _isTcpConnected;
    [ObservableProperty] private bool _isDataVerified;
    [ObservableProperty] private bool _isDataActive;
    [ObservableProperty] private int _channelId = 1;
    
    [ObservableProperty] private int _sampleRate = 1000; // 默认采样频率 1000Hz

    private const int DefaultOnlineChannelCount = 8;

    // 计算属性：根据连接状态返回颜色
    public IBrush TcpStatusColor => IsTcpConnected ? Brushes.Green : Brushes.Red;

    private Task? _consumerTask;
    private readonly TcpDriverManager _tcpDriverManager;
    private readonly DataBus _bus = new();
    private readonly StreamTable _table;
    
    private CancellationTokenSource? _cts = new();
    
    private MovingAverageAlgorithm _algo;
    private OnlineChannelManager _onlineChannelManager;
    private LocalTestServer? _localServer;
    private System.Timers.Timer? _channelTimeUpdateTimer; // 通道计时器


    
    public IRelayCommand ApplyAlgoCommand { get; }
    public IRelayCommand ConnectTcpCommand { get; }
    public IRelayCommand DisconnectTcpCommand { get; }
    public IRelayCommand SendTestPacketCommand { get; }
    public IRelayCommand StartLocalServerCommand { get; }
    public IRelayCommand StopLocalServerCommand { get; }
    
    // 批量通道管理命令
    public IRelayCommand SetAllOnlineCommand { get; }
    public IRelayCommand SetAllOfflineCommand { get; }
    public IRelayCommand SetCh1To32OnlineCommand { get; }
    public IRelayCommand SetCh33To64OnlineCommand { get; }
    public IRelayCommand SetSelectedDeviceCommand { get; }
    
    // 采样频率调节命令
    public IRelayCommand SampleRateChangedCommand { get; }
    public DataBus Bus => _bus;
    [ObservableProperty] private int _selectedDeviceId = 1;
    public DeviceInfo? SelectedDevice => Devices.FirstOrDefault(d => d.DeviceId == SelectedDeviceId);
    public string SelectedDeviceTitle => $"通道在线状态 - AI{SelectedDeviceId}";

    public MainWindowViewModel()
    {
        _bus = new DataBus();
        _table = new StreamTable(_bus);
        
        _algo = new MovingAverageAlgorithm(_maWindow);
        // 将当前算法配置窗口应用到所有曲线视图的绘制平滑
        SkiaMultiChannelView.SetGlobalMovingAverage(true, _maWindow);
        _onlineChannelManager = new OnlineChannelManager();

        for (int d = 1; d <= 64; d++)
        {
            for (int c = 1; c <= 64; c++)
            {
                int id = d * 100 + c;
                var ch = _table.EnsureChannel(id, "CH");
                Channels.Add(ch);
            }
        }

        BuildDevices();
        EnsureDeviceChannelStatuses($"AI{SelectedDeviceId:D2}");

        // 同步Channels初始在线状态到管理器的默认集合
        foreach (var channel in Channels)
        {
            channel.Online = _onlineChannelManager.IsChannelOnline(channel.ChannelId);
        }
        OnPropertyChanged(nameof(OnlineChannelStatus));

        // 监听在线通道变化事件
        _onlineChannelManager.OnlineChannelsChanged += OnOnlineChannelsChanged;
        
        // 启动通道计时器，每秒更新一次在线时长
        _channelTimeUpdateTimer = new System.Timers.Timer(1000); // 1秒
        _channelTimeUpdateTimer.Elapsed += (s, e) =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                foreach (var ch in DeviceChannels)
                {
                    ch.UpdateOnlineTime();
                }
            });
        };
        _channelTimeUpdateTimer.Start();

        // 创建TCP驱动管理器，传入数据总线和流表       
        _tcpDriverManager = new TcpDriverManager(_bus, _table, OnTcpStatusChanged);
        _tcpDriverManager.VerifiedChanged += v => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            IsDataVerified = v;
            if (!v)
            {
                foreach (var c in Channels) c.Online = false;
                foreach (var dev in Devices)
                {
                    dev.OnlineChannelCount = 0;
                    dev.Online = false;
                }
                UpdateDeviceChannels();
            }
            if (v)
            {
                var dev = Devices.FirstOrDefault(d => d.DeviceId == SelectedDeviceId);
                if (dev != null) dev.Online = true;
                UpdateDeviceChannels();
            }
        });
        _tcpDriverManager.ActivityChanged += a => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            IsDataActive = a;
            if (!a)
            {
                foreach (var c in Channels) c.Online = false;
                foreach (var dev in Devices)
                {
                    dev.OnlineChannelCount = 0;
                    dev.Online = false;
                }
                UpdateDeviceChannels();
            }
        });

        // 同步在线通道与数据总线（连接成功后由数据到达驱动）
        _bus.ChannelAdded += (_, ch) => { };
        _bus.ChannelRemoved += (_, ch) => { };
        _bus.DataUpdated += (_, e) =>
        {
            if (IsTcpConnected && IsDataVerified && IsDataActive)
            {
                var ci = Channels.FirstOrDefault(c => c.ChannelId == e.ChannelId);
                if (ci != null) ci.Online = true;
                _onlineChannelManager.SetChannelOnline(e.ChannelId, true);
                foreach (var dev in Devices)
                {
                    int cnt = dev.Channels.Count(c => c.Online);
                    dev.OnlineChannelCount = cnt;
                    dev.Online = cnt > 0;
                }
                OnPropertyChanged(nameof(OnlineChannelStatus));
                UpdateDeviceChannels();
            }
        };

        //命令初始化
        ApplyAlgoCommand = new RelayCommand(ApplyAlgo);
        ConnectTcpCommand = new RelayCommand(ConnectTcp, () => !IsTcpConnected);
        DisconnectTcpCommand = new RelayCommand(DisconnectTcp, () => IsTcpConnected);
        SendTestPacketCommand = new RelayCommand(SendTestPacket, () => _tcpDriverManager.IsConnected);
        StartLocalServerCommand = new RelayCommand(StartLocalServer);
        StopLocalServerCommand = new RelayCommand(StopLocalServer);

        SetAllOnlineCommand = new RelayCommand(SetAllOnline);
        SetAllOfflineCommand = new RelayCommand(SetAllOffline);
        SetCh1To32OnlineCommand = new RelayCommand(SetCh1To32Online);
        SetCh33To64OnlineCommand = new RelayCommand(SetCh33To64Online);

        // 采样频率调节命令初始化
        SampleRateChangedCommand = new RelayCommand<int>(OnSampleRateChangedCommand);
        SetSelectedDeviceCommand = new RelayCommand<int>(id =>
        {
            SelectedDeviceId = Math.Clamp(id, 1, 64);
            EnsureDeviceChannelStatuses($"AI{SelectedDeviceId:D2}");
            UpdateDeviceChannels();
            OnPropertyChanged(nameof(SelectedDevice));
            OnPropertyChanged(nameof(SelectedDeviceTitle));
        });

        // 存储命令初始化
        StartStorageCommand = new AsyncRelayCommand(StartStorageAsync, () => !StorageEnabled);
        StopStorageCommand = new RelayCommand(StopStorage, () => StorageEnabled);
        // 新增命令初始化
        RefreshRecentFilesCommand = new RelayCommand(RefreshRecentFiles);
        OpenOutputFolderCommand = new RelayCommand(OpenOutputFolder);
        TestReadSelectedFileCommand = new RelayCommand(TestReadSelectedFile, () => !string.IsNullOrEmpty(SelectedTdmsFile));

        // 运行时诊断：输出 TDMS 原生库可用性
        try
        {
            var tdmsAvail = DH.Client.App.Services.Storage.TdmsNative.IsAvailable;
            Console.WriteLine($"[TDMS] nilibddc.dll available: {tdmsAvail}");
            if (!tdmsAvail)
            {
                StorageStatusMessage = "TDMS库未检测到，存储不可用（请放置 nilibddc.dll 到应用目录或配置 PATH）";
            }
            else
            {
                StorageStatusMessage = "TDMS库已检测到（写入将生成 .tdms）";
            }
        }
        catch { /* ignore */ }
    }

    private void BuildDevices()
    {
        Devices.Clear();
        int deviceCount = 64;
        int channelsPerDevice = 64;
        for (int d = 1; d <= deviceCount; d++)
        {
            var dev = new DeviceInfo { DeviceId = d };
            for (int idx = 1; idx <= channelsPerDevice; idx++)
            {
                int id = d * 100 + idx;
                var ch = Channels.FirstOrDefault(c => c.ChannelId == id);
                if (ch != null)
                {
                    dev.Channels.Add(ch);
                }
            }
            dev.OnlineChannelCount = dev.Channels.Count(c => c.Online);
            dev.Online = dev.OnlineChannelCount > 0;
            Devices.Add(dev);
        }
    }

    private static int MapPortToDevice(int port)
    {
        int basePort = 4008;
        int dev = port - basePort + 1;
        if (dev < 1) dev = 1;
        if (dev > 64) dev = 64;
        return dev;
    }

    private void OnTcpStatusChanged(bool isConnected, string status)
    {
        Console.WriteLine($"TCP状态更新: {status}, 连接: {isConnected}");
        // 确保在UI线程上更新属性
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            IsTcpConnected = isConnected;
            TcpConnectionStatus = status;

            if (!isConnected)
            {
                IsDataVerified = false;
                IsDataActive = false;
            }

            // 断开连接时清空在线通道，避免离线显示曲线
            if (!isConnected)
            {
                _onlineChannelManager.SetOnlineChannels(Array.Empty<int>());
            }

            // 通知命令的可执行状态变化
            (ConnectTcpCommand as RelayCommand)?.NotifyCanExecuteChanged();
            (DisconnectTcpCommand as RelayCommand)?.NotifyCanExecuteChanged();

            Console.WriteLine($"TCP状态更新: {status}, 连接: {isConnected}");
        });
    }

    private void ConnectTcp()
    {
        if (int.TryParse(TcpServerPort, out var port))
        {
            SelectedDeviceId = MapPortToDevice(port);
            _tcpDriverManager.Connect(TcpServerIp, port);
            OnPropertyChanged(nameof(SelectedDevice));
            OnPropertyChanged(nameof(SelectedDeviceTitle));
        }
    }

    private void DisconnectTcp()
    {
        Console.WriteLine("[MainWindowViewModel] TCP disconnected 1111 ");
        _tcpDriverManager.Disconnect();
        Console.WriteLine("[MainWindowViewModel] TCP disconnected 2222");
        var dev = Devices.FirstOrDefault(d => d.DeviceId == SelectedDeviceId);
        if (dev != null) dev.Online = false;
    }

    private void SendTestPacket()
    {
        if (!_tcpDriverManager.IsConnected) return;
        int pktCount = 128;
        var ch1 = Enumerable.Range(0, pktCount).Select(i => (float)Math.Sin(2 * Math.PI * i / pktCount)).ToArray();
        var ch2 = Enumerable.Range(0, pktCount).Select(i => (float)Math.Cos(2 * Math.PI * i / pktCount)).ToArray();
        var channels = new[] { ch1, ch2 };
        var names = new[] { "AI1-01,mV", "AI1-02,mV" };
        _tcpDriverManager.SendTimeSeriesPacket((ulong)pktCount, channels, names, DateTime.UtcNow);
    }

    private void StartLocalServer()
    {
        if (_localServer != null) return;
        if (!int.TryParse(TcpServerPort, out var port)) return;
        _localServer = new LocalTestServer("127.0.0.1", port);
        _localServer.Start();
    }

    private void StopLocalServer()
    {
        _localServer?.Stop();
        _localServer = null;
    }

    

    private void ApplyAlgo()
    {
        _algo = new MovingAverageAlgorithm(MaWindow);
        // 同步到曲线视图的全局可视化移动平均设置
        SkiaMultiChannelView.SetGlobalMovingAverage(true, MaWindow);
        Console.WriteLine($"[MainWindowViewModel] Algorithm applied with window size: {MaWindow}");
    }

    private void OnOnlineChannelsChanged(object sender, OnlineChannelsChangedEventArgs e)
    {
        // 事件可能来自后台线程，调度到UI线程更新绑定
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var set = new HashSet<int>(e.OnlineChannels);
            foreach (var channel in Channels)
            {
                channel.Online = set.Contains(channel.ChannelId);
            }
            foreach (var dev in Devices)
            {
                int cnt = dev.Channels.Count(c => c.Online);
                dev.OnlineChannelCount = cnt;
                dev.Online = cnt > 0;
            }
            
            OnPropertyChanged(nameof(OnlineChannelStatus));
            UpdateDeviceChannels();
        });
    }

    public class DeviceInfo : ObservableObject
    {
        public int DeviceId { get; init; }
        public ObservableCollection<ChannelInfo> Channels { get; } = new();
        private bool _online;
        public bool Online { get => _online; set => SetProperty(ref _online, value); }
        private int _onlineChannelCount;
        public int OnlineChannelCount { get => _onlineChannelCount; set => SetProperty(ref _onlineChannelCount, value); }
    }

    public class ChannelStatus : ObservableObject
    {
        public string DeviceId { get; set; } = string.Empty;
        public int ChannelNumber { get; set; }
        private bool _isOnline;
        public bool IsOnline 
        { 
            get => _isOnline; 
            set 
            {
                if (SetProperty(ref _isOnline, value))
                {
                    if (value && !_onlineStartTime.HasValue)
                    {
                        // 变为在线状态，开始计时
                        _onlineStartTime = DateTimeOffset.UtcNow;
                        OnPropertyChanged(nameof(OnlineTimeText));
                    }
                    else if (!value)
                    {
                        // 变为离线状态，重置计时
                        _onlineStartTime = null;
                        OnPropertyChanged(nameof(OnlineTimeText));
                    }
                }
            }
        }
        private DateTimeOffset _lastActiveTime;
        public DateTimeOffset LastActiveTime { get => _lastActiveTime; set => SetProperty(ref _lastActiveTime, value); }
        
        // 在线开始时间
        private DateTimeOffset? _onlineStartTime;
        
        // 计算在线时长文本（格式：HH:MM:SS）
        public string OnlineTimeText
        {
            get
            {
                if (_isOnline && _onlineStartTime.HasValue)
                {
                    var duration = DateTimeOffset.UtcNow - _onlineStartTime.Value;
                    return $"{(int)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}";
                }
                return "00:00:00";
            }
        }
        
        // 更新在线时长显示（由外部定时器调用）
        public void UpdateOnlineTime()
        {
            if (_isOnline && _onlineStartTime.HasValue)
            {
                OnPropertyChanged(nameof(OnlineTimeText));
            }
        }
    }

    private void EnsureDeviceChannelStatuses(string deviceId)
    {
        if (DeviceChannels.Count != 64 || DeviceChannels.FirstOrDefault()?.DeviceId != deviceId)
        {
            DeviceChannels.Clear();
            for (int i = 1; i <= 64; i++)
            {
                DeviceChannels.Add(new ChannelStatus { DeviceId = deviceId, ChannelNumber = i, IsOnline = false, LastActiveTime = DateTimeOffset.MinValue });
            }
        }
    }

    private void UpdateDeviceChannels()
    {
        try
        {
            var devIdText = $"AI{SelectedDeviceId:D2}";
            EnsureDeviceChannelStatuses(devIdText);
            var access = _tcpDriverManager.GetChannelAccessTimes();
            var now = DateTimeOffset.UtcNow;
            var deviceChannels = access
                .Select(kv =>
                {
                    var parsed = ChannelIdentifierExtensions.ParseCanonicalKey(kv.Key);
                    if (!parsed.HasValue || parsed.Value.DeviceId != devIdText) return ((int, DateTimeOffset)?)null;
                    return (parsed.Value.ChannelNumber, kv.Value);
                })
                .Where(x => x.HasValue)
                .Select(x => x!.Value)
                .ToList();

            foreach (var ch in DeviceChannels)
            {
                var found = deviceChannels.FirstOrDefault(dc => dc.Item1 == ch.ChannelNumber);
                if (found != default)
                {
                    ch.LastActiveTime = found.Item2;
                    ch.IsOnline = (now - found.Item2).TotalSeconds < 5;
                }
                else
                {
                    ch.IsOnline = false;
                }
            }

            OnlineChannels.Clear();
            foreach (var ch in DeviceChannels.Where(c => c.IsOnline)) OnlineChannels.Add(ch);

            // 更新所有设备的在线统计
            var parsedAll = access
                .Select(kv => ChannelIdentifierExtensions.ParseCanonicalKey(kv.Key))
                .Where(p => p.HasValue)
                .Select(p => p!.Value)
                .ToList();
            var groups = parsedAll.GroupBy(p => p.DeviceId);
            foreach (var g in groups)
            {
                int devNum = int.TryParse(new string(g.Key.Where(char.IsDigit).ToArray()), out var n) ? n : 0;
                var devInfo = Devices.FirstOrDefault(d => d.DeviceId == devNum);
                if (devInfo != null)
                {
                    // 在线判断：5秒内活跃计数
                    int cnt = g.Count(x => (now - access[$"{GetEndpointText()}/{g.Key}/CH{x.ChannelNumber:D2}"]).TotalSeconds < 5);
                    devInfo.OnlineChannelCount = cnt;
                    devInfo.Online = cnt > 0;
                }
            }
        }
        catch { /* ignore */ }
    }

    private string GetEndpointText()
    {
        try
        {
            var ip = IPAddress.Parse(TcpServerIp);
            if (int.TryParse(TcpServerPort, out var port))
            {
                var ep = new IPEndPoint(ip, port);
                return ep.ToString();
            }
        }
        catch { }
        return "127.0.0.1:0";
    }

    // 批量通道管理方法
    private void SetAllOnline()
    {
        var dev = Devices.FirstOrDefault(d => d.DeviceId == SelectedDeviceId);
        if (dev != null)
        {
            foreach (var channel in dev.Channels)
            {
                channel.Online = true;
                _onlineChannelManager.SetChannelOnline(channel.ChannelId, true);
            }
        }
        OnPropertyChanged(nameof(OnlineChannelStatus));
    }
    
    private void SetAllOffline()
    {
        var dev = Devices.FirstOrDefault(d => d.DeviceId == SelectedDeviceId);
        if (dev != null)
        {
            foreach (var channel in dev.Channels)
            {
                channel.Online = false;
                _onlineChannelManager.SetChannelOnline(channel.ChannelId, false);
            }
        }
        OnPropertyChanged(nameof(OnlineChannelStatus));
    }
    
    private void SetCh1To32Online()
    {
        var devId = SelectedDeviceId;
        for (int i = 1; i <= 32; i++)
        {
            var channel = Channels.FirstOrDefault(c => c.ChannelId == devId * 100 + i);
            if (channel != null)
            {
                channel.Online = true;
                _onlineChannelManager.SetChannelOnline(channel.ChannelId, true);
            }
        }
        for (int i = 33; i <= 64; i++)
        {
            var channel = Channels.FirstOrDefault(c => c.ChannelId == devId * 100 + i);
            if (channel != null)
            {
                channel.Online = false;
                _onlineChannelManager.SetChannelOnline(channel.ChannelId, false);
            }
        }
        OnPropertyChanged(nameof(OnlineChannelStatus));
    }
    
    private void SetCh33To64Online()
    {
        var devId = SelectedDeviceId;
        for (int i = 1; i <= 32; i++)
        {
            var channel = Channels.FirstOrDefault(c => c.ChannelId == devId * 100 + i);
            if (channel != null)
            {
                channel.Online = false;
                _onlineChannelManager.SetChannelOnline(channel.ChannelId, false);
            }
        }
        for (int i = 33; i <= 64; i++)
        {
            var channel = Channels.FirstOrDefault(c => c.ChannelId == devId * 100 + i);
            if (channel != null)
            {
                channel.Online = true;
                _onlineChannelManager.SetChannelOnline(channel.ChannelId, true);
            }
        }
        OnPropertyChanged(nameof(OnlineChannelStatus));
    }

    // 公开在线通道管理器，供UI绑定
    public OnlineChannelManager OnlineChannelManager => _onlineChannelManager;
    
    // 采样频率变更事件
    public event EventHandler<int>? SampleRateChanged;

    // 存储控制方法
    // 解析存储路径：绝对路径直接返回；相对路径相对于仓库根（包含 DH.sln）
    private static string ResolveStoragePath(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                var root = GetRepoRoot() ?? Environment.CurrentDirectory;
                return Path.Combine(root, "data");
            }
            if (Path.IsPathRooted(path)) return path;
            var baseDir = GetRepoRoot() ?? Environment.CurrentDirectory;
            return Path.GetFullPath(Path.Combine(baseDir, path));
        }
        catch
        {
            return Path.GetFullPath(path);
        }
    }

    private static string? GetRepoRoot()
    {
        try
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var sln = Path.Combine(dir.FullName, "DH.sln");
                if (File.Exists(sln)) return dir.FullName;
                dir = dir.Parent;
            }
        }
        catch { }
        return null;
    }

    private async Task StartStorageAsync()
    {
        if (StorageEnabled) return;
        var basePath = ResolveStoragePath(StoragePath);
        Directory.CreateDirectory(basePath);
        _storage = StorageMode == StorageModeOption.SingleFile
            ? new TdmsSingleFileStorage() as ITdmsStorage
            : new TdmsPerChannelStorage() as ITdmsStorage;
        var channelIds = Channels.Select(c => c.ChannelId).ToArray();
        await Task.Run(() =>
        {
            try
            {
                _storage!.Start(basePath, channelIds, StorageSessionName, SampleRate, EnableLZ4Compression);
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    _bus.DataUpdated += OnDataUpdatedForStorage;
                    StorageEnabled = true;
                    var compressionStatus = EnableLZ4Compression ? "，LZ4压缩已启用" : "";
                    StorageStatusMessage = $"写入已开始（{(StorageMode == StorageModeOption.SingleFile ? "单文件" : "多文件/每通道")}{compressionStatus}），目录：{basePath}";
                    (StartStorageCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                    (StopStorageCommand as RelayCommand)?.NotifyCanExecuteChanged();
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Storage] Start failed: {ex.Message}");
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    _storage = null;
                    StorageEnabled = false;
                    StorageStatusMessage = $"写入启动失败: {ex.Message}";
                    (StartStorageCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                    (StopStorageCommand as RelayCommand)?.NotifyCanExecuteChanged();
                });
            }
        });
    }

    private void StopStorage()
    {
        if (!StorageEnabled) return;
        _bus.DataUpdated -= OnDataUpdatedForStorage;
        try 
        { 
            _storage?.Flush(); 
            _storage?.Stop();
            _storage?.Dispose(); // 确保释放所有资源
        }
        finally 
        { 
            _storage = null; 
            StorageEnabled = false; 
        }
        StorageStatusMessage = "写入已停止";
        RefreshRecentFiles();
        (StartStorageCommand as RelayCommand)?.NotifyCanExecuteChanged();
        (StopStorageCommand as RelayCommand)?.NotifyCanExecuteChanged();
    }

    private void OnDataUpdatedForStorage(object? sender, DataUpdateEventArgs e)
    {
        if (!_onlineChannelManager.IsChannelOnline(e.ChannelId)) return;
        var list = e.Data;
        if (list == null || list.Count == 0) return;
        var arr = new double[list.Count];
        for (int i = 0; i < list.Count; i++) arr[i] = list[i].Y;
        _storage?.Write(e.ChannelId, arr);
    }

    partial void OnStorageModeIndexChanged(int value)
    {
        StorageMode = value == 0 ? StorageModeOption.SingleFile : StorageModeOption.PerChannel;
    }

    partial void OnStorageModeChanged(StorageModeOption value)
    {
        StorageModeIndex = value == StorageModeOption.SingleFile ? 0 : 1;
    }
    
    partial void OnStorageEnabledChanged(bool value)
    {
        // 当存储状态改变时，通知命令重新评估可用性
        (StartStorageCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        (StopStorageCommand as RelayCommand)?.NotifyCanExecuteChanged();
    }

    private void RefreshRecentFiles()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(StoragePath)) return;
            var path = ResolveStoragePath(StoragePath);
            Directory.CreateDirectory(path);
            var tdmsFiles = Directory.EnumerateFiles(path, "*.tdms", SearchOption.TopDirectoryOnly);
            var tdmFiles = Directory.EnumerateFiles(path, "*.tdm", SearchOption.TopDirectoryOnly);
            var binFiles = Directory.EnumerateFiles(path, "*.bin", SearchOption.TopDirectoryOnly);
            // 也收集公共文档下的 TDMS/TDM（ASCII 路径回退时产生）
            var altBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "DH", "TDMS");
            var altTdmsFiles = Directory.Exists(altBase)
                ? Directory.EnumerateFiles(altBase, "*.tdms", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();
            var altTdmFiles = Directory.Exists(altBase)
                ? Directory.EnumerateFiles(altBase, "*.tdm", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();
            var files = tdmsFiles.Concat(tdmFiles).Concat(binFiles).Concat(altTdmsFiles).Concat(altTdmFiles)
                .Select(fp => new FileInfo(fp))
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .Take(10)
                .Select(fi => fi.FullName)
                .ToArray();
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                RecentTdmsFiles.Clear();
                foreach (var f in files) RecentTdmsFiles.Add(f);
            });
        }
        catch (Exception ex)
        {
            StorageStatusMessage = $"刷新列表失败: {ex.Message}";
        }
    }

    private void OpenOutputFolder()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(StoragePath)) return;
            var fullPath = ResolveStoragePath(StoragePath);
            Directory.CreateDirectory(fullPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{fullPath}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            StorageStatusMessage = $"打开目录失败: {ex.Message}";
        }
    }

    private void TestReadSelectedFile()
    {
        var fp = SelectedTdmsFile;
        if (string.IsNullOrEmpty(fp)) return;
        try
        {
            var map = TdmsReaderUtil.ListGroupsAndChannels(fp);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"文件: {Path.GetFileName(fp)}");
            foreach (var kv in map)
            {
                sb.AppendLine($"组: {kv.Key} 通道: {string.Join(", ", kv.Value)}");
            }
            var g = map.Keys.FirstOrDefault();
            var ch = g != null ? map[g].FirstOrDefault() : null;
            if (g != null && ch != null)
            {
                var data = TdmsReaderUtil.ReadChannelData(fp, g, ch);
                var sample = string.Join(", ", data.Take(10).Select(v => v.ToString("F3")));
                sb.AppendLine($"示例({g}/{ch}): {sample}");
            }
            TdmsReadPreview = sb.ToString();
        }
        catch (Exception ex)
        {
            TdmsReadPreview = $"读取失败: {ex.Message}";
        }
    }

    partial void OnSelectedTdmsFileChanged(string? value)
    {
        (TestReadSelectedFileCommand as RelayCommand)?.NotifyCanExecuteChanged();
    }

    private void OnSampleRateChangedCommand(int newSampleRate)
    {
        // 确保采样频率在合理范围内 (100-10000 Hz)
        if (newSampleRate < 100 || newSampleRate > 10000)
            return;

        SampleRate = newSampleRate;
        Console.WriteLine($"[MainWindowViewModel] Sample rate changed to: {SampleRate} Hz");
        
        // 通知所有曲线面板更新采样频率
        UpdateAllCurvePanelsSampleRate();
        
        // 如果模拟数据正在运行，重启它以应用新的采样频率
        
    }
    
    // 更新所有曲线面板的采样频率
    private void UpdateAllCurvePanelsSampleRate()
    {
        // 这个方法将在主窗口中实现，通过事件或消息机制通知所有CurvePanel
        SampleRateChanged?.Invoke(this, SampleRate);
    }

    partial void OnSelectedDeviceIdChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedDevice));
        OnPropertyChanged(nameof(SelectedDeviceTitle));
    }

    private sealed class LocalTestServer
    {
        private readonly string _ip;
        private readonly int _port;
        private TcpListener? _listener;
        private Thread? _thread;
        private CancellationTokenSource? _cts;
        public LocalTestServer(string ip, int port) { _ip = ip; _port = port; }
        public void Start()
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Parse(_ip), _port);
            _listener.Start();
            _thread = new Thread(() => Run(_cts.Token)) { IsBackground = true };
            _thread.Start();
        }
        public void Stop()
        {
            _cts?.Cancel();
            try { _thread?.Join(500); } catch { }
            _listener?.Stop();
            _thread = null;
            _listener = null;
            _cts = null;
        }
        private void Run(CancellationToken ct)
        {
            using var client = _listener!.AcceptTcpClient();
            using var stream = client.GetStream();
            int pktCount = 128;
            var names = new[] { "AI1-01,mV", "AI1-02,mV" };
            var rand = new Random();
            ulong total = 0;
            while (!ct.IsCancellationRequested)
            {
                var ch1 = Enumerable.Range(0, pktCount).Select(i => (float)Math.Sin(2 * Math.PI * i / pktCount)).ToArray();
                var ch2 = Enumerable.Range(0, pktCount).Select(i => (float)(Math.Cos(2 * Math.PI * i / pktCount) + 0.05 * (rand.NextDouble() - 0.5))).ToArray();
                var packet = BuildPacket(total, new[] { ch1, ch2 }, names, DateTime.UtcNow);
                stream.Write(packet, 0, packet.Length);
                total += (ulong)pktCount;
                Thread.Sleep(50);
            }
        }
        private static byte[] BuildPacket(ulong total, float[][] channels, string[] channelNames, DateTime timestampUtc)
        {
            int chCount = channels.Length;
            int pktCount = channels[0].Length;
            var payload = new List<byte>();
            void WLE(byte[] b) { if (!BitConverter.IsLittleEndian) Array.Reverse(b); payload.AddRange(b); }
            WLE(BitConverter.GetBytes(total));
            WLE(BitConverter.GetBytes((uint)pktCount));
            WLE(BitConverter.GetBytes((uint)chCount));
            for (int p = 0; p < pktCount; p++) for (int c = 0; c < chCount; c++) WLE(BitConverter.GetBytes(channels[c][p]));
            var namesStr = string.Join("|", channelNames);
            var nameBytes = Encoding.ASCII.GetBytes(namesStr);
            WLE(BitConverter.GetBytes((uint)nameBytes.Length));
            payload.AddRange(nameBytes);
            var dto = new DateTimeOffset(timestampUtc.Kind == DateTimeKind.Utc ? timestampUtc : timestampUtc.ToUniversalTime());
            ulong epochSec = (ulong)dto.ToUnixTimeSeconds();
            long ticksInSec = timestampUtc.Ticks % TimeSpan.TicksPerSecond;
            uint usec = (uint)(ticksInSec / 10);
            WLE(BitConverter.GetBytes(epochSec));
            WLE(BitConverter.GetBytes(usec));
            uint magic = 0x55AAAA55;
            uint cmd = 0x7C;
            uint len = (uint)payload.Count;
            var packet = new List<byte>(12 + payload.Count);
            void WH(byte[] b) { if (!BitConverter.IsLittleEndian) Array.Reverse(b); packet.AddRange(b); }
            WH(BitConverter.GetBytes(magic));
            WH(BitConverter.GetBytes(cmd));
            WH(BitConverter.GetBytes(len));
            packet.AddRange(payload);
            return packet.ToArray();
        }
    }
    
    // 清理资源（当窗口关闭时调用）
    public void Cleanup()
    {
        _channelTimeUpdateTimer?.Stop();
        _channelTimeUpdateTimer?.Dispose();
        _channelTimeUpdateTimer = null;
    }
}