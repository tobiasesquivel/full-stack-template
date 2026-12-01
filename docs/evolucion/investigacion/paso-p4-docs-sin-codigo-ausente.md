# Paso P4: los docs que viajan no nombran código que no viaja (investigación)

- Fecha: 2026-12-01.
- Estado: **Listo** como investigación. No pide herramientas nuevas: todo usa markdown-it (ya en `dune/package.json`), Node, xUnit, EF Core y el contenedor de servicios, que el repo ya tiene.
- Alcance: el paso P4 de la prueba del template. Cierra el hueco 4 de [ronda-1-pedido-1.md](../prueba-template/ronda-1-pedido-1.md) y el punto 9 de [inventario.md](../prueba-template/inventario.md): `conventions.md` nombra en código en línea tipos y tests que el template no copia, y el proyecto B citó en su `decisions.tsv` un test que no existe (`AccountClosureParticipationTests`). Preguntas: (1) cómo comprueban las herramientas de docs que un símbolo nombrado existe, (2) cómo distinguir sin compilador un código en línea que nombra un símbolo, (3) cómo probar en .NET que todo módulo con datos personales participa del borrado.
- Base: `main` en `1a3f7d1`. Mientras investigaba, otro hilo cambiaba archivos en este mismo worktree (`template.json`, los dos archivos del test de participación, `check-doc-paths.mjs` y un `check-doc-names.mjs` nuevo). No los leí ni los usé: medí sobre una copia limpia de `1a3f7d1` (`git archive`).
- Método: leí el código del repo en `1a3f7d1` y las fuentes primarias con su link. Corrí un script de medición propio (fuera del repo) sobre los 18 docs que viajan. No compilé ni corrí tests.

**Cómo leer las marcas:**
- `[CÓDIGO archivo:línea]`: lo leí en el repo, en `1a3f7d1`.
- `[FUENTE]`: lo leí en un documento primario, con su link.
- `[MEDIDO]`: salió del script de medición, sección 2.2.
- `[INFERENCIA]`: deducción mía. No la medí.

## Respuesta corta

1. **Ninguna herramienta de docs revisa el código en línea suelto.** Sphinx, rustdoc, DocFX, TypeDoc y Go revisan solo lo que el autor marcó como referencia: un rol, un link entre corchetes, un `xref` o un `{@link}`. Un nombre entre comillas invertidas, sin marca, es texto.
2. **Lo que sí revisan, lo revisan contra lo declarado**, no contra cualquier palabra: Sphinx avisa "for all missing references", rustdoc "when an intra-doc link fails to be resolved", TypeDoc "for `@link` tags which cannot be resolved".
3. **Las referencias externas a propósito se declaran.** Hay tres formas: un link a la doc externa (intersphinx, el `xrefmap` de DocFX, `externalSymbolLinkMappings` de TypeDoc), una lista de excepciones (`nitpick_ignore`, `intentionallyNotExported`) o una marca en el lugar (`!` en Sphinx). El repo ya usa las dos primeras: links fijados al template y `<!-- ruta-no-existe: ... -->`.
4. **Ningún linter de Markdown adivina símbolos.** Vale saltea el código en línea por defecto, markdownlint mira espacios y remark-lint mira referencias de links. Adivinar es caro: en el repo, la regla "parece un identificador y no aparece en el código que viaja" da 42 avisos, más de la mitad falsos, y se le escapan los dos casos reales del pedido `[MEDIDO]`.
5. **En el repo el problema se mide sin adivinar.** El template ya sabe qué no viaja (`template.json` y los bloques `LABORATORIO`). Un chequeo que junta los tipos declarados solo en lo que no viaja y busca esos nombres como código en línea entero da 23 avisos en `conventions.md`, todos reales, y ningún falso positivo `[MEDIDO]`.
6. **Para el cierre de cuenta, la prueba más fuerte mira el host real.** EF Core expone el modelo con `DbContext.Model` y `GetEntityTypes()`, y el contenedor devuelve todos los registros de un tipo como `IEnumerable<T>`. `ClosureParticipation` ya hace eso. Un test de arquitectura (NetArchTest, ArchUnitNET) lee tipos compilados y no ve las anotaciones del modelo ni los registros.
7. **Recomendación:** en orden de la pirámide invertida, (a) que viaje una versión del test de participación solo para el monolito, (b) un gate en el repo del template para nombres de código que no viaja, con la misma excepción que `check-doc-paths`, y (c) reescribir las 23 menciones: sin el nombre, o con un link fijado al template como ya hace `patrones.md`.

