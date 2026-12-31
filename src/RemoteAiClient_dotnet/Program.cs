using System.Net;
using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace RemoteAiClient;

/// <summary>
/// Remote AI Client: establishes an SSH connection AND the AI chat itself, so
/// local vs remote can never be mistaken. The API is reached only through an
/// SSH local port forward on a random free loopback port, owned by this
/// process and torn down deterministically on exit. This program never starts
/// a local AI server and never invokes ollama.exe.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        // Model replies contain emoji/Unicode; default Windows console code
        // page renders them as ??. UTF-8 output fixes it in Windows Terminal.
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* redirected */ }
        Options options;
        try { options = Options.Parse(args); }
        catch (ArgumentException ex) { Console.Error.WriteLine(ex.Message); return 2; }

        if (!options.PromptForMissing()) return 2;

        // Default: public-key authentication. With --PwdAuth: password
        // authentication, prompted only AFTER host-key verification below,
        // so the password is never sent to an unverified server. With
        // --TokenAsUsernameAuth: the username itself is a bearer token
        // (gateway style, e.g. InstaBox) and the server verifies neither
        // key nor password. SSH.NET has no public "none" authentication
        // method, but it always tries SSH "none" authentication first to
        // learn the supported methods; a token gateway accepts that based
        // on the username alone, so the placeholder password below is
        // never actually used (and is empty, never prompted). If a server
        // does not accept none-auth, authentication simply fails.
        AuthenticationMethod phase1Auth;
        PrivateKeyFile? keyFile = null;
        if (options.PwdAuth || options.TokenAuth)
        {
            // Phase 1 aborts before authentication, so this placeholder
            // password is never sent; with --PwdAuth the real one is
            // prompted later, with --TokenAsUsernameAuth there is none.
            phase1Auth = new PasswordAuthenticationMethod(options.Username, string.Empty);
        }
        else
        {
            try { keyFile = LoadKey(options.KeyFile!); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Could not load private key '{options.KeyFile}': {ex.Message}");
                return 2;
            }
            phase1Auth = new PrivateKeyAuthenticationMethod(options.Username, keyFile);
        }

        var knownHosts = new KnownHosts(options.KnownHostsPath);

        // In token mode the username is a credential: never print it.
        var displayUser = options.TokenAuth ? "<token>" : options.Username;
        Console.WriteLine($"Connecting via SSH to {displayUser}@{options.Host}:{options.SshPort} ...");

        // Phase 1: fetch the host key on a throwaway connection that aborts
        // before authentication, then verify/confirm it OUTSIDE any timeout.
        // SSH.NET's ConnectionInfo.Timeout covers the whole Connect() call,
        // including the HostKeyReceived callback — prompting inside it meant
        // a human comparing fingerprints was killed after 30 seconds.
        // Confirmation here has no time limit; a mismatch is refused before
        // any authentication attempt.
        (string KeyType, byte[] HostKey)? fetched;
        try { fetched = FetchHostKey(options, phase1Auth); }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SSH connection failed: {ex.Message}");
            return 1;
        }
        if (fetched is null)
        {
            Console.Error.WriteLine("SSH connection failed: server presented no host key.");
            return 1;
        }
        bool hostKeyTrusted;
        try
        {
            hostKeyTrusted = knownHosts.Verify(
                options.Host!, options.SshPort, fetched.Value.KeyType, fetched.Value.HostKey,
                options.AcceptNewHostKey);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Host-key verification error: {ex}");
            hostKeyTrusted = false;
        }
        if (!hostKeyTrusted) return 1;
        var trustedFingerprint = KnownHosts.FingerprintOf(fetched.Value.HostKey);

        // Phase 2: the real connection, 30s network timeout. The handler is
        // non-interactive: it only checks the presented key is still the one
        // just verified, refusing if it changed between phases.
        AuthenticationMethod auth = phase1Auth;
        if (options.PwdAuth)
        {
            var password = ConsoleInput.ReadSecret(
                $"SSH password for {options.Username}@{options.Host}: ");
            auth = new PasswordAuthenticationMethod(options.Username, password);
        }
        using var ssh = new SshClient(MakeConnectionInfo(options, auth));
        // Keepalives: some servers (Vast images: ClientAliveInterval 10,
        // ClientAliveCountMax 2) drop an idle SSH connection after ~20-30s,
        // which killed the tunnel while sitting at the chat prompt. A 5s
        // keepalive keeps the session — and tunnel — alive while thinking.
        ssh.KeepAliveInterval = TimeSpan.FromSeconds(5);
        ssh.HostKeyReceived += (_, e) =>
        {
            e.CanTrust = KnownHosts.FingerprintOf(e.HostKey) == trustedFingerprint;
            if (!e.CanTrust)
                Console.Error.WriteLine(
                    "Host key changed between verification and connection; refusing.");
        };
        try { ssh.Connect(); }
        catch (SshAuthenticationException)
        {
            // One attempt only, no retry loop. Do not echo any secret.
            Console.Error.WriteLine(options.TokenAuth
                ? $"SSH authentication failed: token rejected for " +
                  $"<token>@{options.Host}. Check the token is correct and " +
                  "has not expired or been revoked, and that this server " +
                  "really uses token-as-username authentication."
                : options.PwdAuth
                ? $"SSH authentication failed: password rejected for " +
                  $"{options.Username}@{options.Host}. Check the username and " +
                  "password, and that the server allows PasswordAuthentication."
                : $"SSH authentication failed: key rejected for " +
                  $"{options.Username}@{options.Host}. Check the username and " +
                  "that the public key is registered on the server.");
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SSH connection failed: {ex.Message}");
            return 1;
        }
        Console.WriteLine("SSH connected.");

        try
        {
            return await RunSessionAsync(ssh, options);
        }
        finally
        {
            // Deterministic teardown: forwarded ports are disposed by the
            // session; here the SSH connection itself closes with the program.
            try { if (ssh.IsConnected) ssh.Disconnect(); } catch { /* exiting anyway */ }
            Console.WriteLine("SSH disconnected. Nothing left listening.");
        }
    }

    private static ConnectionInfo MakeConnectionInfo(
        Options options, AuthenticationMethod auth) =>
        new(options.Host!, options.SshPort, options.Username, auth)
        {
            Timeout = TimeSpan.FromSeconds(30),
        };

    /// <summary>Phase 1: connect only far enough to learn the host key.
    /// The handler captures it and refuses trust, so SSH.NET aborts before
    /// authentication; the resulting exception is expected. Returns null if
    /// no host key was presented.</summary>
    private static (string KeyType, byte[] HostKey)? FetchHostKey(
        Options options, AuthenticationMethod auth)
    {
        (string KeyType, byte[] HostKey)? captured = null;
        using var probe = new SshClient(MakeConnectionInfo(options, auth));
        probe.HostKeyReceived += (_, e) =>
        {
            captured = (e.HostKeyName, e.HostKey);
            e.CanTrust = false; // abort before authentication, by design
        };
        try { probe.Connect(); }
        catch (Exception) when (captured is not null)
        {
            // Expected: refusing trust aborts the handshake after key exchange.
        }
        try { if (probe.IsConnected) probe.Disconnect(); } catch { /* probe only */ }
        return captured;
    }

    private static PrivateKeyFile LoadKey(string path)
    {
        try { return new PrivateKeyFile(path); }
        catch (SshPassPhraseNullOrEmptyException)
        {
            var passphrase = ConsoleInput.ReadSecret($"Passphrase for {path}: ");
            return new PrivateKeyFile(path, passphrase);
        }
        catch (Exception ex) when (ex.Message.Contains("passphrase", StringComparison.OrdinalIgnoreCase)
                                   || ex.Message.Contains("encrypted", StringComparison.OrdinalIgnoreCase))
        {
            var passphrase = ConsoleInput.ReadSecret($"Passphrase for {path}: ");
            return new PrivateKeyFile(path, passphrase);
        }
    }

    /// <summary>One established service connection: tunnel + API client + models.</summary>
    private sealed class Session(
        ServiceProfile profile, ForwardedPortLocal tunnel, ChatApi api, List<string> models)
        : IDisposable
    {
        public ServiceProfile Profile { get; } = profile;
        public ForwardedPortLocal Tunnel { get; } = tunnel;
        public ChatApi Api { get; } = api;
        public List<string> Models { get; } = models;
        public void Dispose()
        {
            Api.Dispose();
            try { if (Tunnel.IsStarted) Tunnel.Stop(); } catch { /* exiting anyway */ }
            Tunnel.Dispose();
        }
    }

    private static async Task<int> RunSessionAsync(SshClient ssh, Options options)
    {
        // Auto-detect probes each distinct port+base-path once; services
        // sharing a port (colibri/vllm on 8000) are told apart afterwards
        // by fingerprinting the /models response.
        var candidates = options.Service is not null
            ? new[] { Services.Find(options.Service)! }
            : Services.All
                .GroupBy(p => (options.RemotePort ?? p.DefaultRemotePort,
                               options.BasePath ?? p.DefaultBasePath))
                .Select(g => g.First())
                .ToArray();

        Session? session = null;
        foreach (var profile in candidates)
        {
            session = await TryServiceAsync(ssh, options, profile);
            if (session is not null) break;
            if (candidates.Length == 1) return 1; // explicit service failed; error already printed
            Console.WriteLine($"  ... no {profile.Name} answering, trying next service.");
        }
        if (session is null)
        {
            Console.Error.WriteLine(
                "No supported service answered on the server " +
                "(tried ollama:11434, llamacpp:8080, colibri/vllm:8000, magnitude:10100). " +
                "Is the AI server running there? Use --service/--remote-port to override.");
            return 1;
        }

        using (session)
        {
            var model = PickModel(options, session.Models);
            if (model is null) return 1;

            Console.WriteLine();
            Console.WriteLine("============================================================");
            Console.WriteLine($"  REMOTE {session.Profile.Name.ToUpperInvariant()}  {options.Host}  model: {model}");
            Console.WriteLine($"  via SSH tunnel 127.0.0.1:{session.Tunnel.BoundPort} -> server port " +
                              $"{options.RemotePort ?? session.Profile.DefaultRemotePort}");
            Console.WriteLine("  This is the REMOTE server. No local AI is involved.");
            Console.WriteLine("============================================================");

            if (options.ListModelsOnly)
            {
                Console.WriteLine("Models on the remote server:");
                foreach (var m in session.Models) Console.WriteLine($"  {m}");
                return 0;
            }

            return await ChatLoopAsync(ssh, session, model, options);
        }
    }

    /// <summary>Open a tunnel to one service's remote port and probe /models.
    /// Returns null (tunnel torn down) if nothing usable answers.</summary>
    private static async Task<Session?> TryServiceAsync(
        SshClient ssh, Options options, ServiceProfile profile)
    {
        var remotePort = options.RemotePort ?? profile.DefaultRemotePort;
        var basePath = options.BasePath ?? profile.DefaultBasePath;
        var localPort = FreeLoopbackPort();

        var tunnel = new ForwardedPortLocal("127.0.0.1", (uint)localPort, "127.0.0.1", (uint)remotePort);
        ssh.AddForwardedPort(tunnel);
        try
        {
            tunnel.Start();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not start local tunnel port {localPort}: {ex.Message}");
            ssh.RemoveForwardedPort(tunnel);
            tunnel.Dispose();
            return null;
        }

        // Verify OUR tunnel owns the local port before sending anything:
        // the SSH connection is up, the forward is started, and a loopback
        // connect to the bound port succeeds through it.
        if (!ssh.IsConnected || !tunnel.IsStarted || !await CanConnectAsync(localPort))
        {
            Console.Error.WriteLine(
                $"Tunnel verification failed for local port {localPort}; refusing to send requests.");
            ssh.RemoveForwardedPort(tunnel);
            tunnel.Stop(); tunnel.Dispose();
            return null;
        }

        var hostPwd = options.LlmHostPwd;
        var api = new ChatApi(localPort, basePath, hostPwd);
        try
        {
            List<string> models;
            string rawModels;
            try
            {
                (models, rawModels) = await api.ListModelsAsync(CancellationToken.None);
            }
            catch (ChatApi.ApiException ex) when (ex.Status is 401 or 403 && hostPwd is null)
            {
                // Service is there but wants an endpoint password. Ask, then retry once.
                Console.WriteLine($"{profile.Name} is answering but requires an LLM host password.");
                hostPwd = ConsoleInput.ReadSecret($"LLM host password for {profile.Name}: ");
                api.Dispose();
                api = new ChatApi(localPort, basePath, hostPwd);
                (models, rawModels) = await api.ListModelsAsync(CancellationToken.None);
            }
            // Identity from response shape, not from the probed port.
            var identified = Services.Identify(rawModels, basePath) ?? profile;
            Console.WriteLine(
                $"Found {identified.Name} on remote port {remotePort} " +
                $"({models.Count} model(s)) via local tunnel port {localPort}.");
            return new Session(identified, tunnel, api, models);
        }
        catch (Exception ex)
        {
            api.Dispose();
            ssh.RemoveForwardedPort(tunnel);
            try { tunnel.Stop(); } catch { /* already down */ }
            tunnel.Dispose();
            if (options.Service is not null)
                Console.Error.WriteLine(
                    $"Could not reach {profile.Name} at remote port {remotePort}{basePath}: {ex.Message}");
            return null;
        }
    }

    private static string? PickModel(Options options, List<string> models)
    {
        if (options.Model is not null)
        {
            if (models.Count > 0 && !models.Contains(options.Model))
                Console.WriteLine(
                    $"Note: model '{options.Model}' is not in the server's list " +
                    $"({string.Join(", ", models)}); trying it anyway.");
            return options.Model;
        }
        if (models.Count == 0)
        {
            Console.Error.WriteLine("The server reports no models. Pull/load a model there first.");
            return null;
        }
        if (models.Count == 1) return models[0];
        Console.WriteLine("Models on the remote server:");
        for (var i = 0; i < models.Count; i++)
            Console.WriteLine($"  {i + 1}. {models[i]}");
        while (true)
        {
            var choice = ConsoleInput.Prompt($"Pick a model (1-{models.Count})", "1");
            if (int.TryParse(choice, out var n) && n >= 1 && n <= models.Count)
                return models[n - 1];
            var byName = models.FirstOrDefault(m =>
                string.Equals(m, choice, StringComparison.OrdinalIgnoreCase));
            if (byName is not null) return byName;
            Console.WriteLine("Please enter a number from the list, or a model name.");
        }
    }

    private static async Task<int> ChatLoopAsync(
        SshClient ssh, Session session, string model, Options options)
    {
        var history = new List<ChatMessage>();
        if (!string.IsNullOrWhiteSpace(options.SystemPrompt))
            history.Add(new ChatMessage("system", options.SystemPrompt));

        var showThinking = options.ShowThinking;
        Console.WriteLine("Type your message. /bye or /exit quits, /clear resets history, " +
            "/thinking toggles reasoning display (hidden by default).");
        while (true)
        {
            Console.WriteLine();
            // Plain prompt: REMOTE service/host/model detail is in the
            // header banner above, shown once (Clement, Dec 26 2026).
            Console.Write("you> ");
            var input = Console.ReadLine();
            if (input is null) break; // EOF (Ctrl+Z / piped input exhausted)
            input = input.Trim();
            if (input.Length == 0) continue;
            if (input is "/bye" or "/exit" or "/quit") break;
            if (input == "/clear")
            {
                history.RemoveAll(m => m.Role != "system");
                Console.WriteLine("(history cleared)");
                continue;
            }
            if (input == "/thinking")
            {
                showThinking = !showThinking;
                Console.WriteLine(showThinking
                    ? "(thinking shown — dim grey, before the cyan answer)"
                    : "(thinking hidden — brief [thinking...] indicator only)");
                continue;
            }

            if (!ssh.IsConnected || !session.Tunnel.IsStarted)
            {
                Console.Error.WriteLine("SSH tunnel is down; cannot send. Exiting.");
                return 1;
            }

            history.Add(new ChatMessage("user", input));
            // Reasoning is display-only: never added to history (only the
            // answer text returned by ChatStreamAsync is). Hidden by default
            // behind a one-time [thinking...] indicator; when shown it is
            // dim grey with a clear break before the cyan answer.
            SetColor(ConsoleColor.Cyan);
            Console.Write("assistant> ");
            ResetColor();
            var reasoningStarted = false;
            var answerStarted = false;
            try
            {
                var reply = await session.Api.ChatStreamAsync(
                    model, history,
                    onContent: text =>
                    {
                        if (!answerStarted)
                        {
                            answerStarted = true;
                            if (reasoningStarted) Console.WriteLine(); // break after thinking
                            SetColor(ConsoleColor.Cyan);
                        }
                        Console.Write(text);
                    },
                    onReasoning: text =>
                    {
                        if (!reasoningStarted)
                        {
                            reasoningStarted = true;
                            SetColor(ConsoleColor.DarkGray);
                            Console.Write(showThinking ? "[thinking] " : "[thinking...]");
                            if (!showThinking) ResetColor();
                        }
                        if (showThinking) Console.Write(text);
                    },
                    CancellationToken.None);
                ResetColor();
                Console.WriteLine();
                history.Add(new ChatMessage("assistant", reply));
            }
            catch (Exception ex)
            {
                ResetColor();
                Console.WriteLine();
                Console.Error.WriteLine($"Request failed: {ex.Message}");
                history.RemoveAt(history.Count - 1); // let the user retry the same prompt
            }
        }
        ResetColor();
        Console.WriteLine("Bye.");
        return 0;
    }

    // Colours only on a real terminal; redirected output stays plain text
    // (no ANSI codes in logs/pipes).
    private static void SetColor(ConsoleColor color)
    {
        if (!Console.IsOutputRedirected) Console.ForegroundColor = color;
    }

    private static void ResetColor()
    {
        if (!Console.IsOutputRedirected) Console.ResetColor();
    }

    private static int FreeLoopbackPort()
    {
        // Bind port 0, let the OS pick a free port, release it for the tunnel.
        // (Tiny race if another process grabs it first; tunnel.Start would
        // then fail loudly rather than silently talk to the wrong service.)
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<bool> CanConnectAsync(int port)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            return client.Connected;
        }
        catch { return false; }
    }
}
