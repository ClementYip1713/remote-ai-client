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
    public string? LlmHostPwd;
    public string? SystemPrompt;
    public bool AcceptNewHostKey;
    public string? KnownHostsPath;
    public bool ListModelsOnly;
    public bool ShowThinking;        // --show-thinking: reasoning shown (dim) from the start
    public bool PwdAuth;             // --PwdAuth: SSH password auth instead of key (default)
    public bool TokenAuth;           // --TokenAsUsernameAuth: username itself is a bearer token

    public static void PrintHelp()
    {
        Console.WriteLine("""
            RemoteAiClient — SSH-tunneled chat client for remote Ollama / llama.cpp /
            Colibri / vLLM / Magnitude

            How it runs:
              1. Connects to your server by SSH. By default it uses your
                 private key (passphrase prompted, masked, if the key has
                 one). With --PwdAuth it uses an SSH password instead
                 (prompted, masked, only after the host key is verified)
                 — for password-only servers. With --TokenAsUsernameAuth
                 the SSH username itself is a bearer token (gateway style,
                 e.g. InstaBox) and no key or password is used. Key auth
                 is the default and preferred.
                 On first connection the server's host-key fingerprint is
                 shown for you to confirm — take as long as you need — then
                 remembered; a later CHANGED key is refused outright.
              2. Opens an SSH tunnel on a random free local port to the AI
                 service on the server (Ollama 11434, llama.cpp 8080, Colibri/vLLM 8000,
                 Magnitude 10100). The service is auto-detected by probing
                 those ports, or pinned with --service. The API is reached
                 only through the tunnel; it is never exposed publicly.
              3. Lists the server's models (you pick if there are several),
                 shows a header banner with the service, server, and full
                 model id once, then drops you at a plain chat prompt: you>
                 Replies stream in cyan. The model's reasoning is hidden
                 by default (a brief [thinking...] indicator only); type
                 /thinking in chat, or pass --show-thinking, to see it
                 dimmed in grey, separated from the answer.
              4. /bye or /exit quits: SSH disconnects, tunnel closes, nothing
                 is left listening. This program never starts a local AI
                 server and never invokes ollama.exe, so local vs remote
                 can never be mistaken.

            Usage:
              RemoteAiClient [options]

            Examples:
              Interactive (prompts for key, host, SSH port, username, service):
                RemoteAiClient
              Vast.ai instance running Colibri:
                RemoteAiClient --key C:\Users\you\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345 --service colibri
              Magnitude (LLM host password prompted, masked):
                RemoteAiClient --key C:\Users\you\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345 --service magnitude
              Connectivity check only:
                RemoteAiClient --host 203.0.113.10 --ssh-port 1345 --list-models
              Password-only server (no key file; password prompted, masked):
                RemoteAiClient --PwdAuth --host 203.0.113.10 --ssh-port 2222 --user alice
              Token-as-username gateway (token prompted, masked):
                RemoteAiClient --TokenAsUsernameAuth --host ssh.example.sh --ssh-port 2222 --service colibri

            Connection (prompted interactively if omitted):
              --key <path>          Private key file (passphrase prompted, masked).
                                    This is the default authentication.
              --PwdAuth             Use SSH password authentication instead of a
                                    key (alias --pwd-auth). No key file is used;
                                    the password is prompted with masked entry
                                    after host-key verification, never stored.
                                    Cannot be combined with --key or
                                    --TokenAsUsernameAuth.
              --TokenAsUsernameAuth The SSH username itself is a bearer token
                                    (alias --token-as-username-auth), as some
                                    gateways use (e.g. InstaBox): the server
                                    verifies neither key nor password. No key
                                    file or password is used. The token is
                                    always prompted with masked entry; --user
                                    is refused in this mode so the token can
                                    never land on the command line, in shell
                                    history, or in process lists. Treat the
                                    token like a password. Cannot be combined
                                    with --key, --PwdAuth, or --user.
              --host <ip|hostname>  Server IP address or hostname
              --ssh-port <port>     Server SSH port (default 22; Vast gives a mapped port)
              --user <name>         SSH username (default root). Refused with
                                    --TokenAsUsernameAuth: the token is only
                                    ever entered at the masked prompt.

            Service:
              --service <name>      ollama | llamacpp | colibri | vllm | magnitude | auto (default auto-detect)
              --remote-port <port>  Override the service's remote API port
              --base-path <path>    Override the API base path (default /v1, magnitude /inference/v1)
              --model <id>          Model id (default: pick from the server's list)
              --llm-host-pwd <pwd>  LLM host endpoint password (e.g. Magnitude).
                                    Prefer the masked prompt; a password on the
                                    command line is visible in process lists.
              --system <text>       System prompt for the chat
              --show-thinking       Show the model's reasoning (dim grey) from the
                                    start; default is hidden. /thinking toggles
                                    it in chat either way.

            Safety / misc:
              --accept-new-host-key Trust a new server host key without asking
                                    (a CHANGED key is still refused)
              --known-hosts <path>  Known-hosts store location
                                    (default ~/.remote-ai-client/known_hosts.json)
              --list-models         Connect, list models, and exit (connectivity check)
              --help                This help

            In chat: /bye or /exit quits, /clear resets the conversation history,
            /thinking toggles showing the model's reasoning (hidden by default,
            dim grey when shown; the answer itself is cyan).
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
                            $"Unknown service '{s}'. Use ollama, llamacpp, colibri, vllm, magnitude or auto.");
                    break;
                case "--remote-port": o.RemotePort = NextPort("--remote-port"); break;
                case "--base-path": o.BasePath = Next("--base-path"); break;
                case "--model": o.Model = Next("--model"); break;
                case "--llm-host-pwd": o.LlmHostPwd = Next("--llm-host-pwd"); break;
                case "--system": o.SystemPrompt = Next("--system"); break;
                case "--accept-new-host-key": o.AcceptNewHostKey = true; break;
                case "--known-hosts": o.KnownHostsPath = Next("--known-hosts"); break;
                case "--list-models": o.ListModelsOnly = true; break;
                case "--show-thinking": o.ShowThinking = true; break;
                case "--PwdAuth": case "--pwd-auth": o.PwdAuth = true; break;
                case "--TokenAsUsernameAuth": case "--token-as-username-auth":
                    o.TokenAuth = true; break;
                default: throw new ArgumentException($"Unknown option '{args[i]}'. Try --help.");
            }
        }
        if (o.PwdAuth && o.KeyFile is not null)
            throw new ArgumentException(
                "--PwdAuth and --key are mutually exclusive: use one authentication method. Try --help.");
        if (o.TokenAuth && o.KeyFile is not null)
            throw new ArgumentException(
                "--TokenAsUsernameAuth and --key are mutually exclusive: use one authentication method. Try --help.");
        if (o.TokenAuth && o.PwdAuth)
            throw new ArgumentException(
                "--TokenAsUsernameAuth and --PwdAuth are mutually exclusive: use one authentication method. Try --help.");
        if (o.TokenAuth && o.UsernameSet)
            throw new ArgumentException(
                "--user is not accepted with --TokenAsUsernameAuth: the token must be entered " +
                "at the masked prompt, so it never lands on the command line, in shell history, " +
                "or in process lists. Remove --user and rerun. Try --help.");
        return o;
    }

    /// <summary>Fill in anything missing by prompting. Returns false if the user bailed out.</summary>
    public bool PromptForMissing()
    {
        if (!PwdAuth && !TokenAuth)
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

        if (TokenAuth)
        {
            // The username IS the credential: always prompt masked, never
            // echo it. --user is refused in this mode (Parse), so the token
            // can never arrive via the command line / shell history.
            Username = ConsoleInput.ReadSecret("SSH token (username): ").Trim();
            if (Username.Length == 0)
            {
                Console.Error.WriteLine("SSH token must not be empty.");
                return false;
            }
        }
        else if (!UsernameSet)
        {
            var user = ConsoleInput.Prompt("SSH username", Username);
            if (!string.IsNullOrWhiteSpace(user))
                Username = user.Trim();
        }

        if (!ServiceSet && Service is null && RemotePort is null)
        {
            var choice = ConsoleInput.Prompt(
                "Service (ollama / llamacpp / colibri / magnitude / auto)", "auto");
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
