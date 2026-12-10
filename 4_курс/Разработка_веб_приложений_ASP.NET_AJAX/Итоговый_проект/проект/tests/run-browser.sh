#!/usr/bin/env bash
set -euo pipefail

tests_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
project_dir="$(dirname "$tests_dir")"
repo_dir="$(git -C "$project_dir" rev-parse --show-toplevel)"
stack="kanban-e2e-$(date +%s)-$$"
browser_container="${stack}-browser"
service="${KANBAN_APP_SERVICE:-kanban}"
compose_file="${KANBAN_COMPOSE_FILE:-$repo_dir/compose.yaml}"
scratch="$(mktemp -d /tmp/kanban-browser.XXXXXXXX)"
compose=(docker compose --project-name "$stack" -f "$compose_file" -f "$scratch/compose.test.yaml")
stack_started=false
browser_started=false

cleanup() {
  local status=$?
  trap - EXIT
  if $browser_started; then docker rm -f "$browser_container" >/dev/null 2>&1 || true; fi
  if $stack_started; then
    if (( status != 0 )); then "${compose[@]}" logs --tail=80 "$service" >&2 || true; fi
    "${compose[@]}" down --volumes --remove-orphans --rmi local >&2 || true
  fi
  rm -r "$scratch"
  exit "$status"
}
trap cleanup EXIT

cat > "$scratch/compose.test.yaml" <<YAML
services:
  $service:
    ports: !override
      - target: 8080
        host_ip: 127.0.0.1
YAML

"${compose[@]}" config --format json > "$scratch/compose.json"
node --input-type=module - "$scratch/compose.json" "$stack" <<'JS'
import fs from 'node:fs';
const [file, project] = process.argv.slice(2);
const config = JSON.parse(fs.readFileSync(file, 'utf8'));
const sharedVolume = Object.values(config.volumes ?? {}).some((volume) =>
  volume.external || !volume.name.startsWith(project + '_'));
const sharedNetwork = Object.values(config.networks ?? {}).some((network) =>
  network.external || !network.name.startsWith(project + '_'));
const sharedService = Object.values(config.services).some((service) =>
  service.container_name || service.volumes?.some((mount) => mount.type === 'bind'));
if (sharedVolume || sharedNetwork || sharedService) {
  throw new Error('Для тестового стенда требуются отдельные сети, контейнеры и тома Compose.');
}
JS

cp "$tests_dir"/{package.json,package-lock.json} "$tests_dir"/*.mjs "$scratch/"
cd "$scratch"
export KANBAN_TEST_OUTPUT_DIR="$tests_dir/test-results/$stack"
npm ci --no-audit --no-fund --ignore-scripts --cache "$scratch/npm-cache"
if [[ "${KANBAN_BROWSER_MODE:-local}" == local ]]; then
  node_modules/.bin/playwright install chromium
fi

stack_started=true
BUILDX_CONFIG="$scratch/buildx" "${compose[@]}" up --detach --build
address="$("${compose[@]}" port "$service" 8080)"
printf '        published: "%s"\n' "${address##*:}" >> "$scratch/compose.test.yaml"
export KANBAN_BROWSER_URL="http://$address"
export KANBAN_RESTART_ARGS="$(node -e 'console.log(JSON.stringify(process.argv.slice(1)))' -- "${compose[@]:1}" restart "$service")"
export KANBAN_COMPOSE_ARGS="$(node -e 'console.log(JSON.stringify(process.argv.slice(1)))' -- "${compose[@]:1}")"
export KANBAN_APP_SERVICE="$service"
if [[ "${KANBAN_SCREENSHOTS:-0}" == 1 ]]; then
  export KANBAN_SCREENSHOT_DIR="$project_dir/docs"
fi

for _ in {1..60}; do
  if curl --silent --fail --max-time 2 "$KANBAN_BROWSER_URL/" >/dev/null; then break; fi
  sleep 1
done
curl --silent --show-error --fail --max-time 3 "$KANBAN_BROWSER_URL/" >/dev/null

if [[ "${KANBAN_BROWSER_MODE:-local}" == docker ]]; then
  version="$(node -p "require('./node_modules/playwright/package.json').version")"
  docker run --detach --init --rm --name "$browser_container" \
    --network "${stack}_default" --ipc=host --publish 127.0.0.1::3000 --env "KANBAN_APP_SERVICE=$service" \
    --mount "type=bind,source=$scratch,target=/e2e,readonly" \
    "mcr.microsoft.com/playwright:v$version-noble" \
    node /e2e/playwright-docker.mjs >/dev/null
  browser_started=true
  browser_address="$(docker port "$browser_container" 3000/tcp)"
  export KANBAN_PLAYWRIGHT_WS="ws://$browser_address/"
  export KANBAN_BROWSER_URL="http://127.0.0.1:8080"
  for _ in {1..30}; do
    if curl --silent --max-time 2 "http://$browser_address/" >/dev/null; then break; fi
    sleep 1
  done
  curl --silent --show-error --max-time 3 "http://$browser_address/" >/dev/null
fi

npm test -- "$@"
