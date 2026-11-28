#!/usr/bin/env bash
set -euo pipefail

destino="$1"
origen="$2"
repo="$(cd "$(dirname "$0")/../.." && pwd)"
hive="$(mktemp -d)"
fuente="$(mktemp -d)"
trap 'rm -rf "$hive" "$fuente"' EXIT

git -C "$repo" ls-files -z --cached --others --exclude-standard \
  | tar -C "$repo" --null --files-from=- --ignore-failed-read -cf - \
  | tar -C "$fuente" -xf -

dotnet new install "$fuente" --debug:custom-hive "$hive"
dotnet new fst -n Acme.Shop --origen "$origen" -o "$destino" --debug:custom-hive "$hive"

cd "$destino"
ConnectionStrings__DefaultConnection='Host=localhost;Database=codegen;Username=codegen;Password=codegen' \
  Messaging__RabbitMqUri='amqp://localhost:5672/' \
  dotnet run --project backend/Hosts/Monolith/Acme.Shop.csproj --configuration Release -- codegen write
git init -q -b main
git add -A
git -c user.name=fst -c user.email=fst@example.invalid commit -q -m "Proyecto creado con dotnet new fst desde $origen"

ignorados="$(git status --ignored --porcelain | sed -n 's/^!! //p' | grep -Ev '(^|/)(bin|obj)/$' || true)"
if [ -n "$ignorados" ]; then
  echo "El proyecto generado tiene archivos que su .gitignore ignora y que no son salida de build; el template no tiene que copiarlos:" >&2
  echo "$ignorados" >&2
  exit 1
fi
