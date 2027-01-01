# Remote AI Client v2 — Agent Mode Design

Status: design notes, Dec 30, 2026. Not implemented.
First milestone decided by Clement: read-only tools confined to a
single user-specified folder.

## Idea

Expand the chat client into an agent: the program on the laptop becomes
a harness. The remote LLM (reached through the existing SSH tunnel to a
self-hosted server — Ollama / llama.cpp / Colibri / Magnitude) can
request tool calls; the harness executes them locally and returns the
results, looping until the model answers in plain text.

Why: agent harnesses such as OpenCode talk only HTTP(S) to a baseURL.
For a rented GPU they require a manually managed `ssh -L` tunnel in a
separate terminal. No harness integrates SSH connection management
(key-pair auth, host-key confirmation/pinning, random tunnel port,
clean teardown) the way this client already does. That integration is
the differentiator, unchanged from v1.

## How agents work (background)

- All harness <-> LLM communication is structured text: JSON over the
  OpenAI-compatible API. Tool definitions go up with the request;
  `tool_calls` come down in the (streamed) reply; tool results go back
  as messages. Images, if ever, travel base64-encoded inside JSON.
- The LLM never executes anything. It requests; the harness decides,
  executes with the user's permissions, and returns results. The
  harness is the security gate.
- The model is stateless; the harness resends history (including tool
  results) each turn. Context management is therefore the harness's job.

## Milestone 1: read-only, single folder

Scope decided Dec 30, 2026: a read-only toolset that can only read a
single folder specified by the user.

- `--workdir <folder>`: prompted if omitted; shown in the REMOTE banner
  so it is never ambiguous what the agent can see.
- Tools: `list_files`, `read_file`, `search_text`. All paths relative
  to the workdir.
- Confinement: every path canonicalized and verified inside the
  workdir. `../` escapes refused. Symlinks pointing outside refused,
  not followed.
- Limits: per-file and per-result size caps; binary files skipped;
  search results capped. One huge log must not blow the context.
- Transparency: each tool call printed in the console as it happens —
  the user sees exactly what the remote model asked to read.
- No write, delete, or command execution in this milestone. The agent
  can explore and answer questions about the folder, nothing more.

Requirements on the model/server: tool-calling support in the
OpenAI-compatible API (Ollama and llama.cpp support it with
tool-capable models, e.g. Qwen3 family) and a context window large
enough for file contents (64k+ recommended by agent harnesses).

## Later milestones (not scoped)

- Write/edit tools behind diff preview + explicit approval.
- Shell command tool behind per-command approval.
- Context trimming/summarization for long sessions.
- Session persistence.
- Internet access tools (fetch a URL, web search) executed by the
  harness on the laptop, behind approval — the remote LLM itself has
  no internet route through the SSH tunnel; the harness would fetch
  and return page text as a tool result. Needs its own safety design
  (which sites, download size caps, untrusted page content treated as
  data, never as instructions).

## Multi-model / multi-modal (future, Dec 31, 2026)

The client should not assume text-only. Future design should cover
models and formats beyond text chat:

- **Input:** text, images, audio, video, documents (PDF etc.) —
  attach a local file, send it through the tunnel to a model that
  accepts that modality (vision/audio models on Ollama / llama.cpp /
  vLLM already accept image input in the OpenAI-compatible format).
- **Output:** text, images, audio, video, other formats — save
  generated media to a user-specified local folder, never execute or
  open it automatically.
- **Model capability detection:** `/v1/models` rarely declares
  modalities; the client may need a per-service capability table or
  a probe, and must say plainly when a model cannot take an
  attachment instead of failing obscurely.
- **Size discipline:** media is large; per-file caps, explicit
  confirmation before sending big attachments through the tunnel,
  and the same transparency rule — every file sent or received is
  printed in the console.
- Mixed sessions: one conversation may use a text model for chat
  and a vision/audio model for attachments; model switching stays
  explicit and shown in the banner/prompt.

## Toolbox: separate EXEs, separate promises (Dec 31, 2026)

Instead of one EXE growing mode switches, the project becomes a
toolbox of small EXEs sharing a common library (chat loop,
streaming, think-tag routing, model picker, masked prompts):

- **RemoteAiClient.exe** — SSH-tunneled chat with your own server
  (Ollama / llama.cpp / vLLM / Colibri / Magnitude). API never
  exposed. This promise never dilutes: no cloud switches in this
  EXE, ever.
- **Cloud client EXE** (name TBD) — chat with cloud LLM APIs such
  as OpenRouter over HTTPS. OpenRouter is OpenAI-compatible, so the
  existing chat code works with a different base URL; this is what
  the reserved `--api-key` flag is for (a genuine provider API
  key). Hundreds of models incl. frontier and multi-modal, one key.
  The filename itself is the warning label: prompts leave your
  network and usage is billed per token — banner must say so
  plainly, with cost display/cap as honest design. API key
  masked-prompted, never stored by default.
- Future tools (agent mode, etc.) slot in as their own EXE the same
  way instead of growing one mega-client.

Why separate EXEs: each command line stays simple (no flags that
only apply in one mode), the local/remote/cloud distinction is made
by which program you run — an explicit choice, never auto-detected
— and the release zip is simply the toolbox (EXEs + LICENSE +
README), still self-contained, no install.

Safety philosophy carries over from v1: never mistaken (banner shows
remote server, model, and workdir), never silent (every tool call
visible), nothing left listening or running after exit.
