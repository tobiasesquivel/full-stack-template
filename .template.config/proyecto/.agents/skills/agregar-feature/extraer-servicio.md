# Extraer una feature a un servicio aparte

Una feature sale del monolito a su propio proceso detrás del gateway, con su host y su imagen. El código de la feature no cambia de carpeta: cambia qué host la compila y cómo habla con las demás.

El caso real es Tasks, en el commit del template desde el que se creó este proyecto (`origen` de `fst.json`): su host es [backend/Hosts/Tasks](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Hosts/Tasks) y la decisión es [ADR-0005](../../../docs/adr/0005-gateway-y-procesos-propios.md). La investigación que lo diseñó, con cada problema que apareció, es [paso-23-2-extraer-tasks.md](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/docs/evolucion/investigacion/paso-23-2-extraer-tasks.md).

Anotá la decisión en `docs/decisions.tsv` antes de empezar. Cada paso termina con los tests en verde.

## 1. Preparar la feature, todavía en el monolito

- **La transacción pasa a la feature.** En el monolito, Wolverine abre, guarda y confirma alrededor de cada comando registrado `Atomic` o `Eager`; en un host propio no hay esa política, y un comando así devuelve éxito sin guardar. Además, DUNE0022 rechaza una llamada remota dentro de esa transacción. La feature declara `[DuneExemption(DuneCheck.TransactionOwner, "motivo")]` en su `<Feature>Feature`, registra cada handler con `MediatorTransaction.None` y cada comando abre, guarda y confirma su propia transacción, como Tasks ([TasksFeature.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Tasks/TasksFeature.cs) y [CreateTaskCommandHandler.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Tasks/CreateTask/CreateTaskCommandHandler.cs)).
- **El inventario.** Listá todo lo que la feature usa de otra y lo que otra usa de ella: `Contracts/`, `I<Feature>Module`, los `Info` que cruzan, los permisos y la participación en el cierre de cuenta. Cada uso cambia de forma en el paso 2.

Terminado cuando la feature maneja su transacción y los tests pasan, todavía en el monolito.

## 2. Cortar y crear el host, en un solo cambio

Los cortes van juntos con el host porque dos de ellos solo funcionan con la feature fuera del monolito: Auth rechaza la declaración remota de permisos de una feature que el monolito compila, y la purga del cierre de cuenta solo llama a los participantes locales registrados.

- **Un comando que pregunta algo a otra feature** pasa a HTTP interno. Quien responde expone una slice bajo `/internal/v1/` (como `backend/Features/Auth/CheckSession/`). Quien llama escribe su cliente tipado y sus DTOs en su feature y lo registra con `AddRemoteClient<T>` ([AuthSessionClient.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Tasks/Access/AuthSessionClient.cs)).
- **Una lectura que necesita datos del otro lado** no llama por HTTP (DUNE0024): lee una copia local que mantiene un consumidor de los eventos del otro lado, como la proyección de Projects ([TaskCountersProjection.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Projects/TaskCountersProjection.cs) y [ApplyTaskEvent](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Projects/ApplyTaskEvent)).
- **Un hecho** pasa al bus. Cada lado guarda su copia del evento de integración y de los nombres de `MessageNames/`; el `Info` de `Contracts/` deja de usarse. Ese consumidor se escribe a mano: `tools/Molde` decide que una feature es de otro proceso porque su carpeta no está en `backend/Features/`, y la carpeta de la feature extraída sigue ahí, así que rechaza `consumidor --de <Proceso>`. Copiá [UserDeletionsConsumer.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Tasks/DeleteOwnedTasks/UserDeletionsConsumer.cs), que consume en Tasks un evento del monolito, con su registro en `<Feature>Feature.cs`.
- **La sesión y los permisos.** La feature valida la sesión contra Auth por HTTP y le declara sus permisos al arrancar ([PermissionsDeclaration.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Tasks/Access/PermissionsDeclaration.cs)).
- **El cierre de cuenta.** Si la feature tiene datos por dueño, deja de ser un participante local y habla el protocolo de Users por el bus: retiene, suelta y borra ([HoldOwnerTasks](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Tasks/HoldOwnerTasks), [DeleteOwnedTasks](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Tasks/DeleteOwnedTasks)). El monolito la nombra en `AccountClosure:RemoteParticipants`.
- Copiá la forma del host de Tasks del template en `backend/Hosts/<Proceso>/`: un `.csproj` que referencia solo `backend/Platform/`, `Program.cs`, un tipo marcador del ensamblado, `appsettings.json` y `Dockerfile`. Su `Program.cs` llama `AddBackendInfrastructure(migratesPlatformSchema: false)`, porque el schema de Platform lo migra solo el monolito.
- El `.csproj` nuevo compila su feature y Health (`<Compile Include="$(BackendRoot)/Features/<Feature>/**/*.cs" />`) y lo declara con `DuneHostFeatures`.
- El `.csproj` del monolito hace las dos cosas: deja de compilar la carpeta (`<Compile Remove="$(BackendRoot)/Features/<Feature>/**" />`) y lo declara con `DuneHostExcludedFeatures`, escrita antes de `DuneHostAllFeatures` en el mismo `PropertyGroup`: `DuneHostAllFeatures` vale solo si `DuneHostExcludedFeatures` está vacía cuando MSBuild la lee. Declarar sin sacar no alcanza: `check-host-items` falla y lista los archivos de la feature que el monolito sigue compilando.
- Sumá el proyecto a la solución. Las migraciones de la feature se generan ahora con `--project` y `--startup-project` del host nuevo.
- `.gitignore` ignora toda carpeta `Generated/` salvo las que nombra con `!`: sumá `!backend/Hosts/<Proceso>/Internal/Generated/` junto a la del monolito, así Git versiona el código generado del host nuevo.
- Generá el código de Wolverine de los dos hosts y versionalo: `dotnet run --project backend/Hosts/<Proceso> -- codegen write`, y lo mismo con `backend/Hosts/Monolith`, que perdió los handlers de la feature. Antes de regenerar el monolito, borrá su `backend/Hosts/Monolith/Internal/Generated/`: el código viejo todavía registra los handlers de la feature, el host no compila y `codegen write` compila primero. Los hosts lo cargan en modo estático, y `check-codegen` falla si falta o quedó viejo. Desde acá, `tools/Molde` trabaja sobre el monolito y no regenera este host: [SKILL.md](SKILL.md) dice qué correr después de cada pieza de esta feature.
- Configurá `Services:<Servicio>:BaseAddress` en cada lado que llama al otro.
- **Pruebas.** El proyecto de `backend/Tests/` referencia el `.csproj` del host nuevo, como referencia el del monolito; sin eso, una prueba que usa el contexto de la feature no compila. Las pruebas que llaman a la feature por HTTP necesitan los dos procesos: `backend/Tests/Support/Hosts/ApiPair.cs` arranca hoy solo el monolito, y el del template suma el host de Tasks y reparte cada request con `InMemoryRoutes` ([ApiPair.cs del template](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Tests/Support/Hosts/ApiPair.cs)). Sin ese cambio, la ruta de la feature llega al monolito y responde 404.

