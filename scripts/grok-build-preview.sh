#!/usr/bin/env bash
# Start mock OpenAI + Everywhere.Server for Grok Build preview_url (loopback only).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export PATH="${HOME}/.dotnet:${PATH}"

MOCK_PORT="${MOCK_PORT:-9898}"
SERVER_PORT="${SERVER_PORT:-8080}"
MOCK_URL="http://127.0.0.1:${MOCK_PORT}"
SERVER_URL="http://127.0.0.1:${SERVER_PORT}"

if [[ -z "${EVERYWHERE_SERVER_API_TOKEN:-}" ]]; then
  echo "Set EVERYWHERE_SERVER_API_TOKEN before starting (do not commit the value)." >&2
  exit 1
fi

export EVERYWHERE_SERVER_PROVIDER_ENDPOINT="${EVERYWHERE_SERVER_PROVIDER_ENDPOINT:-${MOCK_URL}/v1}"
export EVERYWHERE_SERVER_PROVIDER_MODEL="${EVERYWHERE_SERVER_PROVIDER_MODEL:-mock-gpt}"
export EVERYWHERE_SERVER_PROVIDER_API_KEY_ENV="${EVERYWHERE_SERVER_PROVIDER_API_KEY_ENV:-OPENAI_API_KEY}"
export OPENAI_API_KEY="${OPENAI_API_KEY:-test-key}"
export EVERYWHERE_SERVER_DATA_DIR="${EVERYWHERE_SERVER_DATA_DIR:-${ROOT}/.grok-preview-data}"
export EVERYWHERE_SERVER_WORKSPACE_DIR="${EVERYWHERE_SERVER_WORKSPACE_DIR:-${ROOT}/.grok-preview-workspace}"
export ASPNETCORE_URLS="http://127.0.0.1:${SERVER_PORT}"

mkdir -p "${EVERYWHERE_SERVER_DATA_DIR}" "${EVERYWHERE_SERVER_WORKSPACE_DIR}"

python3 "${ROOT}/tools/mock-openai-server.py" &
echo "mock-openai pid=$! port=${MOCK_PORT}"
sleep 0.5

dotnet run --project "${ROOT}/src/Everywhere.Server/Everywhere.Server.csproj" --no-launch-profile &
echo "everywhere-server pid=$! url=${SERVER_URL}"
echo "Preview base: ${SERVER_URL} (healthz: ${SERVER_URL}/healthz)"

wait