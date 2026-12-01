# Arquitectura de TemplateApp

La arquitectura es un monolito modular: un proceso de negocio con módulos que ocultan su implementación.
Cada feature (módulo funcional) contiene vertical slices (casos de uso completos) y funciona como módulo profundo.
La decisión está en [ADR-0004](adr/0004-vertical-slices-deep-modules.md). Las reglas de código están en [conventions.md](conventions.md).

## Forma del backend

El backend (servidor de la aplicación) usa ASP.NET Core 10 y el namespace (espacio de nombres) raíz `TemplateApp`.
El host (proyecto que arranca el proceso) es `backend/Hosts/Monolith/TemplateApp.csproj`.
Compila el código de producción de todo `backend/Features/`: Auth, Users y Health.
La biblioteca `backend/Platform/TemplateApp.Platform.csproj` compila `backend/Infrastructure/` y `backend/Shared/`.
El gateway (puerta de entrada) es un proceso YARP separado que recibe toda llamada pública a la API (interfaz HTTP).

```text
backend/
├── Platform/                  TemplateApp.Platform.csproj
├── Hosts/
│   └── Monolith/              TemplateApp.csproj y Program.cs
├── Infrastructure/            mecanismos técnicos, sin nombres de features
├── Shared/                    núcleo mínimo, sin nombres de features
└── Features/
    ├── Auth/
    ├── Health/
    └── Users/
        ├── UsersFeature.cs    registro de servicios y rutas
        ├── UsersModule.cs     implementación de la puerta del módulo
        ├── Contracts/         interfaz pública y sus datos
        ├── Domain/            modelos y reglas del dominio
        ├── Persistence/       contexto, configuración y migraciones
        ├── Access/            permisos y acceso al cierre
        ├── MessageNames/      nombres estables de mensajes
        ├── Telemetry/         métricas y trazas
        ├── UpdateProfile/
        │   ├── UpdateProfileRequest.cs
        │   ├── UpdateProfileCommand.cs
        │   ├── UpdateProfileCommandValidator.cs
        │   ├── UpdateProfileCommandHandler.cs
        │   ├── UpdateProfileEndpoint.cs
        │   └── UpdateProfileTests.cs
        └── GetUser/
            ├── GetUserQuery.cs
            ├── GetUserQueryHandler.cs
            ├── GetUserEndpoint.cs
            └── GetUserTests.cs
```

- Una feature expone sus contratos y sus rutas HTTP. Solo los contratos son `public`; el resto es `internal` (DUNE0020).
- Auth y Users comparten ensamblado. DUNE0004 impide que una use el interior de la otra, aunque C# permita acceder a tipos internos.
- Una slice tiene su carpeta, su operación y sus pruebas. El endpoint (adaptador HTTP) traduce la petición y despacha la operación.
- Las carpetas técnicas permitidas son las seis que muestra Users. La raíz conserva las piezas compartidas que no encajan en ellas.
- La raíz de una feature no es una slice. No contiene endpoints ni mapea rutas (DUNE0011).
- Domain no depende de EF Core (acceso a datos), ASP.NET Core ni infraestructura.
- Infrastructure reúne mecanismos HTTP, persistencia, mensajería, autorización y composición del host. Shared contiene tipos generales como `ApiResults`.

`Program.cs` no enumera features. El host descubre las implementaciones de `IFeature` que compiló, ordena sus nombres y registra servicios y rutas.
El archivo de proyecto decide qué features compila. [ADR-0006](adr/0006-hosts-descubren-features.md) define ese descubrimiento.
Dentro de Infrastructure, cada mecanismo tiene su carpeta. El namespace sigue la carpeta (DUNE0005).

Las slices separan escritura y lectura mediante CQRS (comandos para cambiar estado y consultas para leerlo), con la misma base.
`UpdateProfileCommand.Handler` carga el perfil rastreado y lo cambia. `GetUserQuery.Handler` carga `UserProfile` con `AsNoTracking`.
Las lecturas proyectan sin rastrear (DUNE0019) y no llaman a otro proceso (DUNE0024). `GetUser` conserva la excepción que carga el perfil completo sin rastreo.

## Estado actual frente al objetivo

La instalación contiene un solo proceso de negocio y una sola base PostgreSQL. Los límites entre features ya existen dentro del monolito.
Extraer una feature a otro proceso es un cambio separado. La entrada única está en [ADR-0005](adr/0005-gateway-y-procesos-propios.md) y el procedimiento, en [extraer-servicio.md](../.agents/skills/agregar-feature/extraer-servicio.md).

## Perfil y propiedad

