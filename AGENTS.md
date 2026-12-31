# full-stack-template

Instrucciones para agentes que trabajan en este repo. `CLAUDE.md` importa este archivo: es la única fuente.

## Qué es

Monorepo template: backend ASP.NET Core 10, frontend Angular 22 con signals y PostgreSQL. La arquitectura es vertical slices dentro de features que funcionan como módulos profundos ([ADR-0004](docs/adr/0004-vertical-slices-deep-modules.md)). Dune (`dune/`) la controla con analyzers Roslyn y gates Node; está en desarrollo.

## Para qué existe

Es la referencia de cómo Tobi quiere **todos** sus proyectos backend. Cada patrón del repo es su estándar y se replica en cada proyecto creado desde el template, grande o chico: CQRS, auth, eventos, un DbContext por feature, módulos y contracts, todo. Ningún patrón está "solo para aprender".

- **Lo que muestran `Tasks` y `Projects` también es estándar,** aunque esas features no viajen. Cada patrón tiene una condición objetiva, no "si hace falta":
  - **Toda feature:** comandos y consultas separados, entidad con invariantes y permisos declarados y chequeados.
  - **Si expone un alta, una edición o un listado:** alta idempotente, edición con concurrencia optimista, listado con paginación keyset y consulta que proyecta a la respuesta sin rastrear la entidad.
  - **Si guarda datos de un usuario:** se borra con su dueño y participa del cierre de cuenta.
  - **Si reacciona a otra feature:** por eventos y contracts, nunca leyendo su base.
  - **Si necesita un dato de otra feature para decidir,** nunca lee su base, y la forma depende de dónde corre la otra:
    - En el mismo proceso, lo pide a su contrato (`I<Feature>Module`) dentro de la misma transacción, con un candado que dura hasta guardar.
    - En otro proceso, lo pide por su endpoint interno. El ejemplo es `ProjectsClient`<!-- nombre-no-existe: ProjectsClient (historia: el cliente HTTP de Tasks cuando corría en otro proceso) -->, de cuando Tasks corría aparte ([commit fijo](https://github.com/tobiasesquivel/full-stack-template/tree/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Tasks)).
  - **Si muestra datos de otra feature,** la forma también depende de dónde corre la otra:
    - En el mismo proceso, los pide a su contrato en un lote por página, como el nombre del dueño en `ProjectResponses`.
    - En otro proceso, usa una proyección propia que alimentan los eventos de esa feature. `TaskCountersProjection` muestra la forma, aunque hoy las dos corren juntas.
  - La lista viaja, con el mecanismo que garantiza cada condición, en el `AGENTS.md` y la skill `agregar-feature` de `.template.config/proyecto/` (paso P3).
- **La única excepción es el proceso propio.** El proyecto es un monolito modular, y una feature pasa a su propio proceso solo cuando hace falta, con `extraer-servicio.md` (Tobi, 2026-11-27). El ejemplo de cómo se hace es `Tasks`, que corrió en su propio proceso hasta el 2026-12-31, cuando Tobi pidió sacar el gateway y RabbitMQ ([ADR-0007](docs/adr/0007-un-solo-proceso.md) y [ADR-0008](docs/adr/0008-colas-en-postgresql.md)).
- **El frontend todavía no forma parte del template.** Lo marcado `LABORATORIO` (en docs y en código) no viaja: el frontend y los ejemplos de `Tasks` y `Projects`.

Tobi, 2026-11-30: "todo todo, no es solo para aprender. es algo que tiene que ser replicable siempre no importa. para eso es el template".

También es donde Tobi construye ese estándar: lleva el backend hasta una arquitectura .NET empresarial completa (patrones, observabilidad, integraciones, mensajería), **un paso por vez y aprendiendo cada concepto**. No alcanza con que funcione: cada paso enseña algo y deja evidencia de que nada se rompió.

El dominio (tareas) es simple a propósito: importa el rigor técnico. **Todo el repo puede cambiar.** El código actual es el punto de partida, no un límite.

**Un patrón del plan se aplica aunque `Tasks` no lo necesite.** Si un informe dice que un patrón no conviene para un CRUD simple, el paso lo hace igual y anota el choque en `docs/decisions.tsv`; no frena a preguntar. Tobi, 2026-11-17: "usemos cqrs porque recorda que el repositorio es para aprender arquitectura empresarial, no importa que no tenga sentido". El motivo vigente es el de 2026-11-30, arriba: el patrón es el estándar de todo proyecto.

## Qué leer

| Archivo | Para qué |
|---|---|
| [docs/evolucion/plan.md](docs/evolucion/plan.md) | Hoja de ruta: Fase 0 (bases), 10 fases más y la Fase T (template genérico del backend). Cada paso tiene Concepto, Cambia y Verifica. |
| [docs/piramide-invertida.md](docs/piramide-invertida.md) | Qué hacer cuando un agente se equivoca: llevar la corrección al nivel más alto posible (código, chequeo, verificación, prosa). |
| [docs/evolucion/progreso.md](docs/evolucion/progreso.md) | Paso actual, estado de cada paso y cierres. Leelo primero. |
| [docs/evolucion/informes/informe-vsa-deep-modules.md](docs/evolucion/informes/informe-vsa-deep-modules.md) | Vertical slices + módulos profundos: dónde vive cada pieza y por qué. |
| [docs/evolucion/informes/informe-deep-mediators.md](docs/evolucion/informes/informe-deep-mediators.md) | Módulos profundos (Ousterhout) vs vertical slices, y mediators/buses en .NET. |
| [docs/evolucion/informes/informe-dotnet-empresarial.md](docs/evolucion/informes/informe-dotnet-empresarial.md) | Arquitectura .NET para apps grandes: paquetes, patrones, observabilidad, pagos, colas, sagas, licencias. |
| [docs/evolucion/informes/informe-angular-moderno.md](docs/evolucion/informes/informe-angular-moderno.md) | Angular v20-v22: nombres sin sufijo, `@Service()`, Signal Forms y la skill oficial `angular-developer`. |
| [docs/evolucion/informes/informe-sesion-angular.md](docs/evolucion/informes/informe-sesion-angular.md) | Sesión en Angular: estado con signals, guards, interceptor con renovación, varias pestañas y BFF frente a token en memoria. |
| [docs/evolucion/informes/informe-componentes-angular.md](docs/evolucion/informes/informe-componentes-angular.md) | Componentes ruteados y presentacionales en Angular v22: cuándo separar, cómo fluye el estado con signals y qué conviene en `Tasks`. |
| [docs/evolucion/informes/informe-frontend-para-agentes.md](docs/evolucion/informes/informe-frontend-para-agentes.md) | Qué hace que un frontend sea fácil para agentes de código, comparado con lo que ya tiene el repo, y los huecos por prioridad. |
| [docs/evolucion/investigacion/](docs/evolucion/investigacion/) | Cómo se implementa cada paso de forma profesional, con fuentes (regla 12). |
| [CONTEXT.md](CONTEXT.md) | Vocabulario del dominio. Usá esos términos. |
| [docs/architecture.md](docs/architecture.md), [docs/conventions.md](docs/conventions.md) | Arquitectura vigente y reglas para escribir código. |
| [docs/decisions.tsv](docs/decisions.tsv), [docs/adr/](docs/adr/) | Decisiones tomadas y su porqué. |

## Reglas de avance

1. **Un paso = un cambio observable.** No juntes dos pasos.
2. **Ningún paso cierra sin evidencia.** Reportá cada etapa por separado: `PASS`, `FAIL` o `NOT_RUN`. Nunca un "anda" global.
3. **Si un paso cambia un contrato HTTP, va completo:** backend, frontend y tests juntos.
4. **Toda regla nueva se hace ejecutable** en Dune, con una fixture válida y una violación deliberada.
5. **Las decisiones de herramienta o licencia son de Tobi.** Los pasos marcados `⏸ DECISIÓN DE TOBI` se bloquean hasta que elija. No elijas por él.
6. **Cada paso va en su rama y su PR.** Push y PR solo de esa rama. Cuando el CI da verde y la revisión independiente de Codex pasó, el hilo mergea su PR a `main` sin preguntar y lo dice en el cierre. Se deshace con un revert. Tobi, 2026-11-27: "hace todo autonomo incluido merges". Si Codex no está disponible por su límite de uso, la revisión independiente la hace un revisor Claude nuevo y sin contexto del hilo, en lugar de esperar, y su aprobación vale igual para el merge. Tobi, 2026-11-30: "si estas esperando a codex, reemplazalo con modelos de claude". La restricción "No autorizo el merge autónomo de pull requests" de [piramide-invertida.md](docs/piramide-invertida.md) vale para los proyectos creados desde el template, no para este repo.
7. **No amplíes el alcance del paso.** Si ves algo para mejorar fuera de él, anotalo como pendiente en `progreso.md`.
8. **No adelantes pasos.** Si el plan parece equivocado, discutilo antes de ejecutar.
9. **No cambies un gate, analyzer o test para tapar una falla.** Sí podés cambiarlo si ese cambio es el objetivo declarado del paso: con un ADR o una línea en `docs/decisions.tsv`, y con su fixture válida y su violación deliberada. Subir el `timeout-minutes` de un job de CI, o el tope de `check-ci-timeouts`, lo aprueba Tobi siempre: primero hacé más rápido el job.
10. **Los docs deciden el diseño; Dune los sigue.** La fuente de verdad es ADR-0004, `architecture.md`, `conventions.md` y los informes de `docs/evolucion/`. Justificá cada decisión de diseño con ellos. Si una regla de Dune choca con los docs, corregí la regla en el mismo paso, con lo que pide la regla 9. Si dos docs se contradicen, frená y preguntale a Tobi.
11. **Un paso cierra cuando Tobi entendió su concepto, no cuando los gates dan verde.** Cada paso para dos veces y espera la respuesta de Tobi: después de la explicación, antes del código, y después de la evidencia, con el concepto explicado sobre el código que cambió. Hasta que Tobi responde, el paso queda `en curso`.
12. **Antes de explicar un paso que cambia código, investigá cómo se implementa de forma profesional.** El plan dice qué pieza entra; la investigación dice cómo queda bien en este código. Delegala a un subagente con la skill `research`: fuentes primarias (documentación oficial, repos y guías de los mantenedores), con un link por afirmación, y dentro de la arquitectura del repo (ADR-0004, `architecture.md`, `conventions.md`). El resultado va en `docs/evolucion/investigacion/paso-<N>-<tema>.md`. Contrastá cada afirmación con el código antes de usarla, y apoyá la explicación previa en ese archivo. Si la investigación choca con los docs del repo, frená y preguntale a Tobi.

## Modo autónomo

Tobi abrió el modo autónomo por tramos. Mientras dura un tramo, la lista "Reglas que cambian durante un tramo" (abajo) y lo que diga ese tramo reemplazan a las reglas que nombran. Las demás siguen valiendo. Fuera de un tramo rigen todas como están arriba.

**Tramos terminados:**
- **Pasos 23.1 a 29.2 y la reorganización del repo.** Tobi, 2026-11-16: "yo ahora voy a saltearme la parte de aprender, lo único que quiero es que por cada hilo se realice un paso". El 2026-11-20 sumó el paso 29 ("crea otro hilo diciendo que siga con el siguiente paso y así hasta que en algún momento se termine el paso 29 o que tenga alguna pregunta") y el 2026-11-24 el 29.2 y la reorganización de carpetas ("Y cuando esos pasos ya estén completados todos, mergealo. Mergealo, no hace falta que me expliques nada, actuar en modo autónomo").
- **La fase Template**, del 2026-11-27 ("sin paradas") al 2026-11-30, cuando cerró T9.

**Tramo cortado: la prueba del template** (desde el 2026-11-30, Tobi: "hace lo que te parezca"; cortado el 2026-12-01, Tobi: "cortas todo"). Si Tobi lo retoma, vuelve a valer lo que sigue. El estado está en `progreso.md`, "Prueba del template".
- **Qué cubre.** Un orquestador crea proyectos descartables con `dotnet new fst`, fuera de este repo. Les pide una app de tareas a agentes que no saben que es una prueba, compara lo que hicieron con `Tasks` y `Projects`, y arregla cada hueco del template lo más arriba posible en la pirámide invertida.
- **Cada arreglo es un paso:** su rama, su PR, su fila en la sección "Prueba del template" de `progreso.md` y su entrada en "Cierres".
- **Aprobación previa.** Con "hace lo que te parezca", Tobi aprobó de antemano los arreglos de este tramo. No hace falta la aprobación que pide `docs/piramide-invertida.md` para mejoras arquitectónicas y mecanismos preventivos nuevos. Tampoco frenan las reglas 10 y 12 ante un choque entre docs o con la investigación: el agente decide con su recomendación y lo anota en `docs/decisions.tsv`. Las herramientas y tecnologías siguen siendo de Tobi (abajo).
- **Qué es un hueco.** Una diferencia de arquitectura con `Tasks` o `Projects`, en lo que el pedido toca, que el template no impidió con código, molde, Dune o doc. Si aparece en los dos proyectos, o en uno solo sin que el template lo guiara, es hueco. Si aparece en uno solo y el template guiaba bien, es un error aislado: se anota en la sección "Prueba del template" de `progreso.md` y no se arregla, salvo que se repita en otra ronda.
- **Las preguntas de los agentes de prueba.** El orquestador les contesta como lo haría Tobi, con lo que dicen los docs del template. Las que piden elegir una herramienta, una librería o una tecnología se las pasa a Tobi, y ese proyecto espera su respuesta. En el pedido, el orquestador se presenta como "hilo coordinador", para que el agente no sepa que es una prueba.
- **Cuándo termina.** Cada ronda crea dos proyectos desde el `main` del momento y les manda los pedidos de [docs/evolucion/prueba-template/pedidos.md](docs/evolucion/prueba-template/pedidos.md), con su texto exacto. El tramo termina cuando una ronda completa sale sin huecos del template frente a `Tasks` y `Projects` en los dos proyectos, o cuando Tobi lo corta.
- **Qué no cubre.** El paso 30 y los siguientes siguen con la regla 11.

**Reglas que cambian durante un tramo:**

- **Regla 11 en pausa.** El paso no para a explicar ni a esperar a Tobi. En "Cierres", `Enseñado` dice "modo autónomo: sin explicación previa" y `Preguntas` dice "ninguna (modo autónomo)".
- **Cada elección la toma el agente con su recomendación** ("Las opciones que él naturalmente me preguntaría van a ser siempre las que él recomiende"). La anota como decisión. Si es de diseño, va en `docs/decisions.tsv`.
- **Excepción: herramientas y tecnologías.** Si el paso tiene que elegir una herramienta, una librería o una tecnología, el hilo frena y le pregunta a Tobi en ese hilo ("siempre que pregunten por elegir una herramienta, yo quiero responder"). La regla 5 sigue igual.
- **Si un hilo pregunta algo,** el orquestador espera la respuesta de Tobi antes de abrir el siguiente.
- **Regla 6, el merge:** el hilo del paso mergea su PR como dice la regla 6 (CI en verde y revisión independiente pasada: Codex, o un revisor Claude si Codex no tiene cupo). El orquestador espera ese merge antes de abrir el paso siguiente, que sale de `main`. En la prueba del template, cada proyecto de prueba nuevo sale de un `main` con todos los arreglos anteriores mergeados.

## Cómo enseñar

- Un concepto por paso.
- **Antes** de tocar código: qué problema resuelve, cómo está hoy, cómo queda y qué conceptos previos asume. Terminá ese mensaje sin código y esperá que Tobi responda: puede preguntar, corregir o elegir.
- **Después**: el resultado con la evidencia. Qué se corrió, qué devolvió y qué significa cada estado. Explicá el concepto del paso sobre el código que cambió y esperá que Tobi responda.
- Explicá sobre el código real: 5 a 10 renglones con clases y archivos del repo. No uses ejemplos genéricos ni pegues el diff completo.
- Nivel: Tobi conoce C# y Angular. Explicá el *porqué* de cada patrón, no la sintaxis.
- Escribí en español técnico simple: frases cortas, voz activa, primero la conclusión.

### Cuando Tobi quiere aprender algo

Si Tobi dice "enseñame", "quiero entender" o "explicámelo", seguí este método. Enseñá sin preguntarle para comprobar: Tobi pregunta lo que necesite.

1. **Elegí 1 a 3 ideas.** La sesión enseña esas ideas, no el tema entero.
2. **Enseñá desde la fuente:** el código con `archivo:línea` o la documentación oficial con su link.
3. **Una idea por vez:** respuesta corta, nombre y definición, mecanismo paso a paso y un ejemplo del repo.
4. **Elegí el medio más simple:**
   - Texto para una definición o una decisión.
   - Mermaid para un flujo o una estructura. Armalo de a poco: cada diagrama agrega una parte, con unos 7 elementos como máximo y un verbo en cada flecha.
   - Página HTML para lo que cambia: un antes y después, un valor que se mueve, un sistema para explorar. En T3 Code, revisala con `html_preview` y publicala en el chat con `html_render`. Fuera de T3, guardala en `~/.aprender/lecciones/` y abrila.

## Verificación

La lista única de comandos está en [docs/verificacion.md](docs/verificacion.md#ejecutar-gates). Las pruebas backend necesitan Docker (PostgreSQL real). El frontend tiene una suite de Vitest con jsdom (`npm test -- --watch=false` en `frontend/`) para funciones puras y componentes de presentación. El recorrido completo se prueba en el navegador con la skill `verify-template`.

Mientras desarrollás un paso, verificá solo con `node tools/verify.mjs` ([cómo](docs/verificacion.md#verificar-mientras-desarrollás)): corre lo que cambió desde la última vez que pasó y responde `CACHED` para el resto. No encadenes a mano `dotnet build`, `dotnet test` y los gates, y no repitas lo que ya pasó. Al cerrar un paso, corré `node .agents/skills/verify-template/scripts/check-all.mjs --run-id <id> --no-e2e`, que suma el runtime de `verify-template`. Las e2e de Playwright tardan unos 7 minutos: corren una sola vez, al cerrar un paso que cambia el frontend o un contrato HTTP. En los demás pasos quedan `NOT_RUN`, y el cierre lo dice.

`.mcp.json` declara el MCP del CLI de Angular en solo lectura (`ng mcp --read-only --root frontend`, con el CLI instalado en `frontend/node_modules`). Da `search_documentation` y `get_best_practices` de la versión instalada y `list_projects`; no ejecuta builds ni el dev server. Claude Code lo pide aprobar la primera vez. Necesita `npm ci` en `frontend/`.

La evidencia de cada corrida va en `artifacts/verify-template/<runId>/`. Esa carpeta no se versiona: el resumen de cada paso va en `progreso.md`.

## Al cerrar un paso

1. Actualizá [docs/evolucion/progreso.md](docs/evolucion/progreso.md): estado, evidencia y una entrada en "Cierres". La entrada se escribe después de la respuesta de Tobi: `Enseñado` nombra lo que explicaste y `Preguntas` registra lo que Tobi preguntó. El PR puede abrirse antes, con la evidencia.
2. Si tomaste una decisión de diseño, agregala a `docs/decisions.tsv`.
3. Cambiá este archivo solo si cambia una regla.
