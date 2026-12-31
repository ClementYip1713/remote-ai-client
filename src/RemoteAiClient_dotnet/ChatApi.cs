using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace RemoteAiClient;

public sealed record ChatMessage(string Role, string Content);

/// <summary>Minimal OpenAI-compatible client: GET /models, POST /chat/completions (streaming).</summary>
public sealed class ChatApi : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _basePath; // e.g. /v1 or /inference/v1, no trailing slash

    public ChatApi(int localTunnelPort, string basePath, string? hostPwd)
    {
        _basePath = "/" + basePath.Trim('/');
        _http = new HttpClient
        {
            BaseAddress = new Uri($"http://127.0.0.1:{localTunnelPort}"),
            Timeout = Timeout.InfiniteTimeSpan, // streaming replies can be slow; per-call CTS instead
        };
        if (!string.IsNullOrEmpty(hostPwd))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", hostPwd);
    }

    public sealed class ApiException(string message, int? status = null) : Exception(message)
    {
        public int? Status { get; } = status;
    }

    /// <summary>Returns model ids. Throws ApiException (Status 401/403 = service is
    /// there but wants a key) or HttpRequestException (nothing answering).</summary>
    public async Task<(List<string> Models, string RawJson)> ListModelsAsync(CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var resp = await _http.GetAsync($"{_basePath}/models", timeout.Token);
        var body = await resp.Content.ReadAsStringAsync(timeout.Token);
        if (!resp.IsSuccessStatusCode)
            throw new ApiException(
                $"GET {_basePath}/models -> {(int)resp.StatusCode} {resp.ReasonPhrase}: {Trim(body)}",
                (int)resp.StatusCode);
        using var doc = JsonDocument.Parse(body);
        var models = new List<string>();
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var item in data.EnumerateArray())
                if (item.TryGetProperty("id", out var id) && id.GetString() is { } s)
                    models.Add(s);
        return (models, body);
    }

    /// <summary>Streams one chat completion, invoking callbacks as tokens arrive.
    /// Returns the full assistant text. Reasoning tokens (when the service sends
    /// them) go to <paramref name="onReasoning"/> separately.</summary>
    public async Task<string> ChatStreamAsync(
        string model, IReadOnlyList<ChatMessage> history,
        Action<string> onContent, Action<string> onReasoning, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            model,
            stream = true,
            messages = history.Select(m => new { role = m.Role, content = m.Content }).ToArray(),
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_basePath}/chat/completions")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new ApiException(
                $"POST {_basePath}/chat/completions -> {(int)resp.StatusCode} {resp.ReasonPhrase}: {Trim(body)}",
                (int)resp.StatusCode);
        }

        var full = new StringBuilder();
        // Some servers (vLLM without a reasoning parser) inline the model's
        // <think>...</think> block in the content stream instead of sending
        // reasoning_content separately. Route it to onReasoning so the
        // show/hide-thinking behaviour is identical either way.
        var think = new ThinkTagRouter(text => { full.Append(text); onContent(text); }, onReasoning);
        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].Trim();
            if (data == "[DONE]") break;
            if (data.Length == 0) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(data); }
            catch (JsonException) { continue; } // tolerate keep-alive junk
            using (doc)
            {
                if (!doc.RootElement.TryGetProperty("choices", out var choices)
                    || choices.ValueKind != JsonValueKind.Array
                    || choices.GetArrayLength() == 0)
                    continue;
                var choice = choices[0];
                // Streaming delta, or a whole message if a service ignores stream=true.
                var part = choice.TryGetProperty("delta", out var delta) ? delta
                    : choice.TryGetProperty("message", out var message) ? message
                    : default;
                if (part.ValueKind != JsonValueKind.Object) continue;
                foreach (var field in new[] { "reasoning_content", "reasoning" })
                    if (part.TryGetProperty(field, out var r) && r.GetString() is { Length: > 0 } rt)
                        onReasoning(rt);
                if (part.TryGetProperty("content", out var c) && c.GetString() is { Length: > 0 } text)
                    think.Feed(text);
            }
        }
        think.Flush();
        return full.ToString();
    }

    /// <summary>Splits a streamed content feed into answer text and
    /// &lt;think&gt;...&lt;/think&gt; reasoning, tolerating tags split
    /// across stream chunks. Reasoning goes to the reasoning callback,
    /// never into the returned answer/history.</summary>
    private sealed class ThinkTagRouter(Action<string> onAnswer, Action<string> onReasoning)
    {
        private const string Open = "<think>";
        private const string Close = "</think>";
        private string _pending = "";
        private bool _inThink;
        private bool _seenAnyContent;

        public void Feed(string chunk)
        {
            var buf = _pending + chunk;
            _pending = "";
            while (buf.Length > 0)
            {
                var tag = _inThink ? Close : Open;
                var idx = buf.IndexOf(tag, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    Emit(buf[..idx]);
                    _inThink = !_inThink;
                    buf = buf[(idx + tag.Length)..];
                    // Swallow one newline right after </think> (separator).
                    if (!_inThink && buf.StartsWith("\n")) buf = buf[1..];
                    continue;
                }
                // No full tag: hold back a possible partial tag at the end.
                var hold = PartialTagSuffix(buf, tag);
                Emit(buf[..^hold]);
                _pending = hold > 0 ? buf[^hold..] : "";
                break;
            }
        }

        public void Flush()
        {
            if (_pending.Length > 0) Emit(_pending);
            _pending = "";
        }

        private void Emit(string text)
        {
            if (text.Length == 0) return;
            // Leading blank lines (e.g. after </think>) are not answer text.
            if (!_seenAnyContent && !_inThink)
            {
                text = text.TrimStart('\r', '\n');
                if (text.Length == 0) return;
            }
            _seenAnyContent = true;
            if (_inThink) onReasoning(text); else onAnswer(text);
        }

        private static int PartialTagSuffix(string buf, string tag)
        {
            for (var n = Math.Min(tag.Length - 1, buf.Length); n > 0; n--)
                if (buf.EndsWith(tag[..n], StringComparison.Ordinal)) return n;
            return 0;
        }
    }

    private static string Trim(string s) => s.Length <= 300 ? s : s[..300] + "...";

    public void Dispose() => _http.Dispose();
}
