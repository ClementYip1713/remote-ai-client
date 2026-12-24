namespace RemoteAiClient;

/// <summary>Per-service defaults for the OpenAI-compatible endpoints we support.</summary>
public sealed record ServiceProfile(
    string Name,
    int DefaultRemotePort,
    string DefaultBasePath,
    bool RequiresApiKey);

public static class Services
{
    public static readonly ServiceProfile Ollama = new("ollama", 11434, "/v1", false);
    public static readonly ServiceProfile Colibri = new("colibri", 8000, "/v1", false);
    public static readonly ServiceProfile Magnitude = new("magnitude", 10100, "/inference/v1", true);

    public static readonly IReadOnlyList<ServiceProfile> All = new[] { Ollama, Colibri, Magnitude };

    public static ServiceProfile? Find(string name) =>
        All.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
}
