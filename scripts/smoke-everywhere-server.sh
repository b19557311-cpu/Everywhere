#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export PATH="${HOME}/.dotnet:${PATH}"

TOKEN="${EVERYWHERE_SERVER_API_TOKEN:-smoke-test-token}"
MOCK_PORT="${MOCK_PORT:-9898}"
SERVER_PORT="${SERVER_PORT:-18080}"
MOCK_URL="http://127.0.0.1:${MOCK_PORT}"
SERVER_URL="http://127.0.0.1:${SERVER_PORT}"

cleanup() {
  if [[ -n "${SERVER_PID:-}" ]]; then kill "${SERVER_PID}" 2>/dev/null || true; fi
  if [[ -n "${MOCK_PID:-}" ]]; then kill "${MOCK_PID}" 2>/dev/null || true; fi
}
trap cleanup EXIT

export MOCK_PORT
python3 "${ROOT}/tools/mock-openai-server.py" &
MOCK_PID=$!
sleep 0.5

export EVERYWHERE_SERVER_API_TOKEN="${TOKEN}"
export EVERYWHERE_SERVER_PROVIDER_ENDPOINT="${MOCK_URL}/v1"
export EVERYWHERE_SERVER_PROVIDER_MODEL="mock-gpt"
export EVERYWHERE_SERVER_PROVIDER_API_KEY_ENV="OPENAI_API_KEY"
export OPENAI_API_KEY="test-key"
export EVERYWHERE_SERVER_DATA_DIR="${ROOT}/.smoke-data"
export EVERYWHERE_SERVER_WORKSPACE_DIR="${ROOT}/.smoke-workspace"
export ASPNETCORE_URLS="http://127.0.0.1:${SERVER_PORT}"
rm -rf "${EVERYWHERE_SERVER_DATA_DIR}"
mkdir -p "${EVERYWHERE_SERVER_DATA_DIR}" "${EVERYWHERE_SERVER_WORKSPACE_DIR}"

dotnet run --project "${ROOT}/src/Everywhere.Server/Everywhere.Server.csproj" --no-launch-profile &
SERVER_PID=$!

for _ in $(seq 1 60); do
  if curl -fsS "${SERVER_URL}/healthz" >/dev/null 2>&1; then
    break
  fi
  sleep 0.5
done

echo "== healthz =="
curl -fsS "${SERVER_URL}/healthz"

echo
echo "== unauthenticated (expect 401) =="
code="$(curl -s -o /dev/null -w '%{http_code}' -X POST "${SERVER_URL}/v1/chat/completions" \
  -H 'Content-Type: application/json' \
  -d '{"messages":[{"role":"user","content":"hello"}]}')"
if [[ "${code}" != "401" && "${code}" != "403" ]]; then
  echo "Expected HTTP 401, got ${code}" >&2
  exit 1
fi

echo
echo "== chat with tool loop =="
response="$(curl -fsS -X POST "${SERVER_URL}/v1/chat/completions" \
  -H "Authorization: Bearer ${TOKEN}" \
  -H 'Content-Type: application/json' \
  -d '{"model":"mock-gpt","messages":[{"role":"user","content":"Fetch example.com"}]}')"

if ! grep -q 'tool execution' <<<"${response}" && ! grep -q 'example.com' <<<"${response}" && ! grep -q 'Mock assistant completed' <<<"${response}"; then
  echo "Unexpected chat response: ${response}" >&2
  exit 1
fi

echo "${response}" | head -c 400
echo
echo "Smoke test passed."