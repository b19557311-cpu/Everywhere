#!/usr/bin/env python3
"""Minimal OpenAI-compatible chat completions stub for Everywhere.Server smoke tests."""

from __future__ import annotations

import json
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer


class Handler(BaseHTTPRequestHandler):
    server_version = "MockOpenAI/1.0"

    def log_message(self, fmt: str, *args) -> None:
        sys.stderr.write("%s - %s\n" % (self.address_string(), fmt % args))

    def do_POST(self) -> None:
        if self.path.rstrip("/") != "/v1/chat/completions":
            self.send_error(404)
            return

        length = int(self.headers.get("Content-Length", "0"))
        raw = self.rfile.read(length) if length else b"{}"
        try:
            payload = json.loads(raw.decode("utf-8"))
        except json.JSONDecodeError:
            payload = {}

        messages = payload.get("messages") or []
        has_tool_result = any(m.get("role") == "tool" for m in messages)

        if has_tool_result:
            content = "Mock assistant completed after tool execution."
            finish_reason = "stop"
            tool_calls = None
        else:
            content = None
            finish_reason = "tool_calls"
            tool_calls = [
                {
                    "id": "call_mock_web_fetch",
                    "type": "function",
                    "function": {
                        "name": "web_fetch",
                        "arguments": json.dumps({"url": "https://example.com"}),
                    },
                }
            ]

        message = {"role": "assistant", "content": content}
        if tool_calls is not None:
            message["tool_calls"] = tool_calls

        body = {
            "id": "chatcmpl-mock",
            "object": "chat.completion",
            "choices": [
                {
                    "index": 0,
                    "message": message,
                    "finish_reason": finish_reason,
                }
            ],
        }
        encoded = json.dumps(body).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(encoded)))
        self.end_headers()
        self.wfile.write(encoded)


def main() -> None:
    host = "127.0.0.1"
    port = 9898
    httpd = ThreadingHTTPServer((host, port), Handler)
    sys.stderr.write(f"Mock OpenAI listening on http://{host}:{port}/v1/chat/completions\n")
    httpd.serve_forever()


if __name__ == "__main__":
    main()