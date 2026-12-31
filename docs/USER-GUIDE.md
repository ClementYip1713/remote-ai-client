# Remote AI Client — user guide

How to use the Remote AI Client day to day: start it, connect, chat,
and quit. This guide is the long form of `--help`.

First-time setup — generating your SSH key pair, registering the public
key with Vast.ai or on a Linux server, and starting the AI service — is
in [SETUP.md](SETUP.md). Building the client from source is a developer
task, covered in the README.

## What it does

RemoteAiClient is an SSH-tunneled chat client for remote Ollama /
vLLM / Colibri / Magnitude servers. It establishes the SSH connection **and**
the AI chat itself, so local vs remote can never be mistaken. It never
starts a local AI server and never invokes `ollama.exe` (the Windows
Ollama CLI auto-launches a local server when nothing answers — the trap
this program exists to avoid).

## How it runs

1. **SSH connect.** By default it connects to your server by SSH
   using your private key (passphrase prompted with masked entry if
   the key has one). With `--PwdAuth` it uses an SSH password instead,
   and with `--TokenAsUsernameAuth` the username itself is a bearer
   token (see "Authentication" below). On first connection the server's host-key fingerprint is
   shown for you to confirm — take as long as you need — then
   remembered; a later **changed** key is refused outright.
2. **Tunnel.** It opens an SSH tunnel on a random free local port to
   the AI service on the server (Ollama 11434, llama.cpp 8080, vLLM/Colibri 8000,
   Magnitude 10100). The service is auto-detected by probing those ports, or
   pinned with `--service`. The API is reached only through the
   tunnel; it is never exposed publicly.
3. **Model and chat.** It lists the server's models (you pick if there
   are several), shows a header banner with the service, server, and
   full model id once, then drops you at a plain chat prompt: `you>`.
   Replies stream in cyan. The model's reasoning is hidden by default
   (a brief `[thinking...]` indicator only); type `/thinking` in chat,
   or pass `--show-thinking`, to see it dimmed in grey, separated from
   the answer.
4. **Quit.** `/bye` or `/exit` quits: SSH disconnects, the tunnel
   closes, and nothing is left listening on your laptop.

## Starting it

Interactive — prompts for anything omitted, in this order: private key
file, server IP address or hostname, SSH port, SSH username, service.
Pressing Enter accepts the bracketed default.

```
.\RemoteAiClient.exe
```

Vast.ai instance running Colibri (Vast maps SSH to a non-standard
port, e.g. `1345` — that is the `--ssh-port` value, not 22; the
username on Vast is `root`):

```
.\RemoteAiClient.exe --key C:\Users\you\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345 --service colibri
```

Magnitude (LLM host password prompted, masked, when the server asks for one):

```
.\RemoteAiClient.exe --key C:\Users\you\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345 --service magnitude
```

Auto-detect the service by probing (this is also the default when
`--service` is omitted and you accept `auto` at the prompt; explicit
`--service auto` counts as answered and does not prompt):

```
.\RemoteAiClient.exe --key C:\Users\you\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345 --service auto
```

Password-only server — no key file, password prompted (masked) after
host-key verification. Interactive prompts then run host, SSH port,
username, service, and the password at connect time:

```
.\RemoteAiClient.exe --PwdAuth --host 203.0.113.10 --ssh-port 2222 --user alice
```

Token-as-username gateway (e.g. InstaBox) — no key file, no password;
the username is the credential. Interactive prompts run host, SSH
port, token (masked), service. `--user` is refused in this mode: the
token is only ever entered at the masked prompt, so it never lands on
the command line or in shell history:

```
.\RemoteAiClient.exe --TokenAsUsernameAuth --host ssh.instabox.sh --ssh-port 2222 --service colibri
```

Connectivity check only — connect, list models, and exit:

```
.\RemoteAiClient.exe --key C:\Users\you\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345 --list-models
```

## All options

Connection (prompted interactively if omitted):

| Option | Meaning |
|---|---|
| `--key <path>` | Private key file (passphrase prompted, masked). Default authentication |
| `--PwdAuth` | SSH password authentication instead of a key (alias `--pwd-auth`). No key file; password prompted masked after host-key verification, never stored. Cannot be combined with `--key` or `--TokenAsUsernameAuth` |
| `--TokenAsUsernameAuth` | The SSH username itself is a bearer token (alias `--token-as-username-auth`), gateway style (e.g. InstaBox); neither key nor password is verified. Token always prompted masked; `--user` is refused in this mode. Cannot be combined with `--key`, `--PwdAuth`, or `--user` |
| `--host <ip\|hostname>` | Server IP address or hostname |
| `--ssh-port <port>` | Server SSH port (default 22; Vast gives a mapped port) |
| `--user <name>` | SSH username (default `root`). Refused with `--TokenAsUsernameAuth` — the token is only ever entered at the masked prompt |

Service:

