using System;
using System.Collections.Generic;

namespace DH.Client.App.Services.Storage
{
    public interface ITdmsStorage : IDisposable
    {
        // 初始化并打开存储（创建文件/通道等）
        void Start(string basePath, IEnumerable<int> channelIds, string sessionName, double sampleRateHz, bool enableCompression = false);
        
        // 写入一批采样点（实时追加）
        void Write(int channelId, ReadOnlySpan<double> samples);
        
        // 刷盘
        void Flush();
        
        // 停止并关闭存储
        void Stop();
    }
}