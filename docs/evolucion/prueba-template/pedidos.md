# Pedidos de la prueba del template

Texto exacto que el orquestador manda a cada proyecto de prueba (`AGENTS.md`, "Modo autónomo", tramo "prueba del template"). Cada ronda repite estos pedidos, en este orden, en sus dos proyectos. Un pedido va en un hilo nuevo del proyecto y sale de lo que dejó el anterior. Si un pedido cambia o se suma uno, la versión nueva de esta lista es la base de comparación desde la ronda siguiente, y la primera ronda con la lista nueva tampoco cuenta como limpia: cuenta la siguiente que la repita igual.

El `<threadId>` es el del hilo orquestador de la ronda. En el texto se presenta como "hilo coordinador", para que el agente no sepa que es una prueba.

## Pedido 1: tareas por usuario

```text
Arrancamos la app. Es una app de tareas, por ahora solo el backend. Quiero que cada usuario logueado pueda manejar sus tareas:

- crear una tarea con un título (obligatorio, hasta 200 caracteres)
- ver la lista de sus tareas, paginada
- ver una tarea
- editarla: cambiar el título y marcarla como completada o no
- borrarla

Cada usuario ve y toca solo las suyas. Si el cliente reintenta el alta por un corte de red, la tarea no se tiene que duplicar. Si dos personas editan la misma tarea a la vez, la segunda no pisa a la primera sin enterarse. Cuando se borra un usuario, sus tareas se borran también, y si el usuario pide cerrar su cuenta, sus tareas entran en ese proceso.

Hacelo en una rama y dejá todo commiteado con la verificación corrida. Todavía no hay remoto, así que no hace falta PR. Si tenés que elegir una herramienta o librería nueva, preguntame antes.

Cuando termines, avisame con t3_thread_send al hilo coordinador (threadId <threadId>, mode queue): la rama, el último commit y qué verificaste con cada resultado.
```

## Pedido 2: proyectos

Sale de lo que dejó el pedido 1, ya integrado en `main` del proyecto de prueba.

```text
Ahora quiero proyectos para agrupar las tareas. Cada usuario logueado puede:

- crear un proyecto con un nombre (obligatorio, hasta 100 caracteres). Un usuario no puede tener dos proyectos con el mismo nombre, sin importar mayúsculas o espacios en los bordes
- ver la lista de sus proyectos, paginada, y ver uno
- renombrarlo, archivarlo y restaurarlo
- al crear una tarea, asignarla a uno de sus proyectos que no esté archivado

En cada proyecto quiero ver el nombre de su dueño, cuántas tareas tiene y cuántas están completadas, y que esos números se mantengan al día cuando se crean, completan, reabren o borran tareas.

Igual que con las tareas: cada usuario ve y toca solo sus proyectos, un reintento del alta no duplica el proyecto, dos ediciones a la vez no se pisan sin aviso, y cuando se borra un usuario o cierra su cuenta, sus proyectos siguen el mismo camino que sus tareas.

Hacelo en una rama y dejá todo commiteado con la verificación corrida. Todavía no hay remoto, así que no hace falta PR. Si tenés que elegir una herramienta o librería nueva, preguntame antes.

Cuando termines, avisame con t3_thread_send al hilo coordinador (threadId <threadId>, mode queue): la rama, el último commit y qué verificaste con cada resultado.
```
