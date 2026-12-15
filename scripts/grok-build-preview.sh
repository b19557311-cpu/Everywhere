#!/usr/bin/env bash
# Start mock OpenAI + Everywhere.Server for Grok Build preview_url (loopback only).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export PATH="${HOME}/.dotnet:${PATH}"

MOCK_PORT="${MOCK_PORT:-9898}"
SERVER_PORT="${SERVER_PORT:-8080}"
MOCK_URL="http://127.0.0.1:${MOCK_PORT}"
SERVER_URL="http://127.0.0.1:${SERVER_PORT}"

cleanup() {
  if [[ -n "${SERVER_PID:-}" ]]; then kill "${SERVER_PID}" 2>/dev/null || true; fi
  if [[ -n "${MOCK_PID:-}" ]]; then kill "${MOCK_PID}" 2>/dev/null || true; fi
}
trap cleanup EXIT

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

export MOCK_PORT
python3 "${ROOT}/tools/mock-openai-server.py" &
MOCK_PID=$!
echo "mock-openai pid=${MOCK_PID} port=${MOCK_PORT}"

dotnet run --project "${ROOT}/src/Everywhere.Server/Everywhere.Server.csproj" --no-launch-profile &
SERVER_PID=$!
echo "everywhere-server pid=${SERVER_PID} url=${SERVER_URL}"

for _ in $(seq 1 120); do
  if curl -fsS "${SERVER_URL}/healthz" >/dev/null 2>&1; then
    break
  fi
  if ! kill -0 "${SERVER_PID}" 2>/dev/null; then
    set +e
    wait "${SERVER_PID}"
    exit_code=$?
    set -e
    echo "Everywhere.Server exited before /healthz became ready (exit ${exit_code})." >&2
    exit "${exit_code}"
  fi
  sleep 0.5
done

if ! curl -fsS "${SERVER_URL}/healthz" >/dev/null 2>&1; then
  echo "Timed out waiting for ${SERVER_URL}/healthz" >&2
  exit 1
fi

echo "Preview ready: ${SERVER_URL} (healthz: ${SERVER_URL}/healthz)"

wait "${SERVER_PID}"