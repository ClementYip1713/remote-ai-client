# Remote AI Client — setup guide

Step-by-step setup for the Remote AI Client: generate an SSH key pair on
your Windows laptop, register the public key on the server (Vast.ai or a
generic Linux machine), start the AI service on the server, and connect
for the first time. This is the user setup guide; day-to-day use is in
[USER-GUIDE.md](USER-GUIDE.md), and building the client from source is
covered in the README for developers.

The client establishes the SSH connection **and** the AI chat itself. The
remote AI API is reached only through an SSH tunnel on a random free
local port, so local vs remote can never be mistaken. Nothing here ever
starts a local AI server.

Commands below are PowerShell on Windows 11 unless marked as running on
the server. Run them one at a time, not chained.

## 1. Prerequisites

- **Windows 11 with OpenSSH client tools.** `ssh-keygen` ships with
  Windows (Settings → System → Optional features → OpenSSH Client, if it
  is missing). Verify in PowerShell:

  ```
  ssh-keygen --help
  ```

- **The published `RemoteAiClient.exe`** — a single self-contained
  executable; no .NET install is needed to run it. Put it in a folder
  you can open in PowerShell. (Building it from source is a developer
  task, covered in the README.)

- **A server** to connect to: a rented Vast.ai instance, or any Linux
  machine you can SSH into, running one of the supported AI services
  (Ollama, Colibri, Magnitude — section 5).

## 2. Generate your SSH key pair (Windows)

**Why a key pair at all?** The client works by opening an SSH
connection to your server and tunnelling the AI chat through it — the
AI service itself only ever listens on the server's localhost and is
never exposed to the internet. SSH needs to prove who you are, and
this program authenticates with a **key pair** by default rather than
a password: the private key stays on your laptop and proves your
identity, while the matching public key is registered on the server
(sections 3–4) as the list of who may log in. No password is sent
over the network, the server never sees your private key, and access
can be revoked at any time by removing the public key from the
server. That is why setup starts with generating the pair.

SSH itself also supports password authentication, and some servers
accept only that (for example Prepare.sh machines, whose gateway
issues a temporary panel password with no way to register a key).
For those, the client has `--PwdAuth`, which must be explicitly
specified: no key file, password prompted with masked entry only
after the host key is verified, sent only inside the encrypted SSH
connection, never stored. Key authentication remains the default and
the preferred method — use `--PwdAuth` only when the server gives no
key option. Vast.ai, for example, is keys-only: password
authentication is disabled on its instances.

A third arrangement exists: some gateways (InstaBox machines, for
example) authenticate by a **token placed in the SSH username
itself** — neither key nor password authentication; whoever presents
the token is let in. For those, the client has
`--TokenAsUsernameAuth`, which must be explicitly specified: no key
file, no password, and the token is always prompted with masked
entry — `--user` is refused in this mode, because a token typed on
the command line would land in shell history and process lists.
Treat the token like a password — it typically expires and can be
revoked provider-side. The three modes
(key by default, `--PwdAuth`, `--TokenAsUsernameAuth`) cannot be
combined.

One key pair per purpose is good practice: a dedicated key for rented
GPU machines, named so you can tell it apart later. This guide uses
`id_ed25519_vast_ai` as the example name.

```
ssh-keygen -t ed25519 -f $env:USERPROFILE\.ssh\id_ed25519_vast_ai -C "my-ssh-key-windows-vast-ai"
```

- `-t ed25519` — modern, fast, short keys. Recommended.
- `-f ...` — where the private key file goes. The public key is written
  next to it with `.pub` added.
- `-C "..."` — a comment stored in the public key, so you can recognise
  it later in a server's `authorized_keys` or a provider console. It is
  a label only; it is not part of the fingerprint and changing it does
  not change the key.

`ssh-keygen` then asks for a **passphrase** (twice). Choose one:

