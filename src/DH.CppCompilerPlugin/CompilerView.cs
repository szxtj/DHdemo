using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using NewAvalonia.FlowEditor;
using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace DH.CppCompilerPlugin;

public class CompilerView : UserControl
{
    private readonly TextBox _codeEditor;
    private readonly TextBox _outputLog;
    private readonly Button _compileButton;
    private readonly Button _runButton;
    private readonly TerminalControl _terminal;

    public CompilerView()
    {
        _codeEditor = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = true,
            FontFamily = new FontFamily("Consolas, Courier New, monospace"),
            FontSize = 14,
            Watermark = "Enter C++ code here...",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 5),
            Text = @"#include <iostream>

extern ""C"" {
    __declspec(dllexport) int process_signal(double* input, int length, double* output) {
        for(int i = 0; i < length; i++) {
            output[i] = input[i] * 2.0; // Example: simple gain
        }
        return 0; // Success
    }
}"
        };

        _outputLog = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas, Courier New, monospace"),
            FontSize = 12,
            Background = new SolidColorBrush(Color.Parse("#1e1e1e")),
            Foreground = Brushes.LightGray,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Watermark = "Compilation output will appear here..."
        };

        _compileButton = new Button
        {
            Content = "Compile to DLL",
            Background = Brushes.DarkBlue,
            Foreground = Brushes.White,
            Padding = new Thickness(10, 5),
            Margin = new Thickness(0, 0, 10, 0)
        };
        _compileButton.Click += async (_, __) => await RunCompilation();

        _runButton = new Button
        {
            Content = "Run EXE",
            Background = Brushes.DarkGreen,
            Foreground = Brushes.White,
            Padding = new Thickness(10, 5),
        };
        _runButton.Click += async (_, __) => await RunExe();

        var buttonsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { _compileButton, _runButton }
        };

        _terminal = new TerminalControl();

        var bottomTabs = new TabControl
        {
            ItemsSource = new List<TabItem>
            {
                new TabItem { Header = "Output", Content = _outputLog },
                new TabItem { Header = "Terminal", Content = _terminal }
            }
        };

        var mainLayout = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto,250"),
            Children =
            {
                _codeEditor,
                buttonsPanel,
                bottomTabs
            }
        };

        Grid.SetRow(_codeEditor, 0);
        Grid.SetRow(buttonsPanel, 1);
        Grid.SetRow(bottomTabs, 2);

        Content = mainLayout;
    }

    private async Task RunCompilation()
    {
        _outputLog.Text = "Starting compilation...\n";
        _compileButton.IsEnabled = false;

        try
        {
            var downloadDir = Path.Combine(AppContext.BaseDirectory, "download");
            if (!Directory.Exists(downloadDir)) Directory.CreateDirectory(downloadDir);

            var sourceFileName = $"temp_{DateTime.Now:yyyyMMdd_HHmmss}.cpp";
            var dllFileName = $"temp_{DateTime.Now:yyyyMMdd_HHmmss}.dll";
            var sourcePath = Path.Combine(downloadDir, sourceFileName);
            var dllPath = Path.Combine(downloadDir, dllFileName);

            await File.WriteAllTextAsync(sourcePath, _codeEditor.Text);
            _outputLog.Text += $"Source saved to: {sourcePath}\n";

            bool success = await CppCompiler.CompileToDllAuto(sourcePath, dllPath);

            if (success)
            {
                _outputLog.Text += $"Compilation successful!\nDLL Generated: {dllPath}\n";
            }
            else
            {
                _outputLog.Text += "Compilation failed. Check environment and toolchains.\n";
            }
        }
        catch (Exception ex)
        {
            _outputLog.Text += $"Error: {ex.Message}\n";
        }
        finally
        {
            _compileButton.IsEnabled = true;
        }
    }
    private async Task RunExe()
    {
        _outputLog.Text = "Starting compilation for Run...\n";
        _compileButton.IsEnabled = false;
        _runButton.IsEnabled = false;

        try
        {
            var downloadDir = Path.Combine(AppContext.BaseDirectory, "download");
            if (!Directory.Exists(downloadDir)) Directory.CreateDirectory(downloadDir);

            var sourceFileName = $"run_temp_{DateTime.Now:yyyyMMdd_HHmmss}.cpp";
            var exeFileName = $"run_temp_{DateTime.Now:yyyyMMdd_HHmmss}.exe";
            var sourcePath = Path.Combine(downloadDir, sourceFileName);
            var exePath = Path.Combine(downloadDir, exeFileName);

            await File.WriteAllTextAsync(sourcePath, _codeEditor.Text);
            _outputLog.Text += $"Source saved to: {sourcePath}\n";

            // Compile to EXE
            bool success = await CppCompiler.CompileToExeAuto(sourcePath, exePath);

            if (success)
            {
                _outputLog.Text += $"Compilation successful!\nEXE Generated: {exePath}\n";

                // Switch to terminal tab (Tab index 1)
                if (Content is Grid grid && grid.Children.Count > 2 && grid.Children[2] is TabControl tabs)
                {
                    tabs.SelectedIndex = 1;
                }

                // Ensure terminal is started
                if (!_terminal.IsRunning)
                {
                    _terminal.StartShell();
                    await Task.Delay(500); // Wait for shell to be ready
                }
                else
                {
                    // If already running, maybe clear previous output? 
                    // users might want to keep history
                }

                // Send command
                _terminal.SendCommand($"\"{exePath}\"");
            }
            else
            {
                _outputLog.Text += "Compilation failed. Check environment and toolchains.\n";
            }
        }
        catch (Exception ex)
        {
            _outputLog.Text += $"Error: {ex.Message}\n";
        }
        finally
        {
            _compileButton.IsEnabled = true;
            _runButton.IsEnabled = true;
        }
    }
}

