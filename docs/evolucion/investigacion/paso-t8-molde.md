# Paso T8: `tools/Molde` (investigación)

- Fecha: 2026-11-28.
- Estado: **Listo** como investigación. Hay tres choques con el repo (sección 7). Ninguno es entre dos docs del repo sobre el diseño de T8, así que la regla 10 no obliga a frenar. La recomendación **no pide librerías nuevas**: usa solo la BCL de .NET 10. Dos puntos rozan la regla 5 (herramientas): `dotnet-ef` en un manifiesto local y Roslyn. Los dos están marcados.
- Alcance: el paso T8 de `docs/evolucion/plan.md` (Fase T). Cómo generan piezas otros generadores, cómo editar `<F>Feature.cs` sin Roslyn, cómo guardar las plantillas, cómo llamar a `dotnet ef`, a `codegen write` de Wolverine y a `git`, y cómo validar el nombre del proyecto.
- Base: `main` en `1850b0f`. SDK 10.0.401 `[CÓDIGO global.json:3]`, EF Core Design 10.0.12 `[CÓDIGO backend/Hosts/Monolith/TemplateApp.csproj:39]`, WolverineFx 6.64.2 `[CÓDIGO backend/Platform/TemplateApp.Platform.csproj:30-35]`.
- Ya decidido, no se reabre: el molde es un programa C# que viaja dentro del proyecto (decisión Q41, `docs/decisions.tsv:602`); la creación son dos comandos, `dotnet new fst` y `Molde inicializar` (Q42, `docs/decisions.tsv:603`); `--origen` queda en `fst.json` (`docs/decisions.tsv:703`); DUNE0036 avisa si falta el registro de una slice y no tiene code fix porque el molde va a escribir ese registro (`docs/decisions.tsv:683`).

**Cómo leer las marcas:**
- `[CÓDIGO archivo:línea]`: lo leí en el repo, en `1850b0f`.
- `[FUENTE]`: lo leí en un documento primario, con su link. El código de terceros está fijado a un commit o a un tag: Thor `8d0c93b`, Rails `c5aa904`, Nx `22.6.5`, Wolverine `V6.64.2` (`db2a42c`), CleanArchitecture de Jason Taylor `f7f9771`.
- `[INFERENCIA]`: deducción mía, sin fuente y sin medir. No corrí builds ni experimentos para este informe.

**Palabras que uso:**
- **Pieza**: lo que genera un subcomando del molde: una feature, un comando, una query, un evento, un contract o un consumidor.
- **Plantilla**: un archivo de texto con marcadores, por ejemplo `{{Feature}}`, que el molde copia reemplazando cada marcador.
- **Ancla**: el texto fijo de un archivo existente que el molde busca para saber dónde insertar una línea.
- **Registro**: la línea suelta en `AddServices` o `MapEndpoints` de `<F>Feature.cs` que DUNE0036 exige para cada slice ([paso-t6-registro-de-slices.md](paso-t6-registro-de-slices.md)).
- **Dry-run** (= "simular"): correr el generador mostrando qué archivos tocaría, sin escribir nada.

---

## 1. Cómo generan piezas otros generadores

### 1.1 Lo que hace cada uno

