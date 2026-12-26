using System.Security.Cryptography;
using System.Text.Json;

namespace RemoteAiClient;

/// <summary>
/// Tiny known-hosts store: maps "host:port" to the SHA256 fingerprint of the
/// server host key, confirmed by the user on first connection. A later
/// mismatch aborts the connection (possible man-in-the-middle or a rebuilt
/// server — the user must delete the entry deliberately to re-trust).
/// </summary>
public sealed class KnownHosts
{
    public sealed record Entry(string Fingerprint, string KeyType, string FirstSeenUtc);

    private readonly string _path;
    private readonly Dictionary<string, Entry> _entries;

    public KnownHosts(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".remote-ai-client", "known_hosts.json");
        _entries = Load(_path);
    }

    public string StorePath => _path;

    public static string FingerprintOf(byte[] hostKey) =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(hostKey)).TrimEnd('=');

    /// <returns>true if the key is trusted (known match, or user confirmed a new one).</returns>
    public bool Verify(string host, int port, string keyType, byte[] hostKey, bool acceptNew)
    {
        var id = $"{host}:{port}";
        var fingerprint = FingerprintOf(hostKey);

        if (_entries.TryGetValue(id, out var known))
        {
            if (known.Fingerprint == fingerprint)
            {
                Console.WriteLine($"Host key verified for {id} ({fingerprint}).");
                return true;
            }
            Console.Error.WriteLine();
            Console.Error.WriteLine("!!! HOST KEY MISMATCH !!!");
            Console.Error.WriteLine($"Server {id} presented {keyType} {fingerprint}");
            Console.Error.WriteLine($"but the stored key is {known.KeyType} {known.Fingerprint}");
            Console.Error.WriteLine($"(first seen {known.FirstSeenUtc}, store: {_path}).");
            Console.Error.WriteLine("This can mean a rebuilt server — or a man-in-the-middle attack.");
            Console.Error.WriteLine("Connection refused. If you are sure the server was rebuilt,");
            Console.Error.WriteLine($"delete the \"{id}\" entry from the store and reconnect.");
            return false;
        }

        Console.WriteLine();
        Console.WriteLine($"First connection to {id}.");
        Console.WriteLine($"Server host key: {keyType} {fingerprint}");
        Console.WriteLine("Compare this with the fingerprint shown by your provider");
        Console.WriteLine("(e.g. the Vast.ai instance page) before trusting it.");
        if (!acceptNew && !ConsoleInput.Confirm("Trust this host key and remember it?"))
        {
            Console.Error.WriteLine("Host key not trusted. Connection refused.");
            return false;
        }
        _entries[id] = new Entry(fingerprint, keyType, DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"));
        Save();
        Console.WriteLine($"Host key remembered in {_path}.");
        return true;
    }

    private static Dictionary<string, Entry> Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<Dictionary<string, Entry>>(json)
                    ?? new Dictionary<string, Entry>();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Warning: could not read known-hosts store {path}: {ex.Message}");
        }
        return new Dictionary<string, Entry>();
    }

    private void Save()
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_path, json);
    }
}