Identity (gestor de cuentas y credenciales) guarda nombre de acceso, correo y contraseña protegida. `UserProfile` guarda `AuthId`, `DisplayName` y `Timezone`.
Cada feature tiene su `DbContext` (unidad de acceso a datos) interno: `AuthDbContext` y `UsersDbContext`.
`PlatformDbContext` posee las claves de idempotencia y la auditoría. El monolito migra los tres contextos.
Cada contexto guarda tablas e historial de migraciones en su schema (espacio de tablas): `auth`, `users` o `platform`.
`DatabaseInitializer` migra y siembra bajo un bloqueo asesor de PostgreSQL. Así dos instancias no migran al mismo tiempo.

Entre features se guardan identificadores, sin navegaciones ni FK (claves foráneas). Dentro de Auth, las sesiones sí tienen FK y borrado en cascada.
Auth crea y consulta perfiles por `IUsersModule`. Users consulta cuentas y permisos por `IAuthModule`.
Ninguna feature conoce el contexto ni las entidades internas de otra. El cierre de cuenta coordina los borrados entre módulos.
Una feature con datos de un usuario los marca con `ErasedWithOwner` y registra su `IAccountClosureParticipant`; DUNE0039 no compila sin las dos. Auth y Users hacen el cierre y lo declaran con una excepción.
Para decidir con un dato de otra feature del mismo proceso, el comando lo pide a su puerta dentro de su transacción, con `FOR SHARE`; para mostrarlo, lo pide en un lote por página (regla por proceso, en las convenciones).
Las migraciones avanzan con expand/contract (agregar primero y retirar después), según las convenciones. No se reinicia la base ni se usa `EnsureCreated`.<!-- nombre-no-existe: EnsureCreated (método de EF Core que no se usa) -->

Toda edición de una entidad con dueño usa concurrencia optimista con una versión que maneja el dominio: `Version` arranca en 1 y sube en cada transición, y EF la compara en el `UPDATE` (`IsConcurrencyToken`).
La versión viaja en cada respuesta y vuelve en la edición. Una versión vieja da 409. Cuando la entidad tiene campos, la edición compara también el estado: si el guardado ya es el pedido, ese reintento responde 200. El handler que genera Molde no tiene campos y responde siempre 409 (DUNE0038 exige el token). No se usa `xmin`, porque Wolverine guarda después del handler y la respuesta saldría con la versión vieja.

## Contratos entre procesos

Auth y Users se llaman por contratos C# dentro del monolito. Sus rutas internas quedan preparadas para consumidores de otro proceso.
Una llamada remota usa HTTP bajo `/internal/v1/`. El consumidor posee sus datos de intercambio y su cliente tipado, sin biblioteca compartida de contratos.
El gateway no publica esas rutas. La red privada es su límite de acceso; `X-On-Behalf-Of` identifica al usuario solo en ese grupo interno.
Auth ofrece comprobación de sesión y declaración sellada de permisos. Data Protection (protección criptográfica de ASP.NET Core) protege esas declaraciones.

Cada feature declara permisos y roles en su carpeta Access. `UsersPermissions` implementa `IFeaturePermissions`.
`HostPermissions` descubre las declaraciones. `RoleSeeder` las entrega a `PermissionCatalog`, que agrega roles y permisos bajo bloqueo transaccional.
No retira permisos al arrancar. DUNE0035 concentra los literales de permisos en su declaración.
Los clientes remotos se construyen solo en el mecanismo HTTP remoto (DUNE0027). Una transacción de usuario no contiene llamadas remotas (DUNE0022).
La resiliencia limita concurrencia y tiempos, reintenta solo operaciones repetibles y abre un circuito ante fallas sostenidas.

## Auditoría de cambios

`AuditInterceptor` agrega una fila en `AuditEntries` por cada entidad `IAuditable` agregada, modificada o borrada. `UserProfile` implementa esa marca.
La fila guarda actor, identificador, operación, nombres de propiedades, fecha y traza. No guarda valores personales.
Users escribe esa tabla mediante `MapSharedAuditEntries`, pero solo `PlatformDbContext` la migra.
La auditoría confirma o revierte junto con el cambio. No observa SQL directo ni cascadas de la base.
DUNE0017 prohíbe `ExecuteUpdate` y `ExecuteDelete`<!-- nombre-no-existe: ExecuteUpdate ExecuteDelete (métodos de EF Core que la regla prohíbe) --> sobre entidades auditables o con eventos de dominio.
`AuditEntries` sobrevive al borrado de la cuenta. Su retención y su protección contra modificaciones requieren una política propia.

## Eventos y outbox

