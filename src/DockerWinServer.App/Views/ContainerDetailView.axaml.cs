using System;
using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using DockerWinServer.App.ViewModels;

namespace DockerWinServer.App.Views;

public partial class ContainerDetailView : UserControl
{
    public ContainerDetailView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is not ContainerDetailViewModel vm) return;

        // Keep the live log and the exec transcript pinned to the newest line, but never yank the view away
        // from someone who scrolled up to read.
        vm.Logs.Lines.CollectionChanged += (_, _) => StickToBottom("LogScroller");
        vm.Exec.Transcript.CollectionChanged += (_, _) => StickToBottom("ExecScroller", always: true);
        vm.Exec.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.Exec.SessionText)) StickToBottom("SessionScroller");
        };
    }

    private void StickToBottom(string name, bool always = false)
    {
        if (this.FindControl<ScrollViewer>(name) is not { } scroller) return;
        var wasAtBottom = scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 40;
        if (always || wasAtBottom) Dispatcher.UIThread.Post(scroller.ScrollToEnd, DispatcherPriority.Background);
    }
}
