# Grok Build apps and Everywhere.Server

`Everywhere.Server` is a **long-running ASP.NET Core** process (SQLite, workspace disk, optional MCP stdio children, SSE streaming). [Grok Build apps](https://docs.grok.com/build/agents-window/cloud-agent/apps) host **serverless web projects** (static sites and Node frameworks) on isolated hosting accounts, with optional **managed Postgres** when `cursor-app.json` declares `{ "database": "postgres" }`.

## Preview on a cloud agent

On the agent VM, use the mock provider and a loopback URL for `publish-app` `preview_url`:

```bash
export EVERYWHERE_SERVER_API_TOKEN='<random secret; never commit>'
export PATH="$HOME/.dotnet:$PATH"
bash scripts/grok-build-preview.sh
# In another shell: curl http://127.0.0.1:8080/healthz
```

The `grok-app/` folder is a minimal pack shell (`package.json` + `public/`) for Grok Build publish proposals; it does **not** replace the .NET runtime.

## Hosting verdict (publish target)

| Requirement | Grok Build apps | Notes |
| --- | --- | --- |
| Always-on ASP.NET / Docker | **No** | No custom container or dotnet process on the hosted app runtime. |
| SQLite + workspace persistence | **No** (ephemeral disk) | Use Postgres + object storage adapters for a future port. |
| Outbound HTTP (`web_fetch`, LLM) | **Partial** | Serverless egress works; SSRF controls still your responsibility. |
| Long-lived SSE (`stream: true`) | **Partial** | Platform request timeouts; not a durable websocket/SSE host. |
| MCP stdio / `run_shell` | **No** | No arbitrary child processes on the hosted runtime. |

**Availability:** Apps require a **paid plan with cloud agents** ([docs](https://docs.grok.com/build/agents-window/cloud-agent/apps)); there is no documented free-tier app hosting.

## Changes before a production publish on Grok Build

If you still want a Grok-hosted surface later:

1. **Persistence:** EF Core provider or repository backed by **Postgres** (`cursor-app.json` + migrations), not SQLite under `/data`.
2. **Workspace files:** S3-compatible blob store with path policy, not local `/workspace`.
3. **Shell / MCP stdio:** Disable (`EVERYWHERE_SERVER_ENABLE_SHELL=false`, empty MCP list) or replace MCP with **HTTP-only** transports.
4. **Streaming:** Honor platform max duration; consider buffered JSON fallback for chat.
5. **Deploy target:** Prefer **VPS + Docker** (`Dockerfile.server`) for full fidelity; use Grok Build only for a thin static status UI or a separate Node BFF.