---
name: agregar-feature
description: Agrega al backend una feature o una pieza (comando, query, evento, contract, consumidor) con tools/Molde y guía lo que pide criterio, el dominio, los eventos y el dueño de cada dato. Usar cuando piden una feature, una slice, un endpoint, un evento o un consumidor nuevos, o extraer una feature a un servicio aparte.
---

# Agregar una feature

El molde escribe la forma y la registra; vos escribís el dominio. Seguí los pasos en orden.

## 1. Generá la forma con tools/Molde

Cada pieza nace de `node tools/molde.mjs <comando>`, desde la raíz del proyecto, nunca a mano:

| Querés | Comando |
|---|---|
| Una feature | `feature <Feature>`, con `--con-dueño` si sus filas pertenecen a un usuario (trae `List<Feature>`, el listado de las de quien llama) |
| El alta de la entidad con dueño | `comando <Slice> --feature <Feature> --alta` |
| La edición de la entidad con dueño, con su versión | `comando <Slice> --feature <Feature> --edicion` (`PUT /{id}`; `--permiso <Permiso>` si no es `Update`) |
| Una slice que carga la entidad con dueño por su Id | `query <Slice> --feature <Feature> --por-id` (lee) o `comando <Slice> --feature <Feature> --por-id` (escribe); `--permiso <Permiso>` si no es `Read` o `Update` |
| Otro listado de las entidades con dueño de quien llama | `query <Slice> --feature <Feature> --listado --ruta /<ruta>` |
| Otra slice que escribe | `comando <Slice> --feature <Feature>` |
| Otra slice que lee | `query <Slice> --feature <Feature>` |
| Un hecho del dominio | `evento <Evento> --feature <Feature>` |
| Que otra feature del proceso reciba ese hecho | `contract <Evento> --feature <Feature> --para <Otra>` |
| Consumir un evento de otro proceso | `consumidor <Slice> --feature <Feature> --de <Proceso> --evento <Evento>` |

`node tools/molde.mjs ayuda` da las opciones exactas. El molde registra la pieza en `<Feature>Feature.cs`, crea la migración si el modelo cambió y regenera el código de Wolverine. Para varias piezas, encadenalas con `+` en una sola tanda. La primera corrida en una carpeta, y la siguiente a cambiar un `.csproj`, `global.json` o Dune, tarda más: Molde le vuelve a preguntar a MSBuild cómo compila cada proyecto. Si algo no compila, deshace lo que escribió y deja el error a la vista: corregí la causa y volvé a correrlo.

El molde no escribe sagas, procesos propios ni parámetros de ruta (`--ruta` acepta solo segmentos literales; `--por-id` suma `{id:guid}` adelante). Esas piezas se escriben a mano, copiando el caso real de [patrones.md](patrones.md).

El molde está hecho para las features que compila el monolito: compila, migra y regenera solo el monolito. En una feature que vive en su propio host (extraída con [extraer-servicio.md](extraer-servicio.md)), una pieza puede salir con 0 sin tocar ese host (una slice) o fallar y deshacerse (lo que migra su contexto). Si sale con 0, cambiá el registro del handler a `MediatorTransaction.None` con su propia transacción, como pide [extraer-servicio.md](extraer-servicio.md) para un host propio, y corré `dotnet run --project backend/Hosts/<Proceso> -- codegen write`. Si falla, escribí la pieza a mano copiando una del mismo tipo de esa feature, registrala en `<Feature>Feature.cs` y corré sobre ese host la compilación, la migración (con su `--project` y `--startup-project`) y `codegen write`.

Terminado cuando la pieza está escrita y registrada en `<Feature>Feature.cs`, el host que compila la feature compila, y su código generado está al día (en el monolito, eso es que el molde salió con 0).

## 2. Qué cumple cada feature

Cada condición es objetiva: si se da, el patrón entra aunque la feature sea chica. La columna del medio dice qué lo garantiza; lo que no tiene regla lo cuidás vos.

