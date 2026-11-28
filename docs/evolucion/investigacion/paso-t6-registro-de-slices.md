# Paso T6: Dune avisa si una slice no está registrada (investigación)

- Fecha: 2026-11-28.
- Estado: **Listo** como investigación. Hay cuatro choques (sección "Choques"). Ninguno es entre dos docs del repo sobre el diseño de T6, así que la regla 10 no obliga a frenar. **No pide herramientas nuevas** con la recomendación: usa Roslyn, que Dune ya tiene. Un code fix (arreglo automático desde el editor) sí pediría un proyecto nuevo: queda marcado como decisión de Tobi (sección 2.3).
- Alcance: el paso T6 de `docs/evolucion/plan.md` (Fase T). Cómo se escribe en Roslyn una regla que cruza archivos, cómo se arma un mensaje que dice la línea que falta, qué pasa hoy en ejecución si falta un registro, y qué tipos mira la regla, qué cuenta como registrado y qué línea sugiere.
- Base: `main` en `98ba68c`. .NET 10, `Microsoft.CodeAnalysis.CSharp` 5.9.0 en `dune/Dune.Analyzers` `[CÓDIGO dune/Dune.Analyzers/Dune.Analyzers.csproj:11]`, WolverineFx 6.64.2 `[CÓDIGO backend/Platform/TemplateApp.Platform.csproj:30-35]`.
- Ya decidido, no se reabre: el registro es explícito dentro de cada `<F>Feature.cs` (no escaneo de ensamblados) y una regla de Dune falla con la línea que falta `[CÓDIGO docs/decisions.tsv:605]`. El id libre es DUNE0036 (el último es DUNE0035) `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:502]`.

**Cómo leer las marcas:**
- `[CÓDIGO archivo:línea]`: lo leí en el repo, en `98ba68c`.
- `[FUENTE]`: lo leí en un documento primario, con su link (Microsoft Learn, repos de `dotnet` fijados a un commit, código de Wolverine fijado al tag `V6.64.2`, commit `db2a42c`).
- `[INFERENCIA]`: deducción mía. No la medí. No corrí ningún build ni experimento para este informe.

**Palabras que uso:**
- **Slice**: la carpeta de un caso de uso, `backend/Features/<F>/<Slice>/` (ADR-0004 punto 2).
- **Registro de ruta**: la línea `<Slice>.<Slice>Endpoint.Map(grupo);` en `<F>Feature.cs`.
- **Registro de handler**: la línea `services.AddMediatorHandler<<Slice>.<Mensaje>.Handler>(MediatorTransaction.X);` en `<F>Feature.cs`. El handler es la clase que ejecuta el caso de uso cuando el endpoint le manda el mensaje por el mediator (Wolverine).
- **Diagnóstico de fin de compilación**: un error que el analyzer (la regla de Roslyn) informa recién cuando terminó de mirar toda la compilación, no archivo por archivo.

## Choques (leer primero)

1. **La línea a agregar no siempre se puede deducir entera.** El plan pide que la regla falle "con el texto de la línea a agregar". Para una ruta, el analyzer no sabe si es pública (`MapEndpoints`) o interna (`MapInternalEndpoints`): las dos usan el mismo `Map(IEndpointRouteBuilder)` y la ruta interna se ve igual que la pública dentro del endpoint `[CÓDIGO backend/Features/Auth/AuthFeature.cs:102-116]`. Para el handler de un comando, no sabe si va `Atomic`, `Eager` o `None`: depende de lo que hace el handler `[CÓDIGO docs/conventions.md:113]`. La regla puede dar una línea que compila y nombrar la alternativa en la misma frase (sección 5.4). No es un choque entre docs; es un límite del plan que el paso tiene que decir.
2. **`conventions.md` se contradice sobre DUNE0028.** La línea 121 todavía dice que DUNE0028 vale para "Tasks, Auth, Users y Projects", que "la lista de features vive en el analyzer" y que solo `Auth/IssueCsrfToken` queda exento `[CÓDIGO docs/conventions.md:121]`. La sección "Excepciones a una regla de Dune" de la misma guía, el código y `decisions.tsv` dicen lo de T1: vale para toda feature y las excepciones se declaran en la slice, también las de Health `[CÓDIGO docs/conventions.md:73-80]`, `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:444-451]`, `[CÓDIGO docs/decisions.tsv:610]`. Es un texto viejo que T1 no actualizó, no una contradicción de diseño. Si T6 edita ese párrafo, conviene corregirlo; si no, va como pendiente en `progreso.md` (regla 7).
3. **La regla no necesita leer la excepción de T1.** El plan dice "conserva las excepciones declaradas en T1". Las tres slices exentas (`IssueCsrfToken`, `GetLiveness`, `GetReadiness`) no tienen handler `[CÓDIGO backend/Features/Auth/IssueCsrfToken/IssueCsrfTokenEndpoint.cs:6-16]`, `[CÓDIGO backend/Features/Health/GetLiveness/GetLivenessEndpoint.cs:5-12]`. Si el chequeo de handler mira solo los handlers que existen, esas slices pasan solas, y su ruta sigue obligada a estar registrada, que es lo que pide el Verifica. Leer `DuneCheck.MediatorEndpoint` en T6 haría que la excepción apague más de lo que declara (sección 5.5).
4. **Sin la regla, hoy una slice sin registrar ya falla, pero tarde.** `check-structure` exige un `<Slice>Tests.cs` por slice `[CÓDIGO dune/gates/check-structure.mjs:78-103]`, y ese test, si pega a la ruta, ve un 404 (ruta sin `Map`) o un 500 (handler sin registrar, sección 3). Pero solo mira que el archivo exista, y el test necesita Docker y minutos. La regla mueve el aviso al build y dice qué línea escribir. Tampoco es un choque con los docs: es el porqué del paso.

## Respuesta corta

