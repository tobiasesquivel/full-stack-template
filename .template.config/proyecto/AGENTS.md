# TemplateApp

Instrucciones para agentes que trabajan en este repo. `CLAUDE.md` importa este archivo: es la única fuente.

## Qué es

Backend ASP.NET Core 10 con PostgreSQL, organizado como monolito modular: vertical slices dentro de features que funcionan como módulos profundos ([ADR-0004](docs/adr/0004-vertical-slices-deep-modules.md)). Corre en un solo proceso ([ADR-0007](docs/adr/0007-un-solo-proceso.md)), y los mensajes entre features viajan por colas guardadas en PostgreSQL ([ADR-0008](docs/adr/0008-colas-en-postgresql.md)). Dune (`dune/`) hace cumplir la arquitectura con analyzers Roslyn y gates de Node.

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

Auth y Users son el ejemplo vivo de cada patrón: comando, query, evento, contract, consumidor y saga. El índice está en la skill `agregar-feature`.

## Qué cumple cada feature

Cada patrón del proyecto es el estándar, aunque la feature sea chica. Cada uno tiene una condición objetiva y un mecanismo que lo garantiza; el detalle está en la skill `agregar-feature` ([SKILL.md](.agents/skills/agregar-feature/SKILL.md), "Qué cumple cada feature").

- **Toda feature:** comandos y consultas separados (DUNE0031, DUNE0019), entidad con invariantes (la de `feature --con-dueño`) y permisos declarados y chequeados (DUNE0035, DUNE0037).
- **Si expone un alta, una edición o un listado:** alta idempotente (DUNE0016), edición con concurrencia optimista (DUNE0038), listado con paginación keyset (`feature --con-dueño` lo trae; `Queryable.Skip` está prohibido) y consulta que proyecta sin rastrear (DUNE0019).
- **Si guarda datos de un usuario:** se borra con su dueño y participa del cierre de cuenta (`feature --con-dueño`, DUNE0039).
- **Si reacciona a otra feature:** por eventos y contracts, nunca leyendo su base (DUNE0004).
- **Si usa un dato de otra feature,** nunca lee su base, y la forma depende de dónde corre la otra:
  - En este proceso, la pide a su contrato `I<Feature>Module`: para decidir, dentro de la misma transacción y con candado; para mostrar, en un lote por página.
  - En otro proceso, para decidir la pide por su endpoint interno, y para mostrar lee una proyección propia que alimentan sus eventos (DUNE0024).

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
node tools/molde.mjs inicializar
```

`inicializar` corre una sola vez. Primero valida el nombre y, si no cumple, sale sin tocar nada. Después rehace las migraciones de Auth, Users y Platform sin la historia del template (conserva las escritas a mano que crean objetos que EF no modela, como el trigger que protege el historial del cierre de cuenta), corre `codegen write` (sin el código de Wolverine el host no arranca, porque lo carga en modo estático) y hace `git init -b main` y el primer commit con el sha de `fst.json`, con la identidad de git de la máquina.

## Agregar piezas

Una feature o una slice nueva nace con `tools/Molde`, no a mano. Seguí la skill `agregar-feature` ([SKILL.md](.agents/skills/agregar-feature/SKILL.md)): qué comando corre cada pieza, qué pide criterio después (dominio, eventos, dueño de cada dato), el caso real de cada patrón y cómo extraer una feature a un servicio aparte.

## Verificación

El CI (`.github/workflows/ci.yml`) corre todo. A mano se verifica con un solo comando:

```sh
node tools/verify.mjs
```

`verify` corre solo los pasos cuyas entradas cambiaron desde la última vez que pasaron en esta carpeta y recuerda lo que pasó en `.verify/`. Compila una vez, corre los tests sin volver a pasar por MSBuild y, si el cambio toca una sola feature, corre solo los tests de esa feature. Imprime cada paso como `PASS`, `FAIL`, `NOT_RUN` o `CACHED` (pasó antes con este mismo código, cuenta como `PASS`), y deja el log completo de cada uno en `.verify/logs/`.

1. **Verificá solo con `verify`.** No encadenes `dotnet build`, `dotnet test`, los gates y `node --test` a mano: cada comando suelto vuelve a hacer restore y build, y repite lo que ya pasó.
2. **No repitas lo que pasó.** Si no cambiaste código, `verify` responde `CACHED` en segundos; `--all` lo fuerza todo y `--fresh` además olvida lo recordado.
3. **Para iterar sobre un test, corré el ejecutable.** Después de que `verify` compiló: `dotnet backend/Tests/bin/Release/net10.0/TemplateApp.Tests.dll --filter-class <Clase>`. Para un paso solo: `node tools/verify.mjs --only backend-tests`.

Los tests necesitan Docker (PostgreSQL real). En local los contenedores quedan levantados y se reusan entre corridas; `TEMPLATEAPP_TEST_FRESH_CONTAINERS=1` los arranca de cero. `check-secrets` necesita gitleaks en el `PATH`. Para probar el sistema entero, la primera vez creá `.env` y cambiá en él `POSTGRES_PASSWORD` (el valor de `.env.example` es de ejemplo y compose publica el puerto de PostgreSQL):

```sh
cp .env.example .env
mkdir -p otel-export && chmod 777 otel-export
```

Con la contraseña cambiada:

```sh
docker compose up --build --wait
node .github/scripts/smoke-api.mjs
```
