# TemplateApp

Instrucciones para agentes que trabajan en este repo. `CLAUDE.md` importa este archivo: es la única fuente.

## Qué es

Backend ASP.NET Core 10 con PostgreSQL y RabbitMQ, organizado como monolito modular: vertical slices dentro de features que funcionan como módulos profundos ([ADR-0004](docs/adr/0004-vertical-slices-deep-modules.md)). Un gateway YARP es la única entrada ([ADR-0005](docs/adr/0005-gateway-y-procesos-propios.md)). Dune (`dune/`) hace cumplir la arquitectura con analyzers Roslyn y gates de Node.

El proyecto nació del template `fst` de [full-stack-template](https://github.com/tobiasesquivel/full-stack-template). `fst.json` guarda el commit de origen.

## Qué leer

| Archivo | Para qué |
|---|---|
| [docs/architecture.md](docs/architecture.md) | Dónde vive cada pieza y por qué. |
| [docs/conventions.md](docs/conventions.md) | Reglas para escribir código. |
| [docs/adr/](docs/adr/) | Decisiones de arquitectura. |
| [docs/decisions.tsv](docs/decisions.tsv) | Decisiones de diseño de este proyecto, una por fila. |
| [docs/piramide-invertida.md](docs/piramide-invertida.md) | Qué hacer cuando un agente se equivoca: llevar la corrección al nivel más alto posible. |
| [docs/operacion/](docs/operacion/) | SLOs, alertas y runbooks. |

Auth y Users son el ejemplo vivo de cada patrón: comando, query, evento, contract, consumidor y saga. Antes de escribir una pieza nueva, leé la pieza equivalente en ellas.

## Reglas

1. **No hay merge autónomo de PRs.** Un agente puede abrir un PR y dejarlo listo; lo mergea una persona.
2. **Un cambio = un PR.** No mezcles cambios que se pueden revisar por separado.
3. **Ningún cambio cierra sin evidencia.** Reportá cada etapa de la verificación por separado: `PASS`, `FAIL` o `NOT_RUN`.
4. **Si cambia un contrato HTTP, el cambio va completo:** backend, consumidores y tests juntos.
5. **No cambies un gate, un analyzer o un test para tapar una falla.** Cambialos solo si ese cambio es el objetivo, con una fila en `docs/decisions.tsv`, una fixture válida y una violación deliberada.
6. **Toda regla nueva se hace ejecutable** en Dune, con una fixture válida y una violación deliberada. La prosa es el último recurso.
7. **Las decisiones de herramienta o licencia son de una persona.** Un agente no elige una librería ni una tecnología nueva por su cuenta.
8. **Cada decisión de diseño va a `docs/decisions.tsv`**, con su porqué y su evidencia.

## Crear el proyecto

`dotnet new fst -n <Nombre> --origen <sha>` copia y renombra. El nombre usa solo letras ASCII, dígitos y puntos, cada segmento empieza con letra y ninguno es una palabra reservada de C# (`Acme.Shop`, no `Acme.event`): con una tilde o una `ñ`, el proyecto compila pero `check-host-items` y `check-codegen` lo rechazan. Después, en la carpeta nueva:

```sh
dotnet run --project backend/Hosts/Monolith/TemplateApp.csproj -- codegen write
git init -b main
git add -A
git commit -m "Proyecto creado con dotnet new fst"
```

`codegen write` genera el código de Wolverine de las features que trae el proyecto. Sin él, el host no arranca, porque carga ese código en modo estático.

## Verificación

El CI (`.github/workflows/ci.yml`) corre todo. Los mismos comandos, a mano:

```sh
dotnet build TemplateApp.slnx --configuration Release
dotnet test TemplateApp.slnx --configuration Release
node dune/gates/check-codegen.mjs --release
node dune/gates/check-host-items.mjs
dotnet run --project dune/Dune.CommentVerifier -- --root .
npm ci --prefix dune
node dune/gates/check-comments.mjs --root .
node dune/gates/check-structure.mjs
node dune/gates/check-runbooks.mjs
node dune/gates/check-secrets.mjs
```

Los tests necesitan Docker (PostgreSQL y RabbitMQ reales). `check-secrets` necesita gitleaks en el `PATH`. Para probar el sistema entero a través del gateway, la primera vez creá `.env` y cambiá en él `POSTGRES_PASSWORD` y `RABBITMQ_PASSWORD` (los valores de `.env.example` son de ejemplo y compose publica el puerto de PostgreSQL):

```sh
cp .env.example .env
mkdir -p otel-export && chmod 777 otel-export
```

Con las contraseñas cambiadas:

```sh
docker compose up --build --wait
node .github/scripts/smoke-gateway.mjs
```