1. **Forma de la regla (pregunta 1).** `RegisterCompilationStartAction` que junta en colecciones concurrentes los tipos de slice (endpoints y handlers) y los registros que encuentra en cada `<F>Feature.cs`, y `RegisterCompilationEndAction` que compara y reporta. Es el patrón del ejemplo oficial de Roslyn para análisis de toda la compilación y el que ya usan DUNE0029 y DUNE0034. El descriptor lleva `WellKnownDiagnosticTags.CompilationEnd` (si falta, avisa RS1037). En el editor estos errores aparecen al compilar o con "Entire solution", no mientras se escribe en un archivo; en el build y en el CI aparecen siempre.
2. **Mensaje accionable (pregunta 2).** El `messageFormat` lleva la línea exacta, el archivo y el método donde va, como CA1825 ("Use `Array.Empty<int>()` instead") y CA2016. El `description` explica el porqué. Sin `helpLinkUri`, como el resto de Dune. Un code fix es lo que hace la industria (CA2016 lo tiene), pero pide un proyecto aparte con `Microsoft.CodeAnalysis.Workspaces` (RS1038): es una herramienta nueva y la decide Tobi. Con `tools/Molde` (T8) escribiendo el registro de cada slice nueva, el code fix suma poco.
3. **Wolverine (pregunta 3).** Si el handler no se incluyó, `InvokeAsync<T>` tira `IndeterminateRoutesException` ("Could not determine any valid subscribers or local handlers for message type ...") y Wolverine registra un error "Failed to create a message handler". En este repo eso sale como un 500.
4. **ASP.NET Core (pregunta 4).** Un endpoint cuyo `Map` nadie llama no existe: la ruta responde 404 y el framework no avisa. Carter y FastEndpoints evitan el olvido escaneando ensamblados; el repo eligió la lista explícita, así que necesita esta regla para no perder ese aviso.
5. **Diseño (pregunta 5).** Endpoint = el tipo de primer nivel de un `*Endpoint.cs` de slice. Handler = lo que mira DUNE0031. Registrado = una llamada dentro de `backend/Features/<F>/<F>Feature.cs` de la misma feature: `X.Map(...)` para el endpoint, `AddMediatorHandler<T>(MediatorTransaction.X)` para el handler. El error se ubica en el tipo sin registrar y apunta, como ubicación extra, a la declaración de la clase `<F>Feature` (la investigación proponía el método donde va la línea; el paso eligió la clase, que siempre existe).

## 1. Una regla de Roslyn que necesita datos de varios archivos

### 1.1 Qué datos hay que juntar

- Los tipos de slice viven en un archivo (`backend/Features/Users/GetUser/GetUserEndpoint.cs`, `GetUserQueryHandler.cs`) y su registro en otro (`backend/Features/Users/UsersFeature.cs:42`, `:64`) `[CÓDIGO]`. Ninguna acción que mira un solo archivo ve las dos cosas.
- Inventario de hoy (contado con un script sobre `backend/Features/*/*/`): 25 slices con `*Endpoint.cs`; 22 tienen exactamente un `*Handler.cs`; las 3 sin handler son las exentas (`Auth/IssueCsrfToken`, `Health/GetLiveness`, `Health/GetReadiness`); ningún `*Handler.cs` vive en una slice sin endpoint. Los 25 endpoints tienen `public static void Map(IEndpointRouteBuilder ...)` y los 25 se registran en su `<F>Feature.cs` `[CÓDIGO backend/Features/*/*Feature.cs]`.

### 1.2 Lo que garantiza Roslyn

- "A compilation start action is invoked once, before any of the analyzer's other kinds of actions are invoked. Actions registered by a compilation start action apply to that compilation only." `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/docs/analyzers/Analyzer%20Actions%20Semantics.md#L23)`
- "A compilation end action is invoked once, after all other applicable actions of an analyzer have been invoked." `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/docs/analyzers/Analyzer%20Actions%20Semantics.md#L39-L42)`
- Fuera de inicio y fin no hay orden: "depending on such an ordering is not safe" `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/docs/analyzers/Analyzer%20Actions%20Semantics.md#L21)`. Entonces la regla no puede comparar mientras recorre: tiene que juntar y comparar al final.
- Con `EnableConcurrentExecution`, las acciones de un mismo analyzer corren en paralelo; sin eso, no `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/docs/analyzers/Analyzer%20Actions%20Semantics.md#L11)`. Por eso el estado compartido tiene que ser seguro entre hilos. El ejemplo oficial de Microsoft usa `lock` sobre una `List` y un `HashSet` `[FUENTE](https://github.com/dotnet/roslyn-sdk/blob/edf7abaeaa0dda98d7faaba31941e5f0ff365ecc/src/RoslynSdk/Samples/CSharp/Analyzers/Analyzers.Implementation/StatefulAnalyzers/CompilationStartedAnalyzerWithCompilationWideAnalysis.cs#L105-L136)`; el repo usa `ConcurrentDictionary` y `ConcurrentBag` `[CÓDIGO dune/Dune.Analyzers/TransactionOwnerAnalyzer.cs:44-45]`. Las dos formas sirven.
- El estado va en variables creadas dentro de la acción de inicio, no en campos del analyzer: RS1008 dice que un analyzer puede vivir más que la compilación y retenerla en memoria `[FUENTE](https://github.com/dotnet/roslyn-analyzers/blob/b47230ca1e40c844d733a2f32d2bf6010f9eeb73/src/Microsoft.CodeAnalysis.Analyzers/Microsoft.CodeAnalysis.Analyzers.md#L87-L89)`.

### 1.3 El patrón oficial

El ejemplo de Microsoft `CompilationStartedAnalyzerWithCompilationWideAnalysis` hace exactamente esto: en la acción de inicio busca los tipos que necesita, registra una acción de símbolos que llena el estado, y registra una acción de fin que reporta "based on the final state" `[FUENTE](https://github.com/dotnet/roslyn-sdk/blob/edf7abaeaa0dda98d7faaba31941e5f0ff365ecc/src/RoslynSdk/Samples/CSharp/Analyzers/Analyzers.Implementation/StatefulAnalyzers/CompilationStartedAnalyzerWithCompilationWideAnalysis.cs#L19-L81)`. Su descriptor lleva `customTags: WellKnownDiagnosticTags.CompilationEnd` `[misma fuente, L37-L46]`.

