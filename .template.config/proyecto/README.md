# TemplateApp

Backend ASP.NET Core 10 organizado como monolito modular, con PostgreSQL, RabbitMQ y un gateway YARP como única entrada. Lo creó el template `fst` de [full-stack-template](https://github.com/tobiasesquivel/full-stack-template); `fst.json` guarda el commit de origen.

## Levantarlo

Necesita el SDK de .NET de `global.json`, Node 26 y Docker. La primera vez, generá el código de Wolverine: la API lo carga en modo estático y sin él no arranca (los pasos completos están en [AGENTS.md](AGENTS.md), "Crear el proyecto").

```sh
dotnet run --project backend/Hosts/Monolith/TemplateApp.csproj -- codegen write
cp .env.example .env
mkdir -p otel-export && chmod 777 otel-export
```

Después cambiá en `.env` los valores de `POSTGRES_PASSWORD` y `RABBITMQ_PASSWORD`: los de `.env.example` son de ejemplo, y compose publica el puerto de PostgreSQL en la máquina. Con las contraseñas cambiadas:

```sh
docker compose up --build --wait
node .github/scripts/smoke-gateway.mjs
```

El gateway queda en `http://localhost:8080`. La API responde bajo `/api/v1/`: `GET /api/v1/health/ready`, `POST /api/v1/auth/register` y `GET /api/v1/users/me`, entre otras.

## Trabajar en el código

[AGENTS.md](AGENTS.md) tiene el mapa del repo, las reglas de trabajo y los comandos de verificación. La arquitectura está en [docs/architecture.md](docs/architecture.md) y las reglas para escribir código en [docs/conventions.md](docs/conventions.md).
