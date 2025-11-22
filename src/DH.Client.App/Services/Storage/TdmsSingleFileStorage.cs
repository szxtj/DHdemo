using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using K4os.Compression.LZ4;

namespace DH.Client.App.Services.Storage
{
    // TDMS 单文件写入：有 NI DLL 时使用原生 TDMS；否则退化为 Binary 单文件
    public class TdmsSingleFileStorage : ITdmsStorage
    {
        private IntPtr _file = IntPtr.Zero;
        private IntPtr _group = IntPtr.Zero;
        private readonly Dictionary<int, IntPtr> _channels = new();
        // private readonly BinarySingleFileStorage _fallback = new(); // removed BIN fallback
        private bool _useTdms;
        private bool _started;
        private string? _path;
        private bool _enableCompression; // LZ4压缩开关
        // TDMS性能优化：按通道缓冲批量写入，减少原生调用次数
        private readonly Dictionary<int, List<double>> _buffers = new();
        private const int BatchSize = 4096;
        
        // 记录每个通道已写入的总样本数，用于计算 wf_start_offset
        private readonly Dictionary<int, long> _totalSamplesWritten = new();

        private double _incrementSeconds = 0.001; // 默认 1kHz

        public void Start(string basePath, IEnumerable<int> channelIds, string sessionName, double sampleRateHz, bool enableCompression = false)
        {
            Directory.CreateDirectory(basePath);
            _useTdms = TdmsNative.IsAvailable;
            _enableCompression = enableCompression;
            if (!_useTdms)
            {
                throw new InvalidOperationException("TDMS库未检测到，无法写入。请将 nilibddc.dll 放置到应用目录或配置 PATH。");
            }

            if (sampleRateHz > 0)
            {
                _incrementSeconds = 1.0 / sampleRateHz;
            }

            // 清理会话名，避免无效文件名字符；并确保目标文件路径唯一/可写
            var safeName = SanitizeName(sessionName);
            _path = Path.Combine(basePath, $"{safeName}.tdms");
            if (File.Exists(_path))
            {
                try { File.Delete(_path); }
                catch { _path = Path.Combine(basePath, $"{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.tdms"); }
            }
            // 清理可能残留的索引文件，避免 USI 认为存储“已存在/损坏”导致 -6211
            var idx = _path + "_index";
            if (File.Exists(idx)) { try { File.Delete(idx); } catch { /* ignore */ } }
            var err = TdmsNative.DDC_CreateFile(_path, "TDMS", SanitizeAscii(safeName), "", SanitizeAscii(safeName), "DH", ref _file);
            if (err != 0)
            {
                // 如果是路径/字符集问题，尝试使用公共文档下的 ASCII 目录重试
                try
                {
                    var asciiBase = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "DH_ASCII");
                    Directory.CreateDirectory(asciiBase);
                    var asciiPath = Path.Combine(asciiBase, SanitizeAscii(Path.GetFileName(_path)));
                    err = TdmsNative.DDC_CreateFile(asciiPath, "TDMS", SanitizeAscii(safeName), "", SanitizeAscii(safeName), "DH", ref _file);
                    _path = asciiPath;
                }
                catch { /* ignore */ }
                if (err != 0)
                {
                    throw new IOException($"DDC_CreateFile 失败: {err} {TdmsNative.DescribeError(err)}");
                }
            }
            // 修正：DDC_AddChannelGroup 需提供 groupDescription 参数
            err = TdmsNative.DDC_AddChannelGroup(_file, "Session", SanitizeAscii(safeName), ref _group);
            if (err != 0)
            {
                try { if (_file != IntPtr.Zero) TdmsNative.DDC_CloseFile(_file); } catch { }
                _file = IntPtr.Zero;
                throw new IOException($"DDC_AddChannelGroup 失败: {err} {TdmsNative.DescribeError(err)}");
            }

            // 懒创建通道：避免在启动时为所有通道建立结构导致界面卡顿

            _started = true;
        }

        public void Write(int channelId, ReadOnlySpan<double> samples)
        {
            if (!_started || samples.Length == 0) return;
            if (!_channels.TryGetValue(channelId, out var ch))
            {
                // 首次写入该通道时创建通道结构
                int devId = Math.Max(0, channelId / 100);
                int chNo = Math.Max(1, channelId % 100);
                string chName = devId > 0 ? $"AI{devId:D2}-{chNo:D2}" : $"CH{channelId}";
                int err = TdmsNative.DDC_AddChannel(_group, TdmsNative.DDCDataType.Double, chName, $"Channel {channelId}", "V", ref ch);
                if (err != 0) throw new IOException($"DDC_AddChannel 懒创建失败 id={channelId}: {err} {TdmsNative.DescribeError(err)}");
                _channels[channelId] = ch;
                
                // 设置波形属性：时间轴配置
                TdmsNative.DDC_CreateChannelPropertyString(ch, "wf_xname", "Time");
                TdmsNative.DDC_CreateChannelPropertyString(ch, "wf_xunit_string", "s");
                TdmsNative.DDC_CreateChannelPropertyDouble(ch, "wf_increment", _incrementSeconds);
                TdmsNative.DDC_CreateChannelPropertyDouble(ch, "wf_start_offset", 0.0); // 初始偏移为0
                
                _buffers[channelId] = new List<double>(BatchSize + 1024);
                _totalSamplesWritten[channelId] = 0; // 初始化已写入样本数
            }
            if (!_buffers.TryGetValue(channelId, out var buf)) { buf = new List<double>(BatchSize + 1024); _buffers[channelId] = buf; }
            // 批量缓冲，减少调用频率
            var arr = samples.ToArray();
            buf.AddRange(arr);
            if (buf.Count >= BatchSize)
            {
                FlushChannelBuffer(channelId, ch, buf);
            }
        }