En el repo, DUNE0029 junta registros `AddMediatorHandler` con una acción de operación (`RegisterOperationAction` = una llamada por cada expresión del tipo pedido, acá cada invocación) y compara al final `[CÓDIGO dune/Dune.Analyzers/TransactionOwnerAnalyzer.cs:42-83]`. DUNE0034 recorre los árboles de la compilación en la acción de fin `[CÓDIGO dune/Dune.Analyzers/FeatureDiscoveryAnalyzer.cs:23-37, 77-101]`. T6 es la misma forma: una acción de símbolo (tipos de slice), una de operación (registros) y una de fin.

### 1.4 La etiqueta `CompilationEnd` y RS1037

- `WellKnownDiagnosticTags.CompilationEnd` "Indicates that the diagnostic is a compilation end diagnostic reported from a compilation end action." `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/src/Compilers/Core/Portable/Diagnostic/WellKnownDiagnosticTags.cs#L71-L74)`
- RS1037 avisa cuando un descriptor se reporta en la acción de fin y no lleva esa etiqueta; está activa por defecto como advertencia `[FUENTE](https://github.com/dotnet/roslyn-analyzers/blob/b47230ca1e40c844d733a2f32d2bf6010f9eeb73/src/Microsoft.CodeAnalysis.Analyzers/Microsoft.CodeAnalysis.Analyzers.md#L451-L459)`.
- El IDE usa la etiqueta para separar los diagnósticos de fin de compilación de los demás (`GetNonCompilationEndDiagnosticDescriptors`, `IsCompilationEndAnalyzer`) `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/src/Workspaces/Core/Portable/Diagnostics/DiagnosticAnalyzerInfoCache.cs#L80-L108)`.
- En el repo, los descriptores de las reglas con acción de fin ya la llevan: DUNE0029, 0030, 0032 y 0034, entre otros `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:442, 461, 480, 499]`.
- `Microsoft.CodeAnalysis.Common` 5.9.0 depende de `Microsoft.CodeAnalysis.Analyzers` (leí el `.nuspec` del caché de NuGet de esta máquina), así que RS1037 llega a `Dune.Analyzers` sin referencia directa `[INFERENCIA]`. No compilé para verlo.

### 1.5 Cómo se ve en el editor y en el build

- En Visual Studio 2022 y posteriores, por defecto los analyzers corren solo en el documento activo; con "Entire solution", en todos los archivos, abiertos o cerrados `[FUENTE](https://learn.microsoft.com/en-us/visualstudio/code-quality/configure-live-code-analysis-scope-managed-code?view=visualstudio)`.
- Roslyn llama "no locales" a los diagnósticos que salen de una acción de fin "OR in a different file from which the callback was made", y para tenerlos completos "Entire project must be analyzed" `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/src/Features/Core/Portable/Diagnostics/IDiagnosticAnalyzerService.cs#L61-L65)`.
- El pedido de diagnósticos de un documento (lo que el editor muestra mientras escribís) no incluye los de fin de compilación "due to cost" `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/src/LanguageServer/Protocol/Handler/Diagnostics/DiagnosticSources/NonLocalDocumentDiagnosticSource.cs#L21-L23)`. El análisis de todo el workspace los trae solo con análisis de solución completa o después de un análisis del proyecto `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/src/LanguageServer/Protocol/Handler/Diagnostics/DiagnosticSourceProviders/WorkspaceDocumentsAndProjectDiagnosticSourceProvider.cs#L65-L67)`.
- **Para T6**: si escribís una slice y te olvidás el registro, el subrayado rojo no aparece mientras tipeás; aparece en la lista de errores al compilar (`dotnet build`, `check-all`, el CI), igual que hoy DUNE0029 y DUNE0034 `[INFERENCIA]`. Como Dune falla el build, el olvido no llega a `main`.

### 1.6 Alternativas y por qué no

| Opción | Cómo sería | Por qué no |
|---|---|---|
| Acción de símbolo con inicio y fin (`RegisterSymbolStartAction` sobre `<F>Feature`) | Juntar los registros dentro de `<F>Feature` y, al cerrar ese símbolo, buscar los tipos de la slice en la compilación | Una acción de inicio de símbolo corre "before any of the analyzer's other kinds of actions are invoked on the symbol or the symbol's members" `[FUENTE](https://github.com/dotnet/roslyn/blob/e164690274becbc5c503382ad1897efc21012bf2/docs/analyzers/Analyzer%20Actions%20Semantics.md#L26)`: sirve para mirar un tipo y sus miembros. Los tipos de slice son otros símbolos en otros archivos, y reportarlos desde ahí también es "no local" (sección 1.5). No gana nada sobre la acción de fin y es menos común en el repo |
| Solo acción de operación | Mirar cada `Map` y cada `AddMediatorHandler` | Ve lo registrado, no lo que falta: la falta es la ausencia de una llamada. Hace falta la lista de tipos de slice |
| Acción de modelo semántico por archivo (como DUNE0028) | Desde el `*Endpoint.cs`, abrir `<F>Feature.cs` con `Compilation.GetSemanticModel` | RS1030: `GetSemanticModel` "creates a completely new semantic model, which does not share compilation data" `[FUENTE](https://github.com/dotnet/roslyn-analyzers/blob/b47230ca1e40c844d733a2f32d2bf6010f9eeb73/src/Microsoft.CodeAnalysis.Analyzers/Microsoft.CodeAnalysis.Analyzers.md#L367-L369)`. Y el resultado seguiría siendo no local |

**Recomendación:** inicio + símbolo + operación + fin, con `EnableConcurrentExecution` y colecciones concurrentes, como DUNE0029.

## 2. Un error accionable

### 2.1 Qué dice Microsoft sobre cada campo