Terminado cuando ninguna feature del monolito importa nada de la feature extraída, los dos hosts compilan con su código generado al día y los tests pasan con los dos procesos.

## 3. Conectar el proceso

- **Gateway.** Una ruta `/api/v1/<feature>/{**rest}` y su cluster en `gateway/appsettings.json`; la ruta general `/api/{**rest}` sigue yendo al monolito. El proceso nuevo no publica puertos: solo el gateway entra desde afuera (`check-structure`).
- **Compose y CI.** Un servicio en `compose.yaml` con su imagen, y la imagen en el job `compose` de `.github/workflows/ci.yml`.
- **Claves de Data Protection compartidas.** El proceso nuevo sella su declaración de permisos con Data Protection y Auth la abre con sus claves: los dos procesos usan el mismo directorio de claves (`DataProtection:KeysDirectory`; en `compose.yaml`, el mismo volumen montado en los dos servicios). Con claves separadas, Auth responde 403 y el proceso nuevo nunca queda listo.
- **Suscripciones viejas.** Cada vínculo que ya no corresponde (exchange, routing key y cola) va a `Messaging:RetiredBindings` del host dueño de esa cola: al arrancar, ese host lo quita de RabbitMQ. La cola sigue existiendo; deja de recibir esos mensajes.

## 4. Desplegar

El corte sale en este orden:

1. **El proceso nuevo, sin tráfico.** El gateway todavía manda la ruta al monolito. El proceso arranca y reintenta declarar sus permisos, pero Auth los rechaza con 400 mientras el monolito compile la feature, así que todavía no está listo: su readiness y sus rutas responden 503 ([PermissionsDeclarationGate.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Tasks/Access/PermissionsDeclarationGate.cs)).
2. **El monolito sin la feature**, con el proceso nuevo en `AccountClosure:RemoteParticipants` si participa del cierre. Desde que arranca, Auth acepta la declaración y el proceso nuevo queda listo.
3. **El gateway con la ruta nueva.** Entre el paso 2 y este, la ruta llega al monolito, que ya no la tiene, y responde 404. Si esa ventana no se tolera, publicá el gateway junto con el monolito: la ventana pasa a ser el 503 del proceso nuevo hasta que Auth acepta sus permisos.

Terminado cuando la sección "Verificación" de [AGENTS.md](../../../AGENTS.md) da `PASS` y el smoke del gateway llega a la feature por su ruta.
