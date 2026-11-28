# Paso T5: el cierre de cuenta con participantes anotados (investigación)

- Fecha: 2026-11-28.
- Estado: **Listo** como investigación. Hay seis choques (sección "Choques"). Ninguno es entre dos docs del repo, salvo el 6, que es entre `architecture.md` y el código y queda sin medir; la regla 10 no obliga a frenar. **No pide herramientas nuevas** con la recomendación: usa Wolverine, RabbitMQ, EF Core y Npgsql, que el repo ya tiene. La opción de reconciliar bindings por la API HTTP de RabbitMQ sí pediría una pieza nueva (sección 5.2) y queda marcada.
- Alcance: el paso T5 de `docs/evolucion/plan.md` (Fase T). Cómo espera la saga de Users a participantes anotados sin nombrarlos, cómo guarda el conjunto pendiente, cómo entran los participantes del mismo proceso y los de otro, cómo se retoman los cierres guardados por la versión anterior, dónde queda la limpieza de bindings retirados, qué hace Wolverine con un mensaje sin handler y cómo se nombra el protocolo.
- Base: `main` en `3d32b6d`. .NET 10, WolverineFx 6.64.2 (tag `V6.64.2`, commit `db2a42c`), Npgsql EF 10.0.3, RabbitMQ 4.4.1.
- Aviso: mientras escribía, este worktree tenía cambios sin commit de otro agente (el código de T5 en curso: `OwnerDataHeldIntegrationEvent`, `ClosureParticipants`, `ReleaseOwnerTasks` que responde aunque no haya retención). No los usé: todo `[CÓDIGO]` es de `3d32b6d`.

**Cómo leer las marcas:**
- `[CÓDIGO archivo:línea]`: lo leí en el repo, en `3d32b6d` (`git show 3d32b6d:<archivo>`).
- `[FUENTE]`: lo leí en un documento primario, con su link (código fijado a un commit, documentación oficial).
- `[INFERENCIA]`: deducción mía. No la medí. No corrí ningún experimento para este informe.

## Choques (leer primero)

1. **El protocolo genérico rompe la convención de nombres de comandos.** Hoy "un comando es un record con sufijo `IntegrationCommand` (...) con nombre en imperativo y el prefijo del que lo recibe (`tasks.hold-owner-tasks`), publicado en el exchange `<feature>.commands` del que lo recibe" `[CÓDIGO docs/conventions.md:130]`. Un comando que va a participantes que Users no conoce no puede llevar el prefijo ni el exchange del que lo recibe: lo tiene que nombrar el dueño del protocolo, Users. El paso tiene que escribir la excepción en `conventions.md` (sección 7).
2. **Wolverine acepta un solo tipo de C# por nombre de mensaje en un proceso, y DUNE0015 exige que otra feature use cada contrato.** Lo primero está medido en el paso 26 `[CÓDIGO docs/decisions.tsv:423]`. Lo segundo: DUNE0015 rechaza un contrato que ninguna otra feature usa, y el uso desde la propia feature, `Infrastructure/` o los tests no cuenta `[CÓDIGO docs/conventions.md:17]`. Entonces, un participante **del mismo proceso** que hable el protocolo por el bus necesita los tipos de Users en `Users.Contracts`; y en el template (T7), sin Projects ni ninguna otra feature que los use, DUNE0015 rompe el build. Este choque pesa en la pregunta 2 (sección 3).
3. **Los nombres de estado son contrato HTTP y etiqueta de métrica.** `GET /api/v1/users/closures/{closureId}` devuelve `state` en `holdingTasks`, `deciding`, `releasingTasks`, `completed` o `rejected` `[CÓDIGO docs/architecture.md:208]`, y `templateapp.account_closures.overdue` se etiqueta con `State.ToString()` `[CÓDIGO backend/Features/Users/OrchestrateAccountClosure/AccountClosureSaga.cs:89]`. Renombrar `HoldingTasks` y `ReleasingTasks` cambia un contrato HTTP: por la regla 3 va con backend, frontend (que hoy no la usa) y tests juntos.
4. **Reenviar el comando para retomar choca con la carrera conocida del paso 27, salvo que las respuestas viejas se descarten.** El pendiente dice: "Reenviar tiene una carrera (un reenvío tardío vuelve a retener después de que Tasks soltó)" `[CÓDIGO docs/evolucion/progreso.md:350]`. La sección 4.4 muestra que, en el arranque de la versión nueva, la carrera no aparece **solo si** la versión nueva no atiende las respuestas viejas (`tasks.owner-tasks-held`). Si el paso conserva un handler para ellas, la carrera vuelve.
5. **Mover la lista de bindings retirados a configuración cambia DUNE0030.** La regla avisa que "quedó ciega" si no encuentra `AddRetiredBinding` con `exchange` y `routingKey` en `Infrastructure/Messaging` `[CÓDIGO dune/Dune.Analyzers/BusNameAnalyzer.cs:26]`, `[CÓDIGO BusNameAnalyzer.cs:80]`. Sacar ese registro es cambiar una regla de Dune: por la regla 9, con una línea en `docs/decisions.tsv`, su fixture válida y su violación deliberada.
6. **Posible diferencia entre `architecture.md` y el código en la purga.** La tabla del orquestador dice que al entrar en `Completed` hace "en la misma transacción" la "purga T4: proyectos, claves y perfil" `[CÓDIGO docs/architecture.md, sección "Cierre de cuenta", tabla de estados]`. Pero `CompleteAccountClosure` exige la transacción de `UsersDbContext` y llama a `IProjectsModule.DeleteOwnedProjectsAsync`, que guarda con `ProjectsDbContext` `[CÓDIGO backend/Features/Users/CompleteAccountClosure/CompleteAccountClosure.cs:27-32]`, `[CÓDIGO backend/Features/Projects/ProjectsModule.cs:16-20]`. No encontré en `Infrastructure/Persistence` nada que comparta la conexión o la transacción entre contextos fuera de `CrossContextTransaction`, y la saga usa la transacción `Eager` de EF, no un `TransactionScope` `[CÓDIGO docs/architecture.md, sección "Transacción del monolito"]`. `[INFERENCIA]` El borrado de proyectos confirma en su propia transacción, y la garantía real es "reintento + idempotencia", no atomicidad. No lo medí: se comprueba con un test que falla después de borrar los proyectos y antes del commit de Users y mira si los proyectos siguen.

