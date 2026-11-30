# Paso T9: docs que viajan y skill (investigación)

- Fecha: 2026-11-30.
- Estado: **Listo** como investigación. Hay cuatro choques con el repo (sección 6). Ninguno es entre dos docs del repo, así que la regla 10 no obliga a frenar. La recomendación **no pide librerías nuevas**: el gate usa solo Node y `git`, como los gates que ya existen.
- Alcance: el paso T9 de `docs/evolucion/plan.md` (Fase T). Dónde vive la skill para que la carguen Claude Code y Codex, cómo se escribe, cómo se detecta una ruta en Markdown, y cómo se fija un link al sha de origen.
- Base: `main` en `25884e7`. Node 26.7.0 en el CI `[CÓDIGO .github/workflows/ci.yml:189]`; `dune/package.json` trae `@angular/compiler`, `postcss`, `typescript` y `yaml`, sin ningún parser de Markdown `[CÓDIGO dune/package.json:5-10]`.
- Ya decidido, no se reabre: extraer un servicio es un procedimiento documentado en la skill, con Tasks de este repo como caso real (`docs/decisions.tsv:598`); Auth y Users son el ejemplo vivo de cada patrón (`docs/decisions.tsv:600`); un gate falla si un doc que viaja nombra una ruta que no existe en el proyecto generado (`docs/decisions.tsv:607`).

**Cómo leer las marcas:**
- `[CÓDIGO archivo:línea]`: lo leí en el repo, en `25884e7`.
- `[FUENTE]`: lo leí en un documento primario, con su link. pstack está fijado al commit `8377190` de `cursor/plugins`.
- `[MEDIDO]`: lo corrí en esta máquina (Windows, git 2.55.0).
- `[INFERENCIA]`: deducción mía, sin fuente y sin medir.

**Palabras que uso:**
- **Doc que viaja**: un Markdown que llega al proyecto creado con `dotnet new fst`.
- **Ruta nombrada**: un texto de un doc que nombra un archivo o una carpeta: el destino de un link o una ruta dentro de código en línea.
- **Link fijado** (= permalink): un link a GitHub con el sha de un commit en lugar de una rama.
- **Falso positivo**: el gate marca una ruta que está bien.

---

## 1. Dónde vive la skill y cómo se escribe

### 1.1 Dónde la busca cada herramienta

