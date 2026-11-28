#!/usr/bin/env bash
set -euo pipefail

destino="$1"
origen="$2"
repo="$(cd "$(dirname "$0")/../.." && pwd)"
hive="$(mktemp -d)"
trap 'rm -rf "$hive"' EXIT

dotnet new install "$repo" --debug:custom-hive "$hive"
dotnet new fst -n Acme.Shop --origen "$origen" -o "$destino" --debug:custom-hive "$hive"

cd "$destino"
ConnectionStrings__DefaultConnection='Host=localhost;Database=codegen;Username=codegen;Password=codegen' \
  Messaging__RabbitMqUri='amqp://localhost:5672/' \
  dotnet run --project backend/Hosts/Monolith/Acme.Shop.csproj --configuration Release -- codegen write
git init -q -b main
git add -A
git -c user.name=fst -c user.email=fst@example.invalid commit -q -m "Proyecto creado con dotnet new fst desde $origen"