## Respuesta corta

1. **Esperar a un conjunto de participantes es un Scatter-Gather con la condición "esperar a todos".** EIP lo define con tres decisiones (correlación, condición de completitud, algoritmo) y avisa que "esperar a todos" se traba si falta una respuesta y obliga a saber cuántas esperar. Wolverine lo documenta como saga con un diccionario de respuestas y un plazo. MassTransit tiene "composite events", pero con un conjunto fijo en compilación (máximo 31, una posición de bit por evento): no sirve para participantes declarados por configuración. **Para este repo:** guardar el conjunto pendiente en la misma fila de la saga como `text[]` (Npgsql lo mapea nativo), correlacionar por `closureId` y por el nombre del participante en el payload, y dejar que el token `Version` resuelva dos respuestas a la vez, como hoy.
2. **Participantes del mismo proceso:** ABP y Orchard Core los llaman en el mismo proceso; Grzybek solo por eventos asíncronos. En este repo, por el choque 2, **recomiendo un puerto en Platform que Users llama en su transacción para los participantes del monolito, y el bus para los de otro proceso** (configuración). Los dos se anotan; solo los remotos hacen esperar.
3. **Sagas guardadas:** las fuentes prefieren mantener vivo el camino viejo (NServiceBus, Durable Functions, Temporal). El paso, en cambio, tiene que terminar sin nombrar a Tasks. **Recomiendo una tarea al arrancar que traduce las filas viejas y reenvía el comando genérico a los participantes pendientes**, sin handler para las respuestas viejas. Funciona solo si cada participante responde también cuando ya hizo el trabajo, y si Tasks sale antes que el monolito.
4. **Bindings retirados:** Wolverine ofrece `UnBindRabbitMqQueue` y nada que borre lo que dejó de declarar. **Recomiendo que el mecanismo siga en Platform y la lista pase a la configuración de cada host**, sin borrar "por ausencia".
5. **Mensaje sin handler:** en 6.64.2, por defecto Wolverine lo registra y lo descarta (`UnknownMessageBehavior.LogOnly`). El repo no cambia ese valor.
6. **Nombres:** un exchange `direct` de Users con una clave por comando, al que cada participante ata su cola (multicast de RabbitMQ), y respuestas con el nombre del participante en el payload.

## 1. Cómo es hoy

- **La saga nombra a Tasks.** `Open` arma `HoldOwnerTasksIntegrationCommand` `[CÓDIGO backend/Features/Users/OrchestrateAccountClosure/AccountClosureSaga.cs:21-30]`. Las respuestas `OwnerTasksHeldIntegrationEvent` y `OwnerTasksReleasedIntegrationEvent` mueven `HoldingTasks → Deciding` y `ReleasingTasks → Rejected` `[CÓDIGO AccountClosureSaga.cs:32-37]`, `[CÓDIGO AccountClosureSaga.cs:66-78]`. El rechazo devuelve `ReleaseOwnerTasksIntegrationCommand` `[CÓDIGO AccountClosureSaga.cs:54-64]`.
- **Users registra los nombres de Tasks.** `AddIntegrationCommand` con `TaskCommands.*` y `AddSagaMessage` con `TaskEvents.*` (exchange `tasks.task-events`) `[CÓDIGO backend/Features/Users/UsersFeature.cs:32-36]`.
- **El estado es texto.** `State` se guarda con `HasConversion<string>()` y `Version` es token de concurrencia `[CÓDIGO backend/Features/Users/Persistence/AccountClosureSagaConfiguration.cs:22]`, `[CÓDIGO AccountClosureSagaConfiguration.cs:30]`. El código que genera Wolverine suma `Version` solo si la entrada quedó `Modified` `[CÓDIGO backend/Hosts/Monolith/Internal/Generated/WolverineHandlers/AccountClosureOverdueHandler275363210.cs:82]`.
- **La purga nombra a Projects.** `CompleteAccountClosure` recibe `IProjectsModule` y borra proyectos y claves de idempotencia antes del perfil `[CÓDIGO CompleteAccountClosure.cs:13-32]`.
- **Auth nombra a Tasks por un binding retirado.** `AddRetiredBinding(TaskEvents.Exchange, TaskEvents.OwnerTasksHeld, ...)` `[CÓDIGO backend/Features/Auth/AuthFeature.cs:39]`. Tasks retira dos bindings que nombran exchanges de Users y Auth `[CÓDIGO backend/Features/Tasks/TasksFeature.cs:57-58]`.
- **El mecanismo de retiro ya es de Platform.** `RetiredBindings` (un `IHostedService` de `Infrastructure/Messaging/Bus`) llama `UnBindRabbitMqQueue` por cada `RetiredBinding` registrado y, si falla, lo deja para el próximo arranque `[CÓDIGO backend/Infrastructure/Messaging/Bus/RetiredBindings.cs:28-31]`, `[CÓDIGO backend/Infrastructure/Messaging/MessagingRegistration.cs:32]`, `[CÓDIGO MessagingRegistration.cs:52]`.
- **Topología.** Cada cola es quorum con `x-single-active-consumer` y se ata con una clave por mensaje; las respuestas de la saga van con inbox durable y los comandos con outbox durable `[CÓDIGO backend/Infrastructure/Messaging/MessagingExtension.cs:110]`, `[CÓDIGO MessagingExtension.cs:121-122]`, `[CÓDIGO MessagingExtension.cs:145-150]`. `AutoProvision()` está prendido `[CÓDIGO MessagingExtension.cs:65]`.
- **Tasks y la idempotencia de sus respuestas.** `HoldOwnerTasks` acepta el mensaje por el inbox y, con un `MessageId` nuevo, vuelve a retener (`Renew`) y vuelve a emitir `OwnerTasksHeld` `[CÓDIGO backend/Features/Tasks/HoldOwnerTasks/HoldOwnerTasks.cs:29-37]`, `[CÓDIGO backend/Features/Tasks/Domain/OwnerHold.cs:27-31]`. `ReleaseOwnerTasks` emite `OwnerTasksReleased` **solo si encuentra la retención de ese cierre**; si ya no está, no responde nada `[CÓDIGO backend/Features/Tasks/ReleaseOwnerTasks/ReleaseOwnerTasks.cs:30-42]`. Esto importa para retomar (sección 4.4).
- **Datos por dueño ya declarados.** Desde T2, cada tabla que el cierre borra lo declara con `ErasedWithOwner` (Auth, Projects, Tasks, Users y las claves de idempotencia de Platform) `[CÓDIGO docs/conventions.md:108]`.

