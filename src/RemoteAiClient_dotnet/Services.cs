namespace RemoteAiClient;

/// <summary>Per-service defaults for the OpenAI-compatible endpoints we support.</summary>
public sealed record ServiceProfile(
    string Name,
    int DefaultRemotePort,
    string DefaultBasePath,
    bool MayRequireHostPwd);

public static class Services
{
    public static readonly ServiceProfile Ollama = new("ollama", 11434, "/v1", false);
    public static readonly ServiceProfile Colibri = new("colibri", 8000, "/v1", false);
    public static readonly ServiceProfile LlamaCpp = new("llamacpp", 8080, "/v1", false);
    public static readonly ServiceProfile Vllm = new("vllm", 8000, "/v1", true);
    public static readonly ServiceProfile Magnitude = new("magnitude", 10100, "/inference/v1", true);

    // Probe order. Port is only a hint: identity comes from fingerprinting
    // the /models response (see Identify), so services sharing a port
    // (colibri and vllm both default to 8000) are told apart by shape,
    // and a service on a non-default port is still named correctly.
    public static readonly IReadOnlyList<ServiceProfile> All =
        new[] { Ollama, LlamaCpp, Vllm, Colibri, Magnitude };

    /// <summary>Identify which service answered from its /models payload,
    /// regardless of the port it was probed on. Returns null when the shape
    /// matches no known fingerprint (caller keeps the probed profile).</summary>
    public static ServiceProfile? Identify(string modelsJson, string basePath)
    {
        if (basePath.Contains("inference", StringComparison.OrdinalIgnoreCase))
            return Magnitude;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(modelsJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("data", out var data) && data.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var item in data.EnumerateArray())
                {
                    // owned_by names the server directly (vllm, colibri).
                    // Note max_model_len is NOT a vLLM fingerprint: Colibri
                    // sends it too (verified Dec 30, 2026 regression).
                    if (item.TryGetProperty("owned_by", out var owner))
                    {
                        if (string.Equals(owner.GetString(), "vllm", StringComparison.OrdinalIgnoreCase))
                            return Vllm;
                        if (string.Equals(owner.GetString(), "colibri", StringComparison.OrdinalIgnoreCase))
                            return Colibri;
                    }
                }
            // llama.cpp adds an Ollama-style models[] array beside data[].
            if (root.TryGetProperty("models", out var models)
                && models.ValueKind == System.Text.Json.JsonValueKind.Array)
                return LlamaCpp;
        }
        catch (System.Text.Json.JsonException) { /* not JSON: no fingerprint */ }
        return null;
    }

    public static ServiceProfile? Find(string name) =>
        All.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)
            || (s.Name == "llamacpp" && (string.Equals(name, "llama.cpp", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "llama-cpp", StringComparison.OrdinalIgnoreCase))));
}