| Si la feature… | Cumple | Lo garantiza | Caso real |
|---|---|---|---|
| existe | Comandos y consultas separados | DUNE0031 (forma del handler) y DUNE0019 (una lectura no escribe) | `backend/Features/Users/UpdateProfile/` y `backend/Features/Users/GetUser/` |
| existe | Entidad con invariantes | Molde (`feature --con-dueño`); sin regla de Dune | `backend/Features/Auth/Domain/AccountClosure.cs` |
| guarda filas de un usuario | La entidad implementa `IOwnedResource` | Molde (`feature --con-dueño`); sin regla de Dune, y sin eso las reglas de abajo no la ven | la entidad que genera el molde |
| existe | Permisos declarados y chequeados | DUNE0035 y DUNE0037 | `backend/Features/Users/DeleteUser/DeleteUserCommandHandler.cs` |
| expone un alta | Alta idempotente | DUNE0016 | `comando --alta` |
| expone una edición | Concurrencia optimista | DUNE0038 | `comando --edicion` |
| expone un listado | Paginación keyset | Molde (`feature --con-dueño`, `query --listado`) y `dune/BannedSymbols.txt`, que prohíbe `Queryable.Skip` | `List<Feature>` que genera el molde |
| lee | Proyecta a la respuesta sin rastrear | DUNE0019 | `query --por-id` y `query --listado` |
| guarda datos de un usuario | Se borra con su dueño y participa del cierre de cuenta | DUNE0039 | `feature --con-dueño` (`DeleteOwned<Feature>`) |
| reacciona a otra feature | Por eventos y contracts, nunca leyendo su base | DUNE0004 | `backend/Features/Auth/Contracts/AccountDeletedInfo.cs` |
| usa un dato de otra feature | Regla por proceso (abajo), nunca leyendo su base | DUNE0004 (mismo proceso) y DUNE0024 (otro proceso) | abajo |

**Datos de otra feature, según dónde corre:**

- **En este proceso**, se piden a su contrato, un método de `I<Feature>Module` que la otra feature implementa con su propio `DbContext`:
  - **Para mostrar**, en un lote por página: una llamada con los Ids de la página, no una por fila.
  - **Para decidir** (por ejemplo, no crear algo dentro de un proyecto archivado), dentro de la transacción del comando: el método lee la fila con `FOR SHARE`, y el candado frena el cambio que la invalidaría hasta que el comando guarda. Escribí el test de esa carrera (el cambio de la otra feature espera al guardado): ninguna regla de Dune lo ve. La regla completa está en [conventions.md](../../../docs/conventions.md), "Dónde va cada cosa".
- **En otro proceso**, no hay transacción compartida:
  - **Para decidir**, se pide por su endpoint interno (`/internal/v1`), antes de abrir la transacción.
  - **Para mostrar**, se lee una proyección propia que alimentan sus eventos. DUNE0024 rechaza una lectura que llama a otro proceso.
- Al extraer una feature a su proceso, la forma cambia: [extraer-servicio.md](extraer-servicio.md).

## 3. Escribí lo que pide criterio

