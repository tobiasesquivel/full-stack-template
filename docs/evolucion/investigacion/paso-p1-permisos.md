# Paso P1: Molde y Dune exigen el chequeo de permisos (investigación)

- Fecha: 2026-11-30.
- Estado: **Listo** como investigación. No hay choques entre docs del repo. No pide herramientas nuevas: todo usa Roslyn, `IAuthModule`, `Caller` y la base de tests que el repo ya tiene.
- Alcance: el paso P1 de la prueba del template (hueco 1 de [ronda-1-pedido-1.md](../prueba-template/ronda-1-pedido-1.md), "Permisos declarados y chequeados"). Qué dicen las fuentes primarias sobre (1) dónde se chequea el acceso a un recurso, (2) qué pide OWASP en cada endpoint, (3) 404 contra 403, (4) cómo hacer cumplir un chequeo con un analyzer (un analizador de código que corre al compilar), (5) cómo lo emiten los generadores de código de otros frameworks y (6) cómo probarlo.
- Base: `main` en `098fa20`. .NET 10, ASP.NET Core 10, WolverineFx como mediator (el que despacha un comando a su handler), ErrorOr.
- Método: leí el código del repo en `098fa20` y las fuentes primarias con su link. Ninguna afirmación sale de un blog. No corrí tests ni compilé nada para este informe.

**Cómo leer las marcas:**
- `[CÓDIGO archivo:línea]`: lo leí en el repo, en `098fa20`.
- `[FUENTE]`: lo leí en un documento primario, con su link (documentación oficial, especificación o código fijado a un commit).
- `[INFERENCIA]`: deducción mía. No la medí.

**Aviso de cambios en paralelo.** Mientras escribía, el worktree tenía cambios sin commitear del propio paso: `dune/Dune.Analyzers/OwnedResourceAccessAnalyzer.cs` (nuevo), `DuneCheck.OwnedResourceAccess` y dos exenciones. Los contrasto en la sección 4.4, pero el resto del informe se apoya en `098fa20`.

## Respuesta corta

1. **El lugar es el handler, después de cargar.** Microsoft dice que la autorización por atributo corre antes de cargar el recurso, así que no alcanza para decidir sobre un recurso; el chequeo va donde el código ya tiene el recurso. El repo lo hace así: carga, 404 si falta, `CanAccessAsync`, 403. Es la misma forma que el tutorial oficial de Microsoft (`NotFound()` y después `Forbid()`).
2. **"Dueño o permiso" = varios handlers de un mismo requisito en ASP.NET.** ASP.NET Core lo arma con un handler para el dueño y otro para el rol, con semántica OR. `IAuthModule.CanAccessAsync` hace lo mismo en un solo método. No conviene cambiarlo: el repo ya concentra la decisión en un módulo, que es lo que pide OWASP API5.
3. **OWASP pide el chequeo en cada endpoint que recibe un Id.** API1:2023 nombra literalmente "todo endpoint que recibe el ID de un objeto". La regla "toda slice que carga un `IOwnedResource` llama a `CanAccess`" es esa misma frase, llevada a la compilación.
4. **404 antes que 403 revela que el Id existe.** RFC 9110 permite las dos respuestas; GitHub elige 404 para no confirmar la existencia. El repo ya eligió 403 para un recurso ajeno (`conventions.md:100`). El costo es bajo porque los Ids son `Guid.NewGuid()`, que OWASP recomienda justamente contra adivinar Ids.
5. **Ningún analyzer oficial chequea la autorización de un recurso.** Los de ASP.NET Core solo miran atributos y middleware. Dune tiene que escribir su propia regla. Roslyn da la mecánica (acciones por símbolo con inicio y fin), pero no sigue datos entre métodos sin un framework de flujo de datos aparte: la regla chequea **presencia** del chequeo en el handler, no su orden.
6. **Los generadores maduros chequean por defecto, pero no el dueño.** ABP chequea el permiso de la operación en la clase base del CRUD antes de cargar; el acceso por recurso es aparte y manual. El scaffolder de Microsoft no emite ninguna autorización. Molde emitiendo el chequeo completo va más allá que los dos, y sigue el "deny by default" de OWASP.

## 1. Cómo es hoy en el repo