| Option | Meaning |
|---|---|
| `--service <name>` | `ollama` \| `llamacpp` \| `colibri` \| `magnitude` \| `auto` (default auto-detect) |
| `--remote-port <port>` | Override the service's remote API port |
| `--base-path <path>` | Override the API base path (default `/v1`, Magnitude `/inference/v1`) |
| `--model <id>` | Model id (default: pick from the server's list) |
| `--llm-host-pwd <pwd>` | LLM host endpoint password (e.g. Magnitude; on a vLLM server this same value is set with `--api-key`). Prefer the masked prompt; a password on the command line is visible in process lists |
| `--system <text>` | System prompt for the chat |
| `--show-thinking` | Show the model's reasoning (dim grey) from the start; default is hidden. `/thinking` toggles it in chat either way |

Safety / misc:

| Option | Meaning |
|---|---|
| `--accept-new-host-key` | Trust a new server host key without asking (a **changed** key is still refused) |
| `--known-hosts <path>` | Known-hosts store location (default `~/.remote-ai-client/known_hosts.json`) |
| `--list-models` | Connect, list models, and exit (connectivity check) |
| `--help` (or `-h`) | Show help and exit |

## Authentication: three explicit modes, key by default

SSH servers choose which authentication methods they accept, in their
`sshd_config`. This client supports three, and you must say which one
you mean — the non-default modes are never tried silently:

| Mode | How you select it | Example |
|---|---|---|
| Key-Pair | **Default** — nothing to specify (`--key <path>` gives the key file) | Vast.ai machine |
| PwdAuth | Must be **explicitly specified** with `--PwdAuth` | Prepare.sh machines |
| TokenAsUsernameAuth | Must be **explicitly specified** with `--TokenAsUsernameAuth` | InstaBox machines |

- **Public key (default, preferred).** Your private key stays on your
  laptop; the server holds the matching public key. No secret is sent
  over the network. This is the only method Vast.ai accepts — Vast
  instances are configured keys-only, with password authentication
  disabled.
- **Password (`--PwdAuth`).** For servers that only accept passwords
  (for example a gateway that issues a temporary panel password and
  offers no way to register a key). No key file is needed or prompted
  for, and `--key` cannot be combined with `--PwdAuth`. The password
  is prompted with masked entry **only after the server's host key
  has been verified**, is sent only inside the encrypted SSH
  connection, is tried once (a wrong password fails with a clear
  error, no retry loop), and is never stored or logged.
- **Token as username (`--TokenAsUsernameAuth`).** Some gateways
  authenticate by a token placed in the SSH username itself — InstaBox's
  gateway works this way. It is neither key nor password
  authentication: the server verifies no key and no password, and
  whoever presents the token is let in. No key file or password is
  needed or prompted for. **Treat the token like a password:** it
  usually expires (InstaBox tokens are short-lived) and can be revoked
  provider-side; anyone holding it has your access until then. If you
  client always prompts for the token with masked entry, and refuses
  `--user` in this mode — a token typed on the command line would land
  in your shell history and be visible in process lists while the
  client runs, so that route is closed entirely. The client never echoes the token in its own output (the
  connecting line shows `<token>@host`). The token does travel inside
  the encrypted SSH connection, so network observers do not see it;
  the exposure is local (history, process lists, anywhere you paste
  the command).

Server-side good practice is to accept keys and refuse passwords:

```
PubkeyAuthentication yes
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin prohibit-password
```

Use `--PwdAuth` or `--TokenAsUsernameAuth` only when the server gives
you no key option, and only the one that matches how that server
actually authenticates: `--PwdAuth` for a password-only SSH server or
gateway such as Prepare.sh, `--TokenAsUsernameAuth` for a
token-in-username gateway such as InstaBox. The three modes cannot be
combined; giving two is an error.

## First connection: host-key confirmation

The first time you connect to a server, the client fetches its host
key, shows the fingerprint, and asks you to trust and remember it.
Compare the fingerprint against a value you got out of band — the Vast
instance page, or `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` on
the server (see [SETUP.md](SETUP.md)) — before answering yes.

**There is no time limit on this step.** Confirmation happens outside
the 30-second network timeout, which applies only to the connection
itself. Take as long as you need to compare fingerprints.

Once confirmed, the fingerprint is pinned in
`~/.remote-ai-client/known_hosts.json`
(`C:\Users\you\.remote-ai-client\known_hosts.json` on Windows). Later
connections to the same server verify silently with no prompt.

If a server later presents a **different** host key, the client
refuses loudly (`!!! HOST KEY MISMATCH !!!`) before any
authentication — that can mean a rebuilt server, the wrong
IP/port reaching a different machine, or something worse. Only if you
know the server was legitimately rebuilt: delete that server's entry
from the known-hosts file (or the whole file) and reconnect; you will
get the first-connection confirmation again. `--accept-new-host-key`
skips confirmation for a *new* server; a changed key is still
refused.

## Service auto-detection and model picker

With `auto`, the client probes the known remote ports through the
tunnel, in this order, skipping ports where nothing answers:

| Order | Service | Remote port | API base path | Host password |
|---|---|---|---|---|
| 1 | Ollama | 11434 | `/v1` | none |
| 2 | llama.cpp | 8080 | `/v1` | none |
| 3 | vLLM / Colibri | 8000 | `/v1` | vLLM: prompted if started with `--api-key` |
| 4 | Magnitude | 10100 | `/inference/v1` | prompted (masked) when the server replies `401` |

Pinning with `--service ollama|llamacpp|colibri|magnitude` skips probing the
other ports. If your service listens on a different port or path, use
`--remote-port` and `--base-path` instead of reconfiguring the server.

After connecting, the client lists the server's models. If there are
several, you pick one; a single model is used automatically.
`--model <id>` pins a model and skips the picker. Note the model id
shown is exactly what the server reports — some servers report long
ids (for example a full `hf:...` path); that is the server's naming,
not a client bug.

## The header banner and prompt

Once connected, a header banner shows the full detail once:

```
============================================================
  REMOTE COLIBRI  203.0.113.10  model: qwen3.6-colibri
  via SSH tunnel 127.0.0.1:55247 -> server port 8000
  This is the REMOTE server. No local AI is involved.
============================================================
Type your message. /bye or /exit quits, /clear resets history, /thinking toggles reasoning display (hidden by default).

you>
```

The local tunnel port (55247 above) is a random free port chosen per
run — never a fixed port that could collide with, or be mistaken for,
a local Ollama. The per-message prompt is a plain `you>`; the REMOTE
service, server, and model detail lives in the header.

## Chatting

- Type a message and press Enter. The reply **streams** in as the
  model generates it, in **cyan**.
- **Reasoning ("thinking") is hidden by default:** you see a brief
  `[thinking...]` indicator, then the answer. Type `/thinking` to
  toggle it on — reasoning then shows in dim grey, separated from the
  cyan answer — and `/thinking` again to hide it. `--show-thinking`
  starts with it shown. Reasoning is display only; it is never added
  to the conversation history sent back to the model.
- `/clear` resets the conversation history (the system prompt, if
  any, is kept).
- `/bye` or `/exit` quits: SSH disconnects, the tunnel closes, and
  nothing is left listening. Ctrl+Z then Enter (end of input) also
  exits cleanly.
- Sitting at the prompt is safe: the client sends SSH keepalives
  every 5 seconds, so servers that drop idle SSH connections will not
  cut you off while you think or type.

## Safety properties

- **Random free local tunnel port** (never a fixed 11435) — cannot
  collide with, or be mistaken for, a local Ollama.
- **Tunnel ownership verified** (SSH up, forward started, loopback
  connect succeeds) before any request is sent; it fails loudly
  otherwise rather than sending your chat somewhere unexpected.
- **Host-key fingerprint** confirmed on first connection, pinned
  afterwards, changed key refused.
- **Deterministic cleanup:** the forwarded port and SSH connection
  close with the program; nothing is left listening after exit.
- **API ports are never exposed publicly;** everything rides the SSH
  tunnel. The AI service should bind to the server's localhost only
  (see [SETUP.md](SETUP.md)).
- **No local AI:** the program never starts a local AI server and
  never invokes `ollama.exe`, so local vs remote can never be
  mistaken. It works with no Ollama installed on your laptop at all.
- **Secrets stay masked:** the key passphrase, the `--PwdAuth` SSH
  password, the `--TokenAsUsernameAuth` token, and the Magnitude API
  key are prompted with masked entry and never stored. The SSH password is asked only after host-key
  verification and sent only inside the encrypted connection. Avoid
  `--llm-host-pwd` on the command line where the masked prompt will do —
  command lines are visible in process lists.

## Common problems

| Symptom | Likely cause | Fix |
|---|---|---|
| `Permission denied (publickey)` | Wrong username, or the public key is not registered on the server | Check `--user` (Vast: `root`); confirm the public key is registered — see [SETUP.md](SETUP.md) sections 3–4 |
| `SSH authentication failed: password rejected` | Wrong username/password with `--PwdAuth`, or the server does not allow password authentication | Check the credentials; if the server is key-only (e.g. Vast), drop `--PwdAuth` and use `--key` |
| `SSH authentication failed: token rejected` | Wrong/expired/revoked token with `--TokenAsUsernameAuth`, or the server is not a token gateway | Get a fresh token from the provider; confirm the server really uses token-as-username authentication |
| `SSH tunnel is down; cannot send` | The SSH connection dropped (server restart, network loss, instance destroyed) | Reconnect; if it recurs while idle on an old client version, update the client (current versions send 5-second SSH keepalives) |
| Auto-detect finds no service | AI service not running on the server, or on a different port | Confirm the service is up on the server (11434 / 8080 / 8000 / 10100), or pin `--service` with `--remote-port` |
| `!!! HOST KEY MISMATCH !!!` | Server rebuilt, wrong IP/port, or man-in-the-middle | Verify out of band first; only if legitimate, delete the known-hosts entry and reconnect (see above) |
| Magnitude keeps asking for the password / `401` | Wrong LLM host password | Enter the password the Magnitude server generated, at the masked prompt |

Full troubleshooting, including key generation and server-side setup,
is in [SETUP.md](SETUP.md) section 8.