- `title`: "A short localizable title describing the diagnostic". `messageFormat`: el texto con `{0}`, `{1}` que se completa al reportar; el ejemplo de CA1001 ya nombra qué hacer: "Implement IDisposable on '{0}' because ...". `description`: "An optional longer localizable description". `helpLinkUri`: "An optional hyperlink that provides a more detailed description" `[FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnosticdescriptor.-ctor?view=roslyn-dotnet-5.9.0)`.
- RS1032: el mensaje no lleva saltos de línea ni espacios al borde, y es una frase sin punto final o varias con punto final `[FUENTE](https://github.com/dotnet/roslyn-analyzers/blob/b47230ca1e40c844d733a2f32d2bf6010f9eeb73/src/Microsoft.CodeAnalysis.Analyzers/Microsoft.CodeAnalysis.Analyzers.md#L391-L393)`. RS1033: la descripción termina con un signo de puntuación `[FUENTE](https://github.com/dotnet/roslyn-analyzers/blob/b47230ca1e40c844d733a2f32d2bf6010f9eeb73/src/Microsoft.CodeAnalysis.Analyzers/Microsoft.CodeAnalysis.Analyzers.md#L403-L405)`.
- RS1015 pide `helpLinkUri` "which points to a help page that does not change over time", pero está apagada por defecto `[FUENTE](https://github.com/dotnet/roslyn-analyzers/blob/b47230ca1e40c844d733a2f32d2bf6010f9eeb73/src/Microsoft.CodeAnalysis.Analyzers/Microsoft.CodeAnalysis.Analyzers.md#L187-L195)`. Ningún descriptor de Dune lleva `helpLinkUri`; el porqué va en `description` `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs]` (búsqueda de `helpLink`: cero resultados). Dune viaja copiado a cada proyecto `[CÓDIGO docs/decisions.tsv:606]`, así que un link a este repo apuntaría afuera del proyecto `[INFERENCIA]`.
- `Diagnostic.Create` acepta `additionalLocations`: "Typically, these are locations of other items referenced in the message" `[FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostic.create?view=roslyn-dotnet-5.9.0)`. Sirve para que el error apunte también al método de `<F>Feature` donde va la línea.

### 2.2 Analyzers de Microsoft cuyo mensaje trae el código

- **CA1825**: el mensaje es "Avoid unnecessary zero-length array allocations.  Use {0} instead." `[FUENTE](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/Microsoft.CodeAnalysis.NetAnalyzers/src/Microsoft.CodeAnalysis.NetAnalyzers/Microsoft.NetCore.Analyzers/MicrosoftNetCoreAnalyzersResources.resx#L359-L364)`, y `{0}` es la llamada armada con el tipo real (`Array.Empty<T>()` construido con el tipo del arreglo) `[FUENTE](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/Microsoft.CodeAnalysis.NetAnalyzers/src/Microsoft.CodeAnalysis.NetAnalyzers/Microsoft.NetCore.Analyzers/Runtime/AvoidZeroLengthArrayAllocations.cs#L105-L108)`. Es el caso de T6: el mensaje trae el código que hay que escribir.
- **CA2016**: "Forward the '{0}' parameter to the '{1}' method or pass in 'CancellationToken.None' explicitly to indicate intentionally not propagating the token" `[FUENTE](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/Microsoft.CodeAnalysis.NetAnalyzers/src/Microsoft.CodeAnalysis.NetAnalyzers/Microsoft.NetCore.Analyzers/MicrosoftNetCoreAnalyzersResources.resx#L1283-L1285)`. Muestra cómo un mensaje nombra la acción recomendada **y** la alternativa en una sola frase. Es el modelo para la clase de transacción de un comando (sección 5.4).

### 2.3 ¿Code fix?

- Un code fix es la clase que arregla el código desde la lamparita del editor. La plantilla oficial "Analyzer with Code Fix" crea cinco proyectos, con el code fix en uno propio (`MakeConst.CodeFixes`) `[FUENTE](https://learn.microsoft.com/en-us/dotnet/csharp/roslyn-sdk/tutorials/how-to-write-csharp-analyzer-code-fix)`. CA2016 lo trae: "use the code fix available in Visual Studio" `[FUENTE](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca2016)`. Es lo que hace la industria.
- RS1038: un analyzer no se declara en un ensamblado que referencia `Microsoft.CodeAnalysis.Workspaces`; el code fix necesita esa referencia y va "in their own assembly" `[FUENTE](https://github.com/dotnet/roslyn-analyzers/blob/b47230ca1e40c844d733a2f32d2bf6010f9eeb73/docs/rules/RS1038.md)`. Para Dune eso es un proyecto nuevo (`Dune.CodeFixes`) con un paquete nuevo.
- **Para este repo:** es una herramienta nueva, así que la decide Tobi (regla 5 y la excepción del modo autónomo). Mi lectura: no es proporcional ahora. Con `tools/Molde` (T8), el camino normal registra la slice al crearla `[CÓDIGO docs/evolucion/plan.md:571]`; el olvido queda para quien escribe a mano, y el mensaje ya le da la línea para copiar `[INFERENCIA]`. El analyzer puede dejar la línea en `Diagnostic.Properties`, "by means of which the analyzer ... can convey more detailed information to the fixer" `[FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostic.create?view=roslyn-dotnet-5.9.0)`, para que un code fix futuro no tenga que recalcularla. Es opcional.

## 3. Qué hace Wolverine con un handler sin registrar