- **El alta pide el permiso de la feature.** `CreateProject` llama `_auth.HasPermissionAsync(command.CallerId, ProjectsPermissions.Create, ct)` y devuelve `ProjectErrors.Forbidden` antes de tocar la base `[CÓDIGO backend/Features/Projects/CreateProject/CreateProjectCommandHandler.cs:29-30]`. En el proceso de Tasks es `command.Caller.HasPermission(TasksPermissions.Create)` `[CÓDIGO backend/Features/Tasks/CreateTask/CreateTaskCommandHandler.cs:30-31]`.
- **Leer, editar y borrar: cargar, 404, dueño o permiso, 403.**
  - `UpdateProject`: `SingleOrDefaultAsync` por Id, `NotFound` si es `null`, `CanAccessAsync(..., ProjectsPermissions.Update, ...)`, `Forbidden` `[CÓDIGO backend/Features/Projects/UpdateProject/UpdateProjectCommandHandler.cs:29-34]`.
  - `GetProject`: igual, pero carga la proyección `ProjectRow`, que implementa `IOwnedResource` `[CÓDIGO backend/Features/Projects/GetProject/GetProjectQueryHandler.cs:26-31]`, `[CÓDIGO backend/Features/Projects/ProjectRow.cs:5-12]`.
  - Tasks: `GetTask` proyecta a un record privado `OwnedTask : IOwnedResource` y llama `query.Caller.CanAccess(task, TasksPermissions.Read)` `[CÓDIGO backend/Features/Tasks/GetTask/GetTaskQueryHandler.cs:27-32, 44]`. `DeleteTask` usa `TasksPermissions.Delete` `[CÓDIGO backend/Features/Tasks/DeleteTask/DeleteTaskCommandHandler.cs:25-26]`.
- **La decisión vive en un solo lugar por proceso.** `AccessPolicy.CanAccessAsync` devuelve `true` si quien llama es el dueño y, si no, pregunta el permiso `[CÓDIGO backend/Features/Auth/Access/AccessPolicy.cs:37-47]`. `Caller.CanAccess` hace lo mismo en el proceso de Tasks, con los permisos que trajo la sesión `[CÓDIGO backend/Features/Tasks/Access/Caller.cs:9-10]`. El dueño se reconoce por `IOwnedResource.OwnerId` `[CÓDIGO backend/Shared/Domain/IOwnedResource.cs:3-6]`.
- **Qué rol recibe cada permiso.** `TasksPermissions` da `Create` a User, Admin y SuperAdmin, y `Read`, `Update` y `Delete` a Admin y SuperAdmin `[CÓDIGO backend/Features/Tasks/Access/TasksPermissions.cs:12-18]`. Entonces un Admin lee una tarea ajena por el permiso, no por ser dueño.
- **La regla escrita.** "Una operación lee el recurso por Id antes de decidir propietario o permiso. Primero 404, después 403" `[CÓDIGO docs/conventions.md:100]`; lo repite `[CÓDIGO docs/architecture.md:261]`.
- **Molde hoy no chequea nada.** El handler de `comando` devuelve `Result.Success` y el de `query` arma la respuesta con `query.CallerId` `[CÓDIGO tools/Molde/Plantillas/comando/CommandHandler.cs.txt:9-10]`, `[CÓDIGO tools/Molde/Plantillas/query/QueryHandler.cs.txt:9-10]`. La declaración que genera tiene solo `Create` y `Read` `[CÓDIGO tools/Molde/Plantillas/feature/Permissions.cs.txt:7-14]`. Las rutas no admiten parámetros: "el molde genera rutas de segmentos literales ... sin parámetros" `[CÓDIGO tools/Molde/PiezaSlice.cs:25-26]`. Entonces Molde hoy no puede generar una slice "por Id".
- **El grupo de rutas solo pide sesión.** `api.MapGroup("/projects").RequireAuthorization()` `[CÓDIGO backend/Features/Projects/ProjectsFeature.cs:42]`. Eso frena al anónimo (401), pero no decide sobre ningún proyecto.
- **El handler no ve HTTP.** En Tasks el endpoint arma `Caller(Id, Permissions)` y lo pone en el comando, porque "el handler corre en un scope propio" `[CÓDIGO docs/architecture.md:158]`.

## 2. Dónde va el chequeo: autorización por recurso en ASP.NET Core