public class TerminalControl : UserControl
{
    private readonly TextBox _terminalBox;
    private readonly ComboBox _shellSelector;
    private readonly Button _toggleButton;
    private Process? _process;
    private StreamWriter? _inputWriter;
    private int _promptIndex = 0;
    private CancellationTokenSource? _readCts;

    public TerminalControl()
    {
        _terminalBox = new TextBox
        {
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas, Courier New, monospace"),
            FontSize = 12,
            Background = Brushes.Black,
            Foreground = Brushes.LightGreen,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            TextWrapping = TextWrapping.Wrap
        };
        _terminalBox.KeyDown += OnTerminalKeyDown;

        _shellSelector = new ComboBox
        {
            ItemsSource = new[] { "cmd.exe", "powershell.exe" },
            SelectedIndex = 0,
            Width = 150
        };

        _toggleButton = new Button
        {
            Content = "Start Shell",
            Margin = new Thickness(5, 0)
        };
        _toggleButton.Click += (_, __) => ToggleShell();

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(5),
            Children = { new TextBlock { Text = "Shell: ", VerticalAlignment = VerticalAlignment.Center }, _shellSelector, _toggleButton }
        };

        Content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children = { toolbar, _terminalBox }
        };

        Grid.SetRow(toolbar, 0);
        Grid.SetRow(_terminalBox, 1);
    }

    private void ToggleShell()
    {
        if (_process != null && !_process.HasExited)
        {
            StopShell();
        }
        else
        {
            StartShell();
        }
    }

    public bool IsRunning => _process != null && !_process.HasExited;

    public void SendCommand(string command)
    {
        if (_inputWriter == null) return;
        try
        {
            _inputWriter.WriteLine(command);

            // Manually echo for feedback if needed, but the shell usually echoes input
            // However, since we are using raw reading, let's trust the shell response
        }
        catch { }
    }

    public void StartShell()
    {
        // Ensure CodePages are available for CP437
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

        var shell = _shellSelector.SelectedItem as string ?? "cmd.exe";

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = shell,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
                // Do not set StandardOutputEncoding here if we want to read raw bytes, 
                // but setting it to match the shell's expected codepage is safer.
                // We'll use CP437 (IBM437) for English output.
                StandardOutputEncoding = System.Text.Encoding.GetEncoding(437),
                StandardErrorEncoding = System.Text.Encoding.GetEncoding(437)
            };

            if (shell.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase))
            {
                // Force English/US-ASCII code page
                startInfo.Arguments = "/K chcp 437";
            }

            _process = new Process { StartInfo = startInfo };
            _process.Start();

            // Writer uses ASCII/CP437 to match the shell
            _inputWriter = new StreamWriter(_process.StandardInput.BaseStream, System.Text.Encoding.GetEncoding(437)) { AutoFlush = true };
            _readCts = new CancellationTokenSource();

            // Start manual reading loops reading RAW BYTES from BaseStream to avoid StreamReader buffering
            Task.Run(() => ReadRawStreamAsync(_process.StandardOutput.BaseStream, _readCts.Token));
            Task.Run(() => ReadRawStreamAsync(_process.StandardError.BaseStream, _readCts.Token));

            _toggleButton.Content = "Stop Shell";
            _terminalBox.Text = $"--- {shell} Started (CP437, Raw Mode) ---\n";
            _promptIndex = _terminalBox.Text.Length;
        }
        catch (Exception ex)
        {
            AppendText($"Failed to start shell: {ex.Message}");
        }
    }

    private async Task ReadRawStreamAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[1024];
        // We assume CP437 for decoding what we read, since we forced `chcp 437`
        var decoder = System.Text.Encoding.GetEncoding(437);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                // ReadAsync on the BaseStream returns as soon as ANY bytes are available.
                int count = await stream.ReadAsync(buffer, 0, buffer.Length, ct);
                if (count <= 0) break;

                var text = decoder.GetString(buffer, 0, count);
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _terminalBox.Text += text;
                    _terminalBox.CaretIndex = _terminalBox.Text.Length;
                    _promptIndex = _terminalBox.Text.Length;
                });
            }
        }
        catch { }
    }

    private void StopShell()
    {
        try
        {
            _readCts?.Cancel();
            if (_process != null && !_process.HasExited)
            {
                _process.Kill(true);
            }
        }
        catch { }
        finally
        {
            _process = null;
            _inputWriter = null;
            _toggleButton.Content = "Start Shell";
            AppendText("\n--- Shell Stopped ---\n");
        }
    }

    private void AppendText(string? text)
    {
        if (text == null) return;
        Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            _terminalBox.Text += text + "\n";
            _terminalBox.CaretIndex = _terminalBox.Text.Length;
            _promptIndex = _terminalBox.Text.Length;
        });
    }

    private void OnTerminalKeyDown(object? sender, KeyEventArgs e)
    {
        if (_process == null || _process.HasExited || _inputWriter == null) return;

        if (e.Key == Key.Enter)
        {
            var currentText = _terminalBox.Text ?? "";
            var command = "";
            if (currentText.Length >= _promptIndex)
            {
                command = currentText.Substring(_promptIndex).TrimEnd('\r', '\n');
            }

            _inputWriter.WriteLine(command);

            // We'll let the output handler update the prompt index
            // But we add a newline locally to show user intent
            _terminalBox.Text += "\n";
            _terminalBox.CaretIndex = _terminalBox.Text.Length;
            _promptIndex = _terminalBox.Text.Length;

            e.Handled = true;
        }
        else if (e.Key == Key.Back || e.Key == Key.Left)
        {
            // Prevent deleting or moving before the prompt
            if (_terminalBox.CaretIndex <= _promptIndex)
            {
                e.Handled = true;
            }
        }
    }
}