- **Dominio.** La entidad protege sus reglas: setters privados, un constructor privado y un método de creación por caso, que registra su evento, como `backend/Features/Auth/Domain/AccountClosure.cs`. El handler llama a esos métodos; no cambia campos sueltos.
- **Eventos.** Publicá un hecho cuando otra feature tiene que reaccionar, no para avisar a quien ya llamó. Si la otra feature corre en este proceso, usá `contract`. Si corre en otro proceso, el evento viaja por el bus y cada lado tiene su copia del tipo; el contrato es el nombre y la versión de `MessageNames/`.
- **Dueño de cada dato.** Cada tabla es de una sola feature. Las otras guardan su id, sin navegación ni clave foránea, y piden lo demás como dice la regla por proceso (arriba). Si los datos son de un usuario, la feature nace con `--con-dueño`: así participa del cierre de cuenta y borra lo suyo. Una entidad con dueño escrita a mano implementa `IOwnedResource` (sin eso, DUNE0037, DUNE0038 y DUNE0039 no la ven), declara `builder.ErasedWithOwner(e => e.OwnerId)` en su configuración, y la feature registra su `IAccountClosureParticipant`: DUNE0039 no compila sin las dos últimas.
- **Permisos.** Los declara la feature dueña, en `Access/<Feature>Permissions.cs`, y toda slice los chequea:
  - El alta pide `<Feature>Permissions.Create` con `IAuthModule.HasPermissionAsync` antes de crear.
  - La slice que carga un recurso con dueño (`IOwnedResource`) por su Id responde 404 si no existe, y después deja pasar al dueño o a quien tenga el permiso con `IAuthModule.CanAccessAsync`; si no, 403.
  - `--alta` y `--por-id` generan los dos chequeos y sus tests. Si escribís esa carga o esa alta a mano, DUNE0037 no compila sin el chequeo.
  - El código que generan crea la entidad con `<Entidad>.Create(ownerId, now)`, el método que trae `feature --con-dueño`. Generá esas slices antes de sumarle datos a `Create`. Después, el compilador te marca cada llamada que tenés que completar. Si `Create` ya pide más datos, el molde no compila, deshace lo que escribió y deja el error a la vista: generá la slice sin la opción y escribí el chequeo como dice [conventions.md](../../../docs/conventions.md).
  - `--edicion` también compara la versión (ver "Concurrencia" abajo). Una slice que cambia la entidad (archivar, renombrar) es una edición aunque tenga su propia ruta: generala con `--edicion --ruta /<acción>` (`PUT /{id}/<acción>`), no con `comando --por-id`, que no trae la versión.
  - Los grants deciden quién ve lo ajeno: `Read`, `Update` y `Delete` son de `Admin` y `SuperAdmin`. Así "cada usuario ve solo lo suyo" ya se cumple, y un admin ve todo. No borres los permisos ni compares solo el dueño para lograrlo.
  - La lista personal filtra por el dueño en la consulta y no pide permiso. La regla completa está en [conventions.md](../../../docs/conventions.md), "Seguridad".

- **Concurrencia.** Toda edición de una entidad con dueño tiene concurrencia optimista, con la versión que maneja el dominio:
  - La entidad que trae `feature --con-dueño` ya la tiene: `Version` arranca en 1 en `Create`, `Touch(now)` la sube y su configuración la marca con `IsConcurrencyToken()`. Cada transición nueva que cambia algo llama a `Touch(now)`.
  - Toda respuesta de la entidad trae `version`, el alta incluida. La edición la recibe en el cuerpo y responde 409 `<Entidad>.Conflict` si quedó vieja, sin pisar el cambio ajeno. `--edicion` genera esa forma y su test.
  - Cuando la transición tenga campos, una versión vieja con el estado ya igual al pedido responde 200: es un reintento, no un conflicto. Sumá esa comparación en el handler.
  - No uses `xmin` (`IsRowVersion`): en un comando `Atomic` la respuesta saldría con la versión vieja y el primer `PUT` daría 409. DUNE0038 no compila sin el token ni con `xmin`.
  - La regla completa está en [conventions.md](../../../docs/conventions.md), "Dónde va cada cosa".

Anotá cada decisión de diseño en `docs/decisions.tsv`, con su porqué. Las reglas de código están en [conventions.md](../../../docs/conventions.md).

## 4. Copiá el caso real

Antes de escribir una pieza a mano, abrí su caso en [patrones.md](patrones.md) y seguí esa forma.

Para mover una feature a su propio proceso, seguí [extraer-servicio.md](extraer-servicio.md).

## 5. Verificá

Corré la sección "Verificación" de [AGENTS.md](../../../AGENTS.md). Terminado cuando cada etapa da `PASS`.