- **Por qué el atributo no alcanza.** "Attribute evaluation occurs before data binding and before execution of any method that loads a resource." Y: "Declarative authorization with an `[Authorize]` attribute doesn't suffice for resource-based authorization" ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/resourcebased?view=aspnetcore-10.0)). La alternativa oficial es imperativa: llamar `IAuthorizationService.AuthorizeAsync(user, resource, requirement)` donde el código ya cargó el recurso ([misma fuente](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/resourcebased?view=aspnetcore-10.0), sección "Use imperative authorization").
- **El orden oficial es 404 y después 403.** El tutorial de datos protegidos, en `EditModel`: `if (contact == null) return NotFound();` y después `if (!isAuthorized.Succeeded) return Forbid();`. Lo justifica así: "Checks must be performed after the app has access to the resource" ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/secure-data?view=aspnetcore-10.0), sección "Update the EditModel"). El alta (`CreateModel`) llama `Forbid()` sin cargar nada, porque todavía no hay recurso ([misma fuente](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/secure-data?view=aspnetcore-10.0)).
- **"Dueño o rol" en ASP.NET.** El tutorial registra tres handlers para el mismo requisito: `ContactIsOwnerAuthorizationHandler` "calls the `context.Succeed` method if the current authenticated user is the contact owner", y otros dos para los roles de gerente y administrador ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/secure-data?view=aspnetcore-10.0), sección "Create owner, manager, and administrator authorization handlers"). La semántica OR la fija la página de políticas: "In cases where you want evaluation to be on an **OR** basis, implement multiple handlers for a single requirement" ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/policies?view=aspnetcore-10.0), sección "Why would I want multiple handlers for a requirement?").
- **Un handler por operación.** `OperationAuthorizationRequirement` "enables you to write a single handler instead of an individual class for each operation type" ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/resourcebased?view=aspnetcore-10.0), sección "Operational requirements"). En el repo, la operación es el string del permiso (`ProjectsPermissions.Update`): cumple el mismo papel `[INFERENCIA]`.

**Comparación con `IAuthModule.CanAccessAsync`.**

| | ASP.NET Core (`IAuthorizationService`) | Repo (`IAuthModule.CanAccessAsync`, `Caller.CanAccess`) |
|---|---|---|
| Dónde se llama | Donde ya está el recurso (página, controlador) | En el handler, después de cargar `[CÓDIGO UpdateProjectCommandHandler.cs:29-33]` |
| Quién llama | `ClaimsPrincipal` del request | `callerId` (string) o `Caller` dentro del comando `[CÓDIGO docs/architecture.md:158]` |
| Dueño o permiso | Varios handlers del mismo requisito, OR | Un método: dueño primero, después permiso `[CÓDIGO AccessPolicy.cs:43-46]` |
| Resultado | `AuthorizationResult.Succeeded` | `bool` |
| 404 antes que 403 | Sí, en el tutorial | Sí, por convención `[CÓDIGO docs/conventions.md:100]` |