Un outbox (tabla de mensajes pendientes) guarda el evento en la misma transacción que el cambio de negocio.
`UserProfile.MarkDeleted` registra `UserDeleted`. Auth registra `AccountDeleted` o `AccountClosureRejected` al decidir el cierre.
`OutboxInterceptor` convierte esos hechos en filas con identificador, nombre estable, versión, datos y contexto de traza.
Auth y Users tienen su propio outbox. El relay (servicio que entrega mensajes confirmados) toma lotes con `FOR UPDATE SKIP LOCKED`.
Dos instancias no toman la misma fila al mismo tiempo. Solo el relay llama a los consumidores de eventos (DUNE0023).
La entrega es al menos una vez: un fallo después del efecto puede repetir un mensaje.
Un inbox (registro de mensajes recibidos) deduplica por mensaje y consumidor en la misma transacción que el efecto.
`AuthEventPublisher` y `UserEventPublisher` publican en RabbitMQ. El relay marca procesado solo después de la confirmación del servidor de mensajes.
Si RabbitMQ está caído, el evento espera sin agotar intentos. Otros errores usan espera creciente y pueden dejar la fila fallida.
El medidor `TemplateApp.Outbox` expone `templateapp.outbox.pending`, `templateapp.outbox.oldest_pending.age` y `templateapp.outbox.delivery.lag`.

## Bus

El bus (transporte de mensajes) usa Wolverine sobre RabbitMQ. Auth recibe decisiones de cierre y Users recibe sus respuestas.
Cada feature conserva nombres estables y versiones en MessageNames. El contrato de transporte es ese texto, no el nombre del tipo C# (DUNE0030).
Los eventos usan el outbox e inbox propios. Las sagas usan el almacenamiento durable de Wolverine en el schema `wolverine`.
Las colas usan un consumidor activo. Los mensajes ilegibles van a una DLQ (cola de mensajes fallidos); las fallas transitorias se reintentan.
Fuera del mecanismo de mensajería, Wolverine solo aparece en orquestadores y como `IMessageBus` en endpoints (DUNE0025).

### Mediator

El mediator (despachador de operaciones dentro del proceso) ejecuta handlers (manejadores de casos de uso) de Wolverine mediante `IMessageBus.InvokeAsync<T>`.
Cada mensaje es un `internal sealed partial record` con los datos y el identificador de quien llama.
El manejador es la clase pública anidada `Handler`, en otro archivo del mensaje. Recibe dependencias y devuelve `ErrorOr<T>` (resultado o error).
DUNE0031 exige esa forma y DUNE0028 exige el resultado genérico. La operación no depende de HTTP.
Cada feature registra sus manejadores y validadores explícitamente. FluentValidation valida antes del manejador y el adaptador de errores responde 400.
Una excepción del mediator se propaga sin reintentos. Los reintentos del bus corresponden a mensajes de colas.
`IssueCsrfToken` y las operaciones de Health declaran sus excepciones: no necesitan un manejador de negocio propio.

### Transacción del monolito

Cada registro declara `MediatorTransaction`. El código generado controla el guardado y la confirmación.

- `Atomic` abre `CrossContextTransaction`, guarda y confirma solo sin error. Lo usan `RegisterUser`, `DeclarePermissions`, `UpdateProfile` y `WithdrawAccountClosure`.
- `Eager` abre una transacción de EF Core y guarda mensajes durables junto con los cambios. `DeleteUser` la usa para agendar el cierre.
- `None` guarda lo pendiente sin abrir una transacción envolvente. Lo usan las lecturas y las operaciones de sesión.

`CrossContextTransaction` permite que el registro guarde identidad, perfil, rol y sesión de forma atómica aunque cruce contextos.
El filtro de idempotencia participa en esa transacción: repetir una petición con la misma clave no repite el efecto.
`AfterCommit` ejecuta acciones después de confirmar transacciones de EF Core. No se dispara dentro de un comando `Atomic` con transacción ambiente.

### Cierre de cuenta

Una saga (proceso con estado persistido y transacciones locales) coordina el cierre. Users orquesta y Auth decide si borra la identidad.
`DELETE /api/v1/users/me` agenda el cierre con 14 días de gracia. Durante la gracia, la cuenta sigue funcionando.
`AccountClosureGracePeriod` guarda recordatorios y vencimiento durables. Una cancelación y un vencimiento compiten por el mismo bloqueo del perfil.
Al vencer, `AccountClosureSaga` espera a los participantes remotos configurados o pasa directamente a decidir si no hay ninguno.
Auth rechaza el cierre del último SuperAdmin. Si acepta, borra la identidad; ese es el pivote irreversible.
Después, Users llama a los participantes locales `IAccountClosureParticipant`, borra claves y perfil, y publica `users.user-deleted`.
Cada participante local confirma con su contexto. Su borrado debe ser idempotente porque un reintento puede volver a llamarlo.
Un participante remoto implementa retención y liberación por mensajes y figura en `AccountClosure:RemoteParticipants`, vacío en la instalación inicial.
La saga guarda participantes pendientes e intento. Ignora respuestas repetidas o viejas y reenvía comandos a quienes faltan.
Si Auth rechaza, primero libera participantes y después reactiva el perfil. Una falla técnica se reintenta; no dispara compensación de negocio.
El estado y los plazos sobreviven a reinicios. Un plazo excedido marca el cierre atrasado y permite seguir observándolo.
`AccountClosureHistory` conserva hechos en orden y sobrevive al perfil. `IAppendOnly`, DUNE0026 y un trigger impiden modificar o borrar esos hechos.