## 2. Una saga que espera a un conjunto de participantes

### 2.1 Enterprise Integration Patterns

- Un Aggregator se diseña con tres decisiones: correlación ("which incoming messages belong together?"), condición de completitud ("when are we ready to publish the result message?") y algoritmo de agregación `[FUENTE https://www.enterpriseintegrationpatterns.com/patterns/messaging/Aggregator.html]`.
- "Wait for All" espera todas las respuestas, y "a single missing or delayed message will prevent further processing of the whole aggregate" `[FUENTE Aggregator.html]`.
- Scatter-Gather reparte el pedido de dos formas. Con una Recipient List, controla la lista de destinatarios pero "requires the Scatter-Gather to be aware of each recipient's message channel". Con un Publish-Subscribe Channel usa un solo canal pero "relinquishes control" `[FUENTE https://www.enterpriseintegrationpatterns.com/patterns/messaging/BroadcastAggregate.html]`.
- El Process Manager mantiene "the state of the sequence and determine[s] the next processing step based on intermediate results" `[FUENTE https://www.enterpriseintegrationpatterns.com/patterns/messaging/ProcessManager.html]`.
- `[INFERENCIA]` T5 es un híbrido: la saga **sabe a quién espera** (anotados y configuración, como la Recipient List), pero **reparte por un solo exchange** (como el Publish-Subscribe Channel). Por eso la saga tiene que guardar la lista al abrir: el canal no le dice cuántos la escucharon.

### 2.2 Wolverine

- La doc de 6.64.2 presenta el Scatter-Gather como saga: `Start` reparte un mensaje por proveedor, guarda `ExpectedResponses`, junta respuestas en un `Dictionary<string, decimal>` por proveedor, completa cuando llegan todas y programa un `TimeoutMessage` "in case some suppliers never respond" `[FUENTE https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/docs/guide/durability/sagas.md#L886-L990]`.
- Para dos respuestas a la vez propone concurrencia optimista (`IRevisioned`, con reintento ante `ConcurrencyException`) o particionar los mensajes de una saga en una cola local secuencial (`UseInferredMessageGrouping`), y recomienda lo segundo para Scatter-Gather con muchas respuestas `[FUENTE sagas.md#L1032-L1104]`.
- `[INFERENCIA]` El ejemplo cuenta respuestas (`Count >= ExpectedResponses`); con una clave por proveedor, una respuesta repetida no suma dos veces. En el cierre conviene lo mismo con el nombre del participante.

### 2.3 MassTransit

- Un composite event se dispara "when all off the required events have been raised", y su estado vive en una propiedad de la instancia (`CompositeEventStatus`, un `int`) `[FUENTE https://github.com/MassTransit/MassTransit/blob/d9f61f764c802785cc9a4be92547d8f5b63018d4/src/MassTransit/SagaStateMachine/MassTransitStateMachine.cs#L497-L530]`, `[FUENTE https://github.com/MassTransit/MassTransit/blob/d9f61f764c802785cc9a4be92547d8f5b63018d4/src/MassTransit.Abstractions/SagaStateMachine/CompositeEventStatus.cs]`.
- Acepta como máximo 31 eventos y asigna a cada uno el bit de su posición en la lista (`var flag = 1 << i`) `[FUENTE MassTransitStateMachine.cs#L651-L668]`.
- `[INFERENCIA]` El conjunto se fija al compilar la máquina de estados, y cambiar el orden de la lista cambia el significado de los bits ya guardados. No sirve para participantes que vienen de la configuración.

### 2.4 NServiceBus

- Recibir, cambiar el estado de la saga y mandar mensajes es una sola operación atómica, y dos handlers de la misma instancia no la hacen a la vez. Según el persister, lo logra con bloqueo pesimista o con concurrencia optimista: "only one message handler is allowed to succeed" y los demás vuelven a recoverability `[FUENTE https://github.com/Particular/docs.particular.net/blob/fda087597b3e752206fe6f6d1fdd63823d9ba7ec/nservicebus/sagas/concurrency.md]`.

### 2.5 Dónde guardar el conjunto pendiente

