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

`dotnet new fst -n <Nombre> --origen <sha>` copia y renombra. El nombre usa solo letras ASCII, dígitos y puntos, cada segmento empieza con letra y ninguno es una palabra reservada de C# (`Acme.Shop`, no `Acme.event`). Después, en la carpeta nueva:

```sh
dotnet run --project tools/Molde -- inicializar
```

`inicializar` corre una sola vez. Primero valida el nombre y, si no cumple, sale sin tocar nada. Después rehace las migraciones de Auth, Users y Platform sin la historia del template (conserva las escritas a mano que crean objetos que EF no modela, como el trigger que protege el historial del cierre de cuenta), corre `codegen write` (sin el código de Wolverine el host no arranca, porque lo carga en modo estático) y hace `git init -b main` y el primer commit con el sha de `fst.json`, con la identidad de git de la máquina.

## Agregar piezas

Una feature o una slice nueva nace con `tools/Molde`, no a mano:

```sh
dotnet run --project tools/Molde -- feature Invoices --con-dueño
dotnet run --project tools/Molde -- feature Payments
dotnet run --project tools/Molde -- comando CreateInvoice --feature Invoices
dotnet run --project tools/Molde -- query GetInvoice --feature Invoices
dotnet run --project tools/Molde -- evento InvoicePaid --feature Invoices
dotnet run --project tools/Molde -- contract InvoicePaid --feature Invoices --para Payments
dotnet run --project tools/Molde -- consumidor ApplyRefundIssued --feature Invoices --de Refunds --evento RefundIssued
```

Cada pieza sale como las de Auth y Users (un tipo por archivo, handler anidado y validador; `comando` y `query` traen su test; el consumidor de un contrato lo trae si el evento tiene la forma que genera `evento`; el de un evento de otro proceso no, porque en este proceso nadie lo publica; cuando falta, el molde lo avisa), registra sus líneas en `<Feature>Feature.cs`, crea la migración si el modelo cambió y corre `codegen write`. El molde no pisa archivos: si la pieza ya existe, falla antes de escribir. Después escribís el dominio. `feature` nace con la query `List<Feature>` (GET a la raíz de su grupo), así la feature ya tiene una slice con su test. `contract` publica un evento como `<Evento>Info` en `Contracts/` y genera el consumidor en la feature que lo pide, porque un contrato nace cuando otra feature lo pide; si el evento tiene la forma que genera `evento`, también genera un test que lo guarda en el outbox de la feature que publica, corre su relay y espera la fila en el inbox de la que consume. La copia de los nombres del bus en la feature que consume lleva la misma versión que publica el emisor. `--ruta` acepta solo segmentos literales en minúsculas (`/paid-invoices`); un parámetro se agrega a mano después, con su test. Una slice nueva falla antes de escribir si repite el verbo y la ruta pública de otra de su feature, o si el grupo de la feature es anónimo, porque la slice lee el usuario de la sesión. Si después de escribir algo no compila, no migra o `codegen write` falla, el molde deshace lo que escribió y deja el error del compilador a la vista. En un proceso, cada mensaje tiene un solo consumidor: `AddIntegrationEventHandler` y `AddSagaMessage` rechazan al arrancar un segundo consumidor del mismo tipo o del mismo nombre, en cualquier versión, y el molde falla antes de escribir si ya hay uno. Las sagas y los procesos propios no los genera: se escriben a mano siguiendo a Users (`OrchestrateAccountClosure`). `dotnet run --project tools/Molde -- ayuda` lista las opciones.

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