- El repo apaga el descubrimiento por convención (`options.Discovery.DisableConventionalDiscovery()`) e incluye solo los handlers registrados con `Discovery.IncludeType(handler)` `[CÓDIGO backend/Infrastructure/Messaging/MessagingExtension.cs:57, 93-94, 127-129]`. `AddMediatorHandler<T>` solo agrega un `MediatorHandlerType` al contenedor `[CÓDIGO backend/Infrastructure/Messaging/MessagingRegistration.cs:65-67]`. La doc de Wolverine: "You can completely turn off any automatic discovery of message handlers through type scanning" `[FUENTE](https://wolverinefx.net/guide/handlers/discovery.html)`.
- `IMessageBus.InvokeAsync<T>` llama a `Runtime.FindInvoker(message.GetType())` `[FUENTE](https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Wolverine/Runtime/MessageBus.cs#L129-L139)`.
- `findInvoker` prueba, en orden, una regla de tipo manejado, `HandlerGraph.CanHandle` y, si no hay handler, `RoutingFor(messageType).FindSingleRouteForSending()`. Si algo tira, registra `"Failed to create a message handler for {MessageType}"` como error y devuelve un `NoHandlerExecutor` con esa excepción guardada `[FUENTE](https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Wolverine/Runtime/WolverineRuntime.cs#L351-L375)`.
- Un tipo sin rutas usa `EmptyMessageRouter`, cuyo `FindSingleRouteForSending` tira `IndeterminateRoutesException` `[FUENTE](https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Wolverine/Runtime/Routing/EmptyMessageRouter.cs#L25-L28)`. Su texto: "Could not determine any valid subscribers or local handlers for message type {tipo}" `[FUENTE](https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Wolverine/Runtime/Routing/IndeterminateRoutesException.cs#L12-L15)`.
- `NoHandlerExecutor.InvokeAsync<T>` vuelve a tirar la excepción guardada, o una `IndeterminateRoutesException` nueva `[FUENTE](https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Wolverine/Runtime/Handlers/NoHandlerExecutor.cs#L55-L64)`. El invocador queda en caché por tipo (`LightweightCache`), así que cada pedido falla igual `[FUENTE](https://github.com/JasperFx/wolverine/blob/db2a42c5ae9900c507df373561d9575fb8891d54/src/Wolverine/Runtime/WolverineRuntime.cs#L195)`.
- Ninguna regla publica por convención un comando del mediator: el repo no usa `UseConventionalRouting` (búsqueda en `backend/`: cero resultados) y `PublishMessage` se aplica solo a eventos y comandos de integración `[CÓDIGO backend/Infrastructure/Messaging/MessagingExtension.cs:86-90, 115-123]`.
- **En pantalla:** el endpoint no atrapa la excepción, `UseExceptionHandler` con `AddProblemDetails` la convierte en un 500 `[CÓDIGO backend/Hosts/Monolith/Program.cs:32]`, `[CÓDIGO backend/Infrastructure/BackendInfrastructure.cs:22]`. El cliente ve un 500 y el log dice qué tipo faltó `[INFERENCIA]`; no lo medí.
- **Otro efecto, en Dune:** DUNE0029 y DUNE0022 revisan solo los handlers que encuentran en un `AddMediatorHandler` `[CÓDIGO dune/Dune.Analyzers/TransactionOwnerAnalyzer.cs:51-55, 77]`, `[CÓDIGO dune/Dune.Analyzers/RemoteCallInTransactionAnalyzer.cs:59-66]`. Un handler sin registrar queda fuera de esas dos reglas. T6 cierra también ese hueco `[INFERENCIA]`.
- `check-codegen` no lo cubre para una slice nueva: un handler que nunca se registró no tiene código generado ni antes ni después `[INFERENCIA]`, `[CÓDIGO dune/gates/check-codegen.mjs:14-25]`.

## 4. ASP.NET Core y otros templates

- En minimal APIs, "Endpoints are defined in the app and configured when the app starts", y `MapGet`, `MapPost` y similares "connect request delegates to the routing system". Si no hay coincidencia, "no route matches and an HTTP 404 is returned" `[FUENTE](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/routing?view=aspnetcore-10.0)`. Nada en el framework compara las clases `*Endpoint` con las rutas mapeadas: una clase cuyo `Map` nadie llama es código muerto `[INFERENCIA]`.
- **Carter** encuentra los módulos "by reading your app's `.deps.json` file", y también deja registrarlos a mano con `c.WithModule<MyModule>()` `[FUENTE](https://github.com/CarterCommunity/Carter/blob/main/README.md)`.
- **FastEndpoints**: "Reflection based assembly scanning is used by default to discover endpoints"; un generador de código (`FastEndpoints.Generator`) es la alternativa `[FUENTE](https://fast-endpoints.com/docs/configuration-settings)`.
- **Para el repo:** el escaneo resuelve el olvido porque no hay lista que olvidar. Tobi eligió la lista explícita dentro de la feature porque se lee y no es una raíz compartida `[CÓDIGO docs/decisions.tsv:605]`. El costo de esa elección es justo el olvido, y T6 lo paga con una regla. Es el mismo trato que el repo ya hizo con los validadores: "Sin escaneo de ensamblados, como el resto del registro del repo" `[CÓDIGO docs/decisions.tsv:515]`.

## 5. Diseño para este repo

Cada punto dice si es **recomendación** o un hecho del código.

### 5.1 Qué tipos mira la regla

- **Endpoint (recomendación).** El tipo de primer nivel cuyo nombre es el del archivo, en un `backend/Features/<F>/<Slice>/*Endpoint.cs`. Es lo que ya usan DUNE0028 (`DunePaths.IsSliceEndpoint`) y las excepciones (`DuneExemptions.IsFileType`) `[CÓDIGO dune/Dune.Analyzers/DunePaths.cs:78-79]`, `[CÓDIGO dune/Dune.Analyzers/DuneExemptions.cs:45-47]`. Así, la regla y DUNE0028 hablan de la misma clase.
- **Handler (recomendación).** El mismo filtro de entrada de DUNE0031: un tipo anidado, público, con un método `Handle`, declarado en una carpeta de slice `[CÓDIGO dune/Dune.Analyzers/MediatorHandlerShapeAnalyzer.cs:24-39]`. No exigir además la forma completa (`<Mensaje>.Handler` en un record `*Command`/`*Query`): si la forma está mal, DUNE0031 ya falla, y T6 suma el aviso de registro. Conviene sacar ese filtro a un ayudante común (como `MediatorRegistrations`) para que las dos reglas no se separen.
- **Lo que no mira (recomendación).** Sagas (`AccountClosureSaga` es de primer nivel), consumidores del bus (`*Consumer`, de primer nivel) y publicadores: no son handlers del mediator y se registran con otros métodos `[CÓDIGO backend/Features/Users/UsersFeature.cs:26-38]`. El filtro de "anidado y público" ya los deja afuera `[CÓDIGO]` (busqué `Handle(` en `backend/Features`: fuera de los `*Handler.cs` solo aparece en endpoints, consumidores, publicadores y sagas, todos de primer nivel).