| Opción | Cómo queda | Qué gana | Qué pierde |
|---|---|---|---|
| **(a) `text[]` en la fila** (`List<string> PendingParticipants`) | Una columna nueva en `users."AccountClosureSagas"` | Npgsql crea `text[]` y "will properly detect changes in them"; `Contains` se traduce a `@>` `[FUENTE https://www.npgsql.org/efcore/mapping/array.html]`. Cambiarla marca la fila `Modified`, así que el código generado suma `Version` y el token cubre la carrera `[CÓDIGO AccountClosureOverdueHandler275363210.cs:82]` | Solo nombres; si hiciera falta guardar algo por participante (fecha de respuesta), no alcanza |
| (b) JSON (colección primitiva de EF 8 o `jsonb`) | Una columna JSON | EF 8 mapea `IEnumerable<T>` de primitivos a JSON por defecto `[FUENTE https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-8.0/whatsnew#primitive-collections]` | En Npgsql la opción nativa es el array; JSON suma poco aquí |
| (c) Tabla hija (`OwnsMany`) | `users."AccountClosureParticipants"` | Una fila por participante con su estado y fecha; EF carga los owned "by default (...) even if the owned types are stored in a separate table" `[FUENTE https://learn.microsoft.com/en-us/ef/core/modeling/owned-entities]` | `[INFERENCIA]` Cambiar solo una fila hija no deja la fila de la saga `Modified`: el código generado no suma `Version` y dos respuestas a la vez pueden pisarse. Además, el token de concurrencia se compara solo "when an update or delete operation is performed" sobre la fila que lo tiene `[FUENTE https://learn.microsoft.com/en-us/ef/core/saving/concurrency]` |

`DbContext.Entry` detecta cambios de esa sola entidad antes de leer su estado `[FUENTE https://github.com/dotnet/EntityFramework.Docs/blob/2e943ce2b1e5ac26e24adde04827d22f2fe7885d/entity-framework/core/change-tracking/change-detection.md#L139-L141]`, así que el `Entry(saga).State == Modified` del código generado ve el cambio del array. **Recomiendo (a).** Si el paso quiere mostrar por participante cuándo respondió, (c) sirve, pero hay que tocar una propiedad de la fila (por ejemplo `StateChangedAt`) en cada respuesta para que `Version` suba.

### 2.6 Correlación, idempotencia y concurrencia en este repo

- **Correlación.** `closureId` sigue siendo la identidad de la saga (`SagaIdentityFrom`), y el nombre del participante va en el payload, igual que el `closureId`: "un paso de saga lleva el id de la saga en el payload (...) no en un header" `[CÓDIGO docs/conventions.md:132]`.
- **Idempotencia.** La respuesta saca su nombre del conjunto pendiente. Si el nombre no está (repetida, tardía o desconocida), se registra y no cambia nada, como hoy hace `TryMove` con un estado que no corresponde `[CÓDIGO AccountClosureSaga.cs:109]`.
- **Concurrencia.** Dos respuestas a la vez chocan en `Version` y la segunda se reintenta: es lo que ya hace el repo `[CÓDIGO docs/architecture.md:205]` y lo que propone Wolverine (sección 2.2). No hace falta la partición secuencial: la cola tiene un solo consumidor activo y son pocos participantes.
- **Foto al abrir.** `[INFERENCIA]` El conjunto se copia en la fila al abrir el cierre y no se relee de la configuración en cada respuesta. Así un cambio de configuración no mueve un cierre en curso, igual que los plazos del período de gracia `[CÓDIGO docs/architecture.md, sección "Período de gracia e historial"]`.
- **Sin participantes.** Con el conjunto vacío, `Open` pasa directo a pedirle la decisión a Auth. Cubre el Verifica "el cierre completa con solo Auth y Users".

## 3. Participantes del mismo proceso y remotos

### 3.1 Precedentes

- **ABP.** Su bus distribuido, sin un proveedor real, usa `LocalDistributedEventBus`, que "works just like the local event bus"; así "you can write a monolithic application now that can be split into microservices later" `[FUENTE https://github.com/abpframework/abp/blob/4c9fce62628d80902bab69f7ab41c0495d327cf9/docs/en/framework/infrastructure/event-bus/distributed/index.md#L16-L24]`. En proceso, los handlers corren en la misma unidad de trabajo y una excepción revierte la transacción `[FUENTE index.md#L425]`. Cada módulo limpia lo suyo al borrarse un usuario con un handler de `EntityDeletedEto<UserEto>` (por ejemplo, los permisos) `[FUENTE https://github.com/abpframework/abp/blob/4c9fce62628d80902bab69f7ab41c0495d327cf9/modules/identity/src/Volo.Abp.PermissionManagement.Domain.Identity/Volo/Abp/PermissionManagement/Identity/UserDeletedEventHandler.cs]`.
- **ABP GDPR (módulo Pro).** Al pedir el borrado publica `GdprUserDataDeletionRequestedEto`; "other participating modules remain responsible for their own data", y "a successful GDPR API response does not by itself prove that every subscriber has completed". Para exportar datos no espera a un conjunto conocido: usa una ventana de tiempo, "not a collector-completion check" `[FUENTE https://abp.io/docs/latest/modules/gdpr]`.
- **Orchard Core.** `IUserEventHandler` tiene `DeletingAsync` y `DeletedAsync` `[FUENTE https://github.com/OrchardCMS/OrchardCore/blob/b70ed044bd81b31a70f12b46774b940f7f87d3cb/src/OrchardCore/OrchardCore.Users.Abstractions/Handlers/IUserEventHandler.cs#L20-L30]`. `UserStore.DeleteAsync` los llama en proceso, y `DeletingAsync` puede cancelar el borrado (`context.Cancel`) `[FUENTE https://github.com/OrchardCMS/OrchardCore/blob/b70ed044bd81b31a70f12b46774b940f7f87d3cb/src/OrchardCore/OrchardCore.Users.Core/Services/UserStore.cs#L127-L140]`. `InvokeAsync` atrapa y registra las excepciones de cada handler sin cortar a los demás `[FUENTE https://github.com/OrchardCMS/OrchardCore/blob/b70ed044bd81b31a70f12b46774b940f7f87d3cb/src/OrchardCore/OrchardCore.Abstractions/Modules/Extensions/InvokeExtensions.cs#L5-L25]`.
- **Kamil Grzybek, modular-monolith-with-ddd.** "Modules communicate each other only asynchronously using Events Bus - direct method calls are not allowed" `[FUENTE https://github.com/kgrzybek/modular-monolith-with-ddd/blob/91c8ef24b4cb6ef558c95d8267fa07d68c7059f8/README.md#L345]`, `[FUENTE README.md#L758]`.
- **Este repo.** Auth está en el mismo proceso que Users y aun así recibe `auth.decide-account-closure` por RabbitMQ, con el tipo `DecideAccountClosureInfo` de `Auth.Contracts` `[CÓDIGO backend/Features/Auth/AuthFeature.cs:38]`, `[CÓDIGO docs/architecture.md, sección "Cierre de cuenta", "Comandos y respuestas"]`.