- **Por qué no conviene pasarse a `IAuthorizationService`.** El handler de Wolverine corre en su propio scope y no recibe el `ClaimsPrincipal` `[CÓDIGO docs/architecture.md:158]`. Habría que meter el principal en cada comando, y cada feature registraría sus handlers de autorización en el contenedor. `IAuthModule` ya es la puerta única de Auth para el monolito y `Caller` la de Tasks `[INFERENCIA]`. Funcionalmente son equivalentes: los dos son "cargar, después decidir con el recurso en la mano".
- **Handler y no endpoint.** El endpoint solo tiene el Id de la ruta; la política del grupo (`RequireAuthorization`) corre antes de cargar, igual que el atributo `[INFERENCIA, por la cita de Microsoft]`. ASVS 5.0 pide además que la autorización viva en una capa de servicio confiable: 8.3.1 "Verify that the application enforces authorization rules at a trusted service layer..." ([FUENTE](https://github.com/OWASP/ASVS/blob/master/5.0/en/0x17-V8-Authorization.md)). El handler es esa capa en el repo.

## 3. Qué pide OWASP en cada endpoint

### 3.1 API1:2023, autorización a nivel de objeto (BOLA)

- **A quién aplica.** "Every API endpoint that receives an ID of an object, and performs any action on the object" debe chequear que quien llama puede hacer esa acción sobre ese objeto ([FUENTE](https://owasp.org/API-Security/editions/2023/en/0xa1-broken-object-level-authorization/), sección "Is the API Vulnerable?").
- **Comparar Ids no alcanza.** Comparar el Id del usuario de la sesión con el Id del parámetro "isn't a sufficient solution to solve Broken Object Level Authorization (BOLA)" ([misma fuente](https://owasp.org/API-Security/editions/2023/en/0xa1-broken-object-level-authorization/)). El chequeo tiene que mirar el dueño **del registro cargado**, que es lo que hace `CanAccessAsync` con `resource.OwnerId` `[CÓDIGO AccessPolicy.cs:43]`.
- **Cómo prevenir** ([misma fuente](https://owasp.org/API-Security/editions/2023/en/0xa1-broken-object-level-authorization/), "How To Prevent"):
  1. "Implement a proper authorization mechanism that relies on the user policies and hierarchy." En el repo: dueño o permiso por rol.
  2. Usar ese mecanismo "to check if the logged-in user has access to perform the requested action on the record" en cada función que usa un Id del cliente. En el repo: `CanAccess` en cada handler que carga por Id.
  3. "Prefer the use of random and unpredictable values as GUIDs for records' IDs." En el repo: `Id = Guid.NewGuid()` `[CÓDIGO backend/Features/Projects/Domain/Project.cs:30]`, `[CÓDIGO backend/Features/Tasks/Domain/TaskItem.cs:31]`, y el molde de entidad hace lo mismo `[CÓDIGO tools/Molde/Plantillas/feature/Entidad.cs.txt:17]`.
  4. "Write tests to evaluate the vulnerability of the authorization mechanism. Do not deploy changes that make the tests fail." Ver sección 6.
- **La regla de P1 coincide.** "Toda slice que carga un `IOwnedResource` llama a `CanAccess`" es el punto 2, aplicado a todo el código del repo en vez de a cada revisión manual `[INFERENCIA]`.

### 3.2 API5:2023, autorización a nivel de función (BFLA)

- **El riesgo.** El atacante manda "legitimate API calls to an API endpoint that they should not have access to" ([FUENTE](https://owasp.org/API-Security/editions/2023/en/0xa5-broken-function-level-authorization/)). En el repo: un usuario sin `Projects.Create` que crea un proyecto.
- **Cómo prevenir** ([misma fuente](https://owasp.org/API-Security/editions/2023/en/0xa5-broken-function-level-authorization/), "How To Prevent"):
  - "Your application should have a consistent and easy-to-analyze authorization module". En el repo: `IAuthModule` y `Caller`.
  - "The enforcement mechanism(s) should deny all access by default, requiring explicit grants to specific roles". En el repo: un permiso sin `PermissionGrant` no lo tiene nadie `[CÓDIGO TasksPermissions.cs:12-18]`. Lo que falta es que el **chequeo** también sea por defecto: hoy una slice nueva de Molde no pide nada (sección 1).
- **El alta es función, no objeto.** No hay objeto que cargar, así que el chequeo es el permiso de la operación (`HasPermission(<F>Permissions.Create)`). Es la segunda mitad de la regla de P1 `[INFERENCIA]`.

### 3.3 Cheat sheet de autorización y ASVS

- **Negar por defecto.** "For security purposes an application should be configured to deny access by default" ([FUENTE](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html), sección "Deny by Default").
- **En cada request, no en la mayoría.** "Validating permissions correctly on just the majority of requests is insufficient" ([misma fuente](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html), sección "Validate the Permissions on Every Request"). Es el argumento para que la falta del chequeo rompa el build y no dependa de acordarse `[INFERENCIA]`.
- **Ids adivinables.** "Perform access control checks on every request for the specific object or functionality being accessed" ([misma fuente](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html), sección "Ensure Lookup IDs are Not Accessible Even When Guessed or Cannot Be Tampered With").
- **ASVS 5.0** separa los dos niveles con requisitos propios: 8.2.1 "function-level access is restricted to consumers with explicit permissions" y 8.2.2 "data-specific access is restricted to consumers with explicit permissions ... to mitigate insecure direct object reference (IDOR) and broken object level authorization (BOLA)" ([FUENTE](https://github.com/OWASP/ASVS/blob/master/5.0/en/0x17-V8-Authorization.md)). Son exactamente las dos mitades de la regla de P1: `HasPermission` en el alta (8.2.1) y `CanAccess` al cargar (8.2.2).

## 4. 404 contra 403 cuando el recurso es de otro

- **RFC 9110 permite las dos.** En 403: "An origin server that wishes to "hide" the current existence of a forbidden target resource MAY instead respond with a status code of 404 (Not Found)" ([FUENTE](https://www.rfc-editor.org/rfc/rfc9110.html#name-403-forbidden)). En 404: "A 404 status code does not indicate whether this lack of representation is temporary or permanent" ([FUENTE](https://www.rfc-editor.org/rfc/rfc9110.html#name-404-not-found)). Entonces 403 no es incorrecto; 404 es la opción para esconder.
- **Qué hace la industria.** GitHub "uses a `404 Not Found` response instead of a `403 Forbidden` response to avoid confirming the existence" de un recurso privado ([FUENTE](https://docs.github.com/en/rest/using-the-rest-api/troubleshooting-the-rest-api), sección "404 Not Found for an existing resource"). Microsoft, en su tutorial, responde 403 (`Forbid()`) a un contacto ajeno ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/secure-data?view=aspnetcore-10.0)).
- **OWASP no fija la respuesta.** El cheat sheet no compara 403 y 404; solo pide salir de forma segura ("oftentimes a simple message or HTTP status code is all that is required") y no exponer detalles internos en el error ([FUENTE](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html), sección "Exit Safely when Authorization Checks Fail").
- **El repo.** Responde 404 si no existe y 403 si existe y es de otro `[CÓDIGO docs/conventions.md:100]`, y un test lo fija (`Project.Forbidden` para Bob) `[CÓDIGO backend/Features/Projects/GetProject/GetProjectTests.cs:122-135]`. La ruta interna `FindAssignableProject` hace lo contrario: 404 si el proyecto es de otro dueño `[CÓDIGO backend/Features/Projects/FindAssignableProject/FindAssignableProjectQueryHandler.cs:20-22]`, `[CÓDIGO docs/architecture.md:83]`.
- **El intercambio (ya decidido, solo lo registro).**
  - Gana con 403: el cliente distingue "no existe" de "no podés", y el Admin que pierde el rol ve por qué falla. Los tests y los logs dicen la verdad.
  - Pierde con 403: un usuario puede confirmar que un Id existe. Para eso tiene que tener el Id. Con `Guid.NewGuid()` (122 bits aleatorios) adivinar uno no es práctico `[INFERENCIA]`; el riesgo queda en Ids filtrados (logs, URLs compartidas), donde 403 confirma la existencia pero no muestra datos.
  - Si un proyecto creado desde el template tiene recursos cuya **existencia** es sensible, el cambio es local: devolver `NotFound` en lugar de `Forbidden` en ese handler, como hace `FindAssignableProject`. La regla de Dune de P1 no depende de cuál error devuelva, solo de que el chequeo exista `[INFERENCIA]`.

## 5. Hacer cumplir el chequeo con análisis estático

### 5.1 Qué hay oficial

- **Los analyzers de ASP.NET Core no miran recursos.** Los que tocan autorización son ASP0001 ("Authorization middleware is incorrectly configured"), ASP0025 (usar `AddAuthorizationBuilder`) y ASP0026 ("`[Authorize]` is overridden by `[AllowAnonymous]` from "farther away"") ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/diagnostics/code-analysis?view=aspnetcore-10.0)). ASP0026 avisa que "might unintentionally expose endpoints that were meant to require authentication", con severidad Information ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/diagnostics/asp0026?view=aspnetcore-10.0)). Ninguno chequea dueño ni permiso de un recurso cargado. Dune tiene que escribir la regla.

### 5.2 La mecánica de Roslyn

- **Acciones por símbolo con inicio y fin.** `RegisterSymbolStartAction` se ejecuta "at start of semantic analysis of an ISymbol and its members" ([FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostics.analysiscontext.registersymbolstartaction?view=roslyn-dotnet)). Dentro, se registran acciones por operación y una acción de fin, que corre "after all other applicable actions of an analyzer have been invoked" ([FUENTE](https://github.com/dotnet/roslyn/blob/main/docs/analyzers/Analyzer%20Actions%20Semantics.md), sección "Ordering of actions"). Esa es la forma para "juntar las cargas y los chequeos del handler y reportar al final".
- **Por método.** `RegisterOperationBlockStartAction` corre "at the start of semantic analysis of a method body" y "can register other actions and/or collect state information ... but cannot itself report any Diagnostics" ([FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostics.analysiscontext.registeroperationblockstartaction?view=roslyn-dotnet)). El fin del bloque corre "after invoking any operation node actions" ([FUENTE](https://github.com/dotnet/roslyn/blob/main/docs/analyzers/Analyzer%20Actions%20Semantics.md)).
- **El repo ya usa operaciones.** `IdempotentPostAnalyzer` registra `OperationKind.Invocation` y sube por la cadena de llamadas `[CÓDIGO dune/Dune.Analyzers/IdempotentPostAnalyzer.cs:22, 53-83]`. `FeaturePermissionsAnalyzer` busca el tipo `IFeaturePermissions` por nombre de metadatos al iniciar la compilación `[CÓDIGO dune/Dune.Analyzers/FeaturePermissionsAnalyzer.cs:28-42]`. Las exenciones se leen con `DuneExemptions.Exempts(tipo, check)`, que exige un motivo no vacío y el atributo en el archivo del tipo `[CÓDIGO dune/Dune.Analyzers/DuneExemptions.cs:18-24]`.

### 5.3 Límites conocidos

- **Flujo de datos entre métodos.** Los analyzers de calidad de .NET que siguen datos lo hacen con opciones propias: `interprocedural_analysis_kind` (`None`, `NonContextSensitive`, `ContextSensitive`) y `max_interprocedural_method_call_chain`, con valor por defecto 3 ([FUENTE](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/code-quality-rule-options), sección "Dataflow analysis options"). Solo algunas reglas los usan (CA1062, CA2000, CA2100 y otras de esa página). Un analyzer común como los de Dune no sigue un valor a otro método `[INFERENCIA]`.
- **El orden requiere un grafo de control.** Roslyn tiene `ControlFlowGraph.Create`, que arma "a set of BasicBlocks, with an entry block, zero or more intermediate basic blocks and an exit block" para un cuerpo de método ([FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.flowanalysis.controlflowgraph?view=roslyn-dotnet)). Con él se podría exigir que el chequeo esté en todo camino entre la carga y el uso. Es mucho más código y más casos raros `[INFERENCIA]`.
- **Qué no ve un chequeo de presencia** `[INFERENCIA]`:
  - Un `CanAccess` que está pero se ignora (`_ = await CanAccessAsync(...)`), o que va después de devolver el dato.
  - Un `CanAccess` sobre otro recurso, o con un permiso que no corresponde a la operación (`Read` en un `Update`).
  - Un chequeo escondido en un método auxiliar de otra clase.
  Esos casos los cubren los tests por slice (sección 6) y la revisión. La regla convierte "olvidarse del chequeo", que es el hueco que encontró la ronda 1, en un error de compilación.

### 5.4 Contraste con el borrador del paso (cambios sin commitear)

- `OwnedResourceAccessAnalyzer` usa `RegisterSymbolStartAction` sobre el handler, junta invocaciones con `RegisterOperationAction` y reporta en `RegisterSymbolEndAction`: la forma de la sección 5.2.
- Reconoce como carga un materializador (por ejemplo `SingleOrDefaultAsync`) cuyo tipo implementa `IOwnedResource`, y como alta `Add`/`AddAsync`/`AddRange`/`AddRangeAsync` de un `IOwnedResource`. Eso cubre las proyecciones `ProjectRow` y `OwnedTask` (sección 1), que no son la entidad.
- Exige que el permiso del alta sea de la propia feature (`AsksOwnPermission`), lo que evita pasar `OtraFeaturePermissions.Create`.
- Las dos exenciones del borrador tienen motivo verificable: `FindAssignableProject` no tiene usuario que llama (ruta interna) y `UpdateProfile` busca por el `AuthId` de quien llama. Coinciden con la regla 9 y la forma de `[DuneExemption]` del repo.

## 6. Generadores de código: qué emiten los frameworks maduros

- **ABP, CRUD por defecto.** La clase base chequea el permiso de la operación **antes** de cargar: `GetAsync` llama `await CheckGetPolicyAsync();` y recién después `GetEntityByIdAsync(id)` ([FUENTE](https://github.com/abpframework/abp/blob/3ae401575fb706f9fb703f0b20b4203f78dd38cf/framework/src/Volo.Abp.Ddd.Application/Volo/Abp/Application/Services/AbstractKeyReadOnlyAppService.cs#L68-L85)); `CreateAsync`, `UpdateAsync` y `DeleteAsync` hacen lo mismo con su política ([FUENTE](https://github.com/abpframework/abp/blob/3ae401575fb706f9fb703f0b20b4203f78dd38cf/framework/src/Volo.Abp.Ddd.Application/Volo/Abp/Application/Services/AbstractKeyCrudAppService.cs#L84-L130)). El tutorial oficial asigna las políticas en el constructor: `CreatePolicyName = BookStorePermissions.Books.Create;` ([FUENTE](https://abp.io/docs/latest/tutorials/book-store/part-05)).
- **ABP deja pasar si falta la política.** `CheckPolicyAsync` hace `if (string.IsNullOrEmpty(policyName)) return;` antes de `AuthorizationService.CheckAsync` ([FUENTE](https://github.com/abpframework/abp/blob/3ae401575fb706f9fb703f0b20b4203f78dd38cf/framework/src/Volo.Abp.Ddd.Application/Volo/Abp/Application/Services/ApplicationService.cs#L107-L115)). Un servicio sin política asignada queda abierto. Es lo contrario de "deny by default" (sección 3.3), y es justo el hueco que P1 cierra con Dune `[INFERENCIA]`.
- **ABP, por recurso, es manual.** El ejemplo carga y después pregunta: `var book = await _bookRepository.GetAsync(id);` y `AuthorizationService.IsGrantedAsync(book, BookStorePermissions.Books.Resources.View)` ([FUENTE](https://abp.io/docs/latest/framework/fundamentals/authorization/resource-based-authorization)). Mismo orden que el repo.
- **ABP Suite genera permisos.** Un caso de soporte muestra que Suite tiene un paso "generate permission code" que escribe en `<YourProjectName>Permission.cs` de `Application.Contracts\Permissions` y falla si no lo encuentra ([FUENTE](https://abp.io/support/questions/7245)). Es una fuente de soporte del fabricante, no la documentación; la página de Suite sobre CRUD no habla de permisos ([FUENTE](https://abp.io/docs/latest/suite/generating-crud-page)).
- **Microsoft no emite autorización.** La página de `dotnet aspnet-codegenerator` no menciona `[Authorize]` ni chequeos de recurso en lo generado ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/tools/dotnet-aspnet-codegenerator?view=aspnetcore-10.0)). El tutorial de datos protegidos parte de páginas generadas ("The app was created by scaffolding the following `Contact` model") y agrega el chequeo a mano en cada una ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/security/authorization/secure-data?view=aspnetcore-10.0)).
- **Qué enseña para Molde.** La industria emite por defecto el chequeo de **función** (ABP); el de **objeto** queda a mano en todos los casos que leí. Molde emitiendo los dos, y Dune exigiéndolos, es más estricto que ABP. Lo justifica que el template es el estándar de todo proyecto (`AGENTS.md`, "Para qué existe") y que los dos agentes de la ronda 1 no escribieron ninguno de los dos chequeos `[CÓDIGO docs/evolucion/prueba-template/ronda-1-pedido-1.md:53]`.

## 7. Cómo probarlo

- **OWASP pide tests de autorización.** "Write tests to evaluate the vulnerability of the authorization mechanism" ([FUENTE](https://owasp.org/API-Security/editions/2023/en/0xa1-broken-object-level-authorization/)); el cheat sheet pide tests unitarios y de integración para la lógica de autorización ([FUENTE](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html), sección "Create Unit and Integration Test Cases for Authorization Logic").
- **Microsoft, con `WebApplicationFactory`.** La guía de integración reemplaza la autenticación con un `TestAuthHandler` registrado en `ConfigureTestServices` dentro de `WithWebHostBuilder`, y verifica el status (`Assert.Equal(HttpStatusCode.OK, response.StatusCode)`) ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests?view=aspnetcore-10.0#mock-authentication)). La página no muestra un test de 403.
- **El repo ya tiene algo mejor que el mock.** Usa sesiones reales con `TestSession` y cambia el rol con `SetRoleAsync` `[CÓDIGO backend/Tests/Support/Clients/TestAccounts.cs:98-101]`. El test de referencia `ForeignProject_IsForbidden_Then_AdminReadsAndUpdatesIt`: Alice crea, Bob recibe 403 `Project.Forbidden` en `GET` y `PUT`, Bob pasa a Admin y recibe 200 en los dos `[CÓDIGO backend/Features/Projects/GetProject/GetProjectTests.cs:122-148]`. Tasks tiene los mismos (`DeleteTaskTests.cs:40`, `GetTaskTests.cs:106`) y tests de handler con un `Caller` armado a mano (`CreateTaskCommandHandlerTests.cs:39`).
- **Qué debería generar Molde** `[INFERENCIA de diseño]`:
  - Alta: 201 o 204 para un usuario con el rol que recibe `Create`; 403 para una cuenta sin ese permiso (quitándole el rol `User` con `SetRoleAsync(..., member: false)`); 401 sin sesión (ya existe en la plantilla `[CÓDIGO tools/Molde/Plantillas/comando/Tests.cs.txt:30-40]`).
  - Slice por Id: 404 con un Id que no existe; 403 para otro usuario; 200 para el dueño; 200 para un Admin (si el permiso de esa operación va a Admin en la declaración generada).
- **Dune, regla 4 de `AGENTS.md`.** Una fixture válida (un handler con carga, 404 y `CanAccess`; un alta con `HasPermission` de su feature) y violaciones deliberadas: carga sin `CanAccess`, alta sin `HasPermission`, alta con el permiso de otra feature, y una exención sin motivo que no exime.

## Conclusión: forma recomendada para este repo

**Molde** `[INFERENCIA de diseño, sobre las fuentes de arriba]`:
1. **Tres formas de slice, no dos.** Hoy `comando` y `query` no saben si la slice carga una entidad (sección 1). Hace falta una marca, por ejemplo una opción para "alta" y otra para "por Id", o derivarlo del nombre (`Create*`, `Get*`, `Update*`, `Delete*`). Lo explícito (una opción) es más fácil de leer y de probar que adivinar por el nombre.
2. **Alta:** el handler empieza con `if (!await _auth.HasPermissionAsync(command.CallerId, <F>Permissions.Create, ct)) return <F>Errors.Forbidden;`, como `CreateProject:29-30`. Es el chequeo de función (API5, ASVS 8.2.1).
3. **Por Id:** ruta con `{id:guid}` (hoy `PiezaSlice` no admite parámetros: hay que abrir ese caso), carga por Id, `NotFound` si es `null`, `CanAccessAsync(callerId, recurso, <F>Permissions.<Operación>, ct)` y `Forbidden`, como `UpdateProject:29-34`. Una query carga su proyección que implementa `IOwnedResource`, como `ProjectRow`. Es el chequeo de objeto (API1, ASVS 8.2.2).
4. **La declaración sigue a la referencia.** `Permissions.cs.txt` suma `Update` y `Delete` con los grants de `TasksPermissions` (Create a User, Admin y SuperAdmin; el resto a Admin y SuperAdmin), como resolvió el orquestador en la ronda 1 `[CÓDIGO ronda-1-pedido-1.md:55, 80]`.
5. **Tests generados** con los casos de la sección 7, sobre `TestSession` y `SetRoleAsync`.
6. **Proceso propio.** Si la feature corre fuera del monolito, el mismo molde cambia `IAuthModule` por `Caller` (`HasPermission`, `CanAccess`), como Tasks. Si Molde hoy no genera slices para un proceso propio, alcanza con que el doc lo diga.

**Regla de Dune:**
1. **Alcance:** handlers de slice (el tipo `Handler` anidado en `<Slice>Command` o `<Slice>Query`), fuera de `backend/Tests/`. Los consumidores del bus quedan fuera: no tienen usuario que llama.
2. **Carga:** si el handler materializa un valor cuyo tipo implementa `IOwnedResource` (entidad o proyección), tiene que haber una llamada a `CanAccess`/`CanAccessAsync` en el mismo tipo.
3. **Alta:** si el handler agrega un `IOwnedResource` a un `DbSet`, tiene que haber `HasPermission`/`HasPermissionAsync` con una constante de `Features/<F>/Access/<F>Permissions` de **su** feature.
4. **Mecánica:** `RegisterSymbolStartAction` por handler, `RegisterOperationAction` para invocaciones y `RegisterSymbolEndAction` para reportar (sección 5.2). Chequeo de presencia, sin flujo de datos ni orden; el mensaje de error trae el código a copiar.
5. **Exenciones** con `[DuneExemption(DuneCheck.OwnedResourceAccess, "<motivo>")]` en el endpoint de la slice, solo con un motivo comprobable (ruta interna sin usuario, recurso buscado por el Id de quien llama). Es la forma que ya usan `IdempotentPost` y `ReadSliceLoadsEntity`.
6. **Lo que no cubre** (sección 5.3) va escrito en el doc de la regla y lo cubren los tests por slice.

**Docs que viajan:** `conventions.md` (la regla "primero 404, después 403" ya está; sumar "el alta pide `<F>Permissions.Create`" y el nombre de la regla nueva) y la skill `agregar-feature` (qué opción de Molde usar para un alta y para una slice por Id). El intercambio de 403 contra 404 de la sección 4 va en `docs/decisions.tsv` como registro, sin cambiar la decisión.

## Qué quedó sin comprobar

- No compilé ni corrí el borrador `OwnedResourceAccessAnalyzer` ni ningún test. La sección 5.4 sale de leer el archivo, no de ejecutarlo.
- No medí cuántos handlers del repo dispara la regla sin exención; solo vi las dos exenciones del borrador.
- La página de pruebas de integración de Microsoft la leí hasta la sección "Mock authentication"; el resto no.
- La página de datos protegidos de Microsoft la leí textual solo en su primera parte; el código de los handlers de gerente y administrador sale de un resumen, no de una cita.
- Que ABP Suite escribe el archivo de permisos sale de un caso de soporte (2024, ABP 7.1.1), no de la documentación; no vi el código de Suite, que no es abierto.
- La afirmación de que adivinar un `Guid.NewGuid()` no es práctico es una deducción sobre 122 bits aleatorios; no la medí.
- No revisé si los analyzers de `Microsoft.CodeAnalysis.NetAnalyzers` exponen su framework de flujo de datos para analyzers de terceros.
