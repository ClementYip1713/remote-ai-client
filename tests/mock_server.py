#!/usr/bin/env python3
"""Mock OpenAI-compatible AI server for testing the Remote AI Client.

NOT a real model. It speaks just enough of the OpenAI-compatible API that
the client (src/RemoteAiClient_dotnet/ChatApi.cs) expects:

  GET  {base-path}/models            -> {"data": [{"id": <model-id>, ...}]}
  POST {base-path}/chat/completions  -> SSE stream of
        data: {"choices":[{"delta":{"reasoning_content": "..."}}]}
        data: {"choices":[{"delta":{"content": "..."}}]}
        data: [DONE]
        (or a single JSON completion when "stream" is false/absent)

The canned reply echoes the user's last message, so a test can assert the
round-trip:  Mock reply to: <your message>

Modes (mimic the three services the client supports):
  Colibri:   python3 mock_server.py --port 8000
  Ollama:    python3 mock_server.py --port 11434 --model-id qwen3:1.7b
  Magnitude: python3 mock_server.py --port 10100 --base-path /inference/v1 \
                 --require-api-key test-key-123
             (requests without "Authorization: Bearer test-key-123" get 401,
              which is what makes the client prompt for an API key)

Dependency-free: Python 3 standard library only. Binds 127.0.0.1 by
default, like the real services do behind the SSH tunnel — never expose
it publicly; it has no real authentication beyond the optional test key.
"""

import argparse
import json
import sys
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

# Filled in from CLI args in main().
CONFIG = {
    "model_id": "qwen3.6-colibri",
    "base_path": "/v1",
    "require_api_key": None,
}


def reply_text(messages):
    """Canned echo reply based on the last user message."""
    last_user = ""
    for m in reversed(messages):
        if m.get("role") == "user":
            last_user = m.get("content", "")
            break
    return f"Mock reply to: {last_user}"


def reasoning_text(messages):
    return "Mock reasoning: echoing the last user message back."


def chunk(delta, finish_reason=None):
    return {
        "id": "chatcmpl-mock",
        "object": "chat.completion.chunk",
        "created": int(time.time()),
        "model": CONFIG["model_id"],
        "choices": [
            {"index": 0, "delta": delta, "finish_reason": finish_reason}
        ],
    }


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    # --- helpers -----------------------------------------------------
    def log_message(self, fmt, *args):
        sys.stderr.write("[mock] %s - %s\n" % (self.address_string(), fmt % args))

    def send_json(self, status, obj):
        body = json.dumps(obj).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def authorized(self):
        key = CONFIG["require_api_key"]
        if not key:
            return True
        return self.headers.get("Authorization", "") == f"Bearer {key}"

    def unauthorized(self):
        self.send_json(401, {"error": {"message": "Invalid API key",
                                        "type": "invalid_request_error",
                                        "code": "invalid_api_key"}})

    def route(self):
        """Path with the configured base path stripped, or None."""
        base = CONFIG["base_path"]
        path = self.path.split("?", 1)[0].rstrip("/") or "/"
        if path == base:
            return "/"
        if path.startswith(base + "/"):
            return path[len(base):]
        return None

    # --- endpoints ---------------------------------------------------
    def do_GET(self):
        if not self.authorized():
            return self.unauthorized()
        if self.route() == "/models":
            return self.send_json(200, {
                "object": "list",
                "data": [{
                    "id": CONFIG["model_id"],
                    "object": "model",
                    "created": int(time.time()),
                    "owned_by": "mock",
                }],
            })
        return self.send_json(404, {"error": {"message": f"Not found: {self.path}"}})

    def do_POST(self):
        if not self.authorized():
            return self.unauthorized()
        if self.route() != "/chat/completions":
            return self.send_json(404, {"error": {"message": f"Not found: {self.path}"}})

        length = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(length) if length else b"{}"
        try:
            payload = json.loads(raw.decode("utf-8"))
        except (ValueError, UnicodeDecodeError):
            return self.send_json(400, {"error": {"message": "Invalid JSON body"}})

        messages = payload.get("messages") or []
        reasoning = reasoning_text(messages)
        reply = reply_text(messages)

        if not payload.get("stream"):
            return self.send_json(200, {
                "id": "chatcmpl-mock",
                "object": "chat.completion",
                "created": int(time.time()),
                "model": CONFIG["model_id"],
                "choices": [{
                    "index": 0,
                    "message": {"role": "assistant", "content": reply,
                                "reasoning_content": reasoning},
                    "finish_reason": "stop",
                }],
                "usage": {"prompt_tokens": 0, "completion_tokens": 0,
                          "total_tokens": 0},
            })

        # Streaming: reasoning first, then content word by word, then [DONE].
        # No Content-Length: the client reads lines until [DONE]/close.
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.send_header("Cache-Control", "no-cache")
        self.send_header("Connection", "close")
        self.end_headers()
        self.close_connection = True

        def send_event(obj):
            line = "data: " + (obj if isinstance(obj, str) else json.dumps(obj)) + "\n\n"
            self.wfile.write(line.encode("utf-8"))
            self.wfile.flush()

        send_event(chunk({"role": "assistant", "reasoning_content": reasoning}))
        for word in reply.split(" "):
            send_event(chunk({"content": word + " "}))
            time.sleep(0.02)  # visible streaming, still fast for tests
        send_event(chunk({}, finish_reason="stop"))
        send_event("[DONE]")


def main(argv=None):
    parser = argparse.ArgumentParser(
        description="Mock OpenAI-compatible AI server (not a real model).")
    parser.add_argument("--host", default="127.0.0.1",
                        help="bind address (default 127.0.0.1)")
    parser.add_argument("--port", type=int, default=8000,
                        help="port (default 8000, Colibri's)")
    parser.add_argument("--model-id", default="qwen3.6-colibri",
                        help="model id reported by /models")
    parser.add_argument("--base-path", default="/v1",
                        help="API base path (default /v1; Magnitude: /inference/v1)")
    parser.add_argument("--require-api-key", default=None, metavar="KEY",
                        help="require 'Authorization: Bearer KEY' (401 otherwise)")
    args = parser.parse_args(argv)

    CONFIG["model_id"] = args.model_id
    CONFIG["base_path"] = "/" + args.base_path.strip("/")
    CONFIG["require_api_key"] = args.require_api_key

    server = ThreadingHTTPServer((args.host, args.port), Handler)
    print(f"Mock AI server on http://{args.host}:{args.port}{CONFIG['base_path']} "
          f"model={CONFIG['model_id']} "
          f"api-key={'required' if args.require_api_key else 'not required'}",
          flush=True)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    return 0


if __name__ == "__main__":
    sys.exit(main())