### 3.2 Las dos formas en este repo

| | (A) Puerto en Platform, llamado en proceso | (B) El mismo protocolo del bus para todos |
|---|---|---|
| Cómo | Una interfaz en `Infrastructure` (vocabulario de dueño, sin nombrar features) que cada feature del monolito implementa y registra; Users llama a todas en el paso que corresponde | Cada feature del monolito ata su cola al exchange de Users y responde como Tasks |
| Espera | No espera: termina dentro del handler de la saga | Espera como un remoto |
| Atomicidad | `[INFERENCIA]` Solo si el otro contexto entra en la transacción de Users; hoy no parece entrar (choque 6). Garantía real: reintento + idempotencia | Ninguna; reintento + idempotencia |
| Tipos | Ninguno compartido | Un solo tipo de C# por nombre en el proceso: los tipos van a `Users.Contracts` y DUNE0015 rompe en el template sin otra feature que los use (choque 2) |
| Extraer la feature a otro proceso | Pasa de puerto a bus, como hizo Tasks en el paso 23 | No cambia nada |
| Precedente | Orchard Core; ABP con el bus local | Grzybek; ABP con un broker; Auth en este repo |

**Recomendación: (A) para los participantes del monolito y el bus para los de otro proceso.** El choque 2 hace caro (B) en el template, y el argumento de (B) (extraer sin cambiar nada) ya tiene un camino conocido en el repo. Las dos clases quedan "anotadas": la del monolito por registrar su implementación del puerto (como `IEnumerable<T>` de T4), la remota por configuración. En este repo, hoy ninguna feature del monolito retiene antes del pivote: Projects solo borra en la purga. Entonces el puerto, por ahora, solo necesita el borrado; retener y soltar en proceso se agregan cuando una feature lo pida (regla 7).

El módulo de prueba del Verifica ("demuestra que el cierre espera su confirmación y lo libera si Auth rechaza") tiene que ser un participante **del bus** declarado por configuración: es el único que hace esperar. `[INFERENCIA]` En el ensamblado de tests puede usar los tipos internos de Users (`InternalsVisibleTo`), así que no choca con el tipo único por nombre.

Una alternativa más corta para el borrado en proceso sería que Platform borre con SQL las tablas `ErasedWithOwner` de cada contexto registrado. `[INFERENCIA]` Saltea la lógica de dominio de cada feature (por ejemplo, Tasks emite `TaskDeleted` al borrar para los contadores), así que no la recomiendo.

## 4. Retomar las sagas guardadas por la versión anterior

### 4.1 Qué dicen las fuentes

- **NServiceBus.** La persistencia SQL guarda la versión del ensamblado de la saga en cada fila y permite deserializar distinto según esa versión: "this allows the serialization approach to evolve while avoiding migrations" `[FUENTE https://github.com/Particular/docs.particular.net/blob/fda087597b3e752206fe6f6d1fdd63823d9ba7ec/persistence/sql/saga.md#L52-L59]`, `[FUENTE saga.md#L107-L109]`. Para cambiar la propiedad de correlación ofrece una "transitional correlation property" que "takes into account in-flight messages and in-progress sagas" `[FUENTE https://github.com/Particular/docs.particular.net/blob/fda087597b3e752206fe6f6d1fdd63823d9ba7ec/persistence/sql/saga_correlation-property_sqlpersistence_%5B3,).partial.md]`. Para un contrato de mensaje nuevo, el handler viejo sigue atendiendo "in-flight messages", y el contrato viejo se retira cuando "in-flight messages in the old format have been handled" `[FUENTE https://github.com/Particular/docs.particular.net/blob/fda087597b3e752206fe6f6d1fdd63823d9ba7ec/nservicebus/messaging/evolving-contracts.md#L22]`, `[FUENTE evolving-contracts.md#L69]`.
- **Durable Functions.** Recomienda versionar la orquestación: cada instancia guarda su versión, el código ramifica por versión, los workers nuevos siguen instancias viejas y "the runtime prevents workers running older orchestrator function versions from executing orchestrations of newer versions". Desplegar un cambio que rompe sin estrategia puede dejar instancias "stuck indefinitely" `[FUENTE https://github.com/MicrosoftDocs/azure-docs/blob/97b4f438d343f45617ed496a3815c1440261d79a/articles/durable-task/durable-functions/durable-functions-versioning.md#L318-L330]`.
- **Temporal.** `Workflow.Patched` corre el código nuevo junto al viejo; el patch se depreca y se borra en despliegues siguientes, y no se puede quitar el camino viejo "until you're certain there are no more running Workflows" del código anterior `[FUENTE https://github.com/temporalio/documentation/blob/d41b25cb4aac0931955433435dc12b6d25342e32/docs/develop/dotnet/workflows/versioning.mdx#L81-L86]`.
- **Wolverine.** La doc de sagas de 6.64.2 no trae una guía para migrar el estado guardado (busqué en `docs/guide/durability/sagas.md`).
- **Reenviar un comando idempotente.** No encontré una fuente primaria que lo llame "la forma estándar" de retomar un paso cuyo formato de respuesta cambió. Las tres fuentes prefieren mantener vivo el camino viejo. El outbox de NServiceBus deduplica por `MessageId`: un mensaje ya procesado no vuelve a producir sus salidas, y un reenvío con otro id es un mensaje nuevo `[FUENTE https://github.com/Particular/docs.particular.net/blob/fda087597b3e752206fe6f6d1fdd63823d9ba7ec/nservicebus/outbox/index.md#L94-L109]`.

