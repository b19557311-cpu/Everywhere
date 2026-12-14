# Everywhere headless server

`Everywhere.Server` is an ASP.NET Core service for running the Everywhere agent stack on a Linux VPS **without Avalonia or a desktop session**. It is additive to the desktop app: desktop projects are unchanged except shared frontmatter sources linked for SKILL.md parsing.

## Quick start (Docker)

```bash
cp .env.example .env
# Set EVERYWHERE_SERVER_API_TOKEN and provider env vars in .env

docker compose -f docker-compose.server.yml build
docker compose -f docker-compose.server.yml up -d

The compose file uses a named `everywhere-server-workspace` volume (tmpfs) so the container user can write inside `/workspace` without depending on a host bind mount's ownership.
curl -fsS http://127.0.0.1:8080/healthz
```

The compose file binds **127.0.0.1:8080** only. Put Cloudflare Tunnel, Tailscale Serve, or another reverse proxy in front for remote access.

## Configuration

| Source | Purpose |
| --- | --- |
| `appsettings.json` | Defaults checked into the repo |
| `EVERYWHERE_SERVER_SETTINGS_FILE` | Optional mounted JSON overlay |
| `EVERYWHERE_SERVER_*` environment variables | Primary production configuration |

Important environment variables (see `.env.example` for the full list):

| Variable | Description |
| --- | --- |
| `EVERYWHERE_SERVER_API_TOKEN` | Required bearer token (also `X-Everywhere-Token`) |
| `EVERYWHERE_SERVER_DATA_DIR` | SQLite directory (default `/data`) |
| `EVERYWHERE_SERVER_WORKSPACE_DIR` | Sandboxed file tool root (default `/workspace`) |
| `EVERYWHERE_SERVER_PROVIDER_SCHEMA` | `OpenAI`, `Anthropic`, `Ollama`, `Mistral`, … |
| `EVERYWHERE_SERVER_PROVIDER_ENDPOINT` | Base URL (OpenRouter, Groq, local mock, etc.) |
| `EVERYWHERE_SERVER_PROVIDER_MODEL` | Model id |
| `EVERYWHERE_SERVER_PROVIDER_API_KEY_ENV` | Name of env var holding the API key |
| `EVERYWHERE_SERVER_ENABLE_SHELL` | `false` by default; runs `/bin/bash -lc` as the container user when `true` |
| `EVERYWHERE_SERVER_ENABLE_CLOUD` / `…_TELEMETRY` | Stay off by default |

Nested settings (tool approval rules, MCP servers) live under the `EverywhereServer` section in JSON. For environment variables use .NET's double-underscore nesting (for example `EverywhereServer__ToolApproval__ApprovalWebhookUrl=https://…`) or mount `EVERYWHERE_SERVER_SETTINGS_FILE`.

### MCP servers

Configure stdio or HTTP transports under `EverywhereServer:Mcp:Servers`:

```json
{
  "Id": "filesystem",
  "Transport": "stdio",
  "Command": "npx",
  "Arguments": ["-y", "@modelcontextprotocol/server-filesystem", "/workspace"]
}
```

Tool names are exposed as `{Id}__{toolName}`.

### Tool approval

Rules are evaluated in order. Each rule uses a glob (`*` wildcard). Decisions:

- `AutoApprove` / `Allow` — run without prompting
- `Deny` — block
- `RequireApproval` — POST JSON `{ "approved": true }` to `ApprovalWebhookUrl`, or deny when unset

There is **no UI prompt**; headless approval is config + optional webhook only.

## HTTP API

| Method | Path | Auth |
| --- | --- | --- |
| `GET` | `/healthz` | No |
| `GET` | `/v1/models` | Yes |
| `POST` | `/v1/chat/completions` | Yes (SSE when `"stream": true`) |
| `GET` | `/api/conversations` | Yes |
| `GET` | `/api/conversations/{id}` | Yes |

OpenAI-compatible clients can point at `http://127.0.0.1:8080/v1` with the bearer token.

## Security notes (review before production)

- **Single shared API token** — rotate via env; no per-user ACLs.
- **Shell tool** — disabled by default; enabling gives the container user arbitrary command execution in `WorkspaceDirectory`.
- **File tools** — constrained to the workspace root, but the model can read/write any file there.
- **MCP stdio** — runs arbitrary commands configured in settings; treat MCP config as trusted code.
- **Web fetch** — server-side SSRF risk toward internal URLs unless you add network egress controls at the VPS/tunnel layer.
- **Webhook approval** — any endpoint that returns `{ "approved": true }` is treated as consent; use mTLS or a shared secret in front of it.

Bind to localhost and use Cloudflare Access or Tailscale ACLs for exposure.

## Exposing safely

### Cloudflare Tunnel + Access

1. Run `cloudflared tunnel` to `http://127.0.0.1:8080`.
2. Add an Access application requiring identity **in addition to** the server bearer token (defense in depth).

### Tailscale

1. Use `tailscale serve --bg http://127.0.0.1:8080` on the VPS.
2. Restrict the tailnet ACL to trusted devices.

## Smoke test (no paid API keys)

```bash
export PATH="$HOME/.dotnet:$PATH"
bash scripts/smoke-everywhere-server.sh
```

This starts `tools/mock-openai-server.py`, runs the server, checks `/healthz`, verifies `401` without a token, and completes a chat request that exercises one `web_fetch` tool call.

## Feature comparison

| Area | Desktop Everywhere | Headless server |
| --- | --- | --- |
| Avalonia UI | Yes | **No** |
| Harness model providers | Full (`ModelSessionFactory`) | OpenAI-compatible, Anthropic, Ollama, Mistral via `HeadlessChatClientFactory` |
| Native Gemini sessions | Yes | **Not yet** (use OpenAI-compatible gateway) |
| MCP | `ManagedMcpClient` + plugins | `ServerMcpHost` (stdio/HTTP, no UI icons) |
| Skills | Full `SkillManager` | `ServerSkillCatalog` + linked frontmatter parser |
| Chat persistence | Chat v2 schema | Lightweight SQLite (`server.db`) |
| Built-in tools | Plugins, automation, terminal | `web_fetch`, workspace file R/W, optional shell |
| Tool approval | UI + rules | Config rules + optional webhook |
| Everywhere Cloud / telemetry | Optional | **Off by default** |
| Modding / themes | Yes | **No** |
| libsecret | Desktop keychain | **Env vars only** |

## Development

```bash
dotnet build src/Everywhere.Server/Everywhere.Server.csproj
dotnet test tests/Everywhere.Server.Tests/Everywhere.Server.Tests.csproj
docker build -f Dockerfile.server -t everywhere-server:local .
```