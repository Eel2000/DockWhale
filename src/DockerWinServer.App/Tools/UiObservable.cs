using System;
using System.Threading;
using System.Reactive.Concurrency;
using System.Reactive.Linq;

namespace DockerWinServer.App.Tools;

/// <summary>Rx helpers for handing results back to the UI thread.</summary>
public static class UiObservable
{
    /// <summary>
    /// Delivers items on the given UI context (or as they come when there is none). It posts to the context through a
    /// scheduler, rather than using the <c>ObserveOn(SynchronizationContext)</c> overload, which tells the context an
    /// operation is open until the subscription ends. A test host's context (xUnit) then waits for that forever.
    /// </summary>
    public static IObservable<T> ObserveOnUi<T>(this IObservable<T> source, SynchronizationContext? ui) =>
        ui is null ? source : source.ObserveOn(new SynchronizationContextScheduler(ui));
}