### 4.2 Las opciones

| Opción | Qué hace | Problema en este repo |
|---|---|---|
| (a) Migración de datos de EF | Un `UPDATE` en una migración cambia `HoldingTasks` por el estado nuevo y llena el conjunto | La migración no conoce la configuración de participantes; y con dos versiones vivas, la vieja lee un estado que no conoce: es destructivo en el mismo release `[CÓDIGO docs/conventions.md:147]`. `[INFERENCIA]` `HasConversion<string>()` falla al leer un texto que no es del enum, así que la versión vieja da 500 en `GET /users/closures` y sus handlers de saga van a reintento y DLQ |
| (b) **Tarea al arrancar que traduce y reenvía** | En una transacción por fila: estado viejo → estado nuevo con el conjunto de participantes de hoy, y el comando genérico sale por el outbox de Wolverine | Cada participante tiene que responder aunque ya haya hecho el trabajo (4.4). Tasks tiene que entender el comando genérico antes |
| (c) Traducción perezosa al cargar | El `Handle` ve un estado viejo y lo traduce, como NServiceBus por versión o Durable por rama | Nada carga la fila: la única respuesta que llegaría es la vieja (`tasks.owner-tasks-held`), y atenderla nombra a Tasks. El plazo `AccountClosureOverdue` vence una sola vez `[CÓDIGO AccountClosureSaga.cs:80-90]` |
| (d) Mantener los handlers viejos un release | La saga nueva atiende `tasks.owner-tasks-held` y `tasks.owner-tasks-released` como "respondió Tasks" | Es lo que hacen las fuentes, pero Users sigue nombrando a Tasks hasta el release de contract, y el Verifica pide que el código final retome los cierres guardados |

### 4.3 Recomendación: (b), con estados viejos leíbles hasta el contract

- **El enum conserva los valores viejos** (`HoldingTasks`, `ReleasingTasks`) solo para leer filas viejas, y la tarea de arranque los traduce. Es expand/contract aplicado a valores de una columna: salen en un release posterior, cuando no queda ninguna fila con ellos. Si el paso renombra los estados, ver el choque 3.
- **El conjunto viejo es "los participantes de hoy".** Una fila `HoldingTasks` queda esperando la retención de todos los participantes remotos configurados; una `ReleasingTasks`, la liberación de todos. `Deciding` no cambia: espera a Auth, cuyos mensajes no cambian.
- **Dónde corre.** En Users, porque la tabla es de Users. `[INFERENCIA]` Tiene que publicar por el outbox durable de Wolverine en la misma transacción que la fila, como `SagaOutbox` al abrir; el orden de arranque respecto del runtime de Wolverine queda para medir en el paso.

### 4.4 Por qué el reenvío no tiene la carrera del paso 27 (y cuándo sí)

- **`HoldingTasks`.** `[INFERENCIA]` Si la versión nueva no atiende `tasks.owner-tasks-held`, la única forma de pasar a `Deciding` es la respuesta al reenvío. Entonces el `release` sale después de que Tasks procesó el reenvío, y no hay retención tardía. El comando viejo que todavía espera en la cola de Tasks va antes que el reenvío (la cola es FIFO con un consumidor activo `[CÓDIGO MessagingExtension.cs:145-148]`). **Si el paso conserva un handler para la respuesta vieja, la carrera de `progreso.md:350` vuelve** (choque 4).
- **`ReleasingTasks`.** Tasks ya pudo soltar y responder con el formato viejo, que se descarta (sección 6). El reenvío encuentra la retención borrada, y hoy **no responde** `[CÓDIGO backend/Features/Tasks/ReleaseOwnerTasks/ReleaseOwnerTasks.cs:30-42]`: el cierre quedaría trabado. Tasks tiene que responder "liberado" también cuando no tiene retención de ese cierre.
- **Retener de nuevo es seguro.** Un reenvío con otro `MessageId` pasa el inbox, renueva la retención y vuelve a responder `[CÓDIGO HoldOwnerTasks.cs:29-37]`, `[CÓDIGO OwnerHold.cs:27-31]`.

### 4.5 Despliegue por tandas

- `[INFERENCIA]` Dos monolitos comparten la tabla y la cola `users.account-closures`, que tiene un solo consumidor activo `[CÓDIGO MessagingExtension.cs:148]`. Si el activo es el viejo y le llega una respuesta del protocolo nuevo, la descarta como tipo desconocido (sección 6) y el cierre queda trabado. Es el mismo problema que resolvió el release B1/R2a de los pasos 26 y 27 `[CÓDIGO docs/architecture.md:211]`, y el mismo que Durable Functions evita impidiendo que un worker viejo atienda una instancia nueva (4.1).
- Orden propuesto, como en los pasos 26 y 27:
  1. **Tasks** entiende el comando genérico y responde con el formato nuevo, y sigue entendiendo los comandos viejos.
  2. **Monolito, expand:** conoce los estados nuevos, la columna `text[]` (nullable), las respuestas nuevas y sus handlers, pero sigue abriendo con el protocolo viejo.
  3. **Monolito, switch:** abre con el protocolo nuevo, corre la tarea de traducción y retira los bindings viejos.
  4. **Contract:** salen los valores viejos del enum y Tasks deja los comandos viejos.