**Jason Taylor, `ca-usecase` (plantilla de ítem de `dotnet new`).**
- Es una plantilla de `dotnet new` con `shortName` `ca-usecase` y `sourceName` `CleanArchitectureUseCase` ([FUENTE: template.json L11-L16](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/templates/ca-use-case/.template.config/template.json#L11-L16)).
- El nombre de la feature es un parámetro obligatorio que renombra la carpeta `FeatureName` ([FUENTE: template.json L31-L35](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/templates/ca-use-case/.template.config/template.json#L31-L35)).
- Elige comando o query excluyendo la carpeta que no corresponde (`exclude: FeatureName/Queries/**/*` si es comando) ([FUENTE: template.json L100-L110](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/templates/ca-use-case/.template.config/template.json#L100-L110)).
- Toma el namespace raíz del proyecto con `msbuild:RootNamespace` ([FUENTE: template.json L21](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/templates/ca-use-case/.template.config/template.json#L21)).
- No edita archivos existentes: no hay acciones posteriores en su `template.json` (lo revisé entero). [INFERENCIA] No lo necesita porque MediatR descubre los handlers por escaneo del ensamblado; este repo eligió registro explícito (`docs/decisions.tsv:605`).

**`dotnet new` en general.**
- Una plantilla de ítem "genera uno o más archivos ... sin generar un proyecto entero" ([FUENTE: Custom templates](https://learn.microsoft.com/en-us/dotnet/core/tools/custom-templates)).
- Si un archivo ya existe, falla: `--force` "fuerza a generar contenido aunque cambie archivos existentes" y "es obligatorio cuando la plantilla sobrescribiría archivos" ([FUENTE: dotnet new](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-new)).
- Tiene dry-run: `--dry-run` "muestra un resumen de lo que pasaría" ([FUENTE: dotnet new](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-new)).
- Las formas del nombre salen de `forms`: `lowerCase`, `firstLowerCase`, `kebabCase`, `titleCase` y otras ([FUENTE: Value-Forms.md](https://github.com/dotnet/templating/blob/main/docs/Value-Forms.md)).
- No edita archivos existentes; por eso el repo descartó `dotnet new` para las piezas ([template-molde-versionado.md](template-molde-versionado.md)).

**Rails (`rails generate`, sobre Thor).**
- Los generadores están construidos sobre Thor, que da el análisis de opciones y "una API para manipular archivos" ([FUENTE: Rails Guides, Generators](https://guides.rubyonrails.org/generators.html)).
- Las plantillas viven en `templates/`; la extensión `.tt` indica que Thor las procesa como ERB antes de copiarlas ([FUENTE: Rails Guides, Generators](https://guides.rubyonrails.org/generators.html)).
- `NamedBase` deriva las formas del nombre de un único argumento: `file_name`, `singular_name`, `class_name`, `human_name`, `plural_name`, `table_name` ([FUENTE: named_base.rb L35-L90](https://github.com/rails/rails/blob/c5aa9044b576da88853dc4a7173e6429d9069cd4/railties/lib/rails/generators/named_base.rb#L35-L90)).
- Tiene dry-run (`--pretend`: "corre pero no hace cambios") y opciones para un archivo que ya existe: `--force` lo sobrescribe y `--skip` lo saltea ([FUENTE: Rails Guides, Generators](https://guides.rubyonrails.org/generators.html)).
- Sin `--force` ni `--skip`, un archivo con contenido distinto es un conflicto y Thor pregunta qué hacer; si el contenido es idéntico, informa `identical` y no escribe ([FUENTE: create_file.rb L73-L101](https://github.com/rails/thor/blob/8d0c93b79c4978132b79aaeeaceef48977efe59e/lib/thor/actions/create_file.rb#L73-L101)).
- Edita archivos existentes con `insert_into_file` (alias `inject_into_file`) y anclas `after:`/`before:`; el ejemplo típico es `route`, que agrega una línea a `config/routes.rb` ([FUENTE: Rails Guides, Generators](https://guides.rubyonrails.org/generators.html)). Qué pasa si el ancla no está: sección 2.3.

**Nx (generadores de `@nx/devkit`).**
- El generador trabaja sobre un `Tree`, un "sistema de archivos virtual" con `read`, `write`, `exists`, `delete` y `listChanges` ([FUENTE: Nx, Tree](https://nx.dev/docs/reference/devkit/Tree)). La implementación guarda cada cambio en memoria (`recordedChanges`) ([FUENTE: tree.ts L122-L130](https://github.com/nrwl/nx/blob/22.6.5/packages/nx/src/generators/tree.ts#L122-L130)).
- Recién al final escribe en disco, y no escribe nada con `--dry-run`: `if (!opts.dryRun) flushChanges(...)`, y avisa "the dryRun flag means no changes were made" ([FUENTE: generate.ts L421-L427](https://github.com/nrwl/nx/blob/22.6.5/packages/nx/src/command-line/generate/generate.ts#L421-L427)).
- `generateFiles` copia una carpeta de plantillas: reemplaza `__name__` en los nombres de archivo y usa EJS (`<%= name %>`) en el contenido; el sufijo `__tmpl__` evita que el editor confunda la plantilla con código ([FUENTE: Nx, generateFiles](https://nx.dev/docs/reference/devkit/generateFiles)).
- Ante un archivo que ya existe, `overwriteStrategy` elige `Overwrite`, `KeepExisting` o `ThrowIfExisting` ([FUENTE: Nx, OverwriteStrategy](https://nx.dev/docs/reference/devkit/OverwriteStrategy)). El valor por defecto es `Overwrite`, y `ThrowIfExisting` lanza "Generated file already exists" ([FUENTE: generate-files.ts L60 y L80-L88](https://github.com/nrwl/nx/blob/22.6.5/packages/devkit/src/generators/generate-files.ts#L60-L88)).
- `names("my-name")` devuelve `name`, `className` (`MyName`), `propertyName` (`myName`), `constantName` (`MY_NAME`) y `fileName` (`my-name`) ([FUENTE: Nx, names](https://nx.dev/docs/reference/devkit/names)).

**Angular schematics (`ng generate`).**
- El schematic trabaja sobre un `Tree` con un "área de preparación" (staging area), igual que Nx ([FUENTE: Authoring schematics](https://angular.dev/tools/cli/schematics-authoring)).
- Crear un archivo que ya existe "sería un error" ([FUENTE: Authoring schematics](https://angular.dev/tools/cli/schematics-authoring)).
- `ng generate --dry-run` "recorre y reporta la actividad sin escribir resultados"; `--force` "fuerza sobrescribir archivos existentes" ([FUENTE: ng generate](https://angular.dev/cli/generate)).

### 1.2 Comparación

| Tema | Jason Taylor | Rails | Nx | Angular |
|---|---|---|---|---|
| Plantillas con marcadores | `sourceName` y símbolos de `dotnet new` | ERB en `.tt` | EJS y `__name__` | plantillas con `strings` |
| Formas del nombre | `forms` de `dotnet new` | `NamedBase` | `names()` | `strings` |
| Edita archivos existentes | No | Sí, con ancla de texto | Sí, sobre el `Tree` | Sí, sobre el `Tree` |
| Dry-run | `--dry-run` | `--pretend` | `--dry-run` | `--dry-run` |
| Archivo que ya existe | Falla sin `--force` | Pregunta, salvo `--force`/`--skip` | Sobrescribe por defecto; `ThrowIfExisting` opcional | Error |
| Correr dos veces | Falla | `identical`/conflicto | Depende del generador | Error |

### 1.3 Recomendación para el molde

- **Planear en memoria, escribir al final**, como el `Tree` de Nx y Angular. El molde arma la lista completa de archivos nuevos y de líneas a insertar, valida todo (que ningún archivo exista, que cada ancla esté) y recién después escribe. Si algo falla, no queda nada a medias en disco.
- **Fallar si un archivo ya existe**, como `dotnet new` sin `--force` y Angular. No preguntar como Rails: el molde lo corren agentes y el CI, sin terminal interactiva. [INFERENCIA] Sin `--force` en T8: sobrescribir una slice es borrar código, y para eso está git.
- **Sin dry-run en T8.** Los cuatro generadores lo tienen, pero el plan no lo pide (regla 7), y el plan en memoria lo deja barato para después. Se anota como pendiente. [INFERENCIA] Con el proyecto en git, `git status` después de correr el molde cumple el mismo papel.
- **Un nombre en Pascal y el resto derivado**, como `names()` y `NamedBase`. El molde recibe `Invoices` y deriva lo demás. No pluraliza como Rails: la feature ya llega en plural (`Users`, `Projects`). [INFERENCIA] Un pluralizador en español o inglés es una fuente de errores que el repo no necesita.

---

## 2. Editar `<F>Feature.cs` sin Roslyn

### 2.1 Cómo es el archivo hoy

- Las cinco features tienen la misma forma: `internal sealed class <F>Feature : IFeature` con `AddServices(IServiceCollection services)` y `MapEndpoints(RouteGroupBuilder api)` ([ADR-0006](../../adr/0006-hosts-descubren-features.md), punto 1).
- `AddServices` es una lista de llamadas sueltas, una por línea, y termina en `    }` con cuatro espacios `[CÓDIGO backend/Features/Users/UsersFeature.cs:22-58]`.
- `MapEndpoints` arma un grupo y después mapea cada slice sobre él: `RouteGroupBuilder users = api.MapGroup("/users")...;` y `GetUser.GetUserEndpoint.Map(users);` `[CÓDIGO backend/Features/Users/UsersFeature.cs:60-70]`. `ProjectsFeature` además tiene `MapInternalEndpoints` `[CÓDIGO backend/Features/Projects/ProjectsFeature.cs:50-53]`.
- La línea que DUNE0036 exige ya está definida en T6: `services.AddMediatorHandler<<Slice>.<Mensaje>.Handler>(MediatorTransaction.X);` y `<Slice>.<Slice>Endpoint.Map(<grupo>);` ([paso-t6-registro-de-slices.md](paso-t6-registro-de-slices.md); `docs/decisions.tsv:680`).

### 2.2 Tres formas de encontrar dónde insertar

**A. Marcador en un comentario** (`// molde:registros`). Es lo que usan muchos generadores. **Aquí no sirve:** DUNE0009 prohíbe comentarios en el código propio de `backend/` `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:80-86]`. Agregar una excepción para el marcador cambiaría un analyzer solo para el molde (regla 9).

**B. Buscar el método por su firma, con texto o regex.** El molde busca la línea `public void AddServices(IServiceCollection <p>)`, lee el nombre del parámetro, y después la primera línea que sea exactamente `    }` (la llave que cierra el método, con la sangría de un miembro de clase). Inserta la nueva línea justo antes, con ocho espacios. Para `MapEndpoints` hace lo mismo y usa como grupo la variable que más aparece en las líneas `.Map(`, la misma heurística que DUNE0036 ([paso-t6-registro-de-slices.md](paso-t6-registro-de-slices.md)). La firma es estable porque la fija `IFeature` (ADR-0006, punto 1).
- Gana: cero dependencias; el ancla es código que ya existe; una feature generada por el molde siempre tiene esa forma.
- Pierde: si alguien reformatea el archivo (otra sangría, una lambda con `}` a cuatro espacios dentro del método), el ancla puede no aparecer. [INFERENCIA] En ese caso el molde falla con un mensaje (2.3), no escribe en un lugar equivocado, porque exige que la firma aparezca una sola vez y que la llave de cierre aparezca después de ella.

**C. Roslyn** (`Microsoft.CodeAnalysis.CSharp`, el paquete que da el árbol de sintaxis de C# [FUENTE: NuGet](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp)). Encontraría el método por su símbolo y no dependería del formato.
- Por qué no aquí: sería un `PackageReference` nuevo en `tools/Molde`. Dune ya lo usa, pero en un analyzer `[CÓDIGO dune/Dune.Analyzers/Dune.Analyzers.csproj:11]`; sumarlo a otro programa es una decisión de herramienta (regla 5), igual que el code fix que T6 dejó afuera por pedir `Microsoft.CodeAnalysis.Workspaces` (`docs/decisions.tsv:683`). El brief del paso pide "sin paquetes NuGet nuevos".

### 2.3 Qué pasa cuando el ancla no está

- **Thor (`insert_into_file`)**: si el ancla no aparece, **no falla**. Deja el archivo igual e imprime en rojo `unchanged` con "File unchanged! Either the supplied flag value not found or the content has already been inserted!" ([FUENTE: inject_into_file.rb L5 y L89-L99](https://github.com/rails/thor/blob/8d0c93b79c4978132b79aaeeaceef48977efe59e/lib/thor/actions/inject_into_file.rb#L89-L99)). La variante con `!` sí lanza "The content of ... did not change" ([FUENTE: misma, L93-L94](https://github.com/rails/thor/blob/8d0c93b79c4978132b79aaeeaceef48977efe59e/lib/thor/actions/inject_into_file.rb#L93-L94)). Si el archivo no existe, lanza error ([FUENTE: misma, L100-L103](https://github.com/rails/thor/blob/8d0c93b79c4978132b79aaeeaceef48977efe59e/lib/thor/actions/inject_into_file.rb#L100-L103)).
- **Thor y la idempotencia**: no inserta si el texto ya está en el archivo (`replacement_present?`), salvo con `force` ([FUENTE: misma, L147-L157](https://github.com/rails/thor/blob/8d0c93b79c4978132b79aaeeaceef48977efe59e/lib/thor/actions/inject_into_file.rb#L147-L157)). Sin ancla, agrega al final del archivo (`after: /\z/`) ([FUENTE: misma, L30](https://github.com/rails/thor/blob/8d0c93b79c4978132b79aaeeaceef48977efe59e/lib/thor/actions/inject_into_file.rb#L30)).
- **Nx**: no tiene una acción de "insertar después de". El generador lee el archivo con `tree.read`, que devuelve `null` si no existe, lo cambia con código propio y lo escribe con `tree.write` ([FUENTE: Nx, Tree](https://nx.dev/docs/reference/devkit/Tree)). Qué hacer sin ancla lo decide cada generador.

**Recomendación:**
- **Fallar siempre** si la firma no aparece, si aparece más de una vez o si no hay llave de cierre. Rails muestra el aviso y sigue: en este repo eso dejaría una slice sin registrar hasta el próximo build. Fallar es la versión `!` de Thor.
- **El mensaje dice qué falta y qué hacer**: el archivo, el ancla que buscó y la línea que hay que pegar a mano. Por ejemplo: "No encontré `public void AddServices(IServiceCollection ...)` en `backend/Features/Invoices/InvoicesFeature.cs`. Agregá esta línea dentro de ese método: `services.AddMediatorHandler<...>(MediatorTransaction.Atomic);`". Es la misma línea que daría DUNE0036 en el build.
- **Idempotente como Thor**: si la línea exacta ya está en el método, no la agrega otra vez.
- **El build es la red**: después de escribir, el molde compila. Si la inserción quedó mal, DUNE0036 falla con la línea que falta `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:511]`. Es la pirámide invertida: el molde escribe, Dune verifica ([piramide-invertida.md](../../piramide-invertida.md)).

---

## 3. Plantillas en .NET sin librerías

### 3.1 Reemplazo de marcadores

- `string.Replace` sobre marcadores como `{{Feature}}`, `{{Slice}}`, `{{feature-kebab}}` alcanza. [INFERENCIA] Las plantillas no necesitan bucles ni condiciones: cada variante (comando o query, con o sin dueño) es un archivo distinto, como hace Jason Taylor con carpetas excluidas.
- El molde falla si después de reemplazar queda un `{{` en el texto. [INFERENCIA] Así un marcador mal escrito no llega al código.
- Formas del nombre sin librerías: Pascal es lo que escribe el usuario; camel es la primera letra en minúscula; kebab en minúsculas lo da `JsonNamingPolicy.KebabCaseLower.ConvertName` de `System.Text.Json`, que es parte de .NET ([FUENTE: JsonNamingPolicy.KebabCaseLower](https://learn.microsoft.com/en-us/dotnet/api/system.text.json.jsonnamingpolicy.kebabcaselower)). El repo usa kebab en rutas (`/users`) y nombres de cola (`users.account-closures`) `[CÓDIGO backend/Features/Users/UsersFeature.cs:20]`.
- **El namespace raíz `TemplateApp` va literal en las plantillas.** `dotnet new fst` reemplaza `sourceName` en el contenido de todos los archivos ([template-generico.md](template-generico.md), sección de `sourceName`), así que en `Acme.Shop` las plantillas ya dicen `Acme.Shop`. [INFERENCIA] Es el mismo mecanismo que renombra el resto del proyecto; el molde no tiene que calcular el namespace. El job de T7 lo comprueba al generar piezas en `Acme.Shop`.

### 3.2 Dónde guardar las plantillas

| Opción | Cómo funciona | Gana | Pierde |
|---|---|---|---|
| Recurso embebido | `<EmbeddedResource Include="Plantillas/**" />`; se lee con `Assembly.GetManifestResourceStream(nombre)` | Un solo ensamblado; no depende de la carpeta desde donde se corre | El nombre distingue mayúsculas y devuelve `null` si no existe |
| Archivo copiado | `<None Include="Plantillas/**" CopyToOutputDirectory="PreserveNewest" />`; se lee desde `AppContext.BaseDirectory` | Se ve en `bin/` | Hay que resolver la ruta; dos fuentes de verdad (fuente y salida) |

- `EmbeddedResource` "representa recursos que se incrustan en el ensamblado generado", con `LogicalName` como nombre lógico ([FUENTE: Common MSBuild items](https://learn.microsoft.com/en-us/visualstudio/msbuild/common-msbuild-project-items)).
- `GetManifestResourceStream` recibe "el nombre, que distingue mayúsculas", y devuelve `null` si el recurso no existe ([FUENTE: GetManifestResourceStream](https://learn.microsoft.com/en-us/dotnet/api/system.reflection.assembly.getmanifestresourcestream)).
- `None` con `CopyToOutputDirectory` copia el archivo a la salida ([FUENTE: Common MSBuild items](https://learn.microsoft.com/en-us/visualstudio/msbuild/common-msbuild-project-items)).

### 3.3 Que el proyecto no compile las plantillas

- El SDK compila por defecto `**/*.cs` ([FUENTE: .NET project SDK overview](https://learn.microsoft.com/en-us/dotnet/core/project-sdk/overview)). Una plantilla `Endpoint.cs` dentro de `tools/Molde/` la compilaría el propio molde, y fallaría por los marcadores.
- La salida simple: otra extensión, por ejemplo `.cs.txt`. Así no hace falta `Compile Remove`. [INFERENCIA] `Compile Remove="Plantillas/**"` también sirve, pero el editor seguiría tratando la plantilla como C# y marcaría errores; es el mismo motivo del sufijo `__tmpl__` de Nx ([FUENTE: Nx, generateFiles](https://nx.dev/docs/reference/devkit/generateFiles)).
- Los hosts no las ven: el monolito compila solo `*.cs`, `Internal/Generated/**` y `Features/**` `[CÓDIGO backend/Hosts/Monolith/TemplateApp.csproj:9-30]`.
- `dotnet new` procesa condiciones en los archivos que no reconoce con `//#if` ([paso-t7-template-fst.md](paso-t7-template-fst.md), línea 175). [INFERENCIA] Una plantilla `.txt` sin comentarios no se ve afectada; DUNE0009 igual prohíbe comentarios en lo que la plantilla genera.

**Recomendación:** recursos embebidos con extensión `.cs.txt`, con `LogicalName` fijo para que el nombre no dependa de la carpeta. El molde lee con `GetManifestResourceStream` y falla con el nombre si devuelve `null`.

---

## 4. `dotnet ef` y `codegen write` desde el molde

### 4.1 `dotnet ef migrations add`

- **`dotnet-ef` no está declarado en el repo.** `git grep dotnet-ef` solo aparece en investigaciones viejas, que usaron la herramienta global (10.0.2 y 10.0.12) `[CÓDIGO docs/evolucion/investigacion/paso-08-concurrencia-optimista.md:61]`. No hay `.config/dotnet-tools.json` y el CI no instala `dotnet-ef` (lo busqué en `.github/`).
- `dotnet ef` se instala como herramienta global o local; como local se restaura desde un manifiesto ([FUENTE: EF Core CLI](https://learn.microsoft.com/en-us/ef/core/cli/dotnet)). El manifiesto se crea con `dotnet new tool-manifest`, vive en `.config/dotnet-tools.json` y `dotnet tool restore` instala todo lo que lista ([FUENTE: Local tools](https://learn.microsoft.com/en-us/dotnet/core/tools/local-tools-how-to-use)).
- El proyecto donde corre necesita `Microsoft.EntityFrameworkCore.Design` ([FUENTE: EF Core CLI](https://learn.microsoft.com/en-us/ef/core/cli/dotnet)); el monolito ya lo tiene `[CÓDIGO backend/Hosts/Monolith/TemplateApp.csproj:39]`.
- Opciones ([FUENTE: EF Core CLI](https://learn.microsoft.com/en-us/ef/core/cli/dotnet)):
  - `--project`: el proyecto destino. `--startup-project`: el que la herramienta compila y ejecuta.
  - `--context`: el `DbContext`; "obligatorio si hay varios". El monolito tiene varios (Auth, Users, Platform).
  - `--output-dir`: relativo a la carpeta del proyecto destino.
  - `--no-build`: no compila; "para cuando el build está al día".
  - `migrations has-pending-model-changes`: "revisa si el modelo cambió desde la última migración" ([FUENTE: EF Core CLI](https://learn.microsoft.com/en-us/ef/core/cli/dotnet#dotnet-ef-migrations-has-pending-model-changes)).
- **El repo ya fija el comando** en `conventions.md`: desde `backend/`, `dotnet ef migrations add <Nombre> --context <F>DbContext --project Hosts/<Host>/<Proyecto>.csproj --startup-project Hosts/<Host>/<Proyecto>.csproj --output-dir ../../Features/<F>/Persistence/Migrations`. El snapshot queda en `Hosts/<Host>/...` y hay que moverlo a la feature; en la primera migración de un contexto queda en `Hosts/<Host>/Migrations/` `[CÓDIGO docs/conventions.md:118]`. El molde tiene que hacer ese movimiento.

**Recomendación:**
- El molde corre exactamente el comando de `conventions.md` y mueve el snapshot. Compila una vez y usa `--no-build` en cada contexto.
- `feature` crea el contexto y corre `InitialCreate`. `inicializar` hace lo mismo con los contextos que viajan (Auth, Users y Platform, `docs/decisions.tsv:704`). [INFERENCIA] Para `comando`, `query`, `evento`, `contract` y `consumidor`, el molde puede preguntar a EF con `has-pending-model-changes` y crear la migración solo si el modelo cambió.
- **`dotnet-ef` en un manifiesto local** fijado a 10.0.12 (la versión de `Microsoft.EntityFrameworkCore.Design`). Así el proyecto generado no depende de lo instalado en cada máquina, y el CI lo restaura con `dotnet tool restore`. **Roza la regla 5**: no es una herramienta nueva (el repo ya la usa en `conventions.md`), pero declararla sí es nuevo. Si el hilo duda, le pregunta a Tobi.

### 4.2 `codegen write` de Wolverine

- `dotnet run -- codegen write` escribe el código de los handlers antes de tiempo; `codegen preview` lo muestra ([FUENTE: codegen.md L573-L581](https://github.com/JasperFx/wolverine/blob/V6.64.2/docs/guide/codegen.md#L573-L581)).
- El verbo existe solo si `Program.cs` le pasa el control a `RunJasperFxCommands(args)` ([FUENTE: codegen.md L235-L241](https://github.com/JasperFx/wolverine/blob/V6.64.2/docs/guide/codegen.md#L235-L241)). El repo lo hace con `RunWithMessagingCommandsAsync` `[CÓDIGO backend/Infrastructure/Messaging/MessagingCommands.cs:9-17]`.
- `codegen write` arranca el host hasta descubrir los handlers y sale; si `Program.cs` se conecta a una base o a un broker antes, falla ([FUENTE: codegen.md L281-L287](https://github.com/JasperFx/wolverine/blob/V6.64.2/docs/guide/codegen.md#L281-L287)). El script de T7 lo corre con cadenas de conexión de mentira `[CÓDIGO .github/scripts/crear-proyecto-fst.sh:19-21]`.
- El repo lo exige: `check-codegen` falla si el código generado quedó viejo `[CÓDIGO docs/conventions.md:131]`.

**Recomendación:** el molde corre el mismo comando que `crear-proyecto-fst.sh` (`dotnet run --project backend/Hosts/Monolith/<Proyecto>.csproj --configuration Release -- codegen write`, con las mismas variables de entorno) al final de cada pieza que agrega un handler, e `inicializar` lo corre antes del primer commit.

---

## 5. Validar el nombre del proyecto

- Palabras reservadas de C#, según la lista oficial: `abstract`, `as`, `base`, `bool`, `break`, `byte`, `case`, `catch`, `char`, `checked`, `class`, `const`, `continue`, `decimal`, `default`, `delegate`, `do`, `double`, `else`, `enum`, `event`, `explicit`, `extern`, `false`, `finally`, `fixed`, `float`, `for`, `foreach`, `goto`, `if`, `implicit`, `in`, `int`, `interface`, `internal`, `is`, `lock`, `long`, `namespace`, `new`, `null`, `object`, `operator`, `out`, `override`, `params`, `private`, `protected`, `public`, `readonly`, `ref`, `return`, `sbyte`, `sealed`, `short`, `sizeof`, `stackalloc`, `static`, `string`, `struct`, `switch`, `this`, `throw`, `true`, `try`, `typeof`, `uint`, `ulong`, `unchecked`, `unsafe`, `ushort`, `using`, `virtual`, `void`, `volatile`, `while` ([FUENTE: C# keywords](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/)).
- No se pueden usar como identificador salvo con `@`; las palabras contextuales "no son reservadas" ([FUENTE: C# keywords](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/)).
- C# acepta identificadores que empiezan con letra o `_` y contienen letras Unicode ([FUENTE: Identifier names](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/identifier-names)). El repo es más estricto: solo ASCII, dígitos y puntos, cada segmento empieza con letra y ninguno es reservado; con una tilde o una `ñ` compila pero `check-host-items` y `check-codegen` lo rechazan `[CÓDIGO .template.config/proyecto/AGENTS.md:37]`.
- La BCL no trae un validador de identificadores C#: `CodeDomProvider.IsValidIdentifier` está en `System.CodeDom`, que es un paquete NuGet aparte ([FUENTE: NuGet System.CodeDom](https://www.nuget.org/packages/System.CodeDom); [FUENTE: IsValidIdentifier](https://learn.microsoft.com/dotnet/api/system.codedom.compiler.codedomprovider.isvalididentifier)). Roslyn tampoco entra (2.2).

**Recomendación:** el molde parte el nombre por `.` y exige en cada segmento `^[A-Za-z][A-Za-z0-9]*$` y que no esté en la lista de arriba, copiada como constante. El mismo validador sirve para los nombres de feature y de slice (en esos, sin puntos). `inicializar` lee el nombre del `.csproj` del monolito (`backend/Hosts/Monolith/<Nombre>.csproj`). [INFERENCIA] Las contextuales (`record`, `var`) se aceptan, como hace el compilador.

---

## 6. `git init` y el primer commit desde .NET

- `git init -b <rama>` (o `--initial-branch`) fija la rama inicial; sin la opción, Git usa `init.defaultBranch` o `master` ([FUENTE: git-init](https://git-scm.com/docs/git-init)).
- El autor sale de `user.name`/`user.email`, y las variables `GIT_AUTHOR_NAME`, `GIT_AUTHOR_EMAIL`, `GIT_COMMITTER_NAME` y `GIT_COMMITTER_EMAIL` les ganan ([FUENTE: git-commit](https://git-scm.com/docs/git-commit)). `git -c nombre=valor` pisa la configuración para un solo comando ([FUENTE: git](https://git-scm.com/docs/git)).
- `ProcessStartInfo.ArgumentList`: "los strings que se agregan no necesitan escaparse antes"; .NET arma la línea de comandos. No se puede usar junto con `Arguments` ([FUENTE: ArgumentList](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.argumentlist)).
- Leer la salida redirigida de forma sincrónica y esperar el proceso puede trabar a los dos ("deadlock"); el ejemplo oficial lee primero y espera después ([FUENTE: RedirectStandardOutput](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.redirectstandardoutput)).
- El script de T7 hace hoy `git init -q -b main`, `git add -A` y un commit con autor fijo (`-c user.name=fst`) `[CÓDIGO .github/scripts/crear-proyecto-fst.sh:22-24]`.

**Recomendación:**
- Una función `Correr(programa, argumentos)` con `ArgumentList`, `UseShellExecute = false`, sin redirigir la salida (el usuario ve lo que imprimen `dotnet ef`, `codegen` y `git`) y `WaitForExitAsync`. Si el código de salida no es 0, el molde corta y nombra el comando. [INFERENCIA] Sin redirigir no hay riesgo de deadlock.
- `inicializar`: falla si ya existe `.git`; corre `git init -b main`, `git add -A` y `git commit -m "Proyecto creado con dotnet new fst desde <sha>"`, con el sha leído de `fst.json` (`docs/decisions.tsv:703`).
- **Autor: el de la máquina, no uno fijo.** El commit es de la persona que crea el proyecto. Si Git no tiene identidad, su error ya lo dice; el job de CI pasa las variables `GIT_AUTHOR_*` y `GIT_COMMITTER_*`.

---

## 7. Choques con el repo

1. **Los comentarios-marcador chocan con DUNE0009.** Muchos generadores anclan con un comentario; aquí está prohibido en `backend/` `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:80-86]`. Se resuelve con la opción B (buscar la firma del método), sin tocar Dune.
2. **Dune no revisa `tools/`.** `Dune.props` carga los analyzers solo en proyectos bajo `backend/` y `gateway/` `[CÓDIGO dune/Dune.props:5]`, y el verificador de comentarios mira solo `backend/` y `dune/` `[CÓDIGO dune/Dune.CommentVerifier/Program.cs:157-168]`. El código del molde no tendría las reglas del resto. No es un choque entre docs: el plan dice `tools/Molde` y no dice si Dune lo revisa. [INFERENCIA] Extender Dune a `tools/` cambia Dune (regla 9) y sería otro paso; se anota como pendiente en `progreso.md`.
3. **`dotnet-ef` sin manifiesto.** El molde necesita `dotnet ef`, y hoy cada máquina lo trae instalado por su cuenta (4.1). Declararlo en `.config/dotnet-tools.json` roza la regla 5.

Ninguno obliga a frenar por la regla 10: no son dos docs del repo que se contradicen.

---

## Qué aplica a este repo

1. **Proyecto**: `tools/Molde/Molde.csproj`, consola .NET 10 sin `PackageReference`, en `TemplateApp.slnx` para que el CI lo compile. Se corre con `dotnet run --project tools/Molde -- <subcomando>`.
2. **Plantillas**: recursos embebidos `tools/Molde/Plantillas/**/*.cs.txt`, con `LogicalName` fijo, un archivo por variante (comando, query, feature con o sin dueño), marcadores `{{Nombre}}` con `string.Replace` y falla si queda un `{{`. `TemplateApp` va literal, porque `dotnet new fst` lo renombra.
3. **Nombres**: el usuario da Pascal; el molde deriva camel y kebab (`JsonNamingPolicy.KebabCaseLower`). Sin pluralizar. Un validador único: ASCII, empieza con letra, sin palabras reservadas.
4. **Plan en memoria, escritura al final**, como el `Tree` de Nx: falla antes de escribir si un archivo ya existe o si falta un ancla.
5. **Registro en `<F>Feature.cs`**: busca la firma de `AddServices`/`MapEndpoints` (fijada por `IFeature`), inserta antes de la llave de cierre del método, con el parámetro o el grupo más usado. No duplica una línea que ya está. Si no encuentra el ancla, falla con la línea para pegar a mano. Después compila: DUNE0036 confirma.
6. **Sin `--force` ni dry-run en T8**; el dry-run queda como pendiente.
7. **Migraciones**: el comando de `conventions.md` con `--context`, `--project`, `--startup-project`, `--output-dir` y el movimiento del snapshot; `dotnet-ef` 10.0.12 en un manifiesto local (decisión a anotar o a preguntar, regla 5).
8. **Wolverine**: `codegen write` con las variables de entorno de `crear-proyecto-fst.sh` al final de cada pieza con handler y en `inicializar`.
9. **`inicializar`**: valida el nombre, corre las migraciones iniciales y `codegen write`, y hace `git init -b main` y el primer commit con el sha de `fst.json` y la identidad de la máquina. Reemplaza los pasos de `crear-proyecto-fst.sh` desde `codegen write` en adelante.
10. **Procesos**: `ProcessStartInfo.ArgumentList`, sin redirigir la salida, código de salida distinto de 0 = el molde corta y nombra el comando.

**Sin comprobar:** no compilé un prototipo del molde, no corrí `dotnet ef` con `has-pending-model-changes` en este repo, no medí qué hace `dotnet new fst` con un archivo `.cs.txt` (si reemplaza `TemplateApp` adentro, sección 3.1) y no probé la búsqueda de la firma contra las cinco features reales.
