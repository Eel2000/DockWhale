using System;
using Avalonia.Controls;
using Avalonia.Threading;
using DockerWinServer.App.ViewModels;

namespace DockerWinServer.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        // Keep the live log pinned to the newest line, but never yank the view away from someone who scrolled up to read.
        vm.Logs.Lines.CollectionChanged += (_, _) =>
        {
            if (this.FindControl<ScrollViewer>("LogScroller") is not { } scroller) return;
            var wasAtBottom = scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 40;
            if (wasAtBottom) Dispatcher.UIThread.Post(scroller.ScrollToEnd, DispatcherPriority.Background);
        };
    }
}