        private void FlushChannelBuffer(int channelId, IntPtr ch, List<double> buf)
        {
            var flushArr = buf.ToArray();
            
            if (_enableCompression)
            {
                // LZ4压缩：将double[]转换为byte[]后压缩
                byte[] rawBytes = new byte[flushArr.Length * sizeof(double)];
                Buffer.BlockCopy(flushArr, 0, rawBytes, 0, rawBytes.Length);
                
                byte[] compressedBytes = new byte[LZ4Codec.MaximumOutputSize(rawBytes.Length)];
                int compressedSize = LZ4Codec.Encode(
                    rawBytes, 0, rawBytes.Length,
                    compressedBytes, 0, compressedBytes.Length,
                    LZ4Level.L00_FAST);
                
                // 将压缩后的数据转换回 double[] （用于 TDMS API）
                // 注意：这里需要存储原始长度和压缩数据
                var metaAndCompressed = new List<double>();
                // 追加签名头，确保读取端能可靠识别压缩批次
                // 使用固定8字节ASCII签名 "DHLZ4v1!"
                var signatureBytes = Encoding.ASCII.GetBytes("DHLZ4v1!");
                double signature = BitConverter.ToDouble(signatureBytes, 0);
                metaAndCompressed.Add(signature);
                // 紧随其后写入元数据：原始样本数与压缩后字节数
                metaAndCompressed.Add(flushArr.Length); // 元数据：原始样本数
                metaAndCompressed.Add(compressedSize); // 元数据：压缩后字节数
                
                // 将压缩字节数组转换为 double 数组（每 8 字节一个 double）
                int doubleCount = (compressedSize + 7) / 8;
                for (int i = 0; i < doubleCount; i++)
                {
                    byte[] temp = new byte[8];
                    int bytesToCopy = Math.Min(8, compressedSize - i * 8);
                    Buffer.BlockCopy(compressedBytes, i * 8, temp, 0, bytesToCopy);
                    double val = BitConverter.ToDouble(temp, 0);
                    metaAndCompressed.Add(val);
                }
                
                var finalArr = metaAndCompressed.ToArray();
                var err = TdmsNative.DDC_AppendDataValuesDouble(ch, finalArr, (uint)finalArr.Length);
                if (err != 0) throw new IOException($"DDC_AppendDataValuesDouble 失败 ch{channelId}: {err} {TdmsNative.DescribeError(err)}");
                
                Console.WriteLine($"[LZ4] CH{channelId}: {flushArr.Length} samples -> {rawBytes.Length} bytes -> {compressedSize} bytes (压缩率: {(1 - (double)compressedSize / rawBytes.Length) * 100:F1}%)");
                if (!_totalSamplesWritten.ContainsKey(channelId))
                    _totalSamplesWritten[channelId] = 0;
                _totalSamplesWritten[channelId] += flushArr.Length;
            }
            else
            {
                // 不压缩，直接写入
                var err = TdmsNative.DDC_AppendDataValuesDouble(ch, flushArr, (uint)flushArr.Length);
                if (err != 0) throw new IOException($"DDC_AppendDataValuesDouble 失败 ch{channelId}: {err} {TdmsNative.DescribeError(err)}");
                
                // 更新已写入样本数统计
                if (!_totalSamplesWritten.ContainsKey(channelId))
                    _totalSamplesWritten[channelId] = 0;
                _totalSamplesWritten[channelId] += flushArr.Length;
            }
            
            buf.Clear();
        }

        public void Flush()
        {
            // 仅刷新缓冲，不调用 SaveFile，以减少频繁刷盘开销
            foreach (var kvp in _channels)
            {
                var id = kvp.Key; var ch = kvp.Value;
                if (_buffers.TryGetValue(id, out var buf) && buf.Count > 0)
                {
                    FlushChannelBuffer(id, ch, buf);
                }
            }
        }

        public void Stop()
        {
            if (_useTdms)
            {
                // 先刷新缓冲，再保存并关闭
                Flush();
                if (_file != IntPtr.Zero)
                {
                    TdmsNative.DDC_SaveFile(_file);
                    TdmsNative.DDC_CloseFile(_file);
                }
                _file = IntPtr.Zero;
                _group = IntPtr.Zero;
                _channels.Clear();
                _buffers.Clear();
                _totalSamplesWritten.Clear();
                _started = false;
            }
        }

        public void Dispose() => Stop();

        private static string SanitizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "session";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (var ch in name)
                sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
            var s = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(s) ? "session" : s;
        }

        private static string SanitizeAscii(string text)
        {
            if (string.IsNullOrEmpty(text)) return "session";
            var sb = new StringBuilder(text.Length);
            foreach (var ch in text)
                sb.Append(ch <= 0x7F ? ch : '_');
            var s = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(s) ? "session" : s;
        }

    }
}
