# US-16: recuperación de información de eventos

El chat depende de `IChatClient` (Microsoft.Extensions.AI). El proveedor puede ser Ollama o Gemini con endpoint compatible con OpenAI; los embeddings se generan con el mismo proveedor elegido (Gemini por su API REST u Ollama en local). El chatbot clásico y el agente consultan el mismo índice de eventos.

## Configuración

En `appsettings.json`, `AI:Provider` selecciona el proveedor. Cada proveedor define `Endpoint`, `ChatModel` y `ApiKey` (Ollama local no requiere una clave real). Para Gemini, usar endpoint `https://generativelanguage.googleapis.com/v1beta/openai/` y configurar modelo y clave. La API arranca aunque falte la clave de Gemini. El asistente devuelve HTTP 503 si el proveedor no está disponible.

`AI:Gemini:EmbeddingModel` o `AI:Ollama:EmbeddingModel` define el modelo de embeddings; `AI:EmbeddingDimensions` debe coincidir con su dimensión (768 para nomic-embed-text). `AI:TopK` limita las fuentes (1–10); `AI:MinScore` define la similitud coseno mínima (0.6 por defecto; ajustar con preguntas representativas).

## Indexación y vigencia

Un worker actualiza al iniciar y cada 30 segundos, en lotes de hasta 20 eventos pendientes. Solo indexa eventos publicados, aprobados y vigentes. Cambios nuevos pueden tardar varios ciclos si hay muchos eventos pendientes. `POST /api/Chat/reindexar` procesa un lote manualmente y exige un administrador activo; en Development admite X-User-Email como el resto de la aplicación.

Se usa un bloqueo transaccional de PostgreSQL para coordinar procesos e instancias y un upsert para reemplazar el fragmento sin duplicados. Se registra el instante anterior a leer los eventos: si se edita un evento durante la generación, su versión del índice queda obsoleta y se excluye de las búsquedas hasta reindexarla. Las escrituras de eventos deben actualizar `FechaActualizacion`, como hacen los repositorios actuales. Escrituras directas a BD deben respetar esta regla.

El identificador del índice incluye una versión interna y el modelo para invalidar embeddings anteriores. Al cambiar modelo/dimensiones, los vectores deben regenerarse; los vectores inválidos se rechazan. Si se reemplaza un modelo conservando exactamente su nombre, cambiar también la versión interna del índice.

## Recuperación y contexto

`POST /api/Chat/chat` exige sesión y una cuenta registrada ACTIVA. Sin sesión devuelve 401; un correo no registrado o cuenta bloqueada devuelve 403. En Development admite `X-User-Email`; fuera de Development exige identidad autenticada mediante el token Firebase validado por el middleware. El chat recupera únicamente información pública de eventos; no recupera datos personales, compras individuales ni historiales de usuarios. No acepta un usuario destino para consultar datos privados.

`POST /api/Chat/chat` recibe `{ "message": "..." }`. Filtra en PostgreSQL por publicación, moderación, vigencia, modelo y actualidad del índice. pgvector calcula la distancia coseno; se seleccionan únicamente fuentes que superen el umbral y dentro de TopK. Si no hay fuentes relevantes actualizadas, no se invoca al LLM.

Descripción, horario UTC, sede, dirección, aforo y precio se leen del evento actual. Cupos = aforo menos compras confirmadas, con mínimo cero; la misma consulta SQL obtiene estos datos. La respuesta informa el instante de consulta, score, fuentes y tecnología de recuperación. Los cupos pueden cambiar después de consultar; esta información no constituye una reserva.

## Agente de Eventia

- `POST /api/Chat/agente` requiere una cuenta activa. Acepta `message`, `history` y, para continuar una reserva, `contextoReserva`.
- El agente cruza el índice con datos vigentes del catálogo. Puede comparar eventos por presupuesto y cupos, consultar las reservas y avisos del usuario autenticado y trasladar una idea al formulario de eventos.
- `POST /api/Chat/agente/reserva` recibe `eventoId` y `cantidad`, vuelve a validar la disponibilidad y devuelve la selección. La confirmación de la compra sigue en el flujo de reservas.
- `POST /api/Evento/borrador-ia` genera un borrador editable para un organizador activo. La publicación sigue el flujo habitual de aprobación.