- **With a passphrase (recommended):** the private key file is encrypted
  at rest. The client asks for the passphrase (masked entry) each time
  it loads the key. If the file ever leaks, it is useless without the
  passphrase.
- **Empty passphrase:** just press Enter twice. Convenient, but anyone
  who copies the file can use it. Only for throwaway test keys.

You now have two files in `C:\Users\<you>\.ssh\`:

| File | What it is | Sharing rule |
|---|---|---|
| `id_ed25519_vast_ai` | **Private** key | Never share, never upload, never paste anywhere |
| `id_ed25519_vast_ai.pub` | **Public** key | Safe to share; this is what goes on servers |

View / export the public key (one line, starts with `ssh-ed25519`):

```
Get-Content $env:USERPROFILE\.ssh\id_ed25519_vast_ai.pub
```

Copy that whole line — it is what you paste into Vast or into a server's
`authorized_keys` in the next sections.

Your key's fingerprint (identifies the key; cannot be used to log in or
to reconstruct it):

```
ssh-keygen -lf $env:USERPROFILE\.ssh\id_ed25519_vast_ai.pub
```

## 3. Server side A — Vast.ai

Register the public key with Vast **before** renting, so every new
instance accepts it:

1. Sign in to the Vast.ai console.
2. Go to your account's SSH keys page (Account → SSH Keys).
3. Add a new key: paste the full public-key line from section 2 and
   save. Give it a recognisable name/comment if asked.
4. Rent an instance as usual. When it is running, note from the
   instance page:
   - the **public IP address**,
   - the **SSH port** (Vast maps SSH to a non-standard port, e.g.
     `1345` — this is the `--ssh-port` value, not 22),
   - the **username**, which on Vast is `root`.
5. **Host-key fingerprint:** the instance page / SSH connection info
   shows the server's host-key fingerprint. Note it — on first
   connection the client shows the fingerprint it received and asks you
   to confirm; compare the two before trusting (section 6).

The AI service itself (Ollama etc.) still has to be installed and
started on the instance — see section 5. It must listen on the
instance's localhost only; the client reaches it through the tunnel.

When the session is over, **destroy** the instance (not just stop it —
a stopped instance still bills storage).

## 4. Server side B — generic Linux server

If the server is your own Linux machine or a plain VPS, install the
public key into the login account's `authorized_keys`.

On the server, as the user you will log in as:

```
mkdir -p ~/.ssh
```

```
chmod 700 ~/.ssh
```

```
touch ~/.ssh/authorized_keys
```

```
chmod 600 ~/.ssh/authorized_keys
```

Then append your public-key line (from section 2) to that file. Paste
it as a single line, e.g. with a text editor, or:

```
echo 'ssh-ed25519 AAAA...your-public-key-line... my-ssh-key-windows-vast-ai' >> ~/.ssh/authorized_keys
```

Make sure SSH allows public-key login. In `/etc/ssh/sshd_config` the
good-practice settings are keys on, passwords off:

```
PubkeyAuthentication yes
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin prohibit-password
```

(`PasswordAuthentication no` is what makes a server refuse
`--PwdAuth` — that refusal is correct behaviour for a server you
control. Only leave password authentication on if some client truly
needs it.)

If you changed `sshd_config`, restart SSH (e.g.
`sudo systemctl restart sshd` — service name may be `ssh` on
Debian/Ubuntu).

Note the values the client will need:

- **Host:** the server's IP address or hostname.
- **SSH port:** 22 unless you configured otherwise.
- **Username:** the account whose `authorized_keys` you edited.
- **Host-key fingerprint** — run this on the server and note the
  `SHA256:...` value:

  ```
  ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
  ```

## 5. AI service on the server

The client talks to an OpenAI-compatible API through the SSH tunnel.
Supported services and their default remote ports:

| Service | Remote port | API base path | Host password |
|---|---|---|---|
| Ollama | 11434 | `/v1` | none |
| llama.cpp | 8080 | `/v1` | none |
| vLLM | 8000 | `/v1` | prompted if the server was started with `--api-key` (server-side name for the LLM host password) |
| Colibri | 8000 | `/v1` | none |
| Magnitude | 10100 | `/inference/v1` | required |

**Terminology — same password, two names.** Some servers protect
their API with a password. On the server side that password is
configured with the server's own flag, which we cannot change —
vLLM calls it `--api-key` (`vllm serve --api-key <value>`), and
Magnitude generates an endpoint password. On the client side, this
client calls the same value the **LLM host password**: it prompts
for it (masked) when the server answers `401`, or you pass it with
`--llm-host-pwd`. It is not a provider API key (like an OpenAI key);
it is a password you set on your own server. So: set `--api-key` on
the server, give the same value to `--llm-host-pwd` (or the masked
prompt) on the client.

Rules that apply to all:

- **Bind to localhost only** (`127.0.0.1`). These APIs are
  unauthenticated (Magnitude's key aside) — never expose the port
  publicly or open it in a firewall. The SSH tunnel is the only way in,
  and that is by design.
- **One engine owns the GPU at a time.** Running two services at once
  can push one of them onto CPU with terrible speed.
- If your service listens on a different port or path, tell the client
  with `--remote-port` and `--base-path` instead of reconfiguring the
  server.

Brief start pointers (full install guides are out of scope here):

- **Ollama:** install on the server, then `ollama serve` (listens on
  `127.0.0.1:11434` by default) and pull a model, e.g.
  `ollama pull qwen3:1.7b`.
- **Colibri:** start its server so the API listens on `127.0.0.1:8000`
  with your model loaded.
- **Magnitude:** start it so the API listens on `127.0.0.1:10100`; note
  the endpoint password it generates — the client prompts for it (masked) when
  the server answers `401`.

**No GPU handy? Test with the mock.** A mock server that imitates the
same API (canned echo replies, not a real model) is available with the
client's test materials. Run it on the server to prove the whole
chain — key, tunnel, host-key pinning, chat — before renting anything.

## 6. First run

Full command-line example (Vast-style mapped SSH port):

```
.\RemoteAiClient.exe --key C:\Users\<you>\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345 --user root --service auto
```

Anything you omit is prompted interactively, in this order:

1. `Private key file [C:\Users\<you>\.ssh\id_ed25519]:`
2. `Server IP address or hostname:`
3. `Server SSH port [22]:`
4. `SSH username [root]:`
5. `Service (ollama / llamacpp / colibri / magnitude / auto) [auto]:`

Pressing Enter accepts the bracketed default. Note that
`--service auto` on the command line also counts as answered — you
will not be prompted for the service.

**Password-only server instead:** add `--PwdAuth` and drop `--key`
(they cannot be combined). There is no key-file prompt; interactive
prompts run host, SSH port, username, service, and the SSH password
is prompted (masked) at connect time, after host-key verification:

```
.\RemoteAiClient.exe --PwdAuth --host 203.0.113.10 --ssh-port 2222 --user alice --service auto
```

**Token-as-username gateway instead** (e.g. InstaBox): add
`--TokenAsUsernameAuth` and drop `--key`. There is no key-file or
password prompt; interactive prompts run host, SSH port, token
(always masked entry — `--user` is refused in this mode so the token
stays off the command line and out of shell history), service:

```
.\RemoteAiClient.exe --TokenAsUsernameAuth --host ssh.instabox.sh --ssh-port 2222 --service auto
```

Then, in order:

1. **Passphrase prompt** (if the key has one): masked entry, characters
   do not echo.
2. **Host-key confirmation (first connection to this server only).**
   The client fetches the server's host key, shows its fingerprint,
   and asks `Trust this host key and remember it?` Compare the
   fingerprint with the one from the Vast instance page (section 3) or
   from `ssh-keygen -lf` on the server (section 4) before answering
   yes. **There is no time limit on this step** — take as long as you
   need; the 30-second network timeout only applies to the connection
   itself, after confirmation.
3. The fingerprint is **pinned** in
   `~/.remote-ai-client/known_hosts.json`
   (`C:\Users\<you>\.remote-ai-client\known_hosts.json` on Windows).
   Later connections to the same server verify silently
   (`Host key verified for ...`) with no prompt.
4. **Service detection:** with `auto`, the client probes Ollama
   (11434), then llama.cpp (8080), then port 8000 (vLLM or Colibri, told apart
   by fingerprinting the `/models` response), then Magnitude (10100) through the
   tunnel, skipping ports where nothing answers. For Magnitude it
   prompts for the LLM host password (masked) when the server replies `401`.
5. **Model picker:** if the server lists several models you choose one;
   a single model is used automatically (`--model <id>` pins one).
6. **REMOTE banner and chat prompt:**

   ```
   ============================================================
     REMOTE COLIBRI  203.0.113.10  model: qwen3.6-colibri
     via SSH tunnel 127.0.0.1:55247 -> server port 8000
     This is the REMOTE server. No local AI is involved.
   ============================================================
   you>
   ```

   The full REMOTE service, server, and model detail is in the header
   banner, shown once; the per-message prompt is a plain `you>`.

   The local tunnel port (55247 above) is a random free port chosen
   per run — never a fixed port that could collide with, or be
   mistaken for, a local Ollama.

**Changed host key:** if a server later presents a *different* host
key, the client refuses loudly (`!!! HOST KEY MISMATCH !!!`) before any
authentication — that can mean a rebuilt server, or something worse.
Only if you know the server was legitimately rebuilt: delete that
server's entry from `~/.remote-ai-client/known_hosts.json` (or the
whole file) and reconnect; you will get the first-connection
confirmation again. `--accept-new-host-key` skips the confirmation for
a *new* server; a changed key is still refused.

## 7. Daily use

- **Connect:** same command as section 6. With the host key pinned and
  `--service` given, it goes straight to the passphrase prompt and
  chat. `--service colibri` / `--service magnitude` skips probing the
  other ports; `--service auto` probes in order.
- **Connectivity check without chatting:**

  ```
  .\RemoteAiClient.exe --key C:\Users\<you>\.ssh\id_ed25519_vast_ai --host 203.0.113.10 --ssh-port 1345 --list-models
  ```

  Connects, lists the server's models, and exits.
- **In chat:** type messages; replies stream in cyan. The model's
  reasoning is hidden by default (a brief `[thinking...]` indicator
  only); type `/thinking` to show it dimmed in grey, separated from
  the answer, or start with `--show-thinking`. `/clear`
  resets conversation history. `/bye` or `/exit` quits — SSH
  disconnects and nothing is left listening on your laptop.
- **The REMOTE banner is the point:** the header banner names the
  service, server, and model you are actually talking to. The
  per-message prompt is a plain `you>`.
- `--help` lists every option, including `--remote-port`,
  `--base-path`, `--model`, `--system`, and `--known-hosts`.

## 8. Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| `Permission denied (publickey)` | Wrong username (e.g. default `root` where the server expects another account), or the public key is not registered on the server | Check `--user`; on Vast the username is `root` and the key must be added to your account before renting (section 3); on a generic server confirm the public-key line is in that user's `~/.ssh/authorized_keys` with `700`/`600` permissions (section 4) |
| `Private key file not found: ...` | Wrong `--key` path, or you pointed at the `.pub` file | Point `--key` at the private key file (no `.pub` suffix); check the path exists |
| Passphrase rejected / key will not load | Wrong passphrase | Re-run and type it carefully (entry is masked); there is no recovery — if forgotten, generate a new key pair and re-register the public key |
| `SSH authentication failed: password rejected` | Wrong username/password with `--PwdAuth`, or the server refuses password authentication (`PasswordAuthentication no`) | Check the credentials; on a key-only server (e.g. Vast) drop `--PwdAuth` and use `--key` |
| `--PwdAuth and --key are mutually exclusive` (or the `--TokenAsUsernameAuth` variants) | Two authentication modes given | Pick one: `--key` (default), `--PwdAuth`, or `--TokenAsUsernameAuth` |
| `--user is not accepted with --TokenAsUsernameAuth` | Token given on the command line | Remove `--user`; the token is entered only at the masked prompt, so it stays out of shell history and process lists |
| `SSH authentication failed: token rejected` | Wrong/expired/revoked token with `--TokenAsUsernameAuth`, or the server is not a token gateway | Get a fresh token from the provider; confirm the server really uses token-as-username authentication |
| `!!! HOST KEY MISMATCH !!!` | Server rebuilt (new host key), wrong IP/port reaching a different machine, or a man-in-the-middle | Verify out of band first (Vast instance page / `ssh-keygen -lf` on the server). Only if legitimate, delete the entry from `~/.remote-ai-client/known_hosts.json` and reconnect to re-confirm |
| SSH connection times out (~30 s) | Wrong IP or SSH port, instance not finished starting, or firewall | Recheck IP and mapped SSH port from the provider page; wait for the instance to report running. Note: the host-key confirmation prompt itself has **no** timeout — a timeout means the network connection, not your reading speed |
| Auto-detect finds no service (`... no ollama answering` for all) | AI service not running on the server, bound to a different port, or crashed | On the server, confirm the service is up and listening on localhost (11434 / 8080 / 8000 / 10100); or pin it with `--service` plus `--remote-port` if it uses another port |
| Magnitude: repeated `401` / password prompt | Wrong LLM host password | Enter the password the Magnitude server generated; prefer the masked prompt over `--llm-host-pwd` on the command line (visible in process lists) |
| Chat works but is extremely slow | Two AI engines running at once, one pushed to CPU; or a model too big for the GPU | Stop the other service — one engine owns the GPU at a time (section 5) |
| Prompted for service despite `--service auto` | Old version of the client | Update to a current `RemoteAiClient.exe`; explicit `--service auto` no longer prompts |

## 9. Security notes

- **The private key never leaves your laptop.** Only the `.pub` line
  goes to Vast or onto servers. Never paste the private key into a
  website, chat, or server — no legitimate step in this guide asks
  for it.
- **One key per purpose.** A dedicated key for rented machines means
  revoking it never locks you out of anything else.
- **Revoking access** is server-side: remove the public-key line from
  the Vast account SSH keys, or from the server's
  `~/.ssh/authorized_keys`. The private file on your laptop then opens
  nothing.
- **Passphrase on the private key** protects it if the file leaks;
  the client prompts with masked entry and never stores it.
- **Prefer key authentication.** `--PwdAuth` exists for password-only
  servers; the password is prompted masked only after host-key
  verification, sent only inside the encrypted SSH connection, tried
  once, and never stored. On servers you control, keep
  `PasswordAuthentication no` (section 4).
- **Treat a token-as-username token like a password.**
  `--TokenAsUsernameAuth` is for bearer-token gateways (e.g. InstaBox);
  whoever holds the token has your access until it expires or is
  revoked. The client enforces this: with `--TokenAsUsernameAuth`,
  `--user` is refused and the token is only ever entered at the masked
  prompt, never on the command line.
- **Host-key pinning** protects you from silently connecting to the
  wrong machine. Confirm the fingerprint on first connection against
  a value you got out of band; treat a mismatch as a stop sign, not a
  nuisance.
- **API ports stay private.** Ollama/Colibri/Magnitude ports are never
  exposed publicly — everything rides the SSH tunnel, which closes
  with the program.
- **Destroy rented instances at session end** (Vast: destroy, not
  stop). A forgotten instance keeps billing and keeps your public key
  on a machine you no longer control.
- **Public data only on rented hosts:** no credentials, private repos,
  or personal files on a machine someone else owns.