### 5.2 Qué cuenta como registrado

- **Ruta (recomendación).** Una invocación del `Map` estático del tipo endpoint, con un parámetro, hecha dentro de `backend/Features/<F>/<F>Feature.cs` de la misma feature `<F>`. DUNE0011 ya reconoce esa llamada con `IsSliceEndpointMap` y exige que reciba un `RouteGroupBuilder` `[CÓDIGO dune/Dune.Analyzers/ApiRouteAnalyzer.cs:132-137, 99-108]`. Vale en `MapEndpoints`, en `MapInternalEndpoints` o en un método privado del mismo archivo. **Reemplazado en el paso:** T6 acepta solo una línea suelta del método que implementa `IFeature` (ver la opción A).
- **Handler (recomendación).** Una llamada que `MediatorRegistrations.TryRead` acepta, dentro de ese mismo archivo `[CÓDIGO dune/Dune.Analyzers/MediatorRegistrations.cs:13-41]`. `TryRead` solo acepta la clase de transacción escrita como `MediatorTransaction.X`. Pedir esa forma mantiene a DUNE0022 y DUNE0029 viendo el registro (ver la opción abierta B).
- **Otra feature.** Que `UsersFeature` registre una slice de Auth ya lo prohíbe DUNE0004: entre features solo se usa `Contracts` `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:37-41]`. T6 no necesita otra regla para eso; solo no cuenta ese registro como válido.
- **Registro doble.** Fuera del alcance (regla 7). Si se quiere, va como pendiente.

### 5.3 La línea sugerida

- **Nombre del tipo (recomendación).** Relativo al namespace de la feature: `TemplateApp.Features.Users.GetUser.GetUserQuery.Handler` menos `TemplateApp.Features.Users.` = `GetUser.GetUserQuery.Handler`. Es lo que escribe hoy cada `<F>Feature` `[CÓDIGO backend/Features/Users/UsersFeature.cs:42, 64]`. Roslyn tiene `ToMinimalDisplayString(semanticModel, position)`, "tailored to a specific location in the source code" `[FUENTE](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.isymbol.tominimaldisplaystring?view=roslyn-dotnet-5.9.0)`, pero en la acción de fin pediría un modelo semántico nuevo (RS1030, sección 1.6). Cortar el namespace es más simple y da lo mismo con las convenciones del repo `[INFERENCIA]`.
- **Ruta (recomendación).** `<Slice>.<Slice>Endpoint.Map(<grupo>);`. El grupo sale del primer argumento de los otros `Map` de slice en `MapEndpoints`, si todos usan el mismo (`users`, `auth`, `health`, `projects`, `tasks`) `[CÓDIGO backend/Features/*/*Feature.cs]`. Si no hay ninguno, el nombre del parámetro de `MapEndpoints` (`api`, de `IFeature`) `[CÓDIGO backend/Infrastructure/Hosting/IFeature.cs:7]`. **Histórico:** en el paso, el grupo propuesto es el más usado por las rutas del método, o un `RouteGroupBuilder` visible en su cuerpo, o el parámetro; con más de uno posible, el mensaje los lista (el grupo base incluido) para elegir según el prefijo, y avisa si un grupo está declarado como `IEndpointRouteBuilder`.
- **Handler (recomendación).** `<servicios>.AddMediatorHandler<<Slice>.<Mensaje>.Handler>(MediatorTransaction.<X>);`, con `<servicios>` = el nombre del parámetro de `AddServices` (`services` en las cinco features) `[CÓDIGO]`.
- **Dónde (recomendación).** El mensaje nombra el archivo y el método: "en AddServices de backend/Features/Users/UsersFeature.cs". La ubicación principal del error es el identificador del tipo sin registrar, en su slice, como DUNE0028, 0031 y 0034 `[CÓDIGO dune/Dune.Analyzers/MediatorEndpointAnalyzer.cs:57-58]`, `[CÓDIGO dune/Dune.Analyzers/FeatureDiscoveryAnalyzer.cs:99-100]`. La ubicación extra (`additionalLocations`) es el identificador de `AddServices` o `MapEndpoints` en `<F>Feature.cs`, si existe. **En el paso:** la ubicación extra es la declaración de la clase `<F>Feature`. La ubicación tiene que estar en un árbol de la compilación analizada: Roslyn rechaza otra `[CÓDIGO docs/decisions.tsv:637]`.

### 5.4 Qué clase de transacción sugerir

Lo que dice el repo `[CÓDIGO docs/conventions.md:113]`:
- `Atomic`: comando todo o nada.
- `Eager`: el handler necesita la transacción de EF que usa el outbox de Wolverine (`DeleteUser`, que arranca una saga).
- `None`: lecturas, y escrituras sueltas que tienen que quedar aunque la respuesta sea un error (`OpenSession`).
- En Tasks, todos van con `None`, porque la feature maneja su transacción y lo declara con `[DuneExemption(DuneCheck.TransactionOwner, ...)]` en `TasksFeature` `[CÓDIGO backend/Features/Tasks/TasksFeature.cs:19, 63-71]`.