**Claude Code.**
- Carga las skills del proyecto de `.claude/skills/<skill-name>/SKILL.md` ([FUENTE: Claude Code, Where skills live](https://code.claude.com/docs/en/skills#where-skills-live)).
- Las busca "en el directorio donde lo arrancás y en cada directorio padre hasta la raíz del repositorio" ([FUENTE: Discovery from parent and nested directories](https://code.claude.com/docs/en/skills#discovery-from-parent-and-nested-directories)).
- Una entrada de `<skill-name>` "puede ser un symlink a un directorio en otra parte del disco" ([FUENTE: Where skills live](https://code.claude.com/docs/en/skills#where-skills-live)).
- Ni la página de skills ni la de memoria nombran `.agents/skills`. La de memoria dice que Claude no lee instrucciones de "nada bajo un directorio `.agents/`" ([FUENTE: When Claude Code reads AGENTS.md](https://code.claude.com/docs/en/memory#when-claude-code-reads-agentsmd)).

**Codex.**
- "Codex recorre `.agents/skills` en cada directorio desde el directorio de trabajo hasta la raíz del repositorio" ([FUENTE: Build skills, Where Codex loads local skills](https://learn.chatgpt.com/docs/build-skills#where-codex-loads-local-skills); `developers.openai.com/codex/skills` redirige ahí).
- Las skills del usuario van en `$HOME/.agents/skills` ([FUENTE: misma sección](https://learn.chatgpt.com/docs/build-skills#where-codex-loads-local-skills)).
- "Codex soporta carpetas de skills que son symlinks y sigue el destino" ([FUENTE: misma sección](https://learn.chatgpt.com/docs/build-skills#where-codex-loads-local-skills)).
- La página no nombra `.claude/skills`.

**Conclusión.** Cada herramienta lee una sola carpeta, y no es la misma. Para que las dos carguen la skill, tiene que estar en `.agents/skills/agregar-feature/` y en `.claude/skills/agregar-feature/`.

### 1.2 Una copia o dos

- **Symlink.** Las dos herramientas lo siguen. En Windows es frágil:
  - Claude Code avisa que crear un symlink "necesita privilegios de Administrador o Developer Mode" y recomienda otra vía ([FUENTE: Share one file with other coding tools](https://code.claude.com/docs/en/memory#share-one-file-with-other-coding-tools)).
  - Esta copia del repo tiene `core.symlinks = false` `[MEDIDO: git config core.symlinks]`. [INFERENCIA] Con ese valor, git escribe el symlink como un archivo de texto con la ruta adentro, y la herramienta no encuentra un `SKILL.md`.
  - [INFERENCIA] No sé si `dotnet new` copia un symlink como symlink. No lo medí.
- **Dos copias iguales.** Es lo que el repo ya hace con `angular-developer`, `angular-new-app` y `excalidraw-diagram` `[CÓDIGO docs/decisions.tsv:44, :593]`. Comprobé que hoy son iguales byte a byte `[MEDIDO: diff -rq .agents/skills/excalidraw-diagram .claude/skills/excalidraw-diagram, sin salida]`. Pero nada lo vigila: `verify-template` está solo en `.agents/skills` `[MEDIDO: git ls-files .claude .agents]`, y un agente de Claude Code no la ve.

**Recomendación:** dos copias, y el mismo gate de T9 falla si difieren. El mensaje nombra los dos archivos y el comando que copia uno sobre el otro. Es el concepto de T2 ("lo derivado no se escribe a mano") aplicado con un chequeo, porque no hay generador.

### 1.3 Cómo se escribe una skill

**Frontmatter.**
- El estándar abierto que adoptan las dos herramientas exige `name` y `description` ([FUENTE: Agent Skills, specification](https://agentskills.io/specification); Codex: "El `SKILL.md` debe incluir `name` y `description`", [FUENTE: Build skills, Create a skill](https://learn.chatgpt.com/docs/build-skills#create-a-skill)).
- `name`: de 1 a 64 caracteres, solo `a-z`, `0-9` y guiones, sin guion al principio, al final ni doble, y "debe coincidir con el nombre de la carpeta" ([FUENTE: specification, name](https://agentskills.io/specification)). Anthropic agrega que no puede contener `anthropic` ni `claude` ([FUENTE: Skill structure](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/overview#skill-structure)). `agregar-feature` cumple.
- `description`: de 1 a 1024 caracteres; dice qué hace la skill y cuándo usarla ([FUENTE: specification, description](https://agentskills.io/specification)). Anthropic pide escribirla "siempre en tercera persona" ([FUENTE: Writing effective descriptions](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#writing-effective-descriptions)).
- Fuera de Claude Code solo valen `name`, `description`, `license`, `compatibility`, `metadata` y `allowed-tools` ([FUENTE: specification](https://agentskills.io/specification)). [INFERENCIA] La skill que viaja usa solo `name` y `description`, así sirve igual a las dos herramientas.

**Tamaño y progressive disclosure** (= cargar el detalle solo cuando hace falta, nivel 4 de [piramide-invertida.md](../../piramide-invertida.md)).
- Al arrancar, el agente carga solo `name` y `description`; el cuerpo entra cuando la skill se usa ([FUENTE: How skills work](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/overview#how-skills-work)).
- "Mantené el `SKILL.md` principal por debajo de 500 líneas"; instrucciones de menos de 5000 tokens ([FUENTE: specification, Progressive disclosure](https://agentskills.io/specification)).
- El detalle va en archivos aparte, "a un solo nivel de profundidad desde `SKILL.md`", con rutas relativas a la carpeta de la skill ([FUENTE: specification, File references](https://agentskills.io/specification); [FUENTE: Avoid deeply nested references](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#avoid-deeply-nested-references)).
- Un archivo de referencia de más de 100 líneas lleva un índice arriba ([FUENTE: misma sección](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#avoid-deeply-nested-references)).

**Redacción** (Anthropic y pstack coinciden).
- "La ventana de contexto es un bien común": cada línea compite con el resto ([FUENTE: Concise is key](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#concise-is-key)).
- Un solo término por concepto ([FUENTE: Use consistent terminology](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#use-consistent-terminology)); pstack: "Llamá a cada cosa por un solo nombre, en todas partes" ([FUENTE: technical-writing L62](https://github.com/cursor/plugins/blob/837719080ab799afe01f1ed142f0feb64a6302bf/pstack/skills/technical-writing/SKILL.md#L62)).
- Barras `/` en las rutas, también en Windows ([FUENTE: Avoid Windows-style paths](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#avoid-windows-style-paths)).
- Sin datos que vencen ([FUENTE: Avoid time-sensitive information](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#avoid-time-sensitive-information)).
- Grados de libertad: un comando exacto cuando el paso es frágil, texto cuando hace falta criterio ([FUENTE: Set appropriate degrees of freedom](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#set-appropriate-degrees-of-freedom)). En T9, `tools/Molde` es el comando exacto; el dominio, los eventos y el dueño de los datos son el criterio.
- pstack: "Escribí el nombre real del símbolo, archivo, flag o comando", "escribí rutas reales" y hacé que cada afirmación de conteo o de árbol "sea cierta en el commit que la agrega" ([FUENTE: technical-writing L14, L70](https://github.com/cursor/plugins/blob/837719080ab799afe01f1ed142f0feb64a6302bf/pstack/skills/technical-writing/SKILL.md#L14)). El gate de T9 hace ejecutable esa última regla.
- pstack supone que el agente "ve solo los archivos que abrió, copia el ejemplo más cercano y toma el camino más corto que compila", y deja los docs "para decisiones de criterio", porque "nada falla cuando un agente los saltea" ([FUENTE: correct L11, L22](https://github.com/cursor/plugins/blob/837719080ab799afe01f1ed142f0feb64a6302bf/pstack/skills/correct/SKILL.md#L11)). [INFERENCIA] Por eso la skill apunta a un archivo real de Auth o Users por patrón: el agente copia el ejemplo más cercano, y así el más cercano es el correcto.
- Anthropic recomienda escribir evaluaciones antes que la documentación larga ([FUENTE: Build evaluations first](https://platform.claude.com/docs/en/agents-and-tools/agent-skills/best-practices#build-evaluations-first)). [INFERENCIA] En T9 la evaluación real ya existe: el job de T7 genera piezas con el molde y las compila. Una evaluación de la skill con un agente queda fuera del paso.

### 1.4 AGENTS.md y CLAUDE.md

- AGENTS.md es Markdown sin campos obligatorios ([FUENTE: agents.md, FAQ](https://agents.md/#faq)). Gana el más cercano al archivo editado ([FUENTE: agents.md, How to use](https://agents.md/#how-to-use-agentsmd)).
- Codex deja de sumar archivos al llegar a `project_doc_max_bytes`, 32 KiB por defecto ([FUENTE: Codex, AGENTS.md](https://learn.chatgpt.com/docs/agent-configuration/agents-md)). [INFERENCIA] El AGENTS.md que viaja está muy por debajo; la skill evita que crezca.
- Claude Code lee AGENTS.md solo si no hay un CLAUDE.md, y recomienda "un import `@AGENTS.md` en un `CLAUDE.md` al lado" ([FUENTE: Share one file with other coding tools](https://code.claude.com/docs/en/memory#share-one-file-with-other-coding-tools)). El repo ya hace eso, y su `CLAUDE.md` viaja porque el template no lo excluye `[CÓDIGO CLAUDE.md:1]` `[CÓDIGO .template.config/template.json:135-193]`.
- Claude Code tiene como objetivo "menos de 200 líneas por CLAUDE.md" ([FUENTE: Write effective instructions](https://code.claude.com/docs/en/memory#write-effective-instructions)). El AGENTS.md que viaja tiene 90 `[CÓDIGO .template.config/proyecto/AGENTS.md]`.
- [INFERENCIA] La sección "Agregar piezas" del AGENTS.md que viaja tiene un párrafo largo con el detalle del molde `[CÓDIGO .template.config/proyecto/AGENTS.md:59]`. Con la skill, ese detalle puede pasar a la skill, y AGENTS.md queda con la línea que la nombra. Es progressive disclosure.

---

## 2. Qué lleva la skill

### 2.1 Forma

- `SKILL.md` corto, en este orden:
  1. Correr `tools/Molde` primero, con el subcomando de la pieza (`feature`, `comando`, `query`, `evento`, `contract`, `consumidor`).
  2. Después, el trabajo de criterio: el dominio, qué eventos publica, quién es dueño de cada dato.
  3. Índice patrón → caso real.
- Dos referencias a un nivel: `patrones.md` (el índice con una línea de porqué por patrón) y `extraer-servicio.md` (el procedimiento).
- [INFERENCIA] La skill no repite lo que el molde o Dune ya hacen cumplir, por el nivel 4 de la pirámide: "Evitá acumular instrucciones que simplemente describen errores que podrían detectarse automáticamente" `[CÓDIGO docs/piramide-invertida.md:131]`.

### 2.2 Índice patrón → caso real (candidatos; el paso los confirma)

| Patrón | Caso en el proyecto generado |
|---|---|
| Comando | `backend/Features/Users/UpdateProfile/` `[CÓDIGO]` |
| Query | `backend/Features/Users/GetUser/` |
| Publicar eventos | `backend/Features/Auth/PublishAuthEvents/AuthEventPublisher.cs` |
| Contract | `backend/Features/Auth/Contracts/AccountDeletedInfo.cs` |
| Consumidor | `backend/Features/Auth/DecideAccountClosure/` (registrado en `AuthFeature.cs:38`) |
| Saga | `backend/Features/Users/OrchestrateAccountClosure/` (registrada en `UsersFeature.cs:36-39`) |
| Permisos | `backend/Features/Users/Access/` |

Solo en el repo del template, con link fijado (sección 4):
- Proyección: `backend/Features/Projects/TaskCountersProjection.cs`, `ApplyTaskEvent/` y `RebuildTaskCounters/`.
- Proceso propio: `backend/Hosts/Tasks/`, con la investigación [paso-23-2-extraer-tasks.md](paso-23-2-extraer-tasks.md) como recorrido.

[INFERENCIA] El gate de la sección 3 revisa estas rutas. Si una pieza de Auth o Users cambia de nombre, el CI falla, y el índice no se pudre en silencio.

### 2.3 Extraer un servicio

- Va como referencia de la misma skill, porque la decisión dice "documentado en la skill" `[CÓDIGO docs/decisions.tsv:598]`.
- El caso real es Tasks: host propio, `Platform` compartido y gateway `[CÓDIGO docs/adr/0005-gateway-y-procesos-propios.md:27]`. Cada archivo del caso va con link fijado, porque Tasks no viaja `[CÓDIGO .template.config/template.json:137,139]`.
- [INFERENCIA] El orden de pasos sale de los pasos 23.1 y 23.2 del laboratorio. Esta investigación no lo reescribe: el paso lo arma desde [paso-23-2-extraer-tasks.md](paso-23-2-extraer-tasks.md) y ADR-0005.

---

## 3. Cómo detectar rutas en Markdown

### 3.1 Qué dice CommonMark

- **Link en línea**: `[texto](destino "título")`; el destino y el título son opcionales ([FUENTE: inline link](https://spec.commonmark.org/0.31.2/#inline-link)).
- **Destino**: entre `<` y `>`, o una secuencia sin espacios ni caracteres de control, con paréntesis solo balanceados o escapados ([FUENTE: link destination](https://spec.commonmark.org/0.31.2/#link-destination)). Con espacios, solo entre `<` y `>` ([FUENTE: links, ejemplos 488-489](https://spec.commonmark.org/0.31.2/#links)).
- **Escapes y entidades**: el destino acepta escapes con `\` y referencias de entidad ([FUENTE: link reference definition](https://spec.commonmark.org/0.31.2/#link-reference-definition); [FUENTE: links, ejemplo 503](https://spec.commonmark.org/0.31.2/#links)).
- **Definición de referencia**: `[etiqueta]: destino "título"`, con hasta tres espacios antes; puede ir antes o después del link que la usa ([FUENTE: link reference definition](https://spec.commonmark.org/0.31.2/#link-reference-definition)). Los links `[a][b]`, `[a][]` y `[a]` usan esa definición ([FUENTE: reference link](https://spec.commonmark.org/0.31.2/#reference-link)).
- **Autolink**: solo URIs absolutas o emails entre `<` y `>` ([FUENTE: autolinks](https://spec.commonmark.org/0.31.2/#autolinks)). [INFERENCIA] `<docs/x.md>` no es un autolink, porque no tiene esquema; ningún autolink apunta a un archivo del repo.
- **Código en línea**: los backticks "tienen más precedencia que cualquier otra construcción en línea, salvo las etiquetas HTML y los autolinks" ([FUENTE: code spans](https://spec.commonmark.org/0.31.2/#code-spans)). Un link no se interpreta dentro de código ([FUENTE: ejemplo 342](https://spec.commonmark.org/0.31.2/#example-342)). Por eso el escáner saca el código en línea **antes** de buscar links.
- **Bloque cercado**: tres o más backticks o tildes, sin mezclar; el cierre usa el mismo carácter y al menos la misma cantidad ([FUENTE: code fence](https://spec.commonmark.org/0.31.2/#code-fence); [FUENTE: fenced code blocks](https://spec.commonmark.org/0.31.2/#fenced-code-blocks)). La cerca puede tener hasta tres espacios de sangría.
- **Bloque con sangría**: cuatro espacios o más; no interrumpe un párrafo ([FUENTE: indented code blocks](https://spec.commonmark.org/0.31.2/#indented-code-blocks)).
- **GitHub**: un link que empieza con `/` es relativo a la raíz del repositorio; también valen `./` y `../` ([FUENTE: GitHub, relative links](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/about-readmes#relative-links-and-image-paths-in-markdown-files)).

### 3.2 Qué hacen los verificadores de links

- **lychee** (Rust, binario o Action): tiene `--offline` ("solo archivos locales"), `--root-dir`, `--base-url` y `--include-verbatim`, que busca links "en secciones literales como bloques `pre` y `code`" ([FUENTE: lychee CLI](https://lychee.cli.rs/guides/cli/)). [INFERENCIA] Sin ese flag no mira el código. Así no ve `frontend/nginx.conf` escrito entre backticks, que es la forma más común de nombrar una ruta en estos docs.
- **markdown-link-check**: busca links y comprueba que respondan; ignora por regex (`ignorePatterns`) o con `<!-- markdown-link-check-disable -->` ([FUENTE: README](https://github.com/tcort/markdown-link-check)). El README no dice si mira el código.
- **remark-validate-links**: comprueba "que los links y las imágenes apunten a archivos y encabezados que existen", funciona sin red, lee el remoto de git para entender links a GitHub y no revisa URLs externas ([FUENTE: README](https://github.com/remarkjs/remark-validate-links)).

[INFERENCIA] Los tres miran links, no código en línea. El caso de T9 es el código en línea: en los docs que viajan, la mayoría de las rutas van entre backticks `[MEDIDO: sección 3.4]`. Ninguno resuelve el problema completo, y los tres son herramientas nuevas (regla 5). No recomiendo ninguno.

### 3.3 Regla recomendada (solo Node y `git`)

> Superada durante la revisión: el gate lee los docs con markdown-it y no revisa los bloques de código. El alcance vigente está en "Alcance final del gate", al final de este archivo.

**Qué archivos mira.** Todo `*.md` del proyecto generado (`git ls-files`). [INFERENCIA] En el proyecto generado, todo Markdown viajó, así que la lista se calcula y no se mantiene a mano (concepto de T2). Cubre AGENTS.md, `docs/**` y las dos copias de la skill.

**Qué cuenta como ruta nombrada.**
1. **Destino de link** en línea o de una definición de referencia. Se saltea si tiene esquema (`https:`, `mailto:`) o empieza con `#`. Se corta el `#fragmento` y el `?query`, se decodifica `%20` y se resuelve desde la carpeta del doc (o desde la raíz si empieza con `/`).
2. **Palabra dentro de código en línea**, si:
   - tiene `/` o termina en una extensión que existe en el proyecto (`.cs`, `.md`, `.mjs`, `.json`, `.yml`…);
   - no empieza con `/` (rutas HTTP como `/api/v1/tasks`), `@` (paquetes) ni `-` (flags);
   - no tiene `://`, `=`, `:` ni `</` (URLs, `Path=/`, XML como `<DuneHostAllFeatures>true</DuneHostAllFeatures>`);
   - no tiene la forma `tipo/subtipo` en minúsculas (`application/json`), salvo que el primer segmento sea una carpeta del proyecto.
3. **Palabra con `/` dentro de un bloque cercado** (comandos como `node dune/gates/check-runbooks.mjs`).

**Cómo se resuelve.**
- Si el primer segmento es una carpeta de la raíz (`backend`, `dune`, `tools`…), la ruta tiene que existir tal cual.
- Si no, alcanza con que algún archivo o carpeta del proyecto termine en ella, alineado por segmentos. `Infrastructure/Messaging` vale por `backend/Infrastructure/Messaging`; `frontend/nginx.conf` no vale.
- Sin extensión, prueba también con `.cs` (los docs nombran tipos como `Infrastructure/Http/ApiSecurityHeaders`).
- Placeholders y globs son comodines de un segmento: `<Feature>`, `<F>`, `{{Feature}}` y `*`; `**` es cualquier cantidad. `Access/<Feature>Permissions.cs` vale si existe `Access/AuthPermissions.cs`.
- El inventario es `git ls-files --cached --others --exclude-standard` más las carpetas que se derivan, como ya hace `check-codegen` `[CÓDIGO dune/gates/check-codegen.mjs:44,53]`. Así cuentan también las piezas que el molde acaba de generar en el job, aunque no estén commiteadas.
- **Lo que crea una herramienta** (`.env`, `otel-export/traces.json`) vale si `git check-ignore -q --no-index` lo da por ignorado. [MEDIDO] Devuelve 0 para `.env` y `otel-export/traces.json` y 1 para `frontend/nginx.conf`. La lista sale de `.gitignore`, sin una lista nueva.
- **Excepción visible**: un comentario `<!-- ruta-no-existe: <ruta> (motivo) -->` en la misma línea o en la anterior. Es para una ruta que no existe a propósito ("no en `Hosts/<Host>/Migrations/`"). Sigue la regla de pstack ("las excepciones van en la línea que falla, con un motivo", [FUENTE: correct L26](https://github.com/cursor/plugins/blob/837719080ab799afe01f1ed142f0feb64a6302bf/pstack/skills/correct/SKILL.md#L26)) y la de T1 (excepción declarada donde está, `docs/decisions.tsv:610`).

**Mensaje.** `docs/conventions.md:30: \`frontend/nginx.conf\` no existe en el proyecto.` Después, las tres salidas: corregir la ruta, sacar la mención o declarar la excepción. Es el concepto de T6: un error accionable dice qué hacer.

**Sin dependencias.** El escáner es un recorrido por líneas: cercas, código en línea, links y definiciones. Usa `node:fs`, `node:path` (con `path.matchesGlob`, que existe en Node 26 `[MEDIDO]`) y `node:child_process` para `git`. [INFERENCIA] No necesita un AST completo: busca rutas, no renderiza. Un parser como `remark` sería una dependencia nueva (regla 5) y no ve rutas dentro del código en línea sin código propio.

**Tests (regla 4).** `node:test` con una carpeta temporal y `git init`, como los gates que ya existen. Fixture válida: un doc con cada forma que pasa (placeholder, sufijo, ignorado, excepción, URL, ruta HTTP, MIME). Violación deliberada: una ruta inexistente en link, en código en línea y en un bloque cercado, y las dos copias de la skill distintas. Caso de borde que el prototipo encontró: una cerca de cierre con sangría (sección 3.4).

### 3.4 Prueba de la regla sobre los docs de hoy

Corrí un prototipo descartable de la regla `[MEDIDO: node proto-doc-paths.mjs, en el scratchpad, fuera del repo]`. Aproxima el proyecto generado con `git ls-files`, las exclusiones y el `include` de `template.json` y los archivos de `.template.config/proyecto/`.

- **82 marcas en 10 docs**: `conventions.md` 53, ADR-0004 17, ADR-0005 5, ADR-0006 1, `slos.md` 2, cada runbook 2.
- **Verdaderos** (nombran algo que no viaja):
  - links a `../evolucion/...` y a `verificacion.md`;
  - ejemplos de Tasks (`CreateTaskEndpoint.cs`, `Features/Tasks/CreateTask/`);
  - la sección del frontend (`frontend/nginx.conf`, `features/<feature>/index.ts`);
  - `progreso.md`;
  - `.agents/skills/verify-template/scripts/check-slo-alerts.mjs` en `slos.md` y en los runbooks.
- **Falsos positivos: 5, de tres clases.**
  - `otel-export/traces.json` (2): lo resuelve `git check-ignore`.
  - `backend/Hosts/<Host>/Internal/Generated/WolverineHandlers/` (2): el prototipo no corre `codegen write`. [INFERENCIA] En el proyecto real `inicializar` lo genera y lo commitea.
  - En `conventions.md:118` (1 a 3): un argumento relativo a un `.csproj` (`../../Features/<Feature>/Persistence/Migrations`) y dos rutas que la CLI crea de paso o que el doc nombra para decir que no van. Necesitan la excepción visible o una redacción nueva.
- AGENTS.md y `architecture.md` del proyecto: 0 marcas.
- El prototipo tenía un error: no cerraba una cerca con sangría de tres espacios, y se tragaba el resto del runbook. Corregido, aparecieron las 4 marcas de los runbooks. Ese caso va a los tests.

[INFERENCIA] La regla tiene alta precisión: sin la excepción, solo `conventions.md:118` queda dudoso. El hallazgo grande es otro: **hoy el gate fallaría con unas 75 rutas reales**. T9 tiene que corregir los docs antes de activar el gate (sección 6, choque 1).

---

## 4. Links fijados al sha de origen

- GitHub: "la versión de un archivo en la punta de una rama puede cambiar con nuevos commits"; un link con el sha "apunta para siempre a la versión exacta del archivo en ese commit" ([FUENTE: Getting permanent links to files](https://docs.github.com/en/repositories/working-with-files/using-files/getting-permanent-links-to-files)).
- Forma de un link con línea: `github.com/<org>/<repo>/blob/<commit_SHA>/archivo#L14` ([FUENTE: Creating a permanent link to a code snippet](https://docs.github.com/en/get-started/writing-on-github/working-with-advanced-formatting/creating-a-permanent-link-to-a-code-snippet#linking-to-markdown)). [INFERENCIA] Una carpeta usa `/tree/<sha>/carpeta`.
- **Cómo llega el sha**: el parámetro `origen` del template ya reemplaza el texto `SHA-DEL-TEMPLATE` `[CÓDIGO .template.config/template.json:24-30]`, y `replaces` actúa sobre "el contenido de los archivos del template", sin filtro por tipo ([FUENTE: Reference for template.json, Parameter symbol](https://github.com/dotnet/templating/wiki/Reference-for-template.json)). La skill escribe `https://github.com/tobiasesquivel/full-stack-template/blob/SHA-DEL-TEMPLATE/backend/Features/Projects/TaskCountersProjection.cs`, y `dotnet new fst --origen <sha>` lo convierte en un link fijado al commit exacto de origen.
- **Qué puede revisar el gate**:
  - En el proyecto, sin la historia del template: que todo link a `tobiasesquivel/full-stack-template` use `/blob/` o `/tree/` con 40 caracteres hexadecimales, nunca `main`.
  - En el job de T7, que tiene el checkout del template: además, que la ruta exista en ese commit, con `git cat-file -e <sha>:<ruta>`. Un flag opcional (`--template <carpeta>`) activa ese chequeo.
- [INFERENCIA] El link sirve solo si el sha está publicado en GitHub. En CI, `--origen` es `github.sha`, que en un PR es un commit de merge temporal: el chequeo con `git cat-file` pasa igual, porque el commit está en el runner.

---

## 5. Cómo se saca del proyecto lo que es del laboratorio

- `conventions.md`, los ADR y `docs/operacion/**` viajan tal cual (`include`) `[CÓDIGO .template.config/template.json:197-203]`.
- El motor procesa condiciones en `.md` con la sintaxis de XML: `<!--#if (cond) -->` … `<!--#endif -->`. `.md` está en la lista de tipos XML ([FUENTE: Conditional processing and comment syntax, XML Files](https://github.com/dotnet/templating/wiki/Conditional-processing-and-comment-syntax#xml-files)). [INFERENCIA] Un bloque `<!--#if (LABORATORIO) -->` en `conventions.md` desaparece en el proyecto y en GitHub no se ve, porque es un comentario HTML. No lo medí con `dotnet new`.
- Para un archivo que cambia entero, el repo ya usa `.template.config/proyecto/` `[CÓDIGO docs/decisions.tsv:701]`. La skill va ahí: `.template.config/proyecto/.agents/skills/agregar-feature/` y `.template.config/proyecto/.claude/skills/agregar-feature/`, porque el template excluye `.agents/**` y `.claude/**` de la raíz `[CÓDIGO .template.config/template.json:143-144]`. [INFERENCIA] El segundo `source` copia carpetas que empiezan con punto; el job lo comprueba.

---

## 6. Choques con el repo

1. **Los docs que viajan nombran unas 75 rutas que no viajan** (sección 3.4). El paso tiene que elegir, doc por doc, entre bloques `<!--#if (LABORATORIO) -->`, un ejemplo de Auth o Users en lugar del de Tasks, o un placeholder. Los ADR son un registro histórico. Cambiar sus ejemplos en la copia del proyecto con `#if` no borra la historia del laboratorio. [INFERENCIA] Es la opción menos invasiva.
2. **La decisión de los bloques `#if` nombra YAML, XML, JSON y C#, no Markdown** `[CÓDIGO docs/decisions.tsv:701]`. Usarlos en `.md` amplía esa decisión: va una fila nueva en `decisions.tsv`.
3. **Las copias de skills no se vigilan hoy** (`verify-template` solo está en `.agents/skills`). El gate de T9 vigila solo la skill que viaja. Extenderlo a las skills del laboratorio sería otro paso (regla 7, pendiente en `progreso.md`).
4. **El `runbook_url` apunta a `blob/main` del laboratorio** `[CÓDIGO dune/gates/check-runbooks.mjs:13]`. En el proyecto generado, las alertas abren los runbooks del template, no los suyos. Está fuera de T9 (regla 7): va como pendiente.

Ninguno obliga a frenar por la regla 10: no son dos docs del repo que se contradicen.

---

## Qué aplica a este repo

1. **Skill**: `agregar-feature`, en `.template.config/proyecto/.agents/skills/` y `.template.config/proyecto/.claude/skills/`, dos copias iguales. Frontmatter solo con `name` y `description` (tercera persona, qué y cuándo).
2. **Cuerpo corto**: primero `tools/Molde`, después el criterio (dominio, eventos, dueño de los datos). Detalle en `patrones.md` y `extraer-servicio.md`, a un nivel.
3. **Índice patrón → caso real** con rutas de Auth y Users. Proyección y proceso propio con links `blob/SHA-DEL-TEMPLATE/...`, que `--origen` convierte en links fijados.
4. **AGENTS.md que viaja**: el párrafo largo del molde pasa a la skill, y AGENTS.md la nombra en una línea.
5. **Gate** `dune/gates/check-doc-paths.mjs`, solo Node y `git`, sin dependencias nuevas. Mira todo `*.md` del proyecto: destinos de link, palabras-ruta en código en línea y en bloques cercados. Resuelve exacto desde la raíz o por sufijo, con placeholders y globs como comodines. Acepta lo ignorado por `.gitignore` y la excepción visible en la línea.
6. **Links al template**: fijados a 40 hexadecimales; con `--template <carpeta>`, además existen en ese commit.
7. **Copias de la skill**: el gate falla si difieren.
8. **Dónde corre**: en el job de T7 sobre `Acme.Shop` después de generar las piezas, y en el `ci.yml` que viaja, para que el proyecto lo siga corriendo.
9. **Antes de activarlo**: corregir los docs que viajan (choque 1) y anotar en `decisions.tsv` el uso de `#if` en Markdown (choque 2).
10. **Tests**: fixture válida y violación deliberada por cada forma, más la cerca con sangría.

**Sin comprobar:** no corrí `dotnet new fst` con un bloque `<!--#if -->` en un `.md` ni con carpetas que empiezan con punto en `.template.config/proyecto/`. No probé si `dotnet new` copia un symlink. El prototipo aproxima el árbol del proyecto con `git ls-files` y no corre `inicializar` ni el molde. No probé la skill con Claude Code ni con Codex. La página de Codex sobre skills la leí en `learn.chatgpt.com`, adonde redirige `developers.openai.com/codex/skills`.

---

## Alcance final del gate (después de la revisión)

La regla de la sección 3.3 se implementó y la revisión de Codex la llevó por 19 rondas. Las rondas 16 a 19 tuvieron la misma causa: el gate intentaba adivinar qué texto dentro del código es una ruta (comillas, `--opción=valor`, redirecciones, tipos MIME, nombres con espacios), y ese conjunto no tiene fin. El orquestador lo marcó y el alcance se achicó a lo que se lee sin adivinar.

**Qué revisa `check-doc-paths`:**
- El destino de cada link, imagen, definición de referencia y enlace automático, leído por markdown-it (CommonMark).
- El código en línea que es una sola palabra con forma de ruta: tiene `/` o una extensión conocida, sin espacios.
- Los links al repo del template: fijados a un sha en el proyecto, `tree/main/` o el marcador del sha en el repo.
- En el proyecto, que las dos copias de cada skill sean iguales.

**Qué queda afuera y por qué:**
- Los bloques de código y el código en línea con espacios (comandos). Distinguir una ruta de un argumento, una opción o un tipo de contenido es adivinar, y cada regla nueva abría otro caso. Son falsos negativos aceptados: los comandos que importan de los docs que viajan (la verificación de `AGENTS.md`) los corre el CI del proyecto generado dentro del job `template`, y un comando roto falla ahí.
- Una ruta escrita en prosa, sin backticks ni link.

El alcance no se escribe como comentario en el gate porque `check-comments` no acepta comentarios en el código del repo: está en esta sección, en `docs/decisions.tsv`, en `docs/verificacion.md` y en el mensaje de falla del gate.
