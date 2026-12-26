# Tests — mock AI server

`mock_server.py` is a dependency-free Python 3 (stdlib only) mock of the
OpenAI-compatible API the Remote AI Client talks to. **It is not a real
model** — it returns a canned echo reply (`Mock reply to: <your message>`)
with a fixed reasoning line, so client plumbing can be regression-tested
without renting a GPU or running Ollama/Colibri/Magnitude.

It implements exactly what `src/RemoteAiClient_dotnet/ChatApi.cs` expects:

- `GET {base-path}/models` → `{"data": [{"id": ...}]}`
- `POST {base-path}/chat/completions` with `"stream": true` → SSE
  `data:` lines: a `reasoning_content` delta, `content` deltas,
  a `finish_reason: "stop"` chunk, then `data: [DONE]`
- Non-streaming requests get a single JSON completion
- `--require-api-key KEY` → `401` unless the request carries
  `Authorization: Bearer KEY` (this is what triggers the client's
  API-key prompt, Magnitude-style)

## Run it locally

```sh
# Colibri mode (default): port 8000, /v1, model qwen3.6-colibri
python3 tests/mock_server.py

# Ollama mode
python3 tests/mock_server.py --port 11434 --model-id qwen3:1.7b

# Magnitude mode: /inference/v1 + API key required
python3 tests/mock_server.py --port 10100 --base-path /inference/v1 \
    --model-id qwen3.6-magnitude --require-api-key test-key-123
```

Quick checks with curl:

```sh
curl http://127.0.0.1:8000/v1/models
curl -N http://127.0.0.1:8000/v1/chat/completions \
  -H 'Content-Type: application/json' \
  -d '{"model":"qwen3.6-colibri","stream":true,
       "messages":[{"role":"user","content":"hello mock"}]}'
```

The mock binds `127.0.0.1` by default, like the real services behind the
SSH tunnel. Never expose it publicly.

## How the Dec 23, 2026 end-to-end test was run (Instabox)

The client's first full test ran on a cloud VPS (Instabox) because the
development VM resets loopback TCP even for published .NET binaries, so a
local client↔mock test was impossible there. The setup was a real
OpenSSH server plus this mock (the original throwaway copy; recreated
here Dec 26, 2026), with throwaway passphrase-protected keys and nothing
sensitive on the machine.

To reproduce on any Linux box you can SSH into:

1. On the remote machine, start the mock on the service's real port:
   `python3 mock_server.py --port 8000` (Colibri mode). For the
   Magnitude flow, also start
   `python3 mock_server.py --port 10100 --base-path /inference/v1 --model-id qwen3.6-magnitude --require-api-key test-key-123`
   (one at a time is fine — auto-detect probes Ollama 11434, then
   Colibri 8000, then Magnitude 10100).
2. Create a throwaway key pair, add the public key to the remote
   account's `~/.ssh/authorized_keys`, and note the remote host-key
   fingerprint (`ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub`).
3. Run the client against it, e.g.:
   `RemoteAiClient --host <remote-ip> --ssh-port 22 --key <private-key-file>`
   (add `--service magnitude` to go straight to the API-key flow).
4. Verify, in order:
   - First connection shows the host-key fingerprint — it must match
     step 2 — and asks to confirm; it is then pinned in
     `~/.remote-ai-client/known_hosts.json`.
   - Auto-detect skips ports with nothing answering and finds the mock.
   - Model picker lists `qwen3.6-colibri` (auto-used, only one model).
   - The REMOTE banner shows service, host, and model.
   - Chat streams back with `[thinking]` reasoning, then
     `Mock reply to: <your message>`.
   - `/clear` resets history; `/bye` exits and leaves nothing listening.
   - Magnitude mode: `401` → masked API-key prompt → entering
     `test-key-123` lists the model.
   - Reconnect verifies the pinned host key silently; tampering with
     the known-hosts entry makes the client refuse loudly.
5. Afterwards: delete the throwaway keys and test files from the remote
   machine.

All of the above passed on Dec 23, 2026 (exit code 0). Still untested:
a real Vast.ai machine running actual Ollama/Colibri/Magnitude, and
masked passphrase entry on the Windows console.