## Autorización y sesión

Una operación busca el recurso y devuelve 404 si no existe. Después exige propiedad o permiso y devuelve 403 si falta autorización.
El alta de un recurso con dueño exige el permiso `Create` de su feature. DUNE0037 rechaza el handler que carga o da de alta un `IOwnedResource` sin esos chequeos.
Una lista personal filtra por dueño; un permiso administrativo no amplía esa lista.
Users concede lectura administrativa a Admin y SuperAdmin, y gestión a SuperAdmin. La propiedad permite acceder a lo propio.
`AccessPolicy` reutiliza los permisos solo durante la petición actual. La sesión guarda identidad, sin roles ni permisos.
La sesión vive en Auth. El cliente recibe `__Host-session`, una cookie `HttpOnly`, `Secure`, `SameSite=Strict` y con `Path=/`.
Data Protection cifra el ticket. Sus claves deben persistir y compartirse entre instancias. El nombre de aplicación es `TemplateApp`.
Cada petición valida existencia, vencimiento e inactividad de la sesión. Borrar su fila revoca el acceso en la petición siguiente.
Abrir y cerrar sesión crea o borra fila y cookie. `GET /api/v1/users/me` devuelve la identidad actual; no se entregan tokens de acceso.
Toda escritura pública valida antiforgery (protección contra peticiones enviadas desde otro sitio), incluso el acceso anónimo. Un token inválido produce 400.
El límite global separa lecturas y escrituras por usuario, o por dirección IP sin sesión. Auth agrega un límite por IP para operaciones de credenciales.
El rechazo produce 429 con `Retry-After`. Los contadores son locales a cada instancia. Health queda exento.
API y gateway escriben cabeceras de seguridad también en errores, evitan caché y ocultan `Server`. HTTPS debe terminar en la entrada del despliegue.

## Gateway

`gateway/` contiene `TemplateApp.Gateway`, sin referencia al monolito ni conocimiento de features. Es la entrada única definida en ADR-0005.
La ruta pública `/api/{**rest}` reenvía al monolito. El gateway rechaza `/internal/` y solo él publica el puerto de acceso en Compose.
Sus comprobaciones de vida y preparación miran su propia configuración. YARP comprueba la vida del destino y lo retira después de fallas consecutivas.
El límite de actividad del destino es 15 segundos. Los errores propios usan `ProblemDetails` (cuerpo de error HTTP) con `code`.
Los errores que ya devuelve la API conservan su cuerpo. La traza enlaza la entrada del gateway, el reenvío y la entrada del monolito.

## Operación

`compose.yaml` levanta `db`, `rabbitmq`, `otel`, `prometheus`, `api` y `gateway`. La API espera a que RabbitMQ acepte conexiones.
`deploy/` contiene configuración de observabilidad. Serilog envía registros y OpenTelemetry envía métricas y trazas por OTLP (protocolo de telemetría).
La preparación de la API comprueba base y migraciones; una falla responde 503. Las fallas del bus quedan degradadas y no retiran la API del servicio.
La comprobación de vida no depende de la base. Health traduce los resultados del framework sin conocer cada dependencia.
Prometheus evalúa disponibilidad y latencia con SLOs (objetivos de nivel de servicio), alertas y procedimientos en [operacion/slos.md](operacion/slos.md).

## Dune

`dune/` hace cumplir la arquitectura con analizadores Roslyn y comprobaciones de Node. Sus comprobaciones y pruebas viven en `dune/gates/`.
`Directory.Build.props` importa `dune/Dune.props`, que carga las reglas en proyectos de backend y gateway. `TemplateApp.slnx` y la integración continua las ejecutan.
Las reglas descubren features, slices y hosts sin listas de nombres. Las excepciones usan `DuneExemption` con motivo obligatorio (DUNE0033).
DUNE0034 exige el registro descubrible de cada feature. DUNE0036 exige registrar rutas y manejadores de cada slice. DUNE0037 exige chequear dueño o permiso al cargar un recurso con dueño, y el permiso al darlo de alta.
DUNE0032 comprueba el límite de despliegue según los archivos y referencias del host. Cada regla tiene un caso válido y una violación deliberada.
Las decisiones documentadas gobiernan las reglas. [piramide-invertida.md](piramide-invertida.md) indica cómo convertir una corrección en una restricción ejecutable.
