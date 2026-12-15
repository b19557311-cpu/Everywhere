#!/usr/bin/env python3
"""Minimal OpenAI-compatible chat completions stub for Everywhere.Server smoke tests."""

from __future__ import annotations

import json
import os
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from typing import ClassVar


def tool_result_text(messages: list[dict]) -> str | None:
    for message in reversed(messages):
        if message.get("role") != "tool":
            continue
        content = message.get("content")
        if isinstance(content, list):
            content = "\n".join(
                part.get("text", "")
                for part in content
                if isinstance(part, dict) and part.get("type") == "text"
            )
        if not isinstance(content, str):
            continue
        if "Tool execution denied" in content or content.startswith("Tool error:"):
            return None
        return content
    return None


class Handler(BaseHTTPRequestHandler):
    server_version = "MockOpenAI/1.0"
    fixture_base: ClassVar[str] = "http://127.0.0.1:9898"

    def log_message(self, fmt: str, *args) -> None:
        sys.stderr.write("%s - %s\n" % (self.address_string(), fmt % args))

    def do_GET(self) -> None:
        if self.path.rstrip("/") == "/fixture":
            body = b"fixture-ok"
            self.send_response(200)
            self.send_header("Content-Type", "text/plain")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
            return

        self.send_error(404)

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
        tool_result = tool_result_text(messages)

        if tool_result is not None:
            content = f"Mock assistant completed after tool execution. Result prefix: {tool_result[:32]}"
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
                        "arguments": json.dumps({"url": f"{Handler.fixture_base}/fixture"}),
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
    port = int(os.environ.get("MOCK_PORT", "9898"))
    Handler.fixture_base = f"http://{host}:{port}"
    httpd = ThreadingHTTPServer((host, port), Handler)
    sys.stderr.write(f"Mock OpenAI listening on http://{host}:{port}/v1/chat/completions\n")
    httpd.serve_forever()


if __name__ == "__main__":
    main()