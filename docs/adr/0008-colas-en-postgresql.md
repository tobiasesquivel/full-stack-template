# ADR-0008: Los mensajes entre features viajan por colas en PostgreSQL

- Estado: aceptada
- Fecha: 2026-12-31
- Decide: Tobi (sacar RabbitMQ del template); el diseño lo eligió el agente que hizo el cambio
- Cambia: el transporte del punto 9 de [ADR-0004](0004-vertical-slices-deep-modules.md)

## Contexto

Los eventos entre features viajaban por RabbitMQ porque una de ellas corría en otro proceso. Con un solo proceso ([ADR-0007](0007-un-solo-proceso.md)), quien publica y quien consume están en el mismo lugar, y PostgreSQL ya guarda el outbox, el inbox y los plazos de las sagas.

## Decisión

1. **Colas locales durables de Wolverine.** Cada consumidor tiene una cola con su nombre estable. Los mensajes se guardan en el schema `wolverine` de la misma base. No entra ningún paquete nuevo: sale el transporte de RabbitMQ.
2. **El outbox y el inbox de cada feature no cambian.** El evento se guarda con el cambio, el relay lo pasa a la cola, y el consumidor aplica el efecto una sola vez.
3. **Un mensaje, una cola.** `MessageQueues` une al que publica con el que consume por el nombre del mensaje. Si los dos lados usan otro tipo de C# u otra versión, el host no arranca. Un evento sin consumidor se publica y no va a ninguna cola.
4. **El tipo del evento vive en `Contracts/` de quien lo publica.** Wolverine acepta un solo tipo por nombre dentro de un proceso.
5. **Una falla de la base reprograma el mensaje cada minuto, y no pausa la cola.** Wolverine 6.64 deja sin entregar, hasta el próximo arranque, un mensaje que una saga manda a una cola local en pausa.
6. **Un mensaje guardado que no llegó a su cola se recupera solo.** Si la conexión se corta justo después de guardar la fila, la fila queda a nombre de un proceso que no la tiene en memoria. Con `InboxStaleTime` en 5 minutos, Wolverine la suelta y la vuelve a entregar. Un handler que tarda más no se repite: el proceso renueva la marca de lo que tiene en memoria.
7. **Un consumidor no depende del orden.** Con dos copias del monolito, cada una procesa los mensajes que ella publicó.

## Consecuencias

- Una pieza menos para instalar, vigilar y respaldar. Las colas entran en el mismo respaldo que los datos.
- PostgreSQL recibe más escrituras: cada mensaje es una fila que se inserta y se borra.
- Si hace falta que dos features consuman el mismo evento, o que un mensaje salga a otro proceso, hay que ampliar `MessageQueues` o elegir un transporte, con su ADR.

## Actualizar una instalación que usaba RabbitMQ

Esta guía es para una instalación del repo de referencia, que tiene la feature `Tasks`. Un proyecto creado desde el template después del 2026-12-31 nunca usó RabbitMQ y no la necesita. Uno creado antes sigue el mismo orden, sin las partes que nombran `tasks`: esas tablas no existen ahí.

Los mensajes que quedan en el broker no pasan a la base. El orden es:

1. Cortar el tráfico y dejar corriendo la versión vieja hasta que no quede nada pendiente.
2. Parar todos los procesos viejos. RabbitMQ y PostgreSQL siguen prendidos.
3. Comprobar que no quedó nada pendiente, **con todo parado**. Antes no alcanza: entre la comprobación y el apagado puede vencer un período de gracia, y un `users.user-deleted` perdido deja las tareas de una cuenta borrada.
   - `rabbitmqctl list_queues name messages` da cero en cada cola.
   - Esta consulta da cero:

     ```sql
     SELECT (SELECT count(*) FROM auth."OutboxMessages" WHERE "ProcessedAt" IS NULL)
          + (SELECT count(*) FROM users."OutboxMessages" WHERE "ProcessedAt" IS NULL)
          + (SELECT count(*) FROM tasks."OutboxMessages" WHERE "ProcessedAt" IS NULL)
          + (SELECT count(*) FROM wolverine.wolverine_outgoing_envelopes)
          + (SELECT count(*) FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Incoming');
     ```

   - Si algo no da cero, volver a arrancar la versión vieja sin tráfico, esperar y repetir desde el paso 2. Un mensaje fallido (cola de fallidos, o fila del outbox con `FailedAt`) no se vacía solo: se resuelve a mano antes de seguir.
4. Vaciar las marcas de cierre de Tasks, que guardan ids de usuarios y la versión nueva ya no limpia. La migración también lo hace, pero corre una sola vez: si se volvió a la versión vieja y se actualiza de nuevo, solo las vacía este paso. Se puede repetir sin riesgo.

   ```sql
   DELETE FROM tasks."OwnerHolds";
   DELETE FROM tasks."ReleasedClosures";
   ```

5. Arrancar la versión nueva. Migra la base y retoma los cierres de cuenta en curso: los que esperaban a un participante que ya no está configurado y los que esperaban la decisión de Auth.
6. Borrar el contenedor y el volumen de RabbitMQ.

Volver a la versión vieja pide lo mismo al revés: parar la nueva y comprobar, con todo parado, que da cero la consulta del paso 3 y también esta, que cuenta los mensajes que esperan un reintento:

```sql
SELECT count(*) FROM wolverine.wolverine_incoming_envelopes
WHERE status = 'Scheduled' AND message_type ~ '^(auth|users|tasks)\.';
```

Los demás `Scheduled` son los plazos del cierre de cuenta, y se quedan. Si alguna no da cero, volver a arrancar la nueva sin tráfico, esperar y repetir.

Los mensajes fallidos no entran en esas cuentas. Se miran aparte, y cada fila se resuelve a mano antes de volver:

```sql
SELECT id, message_type, exception_type FROM wolverine.wolverine_dead_letters;
```

## Alternativas descartadas

- **El transporte de PostgreSQL de Wolverine (colas en tablas propias).** Sirve para varios procesos. Con uno solo agrega tablas y sondeo sin darnos nada.
- **Llamar al consumidor en la misma transacción.** Uniría las bases de dos features y perdería el reintento.
