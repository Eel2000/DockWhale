namespace DockerWinServer.Core.Dto;

/// <summary>What an image build needs besides the folder: the name, build arguments, the stage to stop at, and cache use.</summary>
/// <param name="Target">Name of a stage in a multi-stage Dockerfile to build up to; empty builds the last stage.</param>
public sealed record BuildOptions(
    ImageReference Tag,
    IReadOnlyDictionary<string, string> Args,
    string Target = "",
    bool NoCache = false);