## 1. Cómo comprueban las herramientas de docs que un símbolo existe

### 1.1 Qué dicen las fuentes

| Herramienta | Qué revisa | Alcance | Excepción y referencias externas |
|---|---|---|---|
| Sphinx | Toda referencia cuyo destino no existe | Solo roles (`:py:func:`, `:any:`) | `nitpick_ignore`, `!`, intersphinx |
| rustdoc | Un intra-doc link que no resuelve | Solo `[Nombre]` entre corchetes | Ignora lo que no parece un link |
| DocFX | Un `uid` que no existe | Solo `<xref:...>`, `@uid` y `(xref:...)` | Mapas `xrefmap`, la BCL por defecto |
| TypeDoc | Un `{@link}` que no resuelve, un tipo no exportado | Solo `{@link}` y reflexiones | `intentionallyNotExported`, `externalSymbolLinkMappings` |
| Go | Define `[Nombre]` y `[pkg.Nombre]` | Solo entre corchetes | La página no nombra un chequeo |

- **Sphinx.** `-n` "generates warnings for all missing references" y `-W` hace que "sphinx-build exits with exit status 1 if any warnings are generated" ([FUENTE](https://www.sphinx-doc.org/en/master/man/sphinx-build.html#cmdoption-sphinx-build-n)). Una referencia es un rol: ":role:`target` creates a link to the object called target" ([FUENTE](https://www.sphinx-doc.org/en/master/usage/referencing.html)). El modo `nitpicky` "will warn about all references where the target cannot be found", y `nitpick_ignore` es una lista de pares `(tipo, destino)` "that should be ignored" ([FUENTE](https://www.sphinx-doc.org/en/master/usage/configuration.html), sección "Options for the nitpicky mode"; leí estas tres frases en un resumen de la página, no en el texto completo).
- **Sphinx, marca en el lugar.** "Prefixing with an exclamation mark ( ! ) prevents the creation of a link", y "Suppressing the link prevents warnings in nitpicky mode" ([FUENTE](https://www.sphinx-doc.org/en/master/usage/referencing.html)).
- **Sphinx, externo.** Intersphinx "can generate links to the documentation of objects in external projects", y resuelve "whenever Sphinx encounters a cross-reference that has no matching target in the current documentation set" ([FUENTE](https://www.sphinx-doc.org/en/master/usage/extensions/intersphinx.html)).
- **rustdoc.** `broken_intra_doc_links` "warns by default" y "detects when an intra-doc link fails to be resolved" ([FUENTE](https://doc.rust-lang.org/rustdoc/lints.html#broken_intra_doc_links)). El link se escribe entre corchetes, "[`Bar`]", y "If links do not look 'sufficiently like' an intra-doc link, they will be ignored and no warning will be given" ([FUENTE](https://doc.rust-lang.org/rustdoc/write-documentation/linking-to-items-by-name.html)). Entonces rustdoc prefiere callar antes que avisar de más `[INFERENCIA]`.
- **DocFX.** Las referencias usan `uid`: `<xref:uid>`, `[texto](xref:uid)` y `@uid`, y "a warning would appear if the UID isn't found for a shorthand form xref link" ([FUENTE](https://dotnet.github.io/docfx/docs/links-and-cross-references.html)). Para lo externo, un `xrefmap`: "all UIDs defined in that file can be cross referenced", y "docfx automatically resolves .NET base class library types" ([misma fuente](https://dotnet.github.io/docfx/docs/links-and-cross-references.html)).
- **TypeDoc.** `invalidLink` "Produce warnings for `@link` tags which cannot be resolved"; `notExported` avisa "if a type is referenced by the documentation but the type isn't exported"; `treatValidationWarningsAsErrors` las vuelve errores; `intentionallyNotExported` "Lists symbols which are intentionally excluded ... and should not produce warnings" ([FUENTE](https://typedoc.org/documents/Options.Validation.html)). `externalSymbolLinkMappings` "Can be used to specify locations of externally defined types" ([FUENTE](https://typedoc.org/documents/Options.Comments.html)).
- **Go.** "Doc links are links of the form "[Name1]" or "[Name1.Name2]" to refer to exported identifiers", y `[example.com/sys.File]` es un doc link aunque "will be a broken link" ([FUENTE](https://go.dev/doc/comment#doclinks)). La página no nombra un chequeo que falle.
- **Ninguna página dice que revisa el código en línea sin marca.** Todos los ejemplos usan una marca. Que el código suelto no se revisa lo deduzco de eso `[INFERENCIA]`. La excepción es Sphinx con `default_role`, que convierte el texto entre comillas invertidas en un rol: `:any:` "is a good candidate for setting default_role" ([FUENTE](https://www.sphinx-doc.org/en/master/usage/referencing.html)).

### 1.2 Cómo está hoy en el repo

- **`check-doc-paths` revisa rutas, no nombres.** Lee cada doc con markdown-it y mira los links y el código en línea "que es una sola palabra con forma de ruta: tiene `/` o una extensión conocida" `[CÓDIGO dune/gates/check-doc-paths.mjs:89-95]`. `LiveOwner` no tiene ni `/` ni extensión, así que pasa sin revisión `[CÓDIGO dune/gates/check-doc-paths.mjs:91-94]`.
- **Ya tiene las dos formas de excepción de las herramientas.**
  - Lista en el lugar, como `nitpick_ignore`: `<!-- ruta-no-existe: <ruta> (motivo) -->`, que falla si no excusa nada `[CÓDIGO dune/gates/check-doc-paths.mjs:22, 265]`.
  - Link externo, como intersphinx: un link al repo del template, que en el proyecto tiene que estar fijado a un sha `[CÓDIGO dune/gates/check-doc-paths.mjs:223-233]`.
- **Corre en dos lados.** En el repo revisa los docs que el template copia tal cual; en el proyecto generado, todos sus `.md` `[CÓDIGO dune/gates/check-doc-paths.mjs:302-307]`.
- **La lección de T9.** El gate intentaba adivinar qué texto dentro del código es una ruta, la revisión de Codex llevó 19 rondas y "ese conjunto no tiene fin". El alcance se achicó "a lo que se lee sin adivinar" `[CÓDIGO docs/evolucion/investigacion/paso-t9-docs-que-viajan.md:246]`. Es lo mismo que hace rustdoc con lo que no parece un link `[INFERENCIA]`.

### 1.3 Cómo encaja

- **Encaja:** el repo ya copia el diseño de las herramientas: revisa contra lo que existe, con una excepción declarada que falla si sobra y con links fijados para lo externo.
- **Choca:** las herramientas tienen una marca explícita para "esto es un símbolo" (rol, corchetes, `xref`). Los docs del repo no la tienen: usan comillas invertidas para símbolos, rutas, SQL, verbos HTTP, comandos y ejemplos hipotéticos. Un gate de nombres no puede pedir una marca sin reescribir todos los docs `[INFERENCIA]`. La sección 2 muestra cómo evitarlo.

## 2. Distinguir un código en línea que nombra un símbolo

### 2.1 Qué dicen las fuentes

- **Vale lo saltea.** "The text inside code spans is skipped by default (`IgnoredScopes` defaults to `tt`, `code`, and `kbd`)", "so a rule has to ask for `code` explicitly" ([FUENTE](https://docs.vale.sh/topics/scopes.md)). Si se lo pide, compara texto con patrones; no conoce el código.
- **markdownlint mira forma.** MD038 se dispara "for code spans containing content with unnecessary space" ([FUENTE](https://github.com/DavidAnson/markdownlint/blob/main/doc/Rules.md#md038)). Ninguna regla compara el contenido con el código (leí parte de la página; el resto, en un resumen).
- **remark-lint mira links.** `remark-lint-no-undefined-references` "checks that referenced definitions are defined", con ejemplos como `[Mercury][]` ([FUENTE](https://github.com/remarkjs/remark-lint/tree/main/packages/remark-lint-no-undefined-references)).
- **Conclusión de las fuentes:** no encontré una heurística publicada para decidir sin marca si un código en línea es un símbolo. Las herramientas que revisan símbolos piden la marca; las que no la piden no revisan símbolos.

### 2.2 Medición en el repo

Corrí un script sobre una copia de `1a3f7d1`. Toma la lista de archivos de `template.json` (los `exclude`, el `include` de los docs y lo que copia `proyecto/`), lee los 18 `.md` que viajan con markdown-it y compara dos reglas `[MEDIDO]`.

- **Regla ingenua:** el código en línea tiene forma de identificador (`Mayúscula...`, con `.` opcional) y alguna de sus palabras no aparece en ningún archivo que viaja, fuera de los docs.
  - Da **42 avisos. 23 son falsos**: tipos de .NET (`MethodInfo`, `IHostingStartup`, `ApplicationPart`, `RequiresUnreferencedCode`, `SuppressMessage`), un ejemplo hipotético (`Ventas.Api` en ADR-0004, línea 58), un contraejemplo a propósito ("sin sufijo (`UserDeleted`, no `UserDeletedEvent`)"), SQL (`RETURNING`), verbos HTTP (`PATCH`), métodos de migración de EF (`AddForeignKey`), un genérico (`SagaOutbox<TContext>`), nombres de archivo y variables de entorno (`PATH`).
  - Y **se le escapan los dos casos del pedido.** `AccountClosureParticipationTests` aparece en el texto de un diagnóstico de Dune que viaja `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:544]`. `HandlerCalls` es también un método de Wolverine que usa el código que viaja (`chain.HandlerCalls()`) `[CÓDIGO backend/Infrastructure/Messaging/Mediator/MediatorTransactionPolicy.cs:21]`. Que una palabra aparezca no dice que el símbolo exista.
- **Regla precisa:** el código en línea **entero** es `Tipo`, `Tipo.Miembro`, con `<...>` o `(...)` opcional, y `Tipo` está declarado (`class`, `record`, `struct`, `interface`, `enum`) en un `.cs` que no viaja y en ninguno que viaja (sin contar los bloques `#if LABORATORIO`).
  - Da **23 avisos, todos en `conventions.md` y todos reales**: `ProjectChange` (23), `DeleteOwnedTasks` (35), `TaskAccess.CallerOf(user)` (118), `ListTasksPlanTests` (121), `TaskEventPublisher` (155), `AccountClosureParticipationTests` (159), `ReleaseOwnerTasks` (160), `LiveOwner` (161), `MonolithListener` y `TasksListener` (162 y 234), `AccountClosureGracePeriodTests.EndGracePeriodAsync` (162), `OwnedTask` (166), `TaskResponses.Projection` (167), `TaskResponses.From(t)`, `PermissionProbe` (231), `HeldOwnerLock`, `RemoteFault`, `OutboxLog`, `TaskCounterRows` y `HandlerCalls` y `TaskCounterScenario` (235).
  - **Se le escapan tres**, por tres motivos distintos:
    - `ProjectResponses.ComposeAsync` (168): una fixture de Dune declara `ProjectResponses` dentro de un texto `[CÓDIGO dune/Dune.Analyzers.Tests/RemoteReadAnalyzerTests.cs:61]`. Se arregla sin contar `dune/` como código que viaja `[INFERENCIA]`.
    - `tasks."DeletedOwners"` y `OwnerHolds` (108, 161): son tablas, no tipos de C#. La forma "código entero" no las toma.
    - `IUsersModule.FindDisplayNamesAsync` en `patrones.md:32`: `IUsersModule` viaja, y el miembro se borra con `#if (LABORATORIO)`. Esta mención está bien: lleva link al template y dice "que en el proyecto no existe" `[CÓDIGO .template.config/proyecto/.agents/skills/agregar-feature/patrones.md:32]`.
- **Por qué la regla precisa no da falsos positivos.** No adivina si el texto es un símbolo: solo avisa si el texto es exactamente un nombre que el laboratorio declara y el proyecto no. Un tipo de .NET, un verbo HTTP o un ejemplo hipotético no están declarados en el laboratorio `[INFERENCIA, de la medición]`.

### 2.3 Cómo encaja

- **Dónde corre.** En el repo del template, igual que el modo template de `check-doc-paths`: ahí están las dos listas (lo que viaja y lo que no). En el proyecto generado no hay lista de lo que no viaja, y la regla tendría que volver a adivinar `[INFERENCIA]`.
- **Riesgo que queda.** Un nombre que existe en los dos lados con distinto significado (un homónimo) no se ve. Y la regla con expresiones regulares no es Roslyn: un `class` dentro de un comentario cuenta como declaración. La medición muestra que alcanza en este repo; no lo probé con código nuevo.
- **Choque con `conventions.md`.** Varias de esas menciones son el ejemplo concreto que pide la regla de escribir para agentes (P3, sección 1.1: "API handlers live in `src/api/handlers/`" en vez de "Keep files organized"). Sacar el nombre empeora la guía. La salida que ya usa el repo es el link fijado al template con "(en el template)", como `conventions.md:159` hace con `Projects/DeleteOwnedProjects` `[CÓDIGO docs/conventions.md:159]`. Es lo mismo que intersphinx: el nombre sigue, y apunta a dónde vive de verdad.

## 3. .NET: que todo módulo con datos personales participe del borrado

### 3.1 Qué dicen las fuentes

- **Por qué importa.** El RGPD da el derecho a obtener "the erasure of personal data concerning him or her without undue delay" (art. 17.1; cito el extracto de P3, sección 4.2, que no leyó el artículo entero). La guía de ASP.NET Core dice que "The **Delete** and **Download** links only act on the default identity data" y que "Apps that create custom user data must be extended to delete/download the custom user data" ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/security/gdpr), sección "Personal data"; ese texto está en el bloque de la versión 2.2 de la página).
- **El modelo de EF se lee en ejecución.** `DbContext.Model` es "The metadata about the shape of entities, the relationships between them, and how they map to the database" ([FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.dbcontext.model)). `GetEntityTypes()` "Gets all entity types defined in the model" ([FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.metadata.ireadonlymodel.getentitytypes)). `FindAnnotation` "Gets the annotation with the given name, returning `null` if it does not exist" ([FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.entityframeworkcore.infrastructure.ireadonlyannotatable.findannotation)). La vista de depuración "also includes all the annotations" ([FUENTE](https://learn.microsoft.com/en-us/ef/core/modeling/#debug-view)).
- **Límite del modelo en ejecución.** Desde EF Core 6, el modelo en ejecución hace "removing metadata that is not used at run-time" y "doesn't have all the migrations metadata"; para comparar modelos se usa el de diseño ([FUENTE](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-6.0/breaking-changes)). La página no dice que se pierdan las anotaciones propias. Tampoco lo dice la de modelos compilados ([FUENTE](https://learn.microsoft.com/en-us/ef/core/performance/advanced-performance-topics#compiled-models)).
- **El contenedor devuelve todos los registros.** Un segundo `AddSingleton` "adds to the previous one when multiple services are resolved via `IEnumerable<IMessageWriter>`", en el orden de registro ([FUENTE](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection/service-registration)).
- **Un test puede leer el contenedor del host real.** El ejemplo oficial hace `_factory.Services.CreateScope()` y pide el `DbContext` del host ([FUENTE](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests)).
- **Los tests de arquitectura leen tipos compilados.** NetArchTest "load[s] a set of types from a path, assembly or namespace" y su dependencia principal es Mono.Cecil ([FUENTE](https://github.com/BenMorris/NetArchTest)). ArchUnitNET trabaja "by analyzing C# bytecode" ([FUENTE](https://archunitnet.readthedocs.io/en/latest/)). Ninguno de los dos ejecuta `OnModelCreating` ni arma el contenedor, así que no ven una anotación de EF ni un registro `[INFERENCIA]`.
- **El patrón "todo X tiene su Y" de los mantenedores es un test que valida la configuración real.**
  - AutoMapper (Jimmy Bogard): `AssertConfigurationIsValid` "checks to make sure that *every single* Destination type member has a corresponding type member on the source type", y se pone en "a unit test that sets up the configuration" ([FUENTE](https://docs.automapper.io/en/latest/Configuration-validation.html)).
  - El contenedor de .NET: `ValidateOnBuild` comprueba "to ensure all services can be created" al construirlo ([FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.dependencyinjection.serviceprovideroptions.validateonbuild)).
  - Los dos validan la configuración armada, no el código fuente `[INFERENCIA]`.

### 3.2 Cómo está hoy en el repo

- **La marca vive en el modelo de EF.** `ErasedWithOwner` agrega la anotación `TemplateApp:ErasedWithOwner`, y `TablesErasedWithOwner` la busca con `GetEntityTypes()` y `FindAnnotation` `[CÓDIGO backend/Infrastructure/Persistence/Ownership/OwnerErasure.cs:10-33]`. La purga del cierre usa el mismo método, así que la anotación sobrevive en el modelo en ejecución de este repo `[INFERENCIA]`.
- **El test mira el host real, como recomiendan las fuentes.** `ClosureParticipation.FactsOf` abre un scope, toma los contextos migrados con tablas `ErasedWithOwner`, los `IAccountClosureParticipant` registrados y las suscripciones y publicaciones del bus, todo del contenedor `[CÓDIGO backend/Tests/Support/Hosts/ClosureParticipation.cs:57-70]`. Falla por cada feature con datos por dueño que no participa, salvo Auth y Users `[CÓDIGO backend/Tests/Support/Hosts/ClosureParticipation.cs:20, 31-33]`.
- **Tiene su fixture válida y su violación.** Un contexto de prueba sin participante falla y con participante pasa `[CÓDIGO backend/Tests/Hosting/AccountClosureParticipationTests.cs:46-58]`, con `ProbeDbContext` y `ProbeClosureParticipant` de `Tests/Support/Contexts/`, que viajan `[CÓDIGO .template.config/template.json, sin exclusión para esa carpeta]`.
- **No viaja.** `template.json` excluye el test y su ayudante `[CÓDIGO .template.config/template.json:196, 201]`, y `conventions.md:159` lo nombra como si estuviera. Es el caso que B citó como evidencia.
- **DUNE0039 cubre parte al compilar.** Desde P3, frena una entidad `IOwnedResource` sin `ErasedWithOwner` y una feature con `ErasedWithOwner` sin `IAccountClosureParticipant` `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:538-555]`. No ve el modelo real: deduce del código, y `conventions.md:159` lo admite ("La regla no ve que el participante borre esas filas ni el protocolo del bus").

### 3.3 Cómo encaja

- **El test es el nivel correcto y ya existe.** Las fuentes muestran que el chequeo "todo X tiene su Y" se hace sobre la configuración armada (AutoMapper, `ValidateOnBuild`). `ClosureParticipation` lo hace sobre el modelo de EF y el contenedor reales. NetArchTest no agregaría nada: DUNE0039 ya cubre lo que se ve en los tipos, y lo hace al compilar.
- **Lo que falta es que viaje.** La parte del monolito no necesita a Tasks: la prueba de la violación ya usa `ProbeDbContext` `[CÓDIGO backend/Tests/Hosting/AccountClosureParticipationTests.cs:46-58]`. La parte de otro proceso sí la necesita (`pair.Tasks`, `TasksListens`) `[CÓDIGO backend/Tests/Hosting/AccountClosureParticipationTests.cs:13-24, 60-75]`. Separarlas deja viajar la primera `[INFERENCIA]`.
- **`HandlerCalls` no puede viajar así.** Usa `Caller` de `Features.Tasks.Access` y `CreateTaskCommand` `[CÓDIGO backend/Tests/Support/HandlerCalls.cs:1-25]`. Su método genérico `Handler<THandler>` no depende de Tasks; el resto sí.

## Qué recomiendo para P4

En el orden de [piramide-invertida.md](../../piramide-invertida.md): código, chequeo, verificación y, al final, prosa.

1. **Código que viaja: el test de participación del monolito.** Separar `AccountClosureParticipationTests` en dos: la parte del monolito (Auth y Users exentas, `ProbeDbContext` sin y con participante) viaja; la parte de otro proceso queda en el laboratorio. Así `conventions.md:159` dice la verdad en el proyecto.
2. **Chequeo en el repo del template: un gate de nombres.** Reglas, con lo medido en 2.2:
   - Corre solo en el repo del template, sobre los mismos docs que `check-doc-paths` revisa ahí.
   - Junta los tipos declarados en los `.cs` que `template.json` excluye y en los bloques `#if (LABORATORIO)`, menos los declarados en los `.cs` que viajan, sin contar `dune/`.
   - Avisa cuando un código en línea **entero** es `Tipo`, `Tipo.Miembro`, con `<...>` o `(...)` opcional, de esa lista. No adivina nada más.
   - Excusa la mención con la forma que ya usa el repo: un link al template en la misma oración, o una excepción en el doc del estilo `<!-- ruta-no-existe -->`, que falla si sobra. Es el par intersphinx + `nitpick_ignore`.
   - Su fixture válida: una mención con link al template. Su violación deliberada: `LiveOwner` suelto en un doc que viaja (regla 4 del repo).
3. **Prosa: las 23 menciones.** Cada una elige una de dos salidas.
   - Si es el ejemplo que guía (`LiveOwner`, `TaskResponses.Projection`, `ProjectResponses.ComposeAsync`): link fijado al template y "(en el template)", como `conventions.md:159` y `patrones.md:32`.
   - Si es inventario del laboratorio (las listas de `Tests/Support` de la línea 229 a la 235): sacar los nombres que no viajan.
4. **Fuera de alcance (regla 7):** las tablas en SQL (`tasks."DeletedOwners"`) y los miembros que borra un `#if` dentro de un tipo que viaja no los toma la regla. Anotarlo como pendiente si aparece otra vez.

## Qué quedó sin comprobar

- No compilé ni corrí tests. La medición de 2.2 usa expresiones regulares, no Roslyn: cuenta como declaración un `class X` dentro de un comentario o un texto, como pasó con la fixture de Dune.
- Las frases de `nitpicky` y `nitpick_ignore` de Sphinx salen de un resumen de la página de configuración, no del texto completo. Las de `-n`, `-W`, los roles y `!` son literales.
- La página de reglas de markdownlint vino cortada a la mitad; la falta de una regla que compare código en línea con el código sale en parte de un resumen.
- No encontré una fuente que diga si una anotación propia de EF sobrevive en un modelo compilado (`dotnet ef dbcontext optimize`). El repo no usa modelos compilados.
- La frase de la guía de RGPD de ASP.NET Core está en el bloque de la versión 2.2 de la página. No vi si las versiones nuevas la repiten.
- No probé que la parte del monolito de `AccountClosureParticipationTests` corra en un proyecto generado. Depende de que `IsolatedApi` arranque sin el host de Tasks, y no lo revisé.
- El hilo del paso cambiaba este worktree mientras investigaba. Todo lo `[CÓDIGO]` es de `1a3f7d1`, el `main` de antes de P4.
