using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using DH.Client.App.Data;

namespace DH.Client.App.Views
{
    public partial class ChannelSelector : UserControl
    {
        private ObservableCollection<ChannelItem> _allChannels;
        private ObservableCollection<ChannelItem> _filteredChannels;
        private Data.DataBus? _dataBus;
        private OnlineChannelManager _onlineChannelManager;
        private bool _handlersHooked;

        public ChannelSelector()
        {
            InitializeComponent();
            InitializeChannels();
            SetupEventHandlers(); // 确保按钮事件已绑定
        }
        
        // 设置在线通道管理器
        public void SetOnlineChannelManager(OnlineChannelManager onlineChannelManager)
        {
            if (_onlineChannelManager != null)
            {
                _onlineChannelManager.OnlineChannelsChanged -= OnOnlineChannelsChanged;
            }
            
            _onlineChannelManager = onlineChannelManager;
            
            if (_onlineChannelManager != null)
            {
                _onlineChannelManager.OnlineChannelsChanged += OnOnlineChannelsChanged;
                
                // 初始化通道在线状态
                foreach (var channel in _allChannels)
                {
                    channel.IsOnline = _onlineChannelManager.IsChannelOnline(channel.ChannelId);
                }
                
                // 新设计：自动选择所有在线通道（默认全选）
                AutoSelectOnlineChannels();
                
                UpdateOnlineStatusText();
                SetupEventHandlers();
            }
        }

        // 选中通道变化事件
        public event EventHandler<SelectedChannelsChangedEventArgs>? SelectedChannelsChanged;

        // 获取选中的通道ID列表
        public List<int> GetSelectedChannels()
        {
            return _allChannels.Where(c => c.IsSelected).Select(c => c.ChannelId).ToList();
        }

        // 设置选中的通道
        public void SetSelectedChannels(IEnumerable<int> channelIds)
        {
            var selectedSet = new HashSet<int>(channelIds);
            
            foreach (var channel in _allChannels)
            {
                channel.IsSelected = selectedSet.Contains(channel.ChannelId);
            }
            
            UpdateStatusText();
            OnSelectedChannelsChanged();
        }

        public void AttachDataBus(Data.DataBus dataBus)
        {
            _dataBus = dataBus;
            _dataBus.ChannelAdded += OnChannelAdded;
            _dataBus.ChannelRemoved += OnChannelRemoved;
        }

        private void InitializeChannels()
        {
            _allChannels = new ObservableCollection<ChannelItem>();
            _filteredChannels = new ObservableCollection<ChannelItem>();
            ChannelList.ItemsSource = _filteredChannels;
            UpdateStatusText();
        }

        private void SetupEventHandlers()
        {
            if (_handlersHooked) return; // 避免重复绑定
            _handlersHooked = true;
            // 视图通道选择按钮
            ViewSelectAllButton.Click += OnViewSelectAllClick;
            ViewClearAllButton.Click += OnViewClearAllClick;
            ViewInvertButton.Click += OnViewInvertClick;
            SearchBox.TextChanged += OnSearchTextChanged;
        }

        private void OnChannelItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ChannelItem.IsSelected))
            {
                UpdateStatusText();
                OnSelectedChannelsChanged();
            }
        }

        private void OnOnlineChannelsChanged(object? sender, OnlineChannelsChangedEventArgs e)
        {
            // 将更新调度到UI线程，避免跨线程更新控件导致崩溃
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var channel in _allChannels)
                {
                    channel.IsOnline = e.OnlineChannels.Contains(channel.ChannelId);
                }
                
                UpdateOnlineStatusText();
                UpdateStatusText();
                // 在线状态变化后，自动全选在线通道
                AutoSelectOnlineChannels();
            });
        }
        
        private void OnChannelAdded(object? sender, int channelId)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_allChannels.All(c => c.ChannelId != channelId))
                {
                    var ci = new ChannelItem(channelId);
                    // 新加入的通道默认选中
                    ci.IsSelected = true;
                    ci.PropertyChanged += OnChannelItemPropertyChanged;
                    _allChannels.Add(ci);
                    _filteredChannels.Add(ci);
                }
                UpdateOnlineStatusText();
                UpdateStatusText();
            });
        }

        private void OnChannelRemoved(object? sender, int channelId)
        {
            Dispatcher.UIThread.Post(() =>
            {
                var ci = _allChannels.FirstOrDefault(c => c.ChannelId == channelId);
                if (ci != null)
                {
                    _allChannels.Remove(ci);
                    _filteredChannels.Remove(ci);
                }
                UpdateOnlineStatusText();
                UpdateStatusText();
            });
        }

        private void UpdateOnlineStatusText()
        {
            if (_onlineChannelManager != null)
            {
                var onlineCount = _allChannels.Count(c => c.IsOnline);
                var total = _allChannels.Count;
                OnlineStatusText.Text = $"在线通道: {onlineCount}/{total}";
            }
        }

        // 视图通道选择事件处理
        private void OnViewSelectAllClick(object? sender, RoutedEventArgs e)
        {
            foreach (var channel in _filteredChannels.Where(c => c.IsOnline))
            {
                channel.IsSelected = true;
            }
        }

        private void OnViewClearAllClick(object? sender, RoutedEventArgs e)
        {
            foreach (var channel in _filteredChannels)
            {
                channel.IsSelected = false;
            }
        }

        private void OnViewInvertClick(object? sender, RoutedEventArgs e)
        {
            foreach (var channel in _filteredChannels.Where(c => c.IsOnline))
            {
                channel.IsSelected = !channel.IsSelected;
            }
        }

        private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
        {
            var searchText = SearchBox.Text?.Trim().ToLower() ?? "";
            
            _filteredChannels.Clear();
            
            var filtered = string.IsNullOrEmpty(searchText) 
                ? _allChannels 
                : _allChannels.Where(c => c.ChannelId.ToString().Contains(searchText));
            
            foreach (var channel in filtered)
            {
                _filteredChannels.Add(channel);
            }
        }

        private void UpdateStatusText()
        {
            var selectedCount = _allChannels.Count(c => c.IsSelected);
            var total = _allChannels.Count;
            ViewStatusText.Text = $"已选择视图通道: {selectedCount} / {total}";
        }

        private void OnSelectedChannelsChanged()
        {
            var selectedChannels = GetSelectedChannels();
            SelectedChannelsChanged?.Invoke(this, new SelectedChannelsChangedEventArgs(selectedChannels));
        }
        
        // 新增方法：自动选择所有在线通道（默认全选）
        private void AutoSelectOnlineChannels()
        {
            foreach (var channel in _allChannels)
            {
                if (channel.IsOnline)
                {
                    channel.IsSelected = true;
                }
            }
            UpdateStatusText();
            OnSelectedChannelsChanged();
        }
    }

    // 通道项数据模型
    public class ChannelItem : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _isOnline = true; // 默认在线

        public ChannelItem(int channelId)
        {
            ChannelId = channelId;
        }

        public int ChannelId { get; }
        
        public string DisplayText => $"通道 {ChannelId}";

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }
        }

        public bool IsOnline
        {
            get => _isOnline;
            set
            {
                if (_isOnline != value)
                {
                    _isOnline = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOnline)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TextBrush)));
                }
            }
        }

        public IBrush TextBrush => IsOnline ? Brushes.White : Brushes.Gray;

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    // 选中通道变化事件参数
    public class SelectedChannelsChangedEventArgs : EventArgs
    {
        public SelectedChannelsChangedEventArgs(List<int> selectedChannels)
        {
            SelectedChannels = selectedChannels;
        }

        public List<int> SelectedChannels { get; }
    }
}