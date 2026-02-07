using Avalonia;
using Avalonia.ReactiveUI;
using Avalonia.Media;
using System.Diagnostics;
using System.IO;
using System.Text;
using System;
using System.Threading.Tasks;

namespace DH.Client.App;

public static class Program
{
    private static StreamWriter? _logWriter;

    [STAThread]
    public static void Main(string[] args)
    {
        SetupFileLogging();

        // 统一控制台编码为 UTF-8。
        // 注意：Release 下是 WinExe（无控制台句柄），这里可能会抛异常，因此需要保护。
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        try { Console.InputEncoding = Encoding.UTF8; } catch { }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .With(new FontManagerOptions
        {
            // 使用系统常见默认字体以避免 GlyphTypeface 创建失败
            DefaultFamilyName = "Segoe UI",
            FontFallbacks = new[] {
                new FontFallback { FontFamily = new FontFamily("Noto Sans CJK SC") },
                new FontFallback { FontFamily = new FontFamily("Source Han Sans SC") },
                new FontFallback { FontFamily = new FontFamily("WenQuanYi Micro Hei") },
                new FontFallback { FontFamily = new FontFamily("DejaVu Sans") },
                new FontFallback { FontFamily = new FontFamily("Symbola") },
                new FontFallback { FontFamily = new FontFamily("Segoe UI Emoji") },
                new FontFallback { FontFamily = new FontFamily("Noto Color Emoji") }
            }
        })
        .WithInterFont()
        .UseReactiveUI()
        .LogToTrace();

    private static void SetupFileLogging()
    {
        // Allow opt-out if needed (e.g., for tests)
        if (string.Equals(Environment.GetEnvironmentVariable("DH_DISABLE_FILE_LOG"), "1", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var logDir = Path.Combine(localAppData, "DH", "logs");
            Directory.CreateDirectory(logDir);

            var logPath = Path.Combine(logDir, $"dh-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            var stream = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            _logWriter = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true
            };

            var originalOut = Console.Out;
            var originalErr = Console.Error;

            // In Debug we tee to console + file; in Release the console may not exist.
#if DEBUG
            Console.SetOut(new TeeTextWriter(originalOut, _logWriter));
            Console.SetError(new TeeTextWriter(originalErr, _logWriter));
#else
            Console.SetOut(_logWriter);
            Console.SetError(_logWriter);
#endif

            Trace.Listeners.Add(new TextWriterTraceListener(_logWriter));
            Trace.AutoFlush = true;

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                try { Console.Error.WriteLine("[Fatal] UnhandledException: " + e.ExceptionObject); } catch { }
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                try { Console.Error.WriteLine("[Fatal] UnobservedTaskException: " + e.Exception); } catch { }
            };
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try { _logWriter?.Flush(); } catch { }
            };

            Console.WriteLine($"[Log] File logging enabled: {logPath}");
        }
        catch
        {
            // Never fail app startup due to logging.
        }
    }

    private sealed class TeeTextWriter : TextWriter
    {
        private readonly TextWriter _a;
        private readonly TextWriter _b;

        public TeeTextWriter(TextWriter a, TextWriter b)
        {
            _a = a;
            _b = b;
        }

        public override Encoding Encoding => _b.Encoding;

        public override void Write(char value)
        {
            _a.Write(value);
            _b.Write(value);
        }

        public override void Write(string? value)
        {
            _a.Write(value);
            _b.Write(value);
        }

        public override void WriteLine(string? value)
        {
            _a.WriteLine(value);
            _b.WriteLine(value);
        }

        public override void Flush()
        {
            _a.Flush();
            _b.Flush();
        }
    }
}