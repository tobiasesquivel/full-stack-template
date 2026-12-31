# Patrón → caso real

Cada patrón tiene un caso que funciona en este proyecto. Abrí el caso y copiá su forma; el registro de cada pieza está en el `<Feature>Feature.cs` de su feature.

| Patrón | Caso real | Qué copiar |
|---|---|---|
| Comando | `backend/Features/Users/UpdateProfile/` | Request, comando, validador, handler anidado, endpoint y test. |
| Query | `backend/Features/Users/GetUser/` | Lectura sin rastreo y respuesta propia. |
| Evento de dominio | `backend/Features/Users/Domain/Events/UserDeleted.cs` | El hecho en pasado; lo guarda el outbox de `UsersFeature.cs` con el nombre de `backend/Features/Users/MessageNames/UserEvents.cs`. |
| Publicar un evento de integración | `backend/Features/Users/PublishUserEvents/` | El evento de integración, con los campos que viajan. |
| Contract | `backend/Features/Auth/Contracts/AccountDeletedInfo.cs` | El `Info` que publica Auth y recibe Users. |
| Consumidor | `backend/Features/Auth/DecideAccountClosure/` | Un consumidor con inbox, registrado con `AddIntegrationEventHandler` en `AuthFeature.cs`. |
| Saga | `backend/Features/Users/OrchestrateAccountClosure/AccountClosureSaga.cs` | Estado guardado, respuestas viejas ignoradas y compensación. |
| Plazo durable | `backend/Features/Users/ScheduleAccountClosure/AccountClosureGracePeriod.cs` | Recordatorios y vencimiento que sobreviven a un reinicio. |
| Permisos | `backend/Features/Users/Access/UsersPermissions.cs` | La declaración de permisos y roles de la feature. |
| Dueño o permiso al cargar por Id | `backend/Features/Users/DeleteUser/DeleteUserCommandHandler.cs` | 404 si no existe y después `IAuthModule.CanAccessAsync` con un permiso de la feature; 403 si no pasa. `query --por-id` y `comando --por-id` generan la misma forma. |
| Permiso en el alta | `comando <Slice> --feature <Feature> --alta` de tools/Molde | `IAuthModule.HasPermissionAsync` con `<Feature>Permissions.Create` antes de crear. Ninguna feature que viaja da de alta un recurso con dueño desde una slice, así que el caso es lo que genera el molde. |
| Concurrencia optimista en una edición | `comando <Slice> --feature <Feature> --edicion` de tools/Molde | La versión del dominio (`Version` en 1 al crear, `Touch` la sube, `IsConcurrencyToken()`), 409 con una versión vieja y `DbUpdateConcurrencyException` traducida a 409. Ninguna feature que viaja edita un recurso con dueño con versión, así que el caso es lo que genera el molde. |
| Listado por keyset | `List<Feature>` de `feature <Feature> --con-dueño`, o `query <Slice> --feature <Feature> --listado` de tools/Molde | Las entidades de quien llama, de la más nueva a la más vieja, con `cursor` y `pageSize`, `Take(pageSize + 1)` y la respuesta `{ items, nextCursor }`, proyectadas sin rastrear. Ninguna feature que viaja lista entidades con dueño, así que el caso es lo que genera el molde. |
| Ruta interna | `backend/Features/Auth/CheckSession/` | Una slice bajo `/internal/v1/` para otro proceso. |
| Participante del cierre | `backend/Infrastructure/Persistence/Ownership/IAccountClosureParticipant.cs` | `feature --con-dueño` genera el participante; lo llama `backend/Features/Users/CompleteAccountClosure/CompleteAccountClosure.cs`. |

## Solo en el template

Estos patrones no viajaron al proyecto. Los links apuntan al commit del template desde el que se creó (`origen` de `fst.json`). Los de otro proceso apuntan a un commit anterior: el último en el que Tasks corría en su propio proceso.

| Patrón | Caso en el template |
|---|---|
| Entidad con reglas y un índice único | [Projects/Domain/Project.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Projects/Domain/Project.cs) (las reglas) y [ProjectConfiguration.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Projects/Persistence/ProjectConfiguration.cs) (el índice único) |
| Participante del cierre | [Projects/DeleteOwnedProjects](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Projects/DeleteOwnedProjects) y [Tasks/DeleteOwnedTasks](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Tasks/DeleteOwnedTasks) |
| Participante del cierre en otro proceso | [Tasks/HoldOwnerTasks](https://github.com/tobiasesquivel/full-stack-template/tree/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Tasks/HoldOwnerTasks) y [Tasks/DeleteOwnedTasks](https://github.com/tobiasesquivel/full-stack-template/tree/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Tasks/DeleteOwnedTasks) |
| Mostrar datos de otra feature del mismo proceso, en lote por página | [Projects/ProjectResponses.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Projects/ProjectResponses.cs) (el nombre del dueño, con [`IUsersModule.FindDisplayNamesAsync`](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Users/Contracts/IUsersModule.cs), que en el proyecto no existe: lo agrega quien lo necesita) |
| Decidir con un dato de otra feature del mismo proceso, con candado | [Projects/ProjectsModule.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Projects/ProjectsModule.cs) (el método que lee con `FOR SHARE`), llamado en [Tasks/CreateTask](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Tasks/CreateTask); la carrera se prueba en [ProjectsModuleTests.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Projects/ProjectsModuleTests.cs) |
| Decidir con un dato de otro proceso | [Tasks/ProjectsClient.cs](https://github.com/tobiasesquivel/full-stack-template/blob/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Tasks/ProjectsClient.cs), que llama a [Projects/FindAssignableProject](https://github.com/tobiasesquivel/full-stack-template/tree/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Projects/FindAssignableProject) |
| Proyección de eventos de otra feature | [Projects/TaskCountersProjection.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Projects/TaskCountersProjection.cs), con [ApplyTaskEvent](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Projects/ApplyTaskEvent) y [RebuildTaskCounters](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Projects/RebuildTaskCounters) |
| Dueño o permiso en otro proceso | [Tasks/Access/Caller.cs](https://github.com/tobiasesquivel/full-stack-template/blob/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Tasks/Access/Caller.cs), usado en [Tasks/CreateTask](https://github.com/tobiasesquivel/full-stack-template/tree/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Tasks/CreateTask) y [Tasks/UpdateTask](https://github.com/tobiasesquivel/full-stack-template/tree/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Tasks/UpdateTask) |
| Cliente HTTP de otro proceso | [Tasks/Access/AuthSessionClient.cs](https://github.com/tobiasesquivel/full-stack-template/blob/30e76399d7a2b91517e12ec85019371414208f70/backend/Features/Tasks/Access/AuthSessionClient.cs) |
| Proceso propio | [backend/Hosts/Tasks](https://github.com/tobiasesquivel/full-stack-template/tree/30e76399d7a2b91517e12ec85019371414208f70/backend/Hosts/Tasks); el procedimiento está en [extraer-servicio.md](extraer-servicio.md) |
