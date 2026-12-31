# Remote AI Client — design notes (Clement + Tiffany, Dec 14, 2026 ~02:00 EST)

Status: IMPLEMENTED Dec 23, 2026 at Clement's direction (C# console app, SSH.NET;
see README.md). Verified end-to-end from Clement's laptop Dec 26, 2026 against
three real servers: Vast.ai (key-pair), Prepare.sh (`--PwdAuth`), InstaBox
(`--TokenAsUsernameAuth`); Ollama, Colibri and Magnitude all proven through
the client. Born from Dec 13-14 Vast experiment
(Ollama CLI via SSH tunnel; Colibri via browser; local/remote confusion risk from Windows
Ollama CLI auto-launching a local server when no server answers at OLLAMA_HOST).

## Purpose
Simple generic Windows console client that replaces ollama-CLI for REMOTE use.
Establishes the SSH connection AND the AI chat itself, so local vs remote can
never be mistaken. Connects straight to an AI chat prompt.

## Inputs (3 + service)
1. Authentication, one of three mutually exclusive modes:
   key-pair by default (private key file, masked passphrase; e.g. Vast.ai),
   `--PwdAuth` explicitly for password-only servers (masked password prompt
   after host-key verification; e.g. Prepare.sh), or
   `--TokenAsUsernameAuth` explicitly for token-as-username gateways
   (masked token prompt, `--user` refused; e.g. InstaBox)
2. Server IP address / host
3. Server SSH port (+ SSH username where applicable)
4. Service: Ollama / llama.cpp / Colibri / vLLM / Magnitude — or auto-detect by probing known ports

## Generic via OpenAI-compatible API (all three speak it)
- Ollama:    remote 11434, /v1, no key
- Colibri:   remote 8000,  /v1, no key (model id e.g. qwen3.6-colibri)
- llama.cpp: remote 8080, /v1, no key (added Dec 29, 2026 after a real
  llama-server test on InstaBox CPU)
- vLLM:      remote 8000,  /v1, LLM host password if started with --api-key
  (added Dec 30, 2026 after a real CPU test on InstaBox, Qwen3-0.6B;
  shares port 8000 with Colibri — auto-detect fingerprints the /models
  response: vLLM entries carry owned_by="vllm" and max_model_len)
- Magnitude: remote 10100, /inference/v1, LLM host password may be required (optional input)
Common: GET /v1/models, POST /v1/chat/completions, streaming.
Per-service adapter: remote port/path defaults (overridable), auth, reasoning-token
reporting differences, model-id quirks, context limits.

## Safety design (from tonight's lessons)
- Random free LOCAL tunnel port (never fixed 11435) — cannot collide with local Ollama.
- Verify tunnel owns the local port before any chat request; fail loudly otherwise.
- Host-key fingerprint shown + confirmed on first connection to a new server.
- Prominent banner: REMOTE <service> <IP> <model> at chat prompt.
- Model picker from server's /v1/models (auto-use if only one).
- On exit, SSH connection quits with the program. Nothing left listening.
- Never invoke ollama.exe (auto-launch-local-server trap cannot occur).

## Implementation
- C# console app, SSH.NET in-process (Clement's choice; library, not hand-rolled SSH).
  Private-key auth + passphrase, local port forwarding, host-key event.
  Cleanup deterministic via Dispose — preferred over spawning ssh.exe child
  (acceptable fallback; would need job-object kill-on-exit).
- Cross-platform .NET: build/test on Tiffany's Linux VM
  (SDK 8.0.426 at ~/workspace/.dotnet-sdk/dotnet, not on PATH),
  publish single self-contained win-x64 .exe for Clement's laptop.
- VM quirk: dotnet-CLI-launched processes cannot do outbound loopback TCP;
  published apphost binaries can. Test published binary against a real Vast rental.
- First proof step when starting: SSH.NET tunnel to a cheap rental + list models.
