# Extraer una feature a un servicio aparte

Una feature sale del monolito a su propio proceso detrás del gateway, con su host y su imagen. El código de la feature no cambia de carpeta: cambia qué host la compila y cómo habla con las demás.

El caso real es Tasks, en el commit del template desde el que se creó este proyecto (`origen` de `fst.json`): su host es [backend/Hosts/Tasks](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Hosts/Tasks) y la decisión es [ADR-0005](../../../docs/adr/0005-gateway-y-procesos-propios.md). La investigación que lo diseñó, con cada problema que apareció, es [paso-23-2-extraer-tasks.md](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/docs/evolucion/investigacion/paso-23-2-extraer-tasks.md).

Anotá la decisión en `docs/decisions.tsv` antes de empezar. Hacé cada paso en su commit y verificá antes del siguiente.

## 1. Cortar las llamadas en memoria

Listá todo lo que la feature usa de otra y lo que otra usa de ella: `Contracts/`, `I<Feature>Module` y los `Info` que cruzan. Cada uso pasa a una de estas formas:

- **Una pregunta con respuesta inmediata** pasa a HTTP interno. Quien responde expone una slice bajo `/internal/v1/` (como `backend/Features/Auth/CheckSession/`). Quien llama escribe su cliente tipado y sus DTOs en su feature y lo registra con `AddRemoteClient<T>` ([AuthSessionClient.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Tasks/Access/AuthSessionClient.cs)).
- **Un hecho** pasa al bus. Cada lado guarda su copia del evento de integración y de los nombres de `MessageNames/`; el `Info` de `Contracts/` deja de usarse (consumidor generado con `consumidor --de <Proceso>`).
- **La sesión y los permisos.** La feature extraída valida la sesión contra Auth por HTTP y le declara sus permisos al arrancar ([PermissionsDeclaration.cs](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Tasks/Access/PermissionsDeclaration.cs)).
- **El cierre de cuenta.** Si la feature tiene datos por dueño, deja de ser un participante local y habla el protocolo de Users por el bus: retiene, suelta y borra ([HoldOwnerTasks](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Tasks/HoldOwnerTasks), [DeleteOwnedTasks](https://github.com/tobiasesquivel/full-stack-template/tree/SHA-DEL-TEMPLATE/backend/Features/Tasks/DeleteOwnedTasks)). El monolito la nombra en `AccountClosure:RemoteParticipants`.

Terminado cuando ninguna feature del monolito importa nada de la feature extraída y los tests pasan con las dos todavía en el monolito.

## 2. Crear el host

- Copiá la forma del host de Tasks del template en `backend/Hosts/<Proceso>/`: un `.csproj` que referencia solo `backend/Platform/`, `Program.cs`, un tipo marcador del ensamblado, `appsettings.json` y `Dockerfile`. Su `Program.cs` llama `AddBackendInfrastructure(migratesPlatformSchema: false)`, porque el schema de Platform lo migra solo el monolito.
- El `.csproj` nuevo compila su feature y Health (`<Compile Include="$(BackendRoot)/Features/<Feature>/**/*.cs" />`) y lo declara con `DuneHostFeatures`.
- El `.csproj` del monolito hace las dos cosas: deja de compilar la carpeta (`<Compile Remove="$(BackendRoot)/Features/<Feature>/**" />`) y lo declara con `DuneHostExcludedFeatures`. Declarar sin sacar no alcanza: `check-host-items` falla y lista los archivos de la feature que el monolito sigue compilando.
- Sumá el proyecto a la solución. Las migraciones de la feature se generan ahora con `--project` y `--startup-project` del host nuevo.
- Configurá `Services:<Servicio>:BaseAddress` en cada lado que llama al otro.
- **Pruebas.** El proyecto de `backend/Tests/` referencia el `.csproj` del host nuevo, como referencia el del monolito; sin eso, una prueba que usa el contexto de la feature no compila. Las pruebas que llaman a la feature por HTTP necesitan los dos procesos: `backend/Tests/Support/Hosts/ApiPair.cs` arranca hoy solo el monolito, y el del template suma el host de Tasks y reparte cada request con `InMemoryRoutes` ([ApiPair.cs del template](https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Tests/Support/Hosts/ApiPair.cs)). Sin ese cambio, la ruta de la feature llega al monolito y responde 404.

## 3. Conectar el proceso

- **Gateway.** Una ruta `/api/v1/<feature>/{**rest}` y su cluster en `gateway/appsettings.json`; la ruta general `/api/{**rest}` sigue yendo al monolito. El proceso nuevo no publica puertos: solo el gateway entra desde afuera (`check-structure`).
- **Compose y CI.** Un servicio en `compose.yaml` con su imagen, y la imagen en el job `compose` de `.github/workflows/ci.yml`.
- **Suscripciones viejas.** Cada vínculo que ya no corresponde (exchange, routing key y cola) va a `Messaging:RetiredBindings` del host dueño de esa cola: al arrancar, ese host lo quita de RabbitMQ. La cola sigue existiendo; deja de recibir esos mensajes.

## 4. Desplegar

El proceso nuevo sale primero, y el monolito sin la feature después, en un solo release: así nadie se queda sin quien responda.

Terminado cuando la sección "Verificación" de [AGENTS.md](../../../AGENTS.md) da `PASS` y el smoke del gateway llega a la feature por su ruta.