**Recomendación**, una línea por caso:
- Mensaje `*Query`: `MediatorTransaction.None`. Es determinista: una lectura va con `None`.
- Comando en una feature con la excepción `TransactionOwner`: `MediatorTransaction.None`. También determinista (DUNE0029 ya lee esa excepción con `DuneExemptions.FeatureType`) `[CÓDIGO dune/Dune.Analyzers/TransactionOwnerAnalyzer.cs:98]`.
- **Reemplazado en el paso (ronda 7 de la revisión):** un comando sin clase deducible lleva `MediatorTransaction.<Clase>` y el mensaje explica las tres; con `Atomic` por defecto, `CheckSession` dejaba la sesión vencida en la base. Lo que sigue es la recomendación original.
- Otro comando: `MediatorTransaction.Atomic`, y la misma frase nombra las otras dos, como CA2016: "o Eager si usa el outbox de Wolverine (arranca una saga), o None si una escritura tiene que quedar aunque responda un error". Si el handler llama a otro proceso, `Atomic` hará fallar a DUNE0022, que ya explica el porqué `[CÓDIGO docs/conventions.md:121]`.

Ejemplos de mensaje (recomendación, formato `'{0}' {1}` como DUNE0032, 0034 y 0035 `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:475, 494, 504]`):
- Ruta: `'GetUserEndpoint' no está registrada: agregá "GetUser.GetUserEndpoint.Map(users);" en MapEndpoints de backend/Features/Users/UsersFeature.cs, o "GetUser.GetUserEndpoint.Map(internalApi);" en MapInternalEndpoints si la ruta es interna` (**en el paso**, desde la ronda 8 de la revisión, el mensaje no pone primero la pública: dice que Dune no sabe cuál es y da las dos, cada una con su condición)
- Handler de query: `'GetUserQuery.Handler' no está registrado en el mediator: agregá "services.AddMediatorHandler<GetUser.GetUserQuery.Handler>(MediatorTransaction.None);" en AddServices de backend/Features/Users/UsersFeature.cs`

### 5.5 Las excepciones de T1

- **Recomendación:** T6 no lee `DuneCheck.MediatorEndpoint`. El chequeo de handler mira handlers que existen; las tres slices exentas no tienen, así que pasan. El chequeo de ruta mira todo endpoint, exento o no, así que borrar `IssueCsrfToken.IssueCsrfTokenEndpoint.Map(auth);` o `GetLiveness.GetLivenessEndpoint.Map(health);` falla. Es exactamente el Verifica del plan.
- Por qué no leerla: la excepción dice "esta slice no despacha por el mediator" `[CÓDIGO dune/Dune.Analyzers/DuneDiagnostics.cs:451]`, no "esta slice no se registra". Si la leyera, apagaría el chequeo de ruta o, si alguna vez la slice suma un handler, dejaría ese handler sin revisar.
- No hace falta un `DuneCheck` nuevo: hoy no hay ninguna slice que deba quedar sin registrar.

### 5.6 Proyecto de tests, código generado y archivos raros

- **Tests (recomendación).** Como DUNE0034: no correr en el proyecto cuyo `DuneProjectPath` empieza con `backend/Tests/` `[CÓDIGO dune/Dune.Analyzers/FeatureDiscoveryAnalyzer.cs:25-28, 64-66]`. Ese proyecto compila solo `Features/**/*Tests.cs` y no tiene ningún `<F>Feature.cs` `[CÓDIGO backend/Tests/TemplateApp.Tests.csproj:35]`. Además, ignorar tipos declarados en `*Tests.cs`, como DUNE0031. No usar solo `DunePaths.IsTestsFile`: mira `/Tests/` en cualquier parte de la ruta y dejaba afuera una feature llamada `Tests` (lo encontró la revisión de Codex en T3) `[CÓDIGO docs/decisions.tsv:633-635]`.
- **Código generado (recomendación).** `GeneratedCodeAnalysisFlags.None`, como DUNE0028 y 0031 `[CÓDIGO dune/Dune.Analyzers/MediatorEndpointAnalyzer.cs:20]`. El código de Wolverine vive en `backend/Hosts/<Host>/Internal/Generated/`, fuera de las slices `[CÓDIGO backend/Hosts/Monolith/TemplateApp.csproj:16]`, y la regla filtra por la ruta de slice. Un registro escrito en código generado no cuenta: tiene que estar en `<F>Feature.cs`. **Histórico:** en el paso la regla analiza el código generado (`GeneratedCodeAnalysisFlags.Analyze | ReportDiagnostics`) para ver los registros mal ubicados y para informar en la parte escrita a mano de un tipo; un registro cuenta solo si el compilador no lo marca como generado (`OperationAnalysisContext.IsGeneratedCode`, rondas 2, 3 y 10 de la revisión).
- **Tipos `partial` (recomendación).** Usar el símbolo como clave (`SymbolEqualityComparer.Default`) y reportar una vez por tipo, en la primera ubicación dentro de la compilación. El record del mensaje ya es `partial` por regla (DUNE0031) `[CÓDIGO backend/Features/Users/GetUser/GetUserQueryHandler.cs:11]`; el handler anidado se declara en un solo archivo.
- **Endpoint sin `Map` (recomendación).** Mismo diagnóstico, otra razón: "no tiene public static void Map(IEndpointRouteBuilder ...): declaralo y registralo con ...". Hoy los 25 lo tienen, pero nada lo exige.
- **Cada host por separado.** Cada host compila la feature entera (slices y `<F>Feature.cs`) `[CÓDIGO backend/Hosts/Monolith/TemplateApp.csproj:17-19]`, `[CÓDIGO backend/Hosts/Tasks/TemplateApp.Tasks.csproj:17-19]`, así que la comparación vale en cada compilación. Health se revisa en los dos hosts.

### 5.7 Límites que la regla declara (como las demás)

- No ve si el método privado que registra se llama de verdad (un ayudante muerto pasa). **Histórico:** desde la ronda 2 de la revisión un registro cuenta solo como línea suelta del método de `IFeature`, así que un ayudante no cuenta.
- No ve un registro hecho con un genérico propio (`Registrar<T>()` dentro de `<F>Feature`): el argumento de tipo es un parámetro, no el handler. (Vigente.)
- No decide si una ruta es pública o interna, ni la clase de transacción de un comando: sugiere la más común y nombra la alternativa. **Histórico:** desde las rondas 7 a 9, el mensaje da la línea pública y la interna con su condición y lista los grupos posibles, y para un comando deja `<Clase>` y explica las tres.

