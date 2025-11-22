using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using K4os.Compression.LZ4;

namespace DH.Client.App.Services.Storage
{
    // TDMS 多文件（每通道一个 .tdms）写入；无 DLL 则退化到 BinaryPerChannel 存储
    public class TdmsPerChannelStorage : ITdmsStorage
    {
        private readonly Dictionary<int, IntPtr> _files = new();
        private readonly Dictionary<int, IntPtr> _groups = new();
        private readonly Dictionary<int, IntPtr> _channels = new();
        // private readonly BinaryPerChannelStorage _fallback = new(); // removed BIN fallback
        private bool _useTdms;
        private bool _started;
        private string? _basePath;
        private string? _sessionName;
        private bool _enableCompression; // LZ4压缩开关
        // 性能优化：每通道缓冲批量写入
        private readonly Dictionary<int, List<double>> _buffers = new();
        private const int BatchSize = 4096;
        
        // 记录每个通道已写入的总样本数
        private readonly Dictionary<int, long> _totalSamplesWritten = new();

        private double _incrementSeconds = 0.001; // 默认 1kHz

        public void Start(string basePath, IEnumerable<int> channelIds, string sessionName, double sampleRateHz, bool enableCompression = false)
        {
            Directory.CreateDirectory(basePath);
            _basePath = basePath;
            _sessionName = sessionName;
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

            // 懒创建文件/通道：启动时仅记录参数，避免为所有通道预建文件导致卡顿

            _started = true;
        }

        public void Write(int channelId, ReadOnlySpan<double> samples)
        {
            if (!_started || samples.Length == 0) return;
            if (!_channels.TryGetValue(channelId, out var ch))
            {
                // 首次写入时创建该通道对应的文件与结构
                var safeName = SanitizeName(_sessionName ?? "session");
                int devId = Math.Max(0, channelId / 100);
                int chNo = Math.Max(1, channelId % 100);
                string baseFile = devId > 0 ? $"{safeName}_AI{devId:D2}-{chNo:D2}" : $"{safeName}_ch{channelId}";
                string path = Path.Combine(_basePath ?? ".", $"{baseFile}.tdms");
                if (File.Exists(path))
                {
                    try { File.Delete(path); }
                    catch { path = Path.Combine(_basePath ?? ".", $"{baseFile}_{DateTime.Now:yyyyMMdd_HHmmss}.tdms"); }
                }
                var idx = path + "_index";
                if (File.Exists(idx)) { try { File.Delete(idx); } catch { }
                }
                IntPtr file = IntPtr.Zero;
                string fileNameAscii = devId > 0 ? $"AI{devId:D2}-{chNo:D2}" : $"CH{channelId}";
                int err = TdmsNative.DDC_CreateFile(path, "TDMS", SanitizeAscii(fileNameAscii), "", SanitizeAscii(_sessionName ?? safeName), "DH", ref file);
                if (err != 0) throw new IOException($"DDC_CreateFile 懒创建失败 ch{channelId}: {err} {TdmsNative.DescribeError(err)}");
                IntPtr grp = IntPtr.Zero;
                err = TdmsNative.DDC_AddChannelGroup(file, "Session", SanitizeAscii(_sessionName ?? safeName), ref grp);
                if (err != 0) throw new IOException($"DDC_AddChannelGroup 懒创建失败 ch{channelId}: {err} {TdmsNative.DescribeError(err)}");
                string chName = devId > 0 ? $"AI{devId:D2}-{chNo:D2}" : $"CH{channelId}";
                err = TdmsNative.DDC_AddChannel(grp, TdmsNative.DDCDataType.Double, chName, $"Channel {channelId}", "V", ref ch);
                if (err != 0) throw new IOException($"DDC_AddChannel 懒创建失败 ch{channelId}: {err} {TdmsNative.DescribeError(err)}");
                
                // 设置波形属性
                TdmsNative.DDC_CreateChannelPropertyString(ch, "wf_xname", "Time");
                TdmsNative.DDC_CreateChannelPropertyString(ch, "wf_xunit_string", "s");
                TdmsNative.DDC_CreateChannelPropertyDouble(ch, "wf_increment", _incrementSeconds);
                TdmsNative.DDC_CreateChannelPropertyDouble(ch, "wf_start_offset", 0.0); // 初始偏移为0
                
                _files[channelId] = file;
                _groups[channelId] = grp;
                _channels[channelId] = ch;
                _buffers[channelId] = new List<double>(BatchSize + 1024);
                _totalSamplesWritten[channelId] = 0; // 初始化已写入样本数
            }
            if (!_buffers.TryGetValue(channelId, out var buf)) { buf = new List<double>(BatchSize + 1024); _buffers[channelId] = buf; }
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
                // LZ4压缩
                byte[] rawBytes = new byte[flushArr.Length * sizeof(double)];
                Buffer.BlockCopy(flushArr, 0, rawBytes, 0, rawBytes.Length);
                
                byte[] compressedBytes = new byte[LZ4Codec.MaximumOutputSize(rawBytes.Length)];
                int compressedSize = LZ4Codec.Encode(
                    rawBytes, 0, rawBytes.Length,
                    compressedBytes, 0, compressedBytes.Length,
                    LZ4Level.L00_FAST);
                
                var metaAndCompressed = new List<double>();
                // 追加签名头，确保读取端能可靠识别压缩批次
                var signatureBytes = Encoding.ASCII.GetBytes("DHLZ4v1!");
                double signature = BitConverter.ToDouble(signatureBytes, 0);
                metaAndCompressed.Add(signature);
                // 紧随其后写入元数据：原始样本数与压缩后字节数
                metaAndCompressed.Add(flushArr.Length);
                metaAndCompressed.Add(compressedSize);
                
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
                foreach (var kvp in _files)
                {
                    var id = kvp.Key; var file = kvp.Value;
                    Flush();
                    try { TdmsNative.DDC_SaveFile(file); } catch { }
                    try { TdmsNative.DDC_CloseFile(file); } catch { }
                }
                _files.Clear();
                _groups.Clear();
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
