using System;
using Avalonia.Controls;

namespace DH.Client.App.Views;

public partial class WorkbenchWindow : Window
{
    public WorkbenchWindow()
    {
        Console.WriteLine("[Workbench] WorkbenchWindow created");
        InitializeComponent();
    }
}
