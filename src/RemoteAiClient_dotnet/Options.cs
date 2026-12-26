namespace RemoteAiClient;

public sealed class Options
{
    public string? KeyFile;
    public string? Host;
    public int SshPort = 22;
    public bool SshPortSet;
    public string Username = "root";
    public bool UsernameSet;         // --user given
    public string? Service;          // null = auto-detect
    public bool ServiceSet;          // --service given (incl. explicit "auto")
    public int? RemotePort;          // override service default
    public string? BasePath;         // override service default
    public string? Model;
    public string? ApiKey;
    public string? SystemPrompt;
    public bool AcceptNewHostKey;
    public string? KnownHostsPath;
    public bool ListModelsOnly;

    public static void PrintHelp()
    {
        Console.WriteLine("""
            RemoteAiClient — SSH-tunneled chat client for remote Ollama / Colibri / Magnitude

            Usage:
              RemoteAiClient [options]

            Connection (prompted interactively if omitted):
              --key <path>          Private key file (passphrase prompted, masked)
              --host <ip|hostname>  Server IP address or hostname
              --ssh-port <port>     Server SSH port (default 22; Vast gives a mapped port)
              --user <name>         SSH username (default root)

            Service:
              --service <name>      ollama | colibri | magnitude | auto (default auto-detect)
              --remote-port <port>  Override the service's remote API port
              --base-path <path>    Override the API base path (default /v1, magnitude /inference/v1)
              --model <id>          Model id (default: pick from the server's list)
              --api-key <key>       API key (Magnitude). Prefer the masked prompt;
                                    a key on the command line is visible in process lists.
              --system <text>       System prompt for the chat

            Safety / misc:
              --accept-new-host-key Trust a new server host key without asking
                                    (a CHANGED key is still refused)
              --known-hosts <path>  Known-hosts store location
                                    (default ~/.remote-ai-client/known_hosts.json)
              --list-models         Connect, list models, and exit (connectivity check)
              --help                This help

            In chat: /bye or /exit quits, /clear resets the conversation history.
            The local tunnel port is always a random free port; nothing is left
            listening after exit, and this program never starts a local AI server.
            """);
    }

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next(string flag) =>
                i + 1 < args.Length ? args[++i]
                : throw new ArgumentException($"{flag} needs a value. Try --help.");
            int NextPort(string flag)
            {
                var v = Next(flag);
                if (!int.TryParse(v, out var p) || p is < 1 or > 65535)
                    throw new ArgumentException($"{flag}: '{v}' is not a valid port.");
                return p;
            }

            switch (args[i])
            {
                case "--help": case "-h": PrintHelp(); Environment.Exit(0); break;
                case "--key": o.KeyFile = Next("--key"); break;
                case "--host": o.Host = Next("--host"); break;
                case "--ssh-port": o.SshPort = NextPort("--ssh-port"); o.SshPortSet = true; break;
                case "--user": o.Username = Next("--user"); o.UsernameSet = true; break;
                case "--service":
                    var s = Next("--service");
                    o.ServiceSet = true;
                    o.Service = string.Equals(s, "auto", StringComparison.OrdinalIgnoreCase) ? null : s;
                    if (o.Service is not null && Services.Find(o.Service) is null)
                        throw new ArgumentException(
                            $"Unknown service '{s}'. Use ollama, colibri, magnitude or auto.");
                    break;
                case "--remote-port": o.RemotePort = NextPort("--remote-port"); break;
                case "--base-path": o.BasePath = Next("--base-path"); break;
                case "--model": o.Model = Next("--model"); break;
                case "--api-key": o.ApiKey = Next("--api-key"); break;
                case "--system": o.SystemPrompt = Next("--system"); break;
                case "--accept-new-host-key": o.AcceptNewHostKey = true; break;
                case "--known-hosts": o.KnownHostsPath = Next("--known-hosts"); break;
                case "--list-models": o.ListModelsOnly = true; break;
                default: throw new ArgumentException($"Unknown option '{args[i]}'. Try --help.");
            }
        }
        return o;
    }

    /// <summary>Fill in anything missing by prompting. Returns false if the user bailed out.</summary>
    public bool PromptForMissing()
    {
        KeyFile ??= ConsoleInput.Prompt("Private key file",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".ssh", "id_ed25519"));
        KeyFile = ExpandHome(KeyFile);
        if (!File.Exists(KeyFile))
        {
            Console.Error.WriteLine($"Private key file not found: {KeyFile}");
            return false;
        }

        while (string.IsNullOrWhiteSpace(Host))
            Host = ConsoleInput.Prompt("Server IP address or hostname");

        if (!SshPortSet)
        {
            var text = ConsoleInput.Prompt("Server SSH port", SshPort.ToString());
            if (!int.TryParse(text, out var p) || p is < 1 or > 65535)
            {
                Console.Error.WriteLine($"'{text}' is not a valid port.");
                return false;
            }
            SshPort = p;
        }

        if (!UsernameSet)
        {
            var user = ConsoleInput.Prompt("SSH username", Username);
            if (!string.IsNullOrWhiteSpace(user))
                Username = user.Trim();
        }

        if (!ServiceSet && Service is null && RemotePort is null)
        {
            var choice = ConsoleInput.Prompt(
                "Service (ollama / colibri / magnitude / auto)", "auto");
            if (!string.Equals(choice, "auto", StringComparison.OrdinalIgnoreCase))
            {
                if (Services.Find(choice) is null)
                {
                    Console.Error.WriteLine($"Unknown service '{choice}'.");
                    return false;
                }
                Service = choice;
            }
        }
        return true;
    }

    private static string ExpandHome(string path) =>
        path.StartsWith("~/") || path.StartsWith("~\\")
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..])
            : path;
}