- Un despliegue que para la versión vieja antes de arrancar la nueva (Compose, una instancia) puede juntar etapas `[CÓDIGO docs/conventions.md:156]`. El Verifica ("termina después de actualizar y reiniciar") es ese caso.

## 5. Bindings retirados

### 5.1 Qué ofrecen Wolverine y RabbitMQ

- `AutoProvision()` crea "missing" exchanges, colas y bindings declarados en la configuración `[FUENTE https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/docs/guide/messaging/transports/rabbitmq/object-management.md#L1-L12]`. No encontré nada que borre lo que dejó de declararse. El teardown desata solo los bindings que la configuración actual declara `[FUENTE https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Transports/RabbitMQ/Wolverine.RabbitMQ/RabbitMqBinding.cs#L39-L42]`.
- `UnBindRabbitMqQueue(queue, exchange, key)` desata uno en tiempo de ejecución; por dentro es `QueueUnbindAsync` `[FUENTE object-management.md#L225-L247]`, `[FUENTE https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Transports/RabbitMQ/Wolverine.RabbitMQ/DynamicObjectCreationExtensions.cs#L42-L46]`.
- `queue.unbind` pide permiso `write` sobre la cola y `read` sobre el exchange `[FUENTE https://github.com/rabbitmq/rabbitmq-website/blob/2080f2f914f76231a8211f61ff6588a5c43d6517/docs/access-control.md#L597]`.
- Importar definiciones "will not overwrite anything already in the broker": no sirve para retirar `[FUENTE https://github.com/rabbitmq/rabbitmq-website/blob/2080f2f914f76231a8211f61ff6588a5c43d6517/docs/definitions.md#L257]`.
- La API HTTP de management lista y borra bindings (`DELETE /api/bindings/{vhost}/e/{exchange}/q/{queue}/{props}`) `[FUENTE https://github.com/rabbitmq/rabbitmq-website/blob/2080f2f914f76231a8211f61ff6588a5c43d6517/docs/http-api-reference.md#L928-L986]`.

### 5.2 Opciones

