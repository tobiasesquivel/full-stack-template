# ADR-0007: Un solo proceso, sin gateway

- Estado: aceptada
- Fecha: 2026-12-31
- Decide: Tobi (sacar el gateway y RabbitMQ del template); el diseño lo eligió el agente que hizo el cambio
- Reemplaza: [ADR-0005](0005-gateway-y-procesos-propios.md)

## Contexto

ADR-0005 puso un gateway delante de la API y sacó una feature a su propio proceso, para aprender cómo se hace. Todo proyecto creado desde el template heredaba el gateway, aunque tuviera un solo proceso detrás. Era un contenedor, una imagen y un salto de red más por cada request, sin nada que repartir.

El proyecto es un monolito modular. Una feature pasa a su propio proceso solo cuando hace falta.

## Decisión

1. **Un proceso.** El monolito (`backend/Hosts/Monolith/TemplateApp.csproj`) compila todas las features. Dune hace cumplir los límites entre ellas, como dice ADR-0004.
2. **Sin gateway.** nginx reenvía `/api/` directo a la API, que es el único proceso que publica un puerto. `check-structure.mjs` lo hace cumplir (regla "la API como única entrada").
3. **Entre features, el contrato de C#.** Una feature que necesita un dato de otra para decidir lo pide a su `I<Feature>Module` en la misma transacción, con un candado que dura hasta guardar.
4. **Lo que el gateway hacía y sigue haciendo falta pasa a la API.** El límite de 15 s con 504 y ProblemDetails es `ApiRequestTimeouts`. Las cabeceras de seguridad y la telemetría ya estaban en la API.
5. **`/internal/v1` queda cerrado.** La API publica su propio puerto, así que esas rutas se mapean solo en el entorno `Testing`.
6. **Extraer una feature sigue siendo posible.** Quedan, con sus pruebas, el cliente HTTP con reintentos (`Infrastructure/Http/Remote`), `session-checks`, `feature-permissions` y el protocolo de cierre de cuenta con participantes remotos. La guía es `extraer-servicio.md`, de la skill `agregar-feature`. Cada extracción lleva su ADR, que elige cómo se reparten las rutas y cómo viajan los mensajes.

## Consecuencias

- Un contenedor y una imagen menos por proyecto, y una sola traza por request.
- Con la API caída, nginx responde 502 sin ProblemDetails. Antes el gateway respondía 503 con `code`.
- Un error que agota la memoria o la CPU afecta a todas las features a la vez.
- El ejemplo de una feature en su propio proceso, con su gateway, queda en un [commit fijo](https://github.com/tobiasesquivel/full-stack-template/tree/30e76399d7a2b91517e12ec85019371414208f70/backend/Hosts/Tasks) del template.

## Alternativas descartadas

- **Dejar el gateway solo en el template y no en los proyectos.** El template probaría una arquitectura que ningún proyecto usa.
- **Borrar también lo que sirve para extraer.** La primera extracción tendría que reescribir la validación de sesión, los permisos y el cierre de cuenta entre procesos, que ya están resueltos y probados.