## Opciones abiertas (el paso elige con su recomendación)

**A. Dónde cuenta un registro dentro de `<F>Feature.cs`.**
- A1, en cualquier método del archivo. Gana: acepta ayudantes privados, como los de `AuthFeature` `[CÓDIGO backend/Features/Auth/AuthFeature.cs:61-100]`. Pierde: un ayudante que nadie llama pasa.
- A2, solo directo en `AddServices`, `MapEndpoints` y `MapInternalEndpoints`. Gana: lo que la regla ve es lo que corre. Pierde: prohíbe una forma de ordenar el archivo que el repo ya usa para otros registros.
- Recomiendo **A1**, con el límite escrito en el `description`.
- **Reemplazada en el paso.** La revisión de Codex (rondas 1 y 2) mostró que A1 dejaba pasar registros que el host no corre (un ayudante sin llamar, una sobrecarga, una expresión `false && ...`, otra colección). T6 eligió **A2**: un registro cuenta solo como línea suelta del método que implementa `IFeature` (fila T6 de `docs/decisions.tsv`).

**B. Un `AddMediatorHandler` con la transacción en una variable.**
- B1, no cuenta como registrado (usar `TryRead` tal cual). Gana: DUNE0022 y DUNE0029 siempre leen la clase. Pierde: el mensaje tiene que explicar por qué una línea que existe "no cuenta".
- B2, cuenta (mirar solo el argumento de tipo). Gana: menos sorpresa. Pierde: deja el hueco de DUNE0022 abierto.
- Recomiendo **B1**, con una razón propia: "se registra con MediatorTransaction.X escrito, para que Dune lea la clase".

**C. Ubicación principal del error.**
- C1, en el tipo sin registrar (slice), con `<F>Feature` como ubicación extra. Gana: el error aparece junto al código nuevo, como el resto de Dune; los tests comparan el archivo de la slice. Pierde: hay que leer el mensaje para saber a qué archivo ir.
- C2, en el método de `<F>Feature`. Gana: el error está donde se escribe. Pierde: varios olvidos se apilan en el mismo lugar, y si `<F>Feature.cs` no existe no hay dónde ponerlo (eso ya lo cubre DUNE0034).
- Recomiendo **C1**.

**D. Un analyzer o dos ids.**
- D1, un id (DUNE0036) para ruta y handler, con mensajes distintos. Gana: un concepto, una regla.
- D2, dos ids. Gana: se pueden contar por separado. Pierde: dos descriptores para una sola idea.
- Recomiendo **D1**. El Verifica pide violaciones separadas, no ids separados.

**E. Code fix.** Herramienta nueva, la decide Tobi (sección 2.3). Recomiendo no hacerlo en T6.

## Recomendación para este repo

1. `SliceRegistrationAnalyzer` nuevo con id DUNE0036, severidad `Error`, etiqueta `CompilationEnd` y formato `'{0}' {1}`. Sumarlo a `WarningsAsErrors` de `dune/Dune.props`, como DUNE0034 y DUNE0035 `[CÓDIGO dune/Dune.props:11]`.
2. Estructura: `RegisterCompilationStartAction` (sale si el proyecto es `backend/Tests/`), una acción de símbolo que junta endpoints y handlers de slice, una acción de operación que junta registros hechos en `<F>Feature.cs` (con `IsSliceEndpointMap` y `MediatorRegistrations.TryRead`), y `RegisterCompilationEndAction` que reporta lo que falta. `EnableConcurrentExecution` y colecciones concurrentes.
3. Mensaje con la línea exacta, el archivo y el método; ubicación en el tipo y ubicación extra en `<F>Feature`. Transacción: `None` para queries y para features con `TransactionOwner`; `Atomic` con alternativas para el resto (**reemplazado en el paso**: el resto lleva `<Clase>` y el mensaje explica las tres). Ruta: el grupo de sus hermanas, con la alternativa interna (**en el paso**: las dos líneas, cada una con su condición, sin una por defecto).
4. No leer `DuneCheck.MediatorEndpoint`. Las tres slices exentas pasan porque no tienen handler; sus rutas siguen obligadas.
5. Tests en `dune/Dune.Analyzers.Tests` con `AnalyzerHost.Only<SliceRegistrationAnalyzer>()` `[CÓDIGO dune/Dune.Analyzers.Tests/AnalyzerHost.cs:74-76]`: fixture válida (una feature con ruta y handler registrados, una slice exenta sin handler); violaciones separadas: ruta sin `Map`, handler sin `AddMediatorHandler`, ruta exenta sin `Map` (`IssueCsrfToken` y una de Health), registro con la transacción en una variable, registro en otra feature, endpoint sin método `Map`, y el proyecto de tests que no corre la regla. Cada uno comprueba el texto de la línea sugerida.
6. Docs: una línea en `conventions.md` (junto a la línea 23, que ya dice que `<F>Feature.cs` registra DI y rutas) y la fila de decisiones en `docs/decisions.tsv`. El formato de la línea sugerida tiene que ser el mismo que escriba `tools/Molde` en T8.
7. Sin herramienta nueva: no hace falta preguntarle a Tobi. Si el paso quisiera un code fix, sí.

## Qué quedó sin comprobar

- No compilé ni corrí nada: ni el 500 de un handler sin registrar, ni que RS1037 aparezca en `Dune.Analyzers`, ni que `codegen write` borre el archivo de un handler que se dejó de registrar.
- El comportamiento del editor lo leí en el código de Roslyn en `main` (`e164690`) y en la doc de Visual Studio; no lo probé en Rider ni en VS Code.
- La cita de FastEndpoints es de su sitio oficial, no de su código. La de Carter es del README en `main`, no fijado a un commit.
- No busqué guías de Microsoft escritas en prosa sobre "mensajes accionables": la guía primaria que encontré son las reglas RS1032, RS1033 y RS1015 y los propios mensajes de CA1825 y CA2016.
