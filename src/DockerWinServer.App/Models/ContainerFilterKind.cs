using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using DockerWinServer.Core;
using DockerWinServer.Core.Resources;

namespace DockerWinServer.App.Models;

public enum ContainerFilterKind { All, Running, Stopped, Attention }
