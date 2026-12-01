using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.Models;

/// <summary>A bar in the "Runs" chart: how long one run lasted, relative to the longest.</summary>
public sealed record RunBar(ContainerRun Run, double Percent)
{
    /// <summary>Pixels: the longest run fills most of the 340-wide card.</summary>
    public double BarWidth => Percent * 2.6;
    public string Label => Run.Label;
    public string StartText => Run.StartText;
    public bool Failed => Run.Failed;
}
