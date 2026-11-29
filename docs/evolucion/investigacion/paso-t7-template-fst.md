# Paso T7: el template `fst` (investigación)

- Fecha: 2026-11-28.
- Pregunta: ¿cómo se arma bien el `template.json` que convierte este repo en el template `dotnet new fst`? Cubre las formas del nombre, qué archivos viajan, el parámetro obligatorio `--origen`, la instalación desde la carpeta, la sintaxis que el motor interpreta y cómo prueba Jason Taylor su template.
- Base: `main` en `fcd57bc`. SDK 10.0.401 (`global.json`).
- Antecedentes, que este archivo no repite: [template-generico.md](template-generico.md) (cómo lo hacen otros autores) y [template-molde-versionado.md](template-molde-versionado.md) (por qué el generador de piezas vive en `tools/Molde`).
- Cómo medí: armé templates de prueba en una carpeta temporal y los instalé con `--debug:custom-hive <carpeta>` (= una lista de templates instalados aparte, que no toca la del usuario). También generé el proyecto desde una copia del repo hecha con `git archive HEAD`. No cambié nada del repo salvo este archivo.

**Cómo leer las marcas:**

- `[FUENTE]`: lo leí en una fuente primaria. Cada una tiene su link. El código y la doc del motor están fijados al commit `6cb3a05` de `dotnet/sdk`.
- `[MEDIDO]`: lo corrí con el SDK 10.0.401 en Windows y vi el resultado.
- `[CÓDIGO archivo:línea]`: lo leí en este repo, en `fcd57bc`.
- `[INFERENCIA]`: deducción mía. Nadie la dice así en una fuente.

## Respuesta corta

