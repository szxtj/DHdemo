using Avalonia.Controls;
using Avalonia.Layout;

namespace DH.SamplePlugin;

public sealed class SampleView : UserControl
{
    public SampleView()
    {
        var status = new TextBlock
        {
            Text = "等待交互…",
            Opacity = 0.8
        };

        var btn = new Button
        {
            Content = "点我验证插件已加载",
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 180,
        };
        btn.Click += (_, __) => status.Text = "已点击：插件视图正常工作";

        Content = new StackPanel
        {
            Spacing = 10,
            Margin = new Avalonia.Thickness(16),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Children =
            {
                new TextBlock
                {
                    Text = "Hello from DH.SamplePlugin!",
                    FontSize = 20,
                    FontWeight = Avalonia.Media.FontWeight.Bold
                },
                new TextBlock
                {
                    Text = "这就是一个最小插件：它贡献了一个可打开的页面(View)。\n后续你可以把 TDMS/TCP/算法/设计器都按这个方式拆成插件。",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap
                },
                btn,
                status
            }
        };
    }
}
