# EventosPeruIA – TicketInteligente · Backend

API REST en **ASP.NET Core (.NET 10)** para la plataforma de eventos del curso Desarrollo de Aplicaciones Web (2026-02).
PostgreSQL + pgvector como base de datos, Firebase solo para el inicio de sesión y Gemini (u Ollama) para el asistente con RAG.

| Proyecto | Contenido |
|---|---|
| `EventosIAPeru.Core` | Entidades, DTOs, interfaces, servicios (reglas de negocio) y repositorios (EF Core + Dapper) |
| `EventosIAPeruAPI` | Controllers, middleware, Swagger, SignalR, workers en segundo plano y configuración |
| `EventosIAPeru.Tests` | Pruebas unitarias (xUnit + Moq) |

## Puesta en marcha

Requisitos: .NET SDK 10 y una base PostgreSQL 17 con la extensión **pgvector** (Supabase la incluye).

1. **Cadena de conexión** (una sola vez por máquina). Es un secreto: no va en el repositorio.
   ```bash
   dotnet user-secrets set "ConnectionStrings:EventosPeruIA" "Host=...;Port=5432;Database=postgres;Username=...;Password=..." --project EventosIAPeruAPI
   ```
2. **Ejecutar:**
   ```bash
   dotnet run --project EventosIAPeruAPI
   ```
   La API queda en `http://localhost:5295` y Swagger en `http://localhost:5295/swagger`.

Con eso ya funciona todo menos el asistente de IA. Para activarlo:

3. **Asistente de IA** (opcional, sin instalar nada). Crea una API key gratuita en [Google AI Studio](https://aistudio.google.com/apikey) y guárdala también como secreto:
   ```bash
   dotnet user-secrets set "AI:Gemini:ApiKey" "<tu clave>" --project EventosIAPeruAPI
   ```
   Al reiniciar, la API indexa sola los eventos publicados. Sin la clave la API arranca igual; el chat responde 503 y las reglas de moderación con IA se omiten.

En un servidor se usan variables de entorno: `ConnectionStrings__EventosPeruIA`, `AI__Gemini__ApiKey` y `Qr__ClaveFirma` (mínimo 32 caracteres; en Development se genera sola).

### Base de datos nueva

En una base vacía, ejecutar en orden los scripts de `EventosIAPeru.Core/Infrastructure/Database`:

1. `00_Esquema_Completo.sql` – tablas, índices, función de ventas y extensión `vector`
2. `01_Datos_Base.sql` – roles y categorías
3. `99_Datos_Prueba.sql` – opcional: organizadores, eventos próximos y compras para la demo

Si la base ya existía, aplicar solo los scripts de cambios que falten:
`Auth_Email.sql`, `US14_Notificacion.sql`, `US01_Dni.sql`, `US11_FnVentasPorEvento.sql`, `Seguridad_FirebaseUid.sql`.

**Supabase (seguridad):** ejecutar también `Seguridad_RLS.sql`. Activa Row Level Security en todas las tablas y quita los permisos de los roles `anon` y `authenticated`, así nadie puede leer ni modificar datos por la API REST automática de Supabase. La API .NET no se ve afectada porque se conecta como dueña de las tablas.

### Usar Ollama en lugar de Gemini

Cambia `AI:Provider` a `"Ollama"` en `appsettings.json` y descarga los modelos: `ollama pull nomic-embed-text` y `ollama pull qwen2.5:7b`.
Los modelos de cada proveedor se configuran en `AI:Gemini:*` y `AI:Ollama:*`. Al cambiar de proveedor el índice vectorial se regenera solo, porque cada vector guarda con qué modelo se creó.

## Autenticación y seguridad

- Firebase valida el inicio de sesión (correo y contraseña). La API recibe el token como `Authorization: Bearer <idToken>` y comprueba emisor, audiencia y caducidad.
- **La cuenta se identifica por el UID de Firebase** (`usuario.firebase_uid`), no solo por el correo. El registro (`POST /api/Usuario/registro`, con `{ "nombre", "dni" }`) guarda el UID.
- Un perfil que existe en la base **sin UID** (por ejemplo, creado con `99_Datos_Prueba.sql`) solo se vincula a una cuenta de Firebase cuyo correo esté **verificado**. Así nadie obtiene los roles de otro registrando su correo en Firebase. Para vincularlo a mano, ver el final de `Seguridad_FirebaseUid.sql`.
- **Denegar por defecto:** `IdentidadMiddleware` exige sesión en todas las acciones salvo las marcadas con `[AllowAnonymous]` (cartelera, detalle de evento, categorías y reseñas publicadas).
- Roles y propiedad (mis eventos, mis compras, mis entradas) se comprueban siempre en el servidor.
- Límite de peticiones por usuario: chat 10/min, compra 15/min, registro 5/min.
- Los secretos (cadena de conexión, API key de IA, clave de firma del QR) no están en el repositorio.

### Probar sin token (solo en tu máquina)

Los archivos `.http` y el botón *Authorize* de Swagger usan el header `X-User-Email`. Está **apagado por defecto**; se activa a propósito y solo funciona en Development:

```bash
dotnet user-secrets set "Auth:PermitirHeaderPrueba" "true" --project EventosIAPeruAPI
```

No lo actives en una API a la que puedan llegar otras personas: con ese header cualquiera actúa como cualquier usuario.

## Funcionalidades destacadas

| HU | Endpoint / componente | Detalle |
|---|---|---|
| US-01/02/03 | `/api/Usuario` | Registro con DNI, perfil por UID de Firebase, doble rol asistente/organizador |
| US-04/05 | `/api/Evento`, `/api/Evento/reglas`, `/api/Categoria/populares` | Filtros combinables, chips de categorías, reglas de validación |
| US-06/09 | `POST /api/Compra` | Pago simulado (alcance académico). Bloqueo `SELECT ... FOR UPDATE` en la transacción: no hay sobreventa con compras simultáneas |
| US-07/08 | `GET /api/Entrada/{id}/qr`, `POST /api/Entrada/validar` | QR dinámico firmado (HMAC-SHA256) que vence a los 24 s; check-in de un solo uso |
| US-09 | SignalR `/hubs/aforo`, mensaje `cuposActualizados` | Cupos en tiempo real después de cada compra o cambio de aforo |
| US-10 | `GET /api/Evento/recomendados` | Recomendaciones por categorías de interés y compras anteriores; prioriza eventos con cupos |
| US-11/12 | `/api/Venta/panel`, `/api/Venta/exportar/{excel\|pdf}` | Agregación con Dapper sobre la función `fn_ventas_por_evento` |
| US-13 | `/api/Resena` | Solo reseña quien asistió (entrada con check-in) y cuando el evento terminó |
| US-14 | `/api/Notificacion` | Notificaciones internas con prioridad y recordatorios automáticos |
| US-15 | `/api/Moderacion` | Panel del admin, auditoría, validación SUNAT/municipal registrada por el admin y **reglas automáticas**: al publicar o editar un evento se evalúan las reglas activas (SIMPLE por aforo/precio, IA por criterio en lenguaje natural); un incumplimiento crea un reporte y deja el evento en revisión |
| US-16/17 | `POST /api/Chat/chat` | RAG con Microsoft.Extensions.AI + pgvector; cupos consultados en vivo; fechas en hora de Perú; conversación con memoria de los últimos turnos, guardada en `conversacion_chat` / `mensaje_chat`; cada fuente devuelve su puntaje |

Más detalle del RAG en [`docs/US-16-RAG.md`](docs/US-16-RAG.md) y de las recomendaciones en [`docs/US-10-Recomendaciones.md`](docs/US-10-Recomendaciones.md).

## Pruebas

```bash
dotnet test
```

## Cupos en tiempo real (para el frontend)

```js
import * as signalR from '@microsoft/signalr'

const conexion = new signalR.HubConnectionBuilder().withUrl('/hubs/aforo').withAutomaticReconnect().build()
conexion.on('cuposActualizados', ({ eventoId, cuposDisponibles, agotado }) => { /* actualizar la tarjeta */ })
await conexion.start()
```

Con Vite, agregar al proxy: `'/hubs': { target: 'http://localhost:5295', ws: true }`.

## Usuarios de la demo (`99_Datos_Prueba.sql`)

| Correo | Rol |
|---|---|
| `organizadora.lima@eventia.pe` | Organizador |
| `organizador.cusco@eventia.pe` | Organizador |
| `admin@eventia.pe` | Administrador |
| `asistente.demo@eventia.pe`, `asistente2.demo@eventia.pe` | Asistente |

Existen solo en la base y sus correos no se pueden verificar, así que **no basta con registrarlos en Firebase**: la API rechazará la sesión hasta vincular el UID a mano (`UPDATE usuario SET firebase_uid = ...`, ver `Seguridad_FirebaseUid.sql`). La alternativa más simple para la demo es registrar cuentas nuevas desde el frontend y darles el rol que haga falta con el `INSERT` de ese mismo script.
