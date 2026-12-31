# remote-ai-client

Want to self-host your LLM, but would like it to be on a different (or remote) server?

Generic SSH-tunneled chat client for remote LLM server (hosted by Ollama / llama.cpp / vLLM / Colibri / Magnitude).

```
┌────────────────┐      SSH tunnel (encrypted)      ┌──────────────────────────────┐
│  Your laptop   │ ───────────────────────────────▶ │  Remote server               │
│                │      random local port           │                              │
│  RemoteAi-     │                                  │  LLM  (e.g. Qwen3.6)         │
│  Client.exe    │ ◀──────── chat replies ────────  │                              │
│                │          (streaming)             │  Ollama      :11434          │
│  No local AI   │                                  │  llama.cpp   :8080           │
│  involved      │                                  │  vLLM        :8000           │
└────────────────┘                                  │  Colibri     :8000           │
                                                    │  Magnitude   :10100          │
                                                    │                              │
                                                    │  (only listens on 127.0.0.1) │
                                                    │  (API never exposed publicly)│
                                                    └──────────────────────────────┘
```

It establishes the SSH connection **and** the AI chat itself, so local vs remote
can never be mistaken. The remote API is reached only through an SSH local port
forward on a random free loopback port, owned by this process and torn down when
it exits. It never starts a local AI server and never invokes `ollama.exe`
(the Windows Ollama CLI auto-launches a local server when nothing answers —
the trap this program exists to avoid).

Design notes: [docs/DESIGN.md](docs/DESIGN.md).
First-time setup (key pair, server registration, first run):
[docs/SETUP.md](docs/SETUP.md).
Day-to-day use (options, chatting, thinking display):
[docs/USER-GUIDE.md](docs/USER-GUIDE.md).

## Status

Tested end-to-end from Windows against real servers (Dec 2026):

| Server | Authentication | Service |
| --- | --- | --- |
| Vast.ai | Key-pair (default) | Ollama, Colibri, Magnitude |
| Prepare.sh | `--PwdAuth` | Colibri / Magnitude (mock) |
| InstaBox | `--TokenAsUsernameAuth` | Colibri / Magnitude (mock), llama.cpp and vLLM (real LLM, no GPU) |

All three authentication modes work, including masked passphrase /
password / token entry, host-key confirmation and pinning, service
auto-detection, streaming chat with hidden-by-default reasoning, and
clean disconnect with nothing left listening. Wrong-mode authentication
fails cleanly with an explanatory error (no silent fallback).

## Download

Prebuilt Windows executable on the
[Releases page](https://github.com/ClementYip1713/remote-ai-client/releases):
`RemoteAiClient-win-x64.zip` contains a single self-contained
`RemoteAiClient.exe` (no .NET install needed). The executable is not
code-signed, so Windows SmartScreen may warn on first run
("Windows protected your PC") — choose **More info → Run anyway** if
you trust the download; each release lists the zip's SHA-256 so you
can verify it.

## Usage

For help, type:

```
RemoteAiClient.exe --help
```

To connect:

```
RemoteAiClient --key C:\Users\you\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345
```

Anything omitted is prompted interactively (key file, host, SSH port,
SSH username, service).
The key passphrase is asked with masked entry. Public-key
authentication is the default and the preferred method (e.g. a
Vast.ai machine). Two alternatives exist for servers that give no key
option; each must be explicitly specified, and the three cannot be
combined: `--PwdAuth` for a password-only server (e.g. Prepare.sh
machines; no key
file; password prompted with masked entry only after the host key is
verified, never stored), and `--TokenAsUsernameAuth` for gateways
where the SSH username itself is a bearer token (e.g. InstaBox; no key
or password is verified — the token is always prompted with masked
entry, and `--user` is refused in this mode so the token can never
land on the command line, in shell history, or in process lists;
e.g. InstaBox machines). On first connection to a server,
its host-key fingerprint is shown for confirmation and remembered in
`~/.remote-ai-client/known_hosts.json`; a later **changed** key is refused
outright (delete the entry deliberately if the server was rebuilt).

Service is auto-detected by probing the known remote ports
(Ollama 11434, llama.cpp 8080, vLLM/Colibri 8000, Magnitude 10100), or pinned with
`--service ollama|llamacpp|colibri|vllm|magnitude`. Services sharing a port
(Colibri and vLLM both default to 8000) are told apart by fingerprinting the
`/models` response, not by port. `--remote-port` and `--base-path`
override the defaults. If the LLM host endpoint requires a password (e.g. Magnitude),
it is prompted (masked) when the server asks for one. If the server lists several models you pick one;
a single model is used automatically (`--model <id>` to pin).

A header banner shows the service, server, and full model id once; the
per-message prompt is a plain `you>`:

```
============================================================
  REMOTE COLIBRI  203.0.113.10  model: qwen3.6-colibri
  via SSH tunnel 127.0.0.1:55247 -> server port 8000
  This is the REMOTE server. No local AI is involved.
============================================================
you>
```

`/bye` or `/exit` quits (SSH disconnects, nothing left listening),
`/clear` resets conversation history. Replies stream in cyan; the
model's reasoning is hidden by default behind a brief `[thinking...]`
indicator — `/thinking` in chat (or `--show-thinking` at startup)
shows it dimmed in grey, separated from the answer. `--list-models` connects, lists
models and exits — a quick connectivity check. `--help` for all options.

## Build

Requires the .NET 8 SDK.

```
dotnet build src/RemoteAiClient_dotnet -c Release
```

Single self-contained Windows executable (no .NET install needed on the laptop):

```
dotnet publish src/RemoteAiClient_dotnet -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

## Safety properties

- Random free **local** tunnel port (never a fixed 11435) — cannot collide
  with, or be mistaken for, a local Ollama.
- Tunnel ownership verified (SSH up, forward started, loopback connect
  succeeds) before any request is sent; fails loudly otherwise.
- Host-key fingerprint confirmed on first connection, pinned afterwards.
  With `--PwdAuth` the password is prompted only after that verification
  and sent only inside the encrypted SSH connection. With
  `--TokenAsUsernameAuth` the token is never echoed in the client's own
  output. Server-side good
  practice remains key-only: `PubkeyAuthentication yes`,
  `PasswordAuthentication no` (Vast.ai enforces this).
- Deterministic cleanup via `Dispose`: forwarded port and SSH connection
  close with the program.
- API ports are never exposed publicly; everything rides the SSH tunnel.

## License

MIT — see [LICENSE](LICENSE).
