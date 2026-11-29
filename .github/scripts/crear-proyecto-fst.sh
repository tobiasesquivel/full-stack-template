#!/usr/bin/env bash
set -euo pipefail

destino="$1"
origen="$2"
repo="$(cd "$(dirname "$0")/../.." && pwd)"
hive="$(mktemp -d)"
fuente="$(mktemp -d)"
trap 'rm -rf "$hive" "$fuente"' EXIT

git -C "$repo" ls-files -z --cached \
  | tar -C "$repo" --null --files-from=- --ignore-failed-read -cf - \
  | tar -C "$fuente" -xf -

dotnet new install "$fuente" --debug:custom-hive "$hive"
dotnet new fst -n Acme.Shop --origen "$origen" -o "$destino" --debug:custom-hive "$hive"

cd "$destino"
GIT_AUTHOR_NAME=fst GIT_AUTHOR_EMAIL=fst@example.invalid GIT_COMMITTER_NAME=fst GIT_COMMITTER_EMAIL=fst@example.invalid \
  dotnet run --project tools/Molde -- inicializar

ignorados="$(git status --ignored --porcelain | sed -n 's/^!! //p' | grep -Ev '(^|/)(bin|obj)/$' || true)"
if [ -n "$ignorados" ]; then
  echo "El proyecto generado tiene archivos que su .gitignore ignora y que no son salida de build; el template no tiene que copiarlos:" >&2
  echo "$ignorados" >&2
  exit 1
fi
