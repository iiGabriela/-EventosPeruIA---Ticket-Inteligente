# US-14: notificaciones internas para eventos

## Cuándo se generan

- Una compra confirmada genera un recordatorio cuando el evento publicado comienza dentro de las próximas 24 horas. Se crea uno por usuario y evento, aunque el usuario tenga varias compras. El proceso revisa los eventos cada 15 minutos; abrir la bandeja también genera los recordatorios pendientes de ese usuario.
- Cambiar la fecha o la ubicación de un evento avisa a los usuarios con compras confirmadas. Los recordatorios de la fecha anterior se eliminan y se pueden volver a generar cuando se acerque la nueva fecha.
- Cancelar un evento avisa a esos compradores y elimina sus recordatorios, que ya no son útiles.
- Solo los eventos aprobados por moderación generan recordatorios.

Los avisos de cambios y cancelaciones son prioritarios; los recordatorios son informativos. La bandeja muestra primero las notificaciones no leídas y, dentro de cada grupo, las más recientes.

## Endpoints

- `GET /api/Notificacion`: devuelve `total`, `noLeidas` y `notificaciones` del usuario autenticado.
- `PUT /api/Notificacion/{id}/leer`: marca una notificación propia como leída.
- `PUT /api/Notificacion/leer-todas`: marca todas las notificaciones propias como leídas.