1. **El motor de templates se mudó.** `dotnet/templating` está archivado y su código y su doc viven en `dotnet/sdk` ([FUENTE: README de dotnet/templating](https://github.com/dotnet/templating)). Los links del wiki viejo de las investigaciones anteriores siguen siendo válidos como texto, pero la versión vigente es la de `dotnet/sdk`.
2. **`sourceName` no da cinco reemplazos distintos para `TemplateApp`: da dos.** Con `-n Acme.Shop`, `TemplateApp` pasa a `Acme.Shop` y `templateapp` pasa a `acme.shop` [MEDIDO]. El reemplazo toca también subcadenas: `TemplateAppFactory` queda `Acme.ShopFactory` [MEDIDO]. `TEMPLATEAPP`, `Templateapp` y `templateApp` no cambian [MEDIDO]; el repo no tiene ninguna de esas formas [CÓDIGO: `git grep`].
3. **`templateapp` necesita su propio derivado, y el valor que conviene es `acmeshop`.** Un símbolo `derived` con `replaces: "templateapp"` le gana a la forma en minúsculas del nombre, siempre [MEDIDO]. `acmeshop` (minúsculas, sin separadores) repite cómo el repo ya escribe `templateapp` a partir de `TemplateApp`. Es también el nombre que Docker Compose le da a una carpeta `Acme.Shop` [MEDIDO].
4. **Si definís `exclude` a mano, perdés los valores por defecto.** Sin repetirlos se copiaron `bin/`, `obj/` y `.template.config/` [MEDIDO]. Desde una carpeta además se copian `.git` (carpeta o archivo de worktree) y `.env` [MEDIDO].
5. **`rename` sobre un archivo que ya existe no avisa: gana el último que recorre el motor.** Hay que excluir el original a mano, como hace Ardalis [MEDIDO].
6. **`--origen` sale gratis del nombre del símbolo.** Un símbolo `origen` con `isRequired: true` da la opción `--origen` (y `-or`). Si falta, `dotnet new` sale con código 102 y no crea nada [MEDIDO].
7. **El motor interpreta `#if` en `.cs`, `.yml` y `.md`.** Un `#if DEBUG` en un `.cs` se evalúa y se borra su rama [MEDIDO]. Un `<!--#if (A && B) -->` citado en un `.md` rompe la generación con código 100 y deja archivos a medias [MEDIDO]. Hoy solo `docs/evolucion/` tiene esa sintaxis, y no viaja.
8. **Sobre el repo real funciona.** Con un `template.json` mínimo, los 1071 archivos generados son idénticos a su fuente salvo el nombre, no queda ningún `templateapp` en ninguna forma de mayúsculas, y `Acme.Shop.slnx` compila con 0 errores y las mismas 1202 advertencias que la copia sin renombrar [MEDIDO].
9. **Jason Taylor prueba su template creándolo, pero no prueba el renombre.** Su CI pasa `--name CleanArchitecture`, que es su propio `sourceName`, y no busca restos del nombre ([FUENTE: test-templates.yml:66-71](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.github/workflows/test-templates.yml#L66-L71)).

## 0. Dónde está la fuente

- El README de `dotnet/templating` dice: "Going forward, the .NET SDK team is using the dotnet/sdk repository for further development" ([FUENTE](https://github.com/dotnet/templating)). Su rama por defecto es `archive`.
- La doc pasó a [`documentation/TemplateEngine/`](https://github.com/dotnet/sdk/tree/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine) y el código a `src/TemplateEngine/` de `dotnet/sdk` ([FUENTE](https://github.com/dotnet/sdk/tree/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine)).

## 1. `sourceName` y sus formas

### 1.1 Las cinco formas

- `sourceName` define el símbolo implícito `name` con cinco formas (= transformaciones del valor): `identity`, `safe_name`, `lower_safe_name`, `safe_namespace` y `lower_safe_namespace` ([FUENTE: SymbolValueFormsModel.cs:24-31](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/ConfigModel/SymbolValueFormsModel.cs#L24-L31), [FUENTE: TemplateConfigModel.cs:510-521](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/ConfigModel/TemplateConfigModel.cs#L510-L521)).
- Cada forma se aplica dos veces: al texto que se busca (`TemplateApp`) y al valor del usuario (`Acme.Shop`) ([FUENTE: RunnableProjectConfig.cs:376-385](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/RunnableProjectConfig.cs#L376-L385)). Por eso `TemplateApp` da tres búsquedas iguales (`identity`, `safe_name`, `safe_namespace`) y `templateapp` da dos (`lower_safe_name`, `lower_safe_namespace`).
- La doc avisa que, cuando dos formas buscan el mismo texto, "It is not guaranteed which of `My-App`, `My_App`, `my_app` will be used here", y recomienda un `sourceName` que dé valores distintos en cada forma, como `Template.1` ([FUENTE: Naming-and-default-value-forms.md:5-64](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Naming-and-default-value-forms.md?plain=1#L5-L64)).
- `safe_name` cambia por `_` todo lo que no es letra, dígito ni `_` (el punto también) ([FUENTE: DefaultSafeNameValueFormFactory.cs:15-21](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/ValueForms/DefaultSafeNameValueFormFactory.cs#L15-L21)). `safe_namespace` conserva los puntos ([FUENTE: DefaultSafeNamespaceValueFormFactory.cs](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/ValueForms/DefaultSafeNamespaceValueFormFactory.cs)).

### 1.2 Qué sale en la práctica [MEDIDO]

Template de prueba con `"sourceName": "TemplateApp"` y nada más sobre el nombre. Cinco corridas iguales dieron el mismo resultado.

| Texto en la fuente | `-n Acme.Shop` | `-n My-App` |
|---|---|---|
| `TemplateApp` (contenido) | `Acme.Shop` | `My_App` |
| `templateapp` (contenido) | `acme.shop` | `my_app` |
| `TemplateApp.slnx` (nombre de archivo) | `Acme.Shop.slnx` | `My-App.slnx` |
| `TemplateAppFactory` | `Acme.ShopFactory` | `My_AppFactory` |
| `TEMPLATEAPP`, `Templateapp`, `templateApp` | sin cambio | sin cambio |

- En el contenido ganó la última forma de la lista (`safe_namespace` y `lower_safe_namespace`) [INFERENCIA: lo deduzco del orden de la lista y de los dos nombres; la doc dice que no está garantizado].
- En los nombres de archivo se usa el valor tal cual (`My-App`). Con `-n My-App`, la solución apunta a `backend/Tests/My_App.Tests.csproj` pero el archivo se llama `My-App.Tests.csproj`: la solución queda rota [MEDIDO].
- Ardalis lo evita con un derivado `safe_namespace` que renombra archivos ([FUENTE: template.json:19-26](https://github.com/ardalis/CleanArchitecture/blob/7aa766ab5d66110c30641b8023ed573ed63351cb/.template.config/template.json#L19-L26)). Medí lo mismo: con `"nombreSeguro": { "type": "derived", "valueSource": "name", "valueTransform": "safe_namespace", "fileRename": "TemplateApp" }`, `-n My-App` da `My_App.slnx` y `My_App.Tests.csproj`, iguales al contenido [MEDIDO]. Con `Acme.Shop` no cambia nada.
- El reemplazo distingue mayúsculas y toca subcadenas [MEDIDO]. En este repo `TemplateApp` nunca aparece pegado a otra letra o dígito [CÓDIGO: `git grep -o "[A-Za-z]*TemplateApp[A-Za-z]*"` solo devuelve `TemplateApp`], así que no nacen identificadores inválidos como `Acme.ShopFactory`.

### 1.3 Un derivado para `templateapp`

- Un símbolo `derived` toma otro símbolo (`valueSource`) y le aplica una forma (`valueTransform`); acepta `replaces` y `fileRename` ([FUENTE: Reference-for-template.json.md:308-318](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reference-for-template.json.md?plain=1#L308-L318)).
- `valueTransform` puede nombrar una forma de fábrica sin declararla (`kebabCase`, `lowerCaseInvariant`, `safe_name`…), porque el motor registra todas con su identificador ([FUENTE: TemplateConfigModel.cs:523-535](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/ConfigModel/TemplateConfigModel.cs#L523-L535)). Las que necesitan parámetros (`replace`, `chain`) se declaran en `forms` ([FUENTE: Value-Forms.md:41-60](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Value-Forms.md?plain=1#L41-L60)).
- `kebabCase` separa palabras con `-` y pasa a minúsculas ([FUENTE: KebabCaseValueFormFactory.cs:22](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/ValueForms/KebabCaseValueFormFactory.cs#L22)).

Medí tres variantes. En todas, el derivado le ganó a la forma en minúsculas del nombre, tanto declarado antes como después de otro símbolo, en tres corridas seguidas [MEDIDO]:

| `valueTransform` | `Acme.Shop` | `My-App` | `Contoso.Order_Management` |
|---|---|---|---|
| sin derivado (lo que hace el motor solo) | `acme.shop` | `my_app` | — |
| `kebabCase` | `acme-shop` | `my-app` | — |
| `chain` de `lowerCaseInvariant` + `replace` de `[^a-z0-9]` por `""` | `acmeshop` | `myapp` | `contosoordermanagement` |

Con `"fileRename": "templateapp"`, un archivo `templateapp.lower.txt` pasó a `acmeshop.lower.txt` [MEDIDO]. El repo no tiene archivos con `templateapp` en minúsculas en el nombre [CÓDIGO: `git ls-files`].

### 1.4 Qué valor sirve en cada lugar donde aparece `templateapp`

El repo usa `templateapp` como base de datos y usuario de RabbitMQ (`compose.yaml:6`, `.env.example:2,6`), ruta (`/var/lib/templateapp`, `backend/Hosts/Monolith/Dockerfile:11`), `service.name` (`"templateapp-api"`, `backend/Hosts/Monolith/Program.cs:16`), prefijo de métricas y etiquetas (`templateapp.outbox.type`, `OutboxMetrics.cs:8`), cabeceras de mensajes (`MessageHeaders.cs:5`), `UserSecretsId` (`TemplateApp.csproj:8`) y base de tests (`templateapp_tests`, `PostgresFixture.cs:27`) [CÓDIGO].

| Lugar | Regla | `acme.shop` | `acme-shop` | `acmeshop` |
|---|---|---|---|---|
| Base de PostgreSQL | Sin comillas: letras, dígitos, `_` y `$`, empieza con letra o `_`; con comillas, cualquier carácter ([FUENTE](https://www.postgresql.org/docs/current/sql-syntax-lexical.html#SQL-SYNTAX-IDENTIFIERS)) | solo con comillas | solo con comillas | sí |
| Nombre de métrica OTel | `ALPHA 0*254("_" / "." / "-" / "/" / ALPHA / DIGIT)` ([FUENTE](https://github.com/open-telemetry/opentelemetry-specification/blob/main/specification/metrics/api.md#instrument-name-syntax)) | válido, pero el punto agrega un nivel de namespace ([FUENTE: naming](https://opentelemetry.io/docs/specs/semconv/general/naming/)) | válido | válido |
| Prometheus (receptor OTLP) | Por defecto `UnderscoreEscapingWithSuffixes`: puntos y otros caracteres pasan a `_` ([FUENTE](https://prometheus.io/docs/guides/opentelemetry/)) | `acme_shop_…` | `acme_shop_…` | `acmeshop_…` |
| Proyecto de Compose | Minúsculas, dígitos, `-` y `_`, empieza con letra o dígito ([FUENTE](https://docs.docker.com/compose/how-tos/project-name/)) | — | — | Compose 5.4.0 normaliza una carpeta `Acme.Shop` (y `name: acme.shop`) a `acmeshop` [MEDIDO] |
| Ruta, usuario de RabbitMQ, `UserSecretsId`, cabecera AMQP | Texto libre en la práctica [INFERENCIA] | sí | sí | sí |

- `compose.yaml` no tiene `name:`. El nombre del proyecto de Compose sale de la carpeta, no de `templateapp` [CÓDIGO compose.yaml]. Lo medí igual porque muestra qué normalización usa la herramienta.
- Las reglas de Prometheus que viajan filtran por `job=~"templateapp-api|templateapp-tasks"` [CÓDIGO deploy/prometheus/rules/slo-api.rules.yml:7]. Ese `job` sale de `service.name`, así que se renombra junto con `Program.cs` [INFERENCIA]. Ningún archivo que viaja usa la forma Prometheus `templateapp_…` de una métrica propia [CÓDIGO: `git grep "templateapp_[a-z]"` fuera de `docs/evolucion` solo da `templateapp_tests`].
- Caso borde: un nombre que empieza con dígito (`-n 1Shop`) da `1shop`, que no vale como nombre de métrica OTel ni como base sin comillas [INFERENCIA, por las dos reglas de la tabla].

## 2. Qué archivos viajan

### 2.1 `exclude` y sus valores por defecto

- Por defecto, `exclude` vale `**/[Bb]in/**`, `**/[Oo]bj/**`, `.template.config/**/*`, `**/*.filelist`, `**/*.user`, `**/*.lock.json`, y `copyOnly` vale `**/node_modules/**/*` ([FUENTE: Reference-for-template.json.md:86-87](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reference-for-template.json.md?plain=1#L86-L87)). En el código, `.template.config` figura como `**/.template.config/**` ([FUENTE: RunnableProjectConfig.cs:30-40](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/RunnableProjectConfig.cs#L30-L40)).
- Los valores por defecto solo se usan si la lista está vacía ([FUENTE: RunnableProjectConfig.cs:259-262](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/RunnableProjectConfig.cs#L257-L262)). Con `"exclude": ["frontend/**", "docs/lab/**"]` se copiaron `bin/Debug/TemplateApp.dll` (renombrado a `Acme.Shop.dll`), `obj/project.assets.json` y `.template.config/template.json` [MEDIDO]. Hay que repetirlos.
- Un `exclude` de un solo elemento que es la ruta de un archivo existente se lee como lista desde ese archivo ([FUENTE: RunnableProjectConfig.cs:252-278](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/RunnableProjectConfig.cs#L252-L278)).

### 2.2 Globs y modificadores [MEDIDO]

- Los patrones son relativos a la raíz del template. `README.md` excluye solo el de la raíz (`sub/README.md` viajó). `frontend/**` excluye la carpeta entera, `node_modules` incluido. `docs/**` excluye todo `docs/`.
- `sources[].modifiers[]` agrega `include`, `exclude`, `copyOnly` y `rename`. El motor evalúa primero los modificadores (del último al primero) y al final la lista principal; el primero que da `Exclude` o `Include` decide ([FUENTE: FileSourceHierarchicalPathMatcher.cs:40-45 y 63-95](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/FileSourceHierarchicalPathMatcher.cs#L40-L95)). Consecuencia medida: con `exclude: ["docs/**"]` y un modificador `include: ["docs/adr/**"]`, viajó `docs/adr/0001.md` y nada más de `docs/` [MEDIDO]. Sirve como lista blanca. Jason Taylor usa el mismo mecanismo para sus `appsettings.*.json` ([FUENTE: template.json:360-372 y 425-451](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.template.config/template.json#L360-L451)).
- La doc marca `condition` como obligatoria en un modificador ([FUENTE: Reference-for-template.json.md:92-98](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reference-for-template.json.md?plain=1#L92-L98)), pero uno sin `condition` (como el `rename` de Ardalis) se aplicó igual [MEDIDO]. La misma tabla no lista `rename` en los modificadores, y el código sí lo lee ([FUENTE: RunnableProjectConfig.cs:546-566](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/RunnableProjectConfig.cs#L546-L566)). Poner `"condition": "true"` evita depender de lo no documentado [INFERENCIA].

### 2.3 `rename` para cambiar un archivo por otro

- `rename` mapea una ruta de la fuente a una de destino; solo el destino se procesa con los valores del usuario ([FUENTE: Reference-for-template.json.md:88](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reference-for-template.json.md?plain=1#L88)).
- **Si el destino ya existe en la fuente, el motor no avisa y gana el archivo que recorre último** [MEDIDO]:
  - `README.template.md` → `README.md`, sin excluir `README.md`: ganó el del template.
  - `a-first.md` → `z-last.md`, sin excluir `z-last.md`: ganó el original. Al regenerar sobre la misma carpeta, `dotnet new` listó `Overwrite z-last.md` dos veces.
  - El orden depende de cómo el sistema de archivos enumera la carpeta ([FUENTE: Orchestrator.cs:140](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Core/Util/Orchestrator.cs#L140)). En Windows fue alfabético [MEDIDO]; en Linux puede ser otro [INFERENCIA].
- **Un archivo dentro de `.template.config/` puede ser la fuente de un `rename`** si un modificador lo vuelve a incluir: con `include: [".template.config/files/**"]`, `rename: {".template.config/files/AGENTS.md": "AGENTS.md"}` y `AGENTS.md` en `exclude`, el proyecto recibió el `AGENTS.md` corto, con el nombre reemplazado, y no recibió `.template.config/template.json` [MEDIDO].

### 2.4 Cómo cambian el README Jason Taylor y Ardalis

- **Ardalis** excluye `README.md` y renombra `README.template.md` a `README.md` ([FUENTE: template.json:32-63](https://github.com/ardalis/CleanArchitecture/blob/7aa766ab5d66110c30641b8023ed573ed63351cb/.template.config/template.json#L32-L63)). Es la forma segura de 2.3.
- **Jason Taylor** renombra `README-template.md` a `README.md` sin excluir `README.md` ([FUENTE: template.json:373-375](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.template.config/template.json#L373-L375)). En su paquete funciona porque el `.nuspec` no empaqueta `README.md` ([FUENTE: CleanArchitecture.nuspec:33](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/CleanArchitecture.nuspec#L33)). Instalado desde la carpeta, como hace su CI, reproduje su caso en Windows y ganó el `README.md` original [MEDIDO].

### 2.5 Dotfiles, `.git` y `.env` desde una carpeta [MEDIDO]

- Instalado desde carpeta, viajan `.github/`, `.agents/`, `.gitignore`, `.env.example` y cualquier archivo que empiece con punto. (El problema de `NoDefaultExcludes` que nombra [template-generico.md](template-generico.md) es del empaquetado en `.nupkg`, no de la instalación desde carpeta.)
- También viajan la carpeta `.git`, el archivo `.git` de un worktree (`gitdir: …`, que apunta al repo del template) y un `.env` con secretos. Ninguno está en los valores por defecto. Ardalis excluye `.git` y `.git/**` ([FUENTE: template.json:35-36](https://github.com/ardalis/CleanArchitecture/blob/7aa766ab5d66110c30641b8023ed573ed63351cb/.template.config/template.json#L35-L36)).
- [INFERENCIA] Con un archivo `.git` copiado, el `git init` que pide T7 en el proyecto temporal operaría sobre el repo del template, no sobre uno nuevo.

### 2.6 Binarios y `copyOnly`

- El motor no distingue binarios: en un PNG con los bytes `TemplateApp templateapp` al final, los cambió por `Acme.Shop acme.shop` [MEDIDO]. El PNG y el `.ico` del repo no contienen el nombre y salieron idénticos (mismo SHA-256) [MEDIDO].
- Un `copyOnly` en un modificador (`"copyOnly": ["**/*.png"]`) dejó el PNG de prueba intacto [MEDIDO]. Ardalis marca así `*.png`, `*.ico`, `*.jpg`, `*.dll`, `*.ps1` ([FUENTE: template.json:53-57](https://github.com/ardalis/CleanArchitecture/blob/7aa766ab5d66110c30641b8023ed573ed63351cb/.template.config/template.json#L53-L57)).
- `copyOnly` también apaga el procesamiento de condiciones de un archivo entero ([FUENTE: Conditional-processing-and-comment-syntax.md:253-275](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Conditional-processing-and-comment-syntax.md?plain=1#L253-L275)). Ojo: un archivo `copyOnly` tampoco recibe el reemplazo del nombre. Un `.mjs` con `templateapp` marcado `copyOnly` quedaría con `templateapp` y el control de restos fallaría [INFERENCIA, por la definición de `copyOnly`].

### 2.7 Cualquier `template.json` se lee como template

- Al instalar, el motor busca archivos llamados `template.json` en todas las subcarpetas, no solo en `.template.config/` ([FUENTE: RunnableProjectGenerator.cs:338](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/RunnableProjectGenerator.cs#L338)).
- Un `deploy/template.json` cualquiera dio `Error: Failed to load template … 'identity' is missing` en cada instalación y en cada `dotnet new`, aunque el template bueno se instaló y generó igual [MEDIDO]. El repo no versiona ningún `template.json` [CÓDIGO: `git ls-files`].

## 3. El parámetro obligatorio `--origen` [MEDIDO salvo donde se indica]

- Un símbolo `parameter` con `isRequired: true` hace fallar la validación si el usuario no da el valor, aunque tenga `defaultValue` ([FUENTE: Reference-for-template.json.md:184-189](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reference-for-template.json.md?plain=1#L184-L189)).
- `dotnet new` arma el alias largo con `--` más el nombre del símbolo y el corto con su primera letra; si choca, alarga el corto ([FUENTE: Reserved-Aliases.md:1-16](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reserved-Aliases.md?plain=1#L1-L16)). Los alias distinguen mayúsculas. Medido: `dotnet new fstr -h` muestra `-or, --origen <origen>`, `Required: *true*`, porque `-o` ya es `--output`.
- Sin `--origen`: `Missing mandatory option(s) for the template 'fst research': '--origen'.`, código de salida 102, y no crea la carpeta. Con `--origen abc123`: código 0.
- El valor se escribe con `replaces`: un archivo con solo el marcador `__FST_ORIGEN__` salió con `abc123`, y el mismo marcador dentro de un README también se reemplazó.
- La tabla de `parameter` no tiene una propiedad para validar el formato del valor (por ejemplo, 40 caracteres hexadecimales) ([FUENTE: Reference-for-template.json.md:176-196](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reference-for-template.json.md?plain=1#L176-L196)). Esa validación queda para el CI o para `tools/Molde inicializar` (T8) [INFERENCIA].

## 4. Cómo prueba Jason Taylor su template en CI

Archivos leídos en `main` el 2026-11-28 (commit `f7f9771`):

- [`.github/workflows/test-templates.yml`](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.github/workflows/test-templates.yml) corre en cada push a `main` y a mano (`workflow_dispatch`).
- Matriz de 18 combinaciones: `framework` (`net10.0`, `net11.0`) × `client-framework` (`angular`, `react`, `none`) × `database` (`sqlite`, `sqlserver`, `postgresql`), con `fail-fast: false` ([L16-L21](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.github/workflows/test-templates.yml#L16-L21)).
- Pasos: checkout; instala solo el SDK del job con `dotnet-install.sh`; Node y caché de npm si hay cliente; caché de NuGet; `dotnet new install .` ([L62](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.github/workflows/test-templates.yml#L62)); `dotnet new ca-sln --framework … --client-framework … --database … --name CleanArchitecture --output generated --no-update-check` ([L64-L72](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.github/workflows/test-templates.yml#L64-L72)); `dotnet build --configuration Release` en `generated`; `npm ci` y `npm run build` del cliente; navegadores de Playwright; `dotnet test --no-build --configuration Release` ([L74-L92](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.github/workflows/test-templates.yml#L74-L92)).
- No hay ningún paso que busque restos del `sourceName`, y `--name CleanArchitecture` es igual a su `"sourceName": "CleanArchitecture"` ([template.json:25](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.template.config/template.json#L25)). [INFERENCIA] Su CI no ejercita el renombre; un nombre con punto, como pide T7, sí lo hace.
- Su `template.json` raíz: `identity` `Clean.Architecture.Solution.CSharp`, `groupIdentity`, `shortName` `ca-sln`, `preferNameDirectory: true`, puertos generados, constantes (`caRepositoryUrl`) escritas con `replaces`, y un `exclude` propio que **no** repite `**/[Bb]in/**` ni `**/[Oo]bj/**` ([L18-L26 y L360-L372](https://github.com/jasontaylordev/CleanArchitecture/blob/f7f977156ccfbea21f5789863acb74bb79c01273/.template.config/template.json#L18-L372)). Le alcanza porque su CI instala desde un checkout limpio y su `.nuspec` excluye `bin` y `obj` al empaquetar [INFERENCIA].

## 5. Instalar desde la carpeta [MEDIDO salvo donde se indica]

- Instalar de nuevo la misma carpeta: `… is already installed. To reinstall the same version of the template package, use '--force' option`, código 106. La doc: "If the argument is a PATH and it's already installed, it won't be reinstalled" ([FUENTE: dotnet new install](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-new-install)).
- Con `--force`: desinstala y vuelve a instalar, código 0. La doc describe `--force` como permitir que un paquete pise a otro de otra fuente ([misma fuente](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-new-install)).
- `dotnet new uninstall` sin argumento lista lo instalado con su comando de desinstalación. `dotnet new uninstall <ruta>` desinstala por ruta, código 0 ([FUENTE: dotnet new uninstall](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-new-uninstall)). Después, `dotnet new list fstr` da código 103.
- La instalación desde carpeta lee los archivos en el lugar: un cambio en la fuente se ve sin reinstalar (medido en [template-molde-versionado.md](template-molde-versionado.md)).
- `identity` es "A unique name for this template". Si dos templates instalados comparten `shortName` y no comparten `groupIdentity`, no se puede usar ninguno hasta desinstalar uno ([FUENTE: Reference-for-template.json.md:36-42](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reference-for-template.json.md?plain=1#L36-L42)). En esta máquina, `dotnet new list fst` no encontró ningún template con ese nombre corto. No revisé NuGet.
- `preferNameDirectory: true` con `-n Acme.Shop` y sin `-o` creó la carpeta `Acme.Shop` ([FUENTE: Reference-for-template.json.md:496](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Reference-for-template.json.md?plain=1#L496)). Sin `-n` ni `-o`, usó la carpeta actual como nombre (`Acme.Mall`) ([FUENTE: dotnet new](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-new)). Generar sobre una carpeta con archivos: lista los `Overwrite`, pide `--force` y sale con 73.
- **`bin`, `obj` y `node_modules` cuestan aunque estén excluidos.** El motor recorre todos los archivos de la carpeta y recién después aplica `include` y `exclude` ([FUENTE: Orchestrator.cs:140-160](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Core/Util/Orchestrator.cs#L140-L160)). Medido con un archivo `.cs` más 30 000 archivos en `frontend/node_modules`:

| Caso | Instalar | Crear el proyecto |
|---|---|---|
| Sin `node_modules` | 389 ms | 307-311 ms |
| `node_modules` excluido con `frontend/**` | 383 ms | 11,1-11,4 s |
| `node_modules` no excluido (queda `copyOnly`) | — | 24,9 s, copia 30 000 archivos sin reemplazar el nombre |

- La copia del repo hecha con `git archive` (1128 archivos) generó en 1,3-1,8 s [MEDIDO].
- `--debug:custom-hive` sigue oculta (`Hidden = true`) ([FUENTE: NewCommandDefinition.cs:46-49](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/Cli/Microsoft.DotNet.Cli.Definitions/Commands/New/NewCommandDefinition.cs#L46-L49)).

## 6. Sintaxis que el motor interpreta

- El motor procesa condiciones según la extensión: `.cs` con `#if`; `.js` y `.ts` con `//#if`; `.yml`, `.yaml`, `.sh`, `.ps1`, `Dockerfile`, `.gitignore`, `.editorconfig`, `nginx.conf` con `#if`; `.md` y otros XML con `<!--#if`; proyectos MSBuild con `<!--#if` y además el atributo `Condition`; el resto (por ejemplo `.mjs`) con `//#if` ([FUENTE: Conditional-processing-and-comment-syntax.md](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Conditional-processing-and-comment-syntax.md)).
- "Template engine attempts to process all conditional statements in language files" ([FUENTE: L254](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Conditional-processing-and-comment-syntax.md?plain=1#L254)). Para no procesar se usa `copyOnly` en el archivo o `//-:cnd:noEmit` … `//+:cnd:noEmit` en un tramo ([FUENTE: L256-L300](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Conditional-processing-and-comment-syntax.md?plain=1#L256-L300)).

Medido sobre los archivos de prueba [MEDIDO]:

| Archivo | Contenido | Resultado |
|---|---|---|
| `.cs` | `#if DEBUG … #else … #endif` | **Se borró la rama `DEBUG`** y quedó solo la del `#else`, sin las directivas |
| `.yml` | `${{ github.workflow }}`, `${{ github.sha }}` | intacto |
| `.yml` | `# if the build fails…` (comentario con espacio) | intacto |
| `.yml` | `#if (false)` … `#endif` | se borró el bloque |
| `Dune.props` (copia real) | `Condition="'$(DuneApplies)' == 'true'"` y `$([MSBuild]::…)` | intacto |
| `.csproj` | `$(MSBuildProjectDirectory)` | intacto |
| `Dockerfile`, `compose.yaml` | `http://+:8080` | intacto (los interruptores son `//+:cnd`, `//+:repl`… exactos ([FUENTE: FlagsConfig.cs](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/src/TemplateEngine/Microsoft.TemplateEngine.Orchestrator.RunnableProjects/OperationConfig/FlagsConfig.cs))) |
| `.mjs` | `'templateapp.tasks.created'`, regex | solo cambió el nombre |
| `.md` | `` `<!--#if (A && B) -->` `` citado como código | **la generación falló**: `Error while processing file /one.md`, `Object reference not set to an instance of an object`, código 100 |
| `.md` | `#if DEBUG` dentro de un bloque de código | intacto (en `.md` solo cuenta `<!--#if`) |

- El fallo del `.md` pasó con el repo real: `docs/evolucion/investigacion/template-generico.md:97` cita esa sintaxis, y la generación salió con 100 dejando 395 archivos escritos en la carpeta de salida [MEDIDO]. El código 100 es "Instantiation Failed - Processing issues" ([FUENTE: Exit-Codes.md:73](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Exit-Codes.md?plain=1#L73)). No encontré un issue abierto para ese caso.
- En el repo hoy no hay `#if` en `.cs`, ni `#if`/`#endif` en `.yml`, `.sh`, `Dockerfile` o `.gitignore`, ni `//#if` o `<!--#if` fuera de `docs/evolucion/` [CÓDIGO: `git grep`]. Las únicas `Condition` de MSBuild están en `dune/Dune.props` y salieron intactas [MEDIDO].

## 7. Prueba sobre el repo real [MEDIDO]

Copia de `fcd57bc` con `git archive`, más un `template.json` con `sourceName`, el derivado `acmeshop`, `--origen` y `exclude` con los valores por defecto, `.git` y `docs/evolucion/**`. Esto **no** es la lista de exclusiones de T7: Tasks, Projects y el frontend siguen adentro.

- `dotnet new … -n Acme.Shop --origen deadbeef`: código 0, 1071 archivos, 1,8 s.
- `grep -r -i -l templateapp` y `find -iname "*templateapp*"` sobre la salida: cero resultados.
- Comparé cada archivo generado con su fuente después de aplicar solo `TemplateApp`→`Acme.Shop`, `templateapp`→`acmeshop` y `__FST_ORIGEN__`→`deadbeef`: los 1071 coinciden byte a byte (los finales de línea incluidos). El motor no cambió nada más.
- `dotnet build Acme.Shop.slnx -c Release`: 0 errores, 1202 advertencias. La copia sin renombrar da las mismas 1202 advertencias. No corrí tests, Dune por separado ni gates de Node.

## Qué aplica a este repo

Recomendaciones para `.template.config/template.json`, dentro del alcance de T7.

**Identidad.**

- `"identity": "FullStackTemplate.Fst"`, `"shortName": "fst"`, `"tags": { "language": "C#", "type": "project" }`, `"preferNameDirectory": true`. Sin `groupIdentity`: hay un solo template [INFERENCIA].
- `"sourceName": "TemplateApp"`. No vale la pena cambiarlo a algo como `Template.1` (lo que recomienda la doc): con nombres de letras y puntos, `identity` y `safe_namespace` coinciden y el resultado es estable [MEDIDO, 1.2].
- Un derivado `safe_namespace` con `"fileRename": "TemplateApp"`, como Ardalis, para que un nombre con guion (`My-App`) no deje la solución apuntando a archivos que no existen [MEDIDO, 1.2]. Con `Acme.Shop` no cambia nada.

**`templateapp`.**

- Un derivado `nombreMinusculas` con `"valueTransform"` igual a un `chain` de `lowerCaseInvariant` y un `replace` de `[^a-z0-9]` por `""`, `"replaces": "templateapp"` y `"fileRename": "templateapp"`. Para `Acme.Shop` produce **`acmeshop`** [MEDIDO, 1.3].
- Por qué `acmeshop` y no lo que da el motor solo (`acme.shop`):
  - repite la regla que el repo ya usa (`TemplateApp` → `templateapp`, sin separador);
  - vale como base de PostgreSQL sin comillas, como prefijo de métrica OTel y en Prometheus sin cambios;
  - coincide con el nombre que Compose le da a la carpeta `Acme.Shop` [MEDIDO];
  - `acme.shop` necesita comillas como base y agrega un nivel de namespace a cada métrica (`acme.shop.outbox.pending`).
- Usar `lowerCaseInvariant`, no `lowerCase`: `lowerCase` usa "the casing rules of the current culture" ([FUENTE: Value-Forms.md:71-84](https://github.com/dotnet/sdk/blob/6cb3a052c15e1428f1de03acc08c341fe14ea907/documentation/TemplateEngine/Value-Forms.md?plain=1#L71-L84)). [INFERENCIA, sin probar] En una máquina con cultura turca, la `I` de `-n Inventory` pasaría a `ı` (i sin punto), y el `replace` de `[^a-z0-9]` la borraría: `nventory`.
- Alternativa: `lower_safe_name` (`acme_shop`). Gana: conserva el límite entre palabras y es una forma de fábrica, sin `forms` propios. Pierde: no coincide con el proyecto de Compose y mezcla `_` y `-` en `acme_shop-api`.
- Límite: el nombre tiene que empezar con letra (ver 1.4). [INFERENCIA] Conviene decirlo en el README que viaja.

**`--origen`.**

- `"origen": { "type": "parameter", "datatype": "string", "isRequired": true, "replaces": "__FST_ORIGEN__" }` [MEDIDO, 3].
- El marcador va en un solo archivo propio, que T8 lee. Ese marcador no puede aparecer en ningún otro archivo que viaja, porque `replaces` lo cambia en todos [MEDIDO].
- El job de CI pasa `--origen ${{ github.sha }}` y comprueba que el archivo tenga ese sha.

**`sources`.**

- `exclude` repite los seis valores por defecto [MEDIDO, 2.1] y agrega:
  - `.git` y `.git/**`: en un worktree, `.git` es un archivo [MEDIDO, 2.5];
  - archivos locales que `.gitignore` ya ignora pero que una instalación desde carpeta copiaría: `**/.env`, `**/appsettings.Local.json`, `**/node_modules/**`, `**/artifacts/**`, `otel-export/**`, `**/TestResults/**`, `.vs/**` [MEDIDO para `.env`; los demás por la misma regla];
  - lo que T7 deja afuera: `frontend/**`, `backend/Features/Tasks/**`, `backend/Features/Projects/**`, `backend/Hosts/Tasks/**`;
  - `docs/**`, y un modificador `include` con la lista blanca de docs que viajan (`docs/conventions.md`, `docs/piramide-invertida.md`, `docs/adr/**`) [MEDIDO, 2.2]. Así `docs/evolucion/`, que además rompe la generación, nunca entra por descuido [MEDIDO, 6].
- Los archivos que reemplazan a los del laboratorio (`AGENTS.md` corto, `architecture.md` genérico, `decisions.tsv` vacío, README) van en `.template.config/files/`, con un modificador `include: [".template.config/files/**"]`, un `rename` a su destino y el original en `exclude` [MEDIDO, 2.3]. La otra forma es la de Ardalis (`README.template.md` junto al original). Gana: el archivo queda a la vista. Pierde: la raíz del repo tiene dos README. En los dos casos el original **tiene que** estar en `exclude`.
- `"modifiers": [{ "condition": "true", "copyOnly": ["**/*.png", "**/*.ico"] }]` para los binarios [MEDIDO, 2.6]. No marcar `copyOnly` ningún archivo de texto que contenga `TemplateApp` o `templateapp`.
- Fuera de lo que investigué, quedan para el paso: si viajan `.agents/`, `.claude/`, `.mcp.json`, `skills-lock.json`, `CLAUDE.md`, `CONTEXT.md`, `backend/AGENTS.md`, `docs/agents/`, `docs/operacion/`, `docs/desarrollo.md` y `docs/verificacion.md`. `.agents/skills/verify-template` y `dune/gates/check-frontend.mjs` cargan cosas de `frontend/` [CÓDIGO dune/gates/check-frontend.mjs:7].

**El job de CI.**

- Instala desde el checkout limpio (`dotnet new install .`), como Jason Taylor. No hay `node_modules`, `bin` ni `obj`, así que generar tarda segundos [MEDIDO, 5].
- Instalar desde la copia de trabajo de un desarrollador arrastra todo lo no versionado (`.env`, `node_modules`, `bin`, `obj`). Para probar a mano, instalar desde un `git archive` o un worktree limpio [INFERENCIA].
- Genera con `-n Acme.Shop -o <temporal>/Acme.Shop --origen ${{ github.sha }}`. El nombre con punto ejercita el renombre, cosa que el CI de Jason Taylor no hace.
- El control de restos usa `grep -r -i` sobre el contenido y `find -iname` sobre los nombres. Con `-i` cubre cualquier mayúscula, incluso las que `sourceName` no reemplaza [MEDIDO, 7].
- [INFERENCIA] Un control más vale la pena: comparar cada archivo generado con su fuente después de aplicar solo los reemplazos del nombre (lo de la sección 7). Detecta lo que el motor cambie por su cuenta: un `#if DEBUG` futuro en un `.cs`, o un `<!--#if` en un doc que viaja. Hoy da cero diferencias.
- Si un `dotnet new` falla a mitad (código 100), la carpeta de salida queda con archivos sueltos [MEDIDO]. El job tiene que crearla vacía en cada corrida.

## Lo que no comprobé

- No corrí tests, Dune por separado ni los gates de Node sobre el proyecto generado; solo `dotnet build`.
- No probé `docker compose up` con `POSTGRES_DB=acmeshop` ni con `acme.shop`; la validez sale de la doc de PostgreSQL.
- Todo lo medido fue en Windows (NTFS). En Linux, el orden en que el motor recorre los archivos puede cambiar quién gana en un choque de `rename`.
- No busqué en NuGet si otro paquete usa el nombre corto `fst`.
- No armé el `template.json` completo de T7 ni probé sus exclusiones de Tasks, Projects y el frontend: eso es el paso.
