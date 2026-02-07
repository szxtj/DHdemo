using System;

namespace DH.AppHost;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // 直接启动客户端入口，便于发布为单一应用目录（self-contained）。
        // Avalonia 生命周期会阻塞直到主窗口退出。
        DH.Client.App.Program.Main(args);
        return 0;
    }
}