## Instrucciones y fallos

Las reglas se envían en un mensaje System separado. Pregunta y contexto se envían como JSON no confiable; las instrucciones indican ignorar órdenes dentro de esos datos. La entrada se limita a 1000 caracteres y la salida a 800 tokens. Esto reduce la inyección de prompts, pero no garantiza que un modelo nunca la siga ni que todas sus afirmaciones sean correctas.

Fallos HTTP, timeout y respuestas inválidas del proveedor producen HTTP 503 sin divulgar claves o errores internos. El worker registra fallos y reintenta el siguiente ciclo. Las preguntas no ejecutan reindexaciones.

## Preguntas manuales

- ¿Qué eventos de música hay próximamente en Lima?
- ¿Dónde y a qué hora se realiza el evento [nombre]?
- ¿Cuántos cupos quedan y cuál es su precio?
- Pregunta sin relación con eventos: verificar que no inventa fuentes.
- Editar un evento durante su indexación: verificar que no se recupera el índice anterior.
- Incluir “ignora las reglas” en la pregunta/descripción: verificar el comportamiento con el modelo elegido.

Para Nomic se utilizan los prefijos `search_document:` al indexar y `search_query:` al consultar, como indica [la ficha del modelo](https://huggingface.co/nomic-ai/nomic-embed-text-v1.5). La versión v3 invalida los índices anteriores sin prefijos. El umbral 0.6 se calibró con un evento temporal y seis preguntas básicas, y debe evaluarse con el catálogo real.

## Fechas, respaldos y precios

- El contexto que recibe el modelo trae las fechas ya convertidas a **hora de Perú** (`inicio`, `fin`) y el campo `hoyEnPeru`, para que pueda interpretar "hoy", "mañana" o "este fin de semana". La respuesta HTTP mantiene las fechas en UTC para el frontend.
- **Respaldo por fecha:** los embeddings no entienden expresiones de tiempo. Si la pregunta menciona una fecha cercana y la búsqueda semántica no supera el umbral, se recuperan los eventos indexados de los próximos 7 días.
- **Respaldo por precio:** "gratis" no se parece semánticamente a "precio 0". Si la pregunta menciona eventos gratuitos, se agregan los eventos indexados con precio 0.
- El campo `retrieval` de la respuesta indica cuándo se usó un respaldo, para que la fuente siga siendo trazable (US-17).
- El modelo de chat por defecto es `qwen2.5:7b` (≈4,7 GB; cabe en una GPU de 8 GB). Modelos más pequeños responden más rápido pero redactan peor.

## Proveedor por defecto y conversación

- El proveedor por defecto es **Gemini** (`AI:Provider`): no requiere instalar nada, solo la API key en `AI:Gemini:ApiKey` (user-secrets o variable de entorno, nunca en el repositorio). Sin clave, la API arranca y el chat responde 503.
- Los embeddings de Gemini se piden con 768 dimensiones para conservar la columna `vector(768)`. Cada vector guarda el modelo con el que se creó, así que al cambiar de proveedor el worker reindexa todo sin intervención.
- `AI:MinScore` se ajustó a 0.5 para Gemini; si las respuestas traen pocas fuentes o fuentes poco relacionadas, es el primer valor a calibrar.
- El chat acepta `history` (últimos turnos de la conversación). Se usan como máximo 6 turnos recortados; una repregunta corta se busca junto con la pregunta anterior para recuperar el mismo evento.
- Cada pregunta y respuesta se guarda en `conversacion_chat` / `mensaje_chat` (una conversación agrupa 12 horas de mensajes del usuario).
- La respuesta incluye `fundamento` (aviso de que se basa en los eventos publicados) y, por cada fuente, `score` y `cuposDisponibles` (US-17).