| Opción | Las features se nombran entre sí | Despliegue por tandas | Costo |
|---|---|---|---|
| (1) En el código de cada feature (hoy) | Sí: Auth nombra el exchange de Tasks `[CÓDIGO AuthFeature.cs:39]`, que el plan pide sacar | Seguro: solo quita lo que se declara retirado | Ninguno |
| (2) **Platform con una lista por host en configuración** (`Messaging:RetiredBindings`) | No: los nombres viven en el `appsettings.json` del host, que ya decide qué despliega cada proceso (ADR-0006) | Seguro, por la misma razón | DUNE0030 cambia (choque 5); el test lee la configuración del host |
| (2') Platform con la lista en código | No entre features, pero `Infrastructure` nombraría exchanges de features, contra "`Infrastructure/` y `Shared/` no nombran ninguna feature" `[CÓDIGO docs/conventions.md:24]` | Seguro | Ninguno |
| (3) Reconciliar por la API HTTP: borrar todo binding de mis colas que no declaro | No | **Inseguro**: la versión nueva borra lo que la vieja todavía usa. Es el mismo "quitar por ausencia" que la investigación de T4 descartó para permisos | **Pieza nueva**: plugin de management y credenciales HTTP en cada entorno, más un cliente HTTP. Es una decisión de herramienta (regla 5) |
| (4) Borrar la lista | — | — | El Verifica pide que las suscripciones retiradas desaparezcan, "consultado como hoy en `RetiredBindingsTests`"; y T5 retira bindings nuevos |

**Recomiendo (2).** Mantiene el mecanismo que ya existe y su semántica (retirar solo lo que se declara retirado), y saca los nombres de las features. Retirar un binding es historia del despliegue, no código de una feature. Los bindings que T5 deja (las respuestas `tasks.*` de `users.account-closures`, los comandos `tasks.*` de `tasks.account-closures`) entran en la configuración del host que tiene esa cola.

## 6. Un mensaje sin handler en Wolverine 6.64.2

- Wolverine elige el handler por el nombre del tipo que viaja en el sobre. "Out of the box Wolverine will simply log that it received an unknown message type and discard the message" `[FUENTE https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/docs/guide/messaging/unknown.md#L1-L9]`.
- El valor por defecto es `UnknownMessageBehavior.LogOnly`; `DeadLetterQueue` lo manda a la DLQ del endpoint que lo recibió `[FUENTE https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Wolverine/WolverineOptions.cs#L69-L80]`, `[FUENTE unknown.md#L11-L32]`. También acepta `IMissingHandler` propios, que se suman `[FUENTE unknown.md#L34-L100]`.
- El repo no cambia ese valor: no hay `UnknownMessageBehavior` ni `IMissingHandler` en `backend/` (búsqueda en el árbol). La doc del repo ya lo describe para `tasks.owner-tasks-released` en el paso 27: "lo descarta como tipo desconocido" `[CÓDIGO docs/architecture.md:211]`.
- Un tipo conocido con versión desconocida es otro caso: `IntegrationEnvelopeCheck` tira `UnreadableMessageException` y va a la DLQ en el primer intento `[CÓDIGO backend/Infrastructure/Messaging/Bus/IntegrationEnvelopeCheck.cs]`, `[CÓDIGO docs/architecture.md, sección "Bus", "Reintento o DLQ"]`.
- **Para T5.** Una respuesta vieja que llega después de actualizar se registra y se descarta. Con el reenvío de 4.3 no hace falta: el participante responde de nuevo. `[INFERENCIA]` Si la respuesta vieja ya estaba en el inbox durable de Wolverine sin procesar, al recuperarla sigue el mismo camino. No lo medí.

## 7. Nombres del protocolo

- **Multicast en un exchange `direct`.** "If multiple queues are bound to a direct exchange with the same routing key K, the exchange will route the message to all queues for which K = R" `[FUENTE https://github.com/rabbitmq/rabbitmq-website/blob/2080f2f914f76231a8211f61ff6588a5c43d6517/tutorials/amqp-concepts/index.md#L174-L188]`. Users publica una vez y cada participante recibe su copia en su cola.
- **Wolverine ve una sola ruta.** El repo publica cada tipo con `ToRabbitRoutingKey(exchange, nombre)` `[CÓDIGO MessagingExtension.cs:121]`. El reparto lo hace RabbitMQ. `SendAsync` exige "at least one subscriber" y `PublishAsync` ignora el mensaje sin suscriptor `[FUENTE https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/docs/guide/messaging/message-bus.md#L56-L57]`; "suscriptor" es una ruta de Wolverine, no un binding.
- **Sin binding, el mensaje se pierde.** Con `mandatory` en `false` (por defecto), un mensaje que no llega a ninguna cola "is discarded" `[FUENTE https://github.com/rabbitmq/rabbitmq-website/blob/2080f2f914f76231a8211f61ff6588a5c43d6517/docs/publishers/index.md#L126-L127]`. Es el pendiente de hoy con `tasks.account-closures` `[CÓDIGO docs/architecture.md:212]`: un participante configurado que nunca declaró su cola deja el cierre esperando y marcado atrasado.
- **Propuesta de nombres** (decisión del paso, choque 1):
  - Exchange `direct` del dueño del protocolo: `users.account-closure` (distinto de la cola `users.account-closures`, que sigue siendo la de las respuestas).
  - Comandos en imperativo con el prefijo de Users: `users.hold-owner-data` y `users.release-owner-data`. Cada participante ata su cola (`<feature>.account-closures`) con esas claves.
  - Respuestas con el prefijo de Users: `users.owner-data-held` y `users.owner-data-released`, con `closureId` y `participant` en el payload. Los participantes las publican en el exchange de Users, y Users ata solo su propia cola: no nombra exchanges de nadie.
  - Cada feature guarda su copia de estos nombres en su `MessageNames/` (DUNE0030), como hoy `[CÓDIGO docs/conventions.md:129]`.
- **En vocabulario EIP**, es un Scatter-Gather con la lista conocida y reparto por canal compartido (2.1); las respuestas llevan el Correlation Identifier (`closureId`) y el nombre de quien responde.

## 8. Cómo probarlo (Verifica del plan)

- **V1-V7 del paso 26** siguen verdes, con Tasks como participante remoto configurado.
- **Cierre guardado en `HoldingTasks`:** insertar la fila con el texto viejo (y la retención en Tasks, si corresponde), arrancar los hosts nuevos, esperar `Completed`. Afirmar un solo `users.hold-owner-data` por cierre en el outbox y ningún `tasks.hold-owner-tasks` nuevo.
- **Cierre guardado en `ReleasingTasks` con Tasks que ya soltó:** el reenvío tiene que terminar en `Rejected` (prueba la respuesta "liberado" sin retención, sección 4.4).
- **Bindings retirados:** `RetiredBindingsTests` ata los bindings viejos a mano y comprueba que desaparecen `[CÓDIGO backend/Tests/Messaging/RetiredBindingsTests.cs:25-35]`; con la opción (2), la lista sale de la configuración del host.
- **Módulo de prueba:** un participante del bus declarado por configuración en el host de test. El cierre queda en espera hasta que responde; con Auth rechazando, recibe `users.release-owner-data`.
- **Solo Auth y Users:** sin participantes configurados, el cierre pasa directo a `Deciding` y completa.
- **DUNE0030:** si cambia (choque 5), fixture válida y violación deliberada.

## Recomendación para este repo

1. Guardar el conjunto pendiente como `text[]` en `users."AccountClosureSagas"`, copiado al abrir; correlacionar por `closureId` y por el nombre del participante en el payload; dos respuestas a la vez las resuelve `Version`.
2. Participantes del monolito: un puerto en Platform que Users llama en su transacción (hoy, solo el borrado de Projects y de las claves de Platform). Participantes de otro proceso: el bus, declarados en `AccountClosure` de la configuración del monolito.
3. Protocolo genérico de Users: exchange `direct` propio, dos comandos y dos respuestas con el nombre del participante; cada participante ata su cola. Documentar la excepción a la convención de comandos.
4. Retomar con una tarea al arrancar que traduce `HoldingTasks` y `ReleasingTasks` y reenvía el comando genérico; sin handler para las respuestas viejas. Tasks responde "liberado" aunque ya no tenga la retención.
5. Releases: Tasks primero; después el monolito en expand y switch; los valores viejos del enum salen en un contract posterior.
6. La limpieza de bindings sigue en Platform y la lista pasa a `Messaging:RetiredBindings` de cada host; cambiar DUNE0030 con su fixture.
7. No cambiar `UnknownMessageBehavior`: el descarte con log alcanza con el reenvío.

## Qué quedó sin comprobar

- No medí nada: ni la traducción al arrancar, ni el orden de arranque respecto de Wolverine, ni qué pasa con una respuesta vieja que ya estaba en el inbox durable.
- No medí si la purga de proyectos entra en la transacción de Users (choque 6).
- No leí la documentación de MassTransit sobre composite events: su sitio redirige a otro dominio. Usé su código fuente.
- De la página de EIP solo está el resumen público; el texto completo del patrón es del libro.
- No encontré una fuente primaria que llame "estándar" al reenvío de un comando idempotente para retomar (sección 4.1).
