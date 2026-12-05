using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace EventosIAPeru.API.Services;

// Una instancia por solicitud. Gemini exige reenviar extra_content con la llamada original.
internal sealed class GeminiToolSignaturePolicy : PipelinePolicy
{
    private readonly ConcurrentDictionary<string, JsonNode> metadatos = new(StringComparer.Ordinal);

    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        var original = message.Request.Content;
        using var modificado = RestaurarMetadatos(message);
        if (modificado != null) message.Request.Content = modificado;
        try
        {
            ProcessNext(message, pipeline, currentIndex);
            GuardarMetadatos(message);
        }
        finally
        {
            if (modificado != null) message.Request.Content = original;
        }
    }

    public override async ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        var original = message.Request.Content;
        using var modificado = RestaurarMetadatos(message);
        if (modificado != null) message.Request.Content = modificado;
        try
        {
            await ProcessNextAsync(message, pipeline, currentIndex).ConfigureAwait(false);
            GuardarMetadatos(message);
        }
        finally
        {
            if (modificado != null) message.Request.Content = original;
        }
    }

    private BinaryContent? RestaurarMetadatos(PipelineMessage message)
    {
        if (metadatos.IsEmpty || !message.BufferResponse || message.Request.Content is not { } contenido)
            return null;

        using var json = new MemoryStream();
        contenido.WriteTo(json, message.CancellationToken);
        json.Position = 0;
        if (JsonNode.Parse(json) is not JsonObject solicitud || solicitud["messages"] is not JsonArray mensajes)
            return null;

        var modificado = false;
        foreach (var turno in mensajes.OfType<JsonObject>())
        {
            if (turno["tool_calls"] is not JsonArray llamadas) continue;
            foreach (var llamada in llamadas.OfType<JsonObject>())
            {
                if (llamada["extra_content"] == null && llamada["id"]?.GetValue<string>() is { } id
                    && metadatos.TryGetValue(id, out var extra))
                {
                    llamada["extra_content"] = extra.DeepClone();
                    modificado = true;
                }
            }
        }
        return modificado ? BinaryContent.CreateJson(solicitud) : null;
    }

    private void GuardarMetadatos(PipelineMessage message)
    {
        if (!message.BufferResponse || message.Response is not { IsError: false, Content: { } contenido }
            || contenido.ToMemory().IsEmpty)
            return;

        if (JsonNode.Parse(contenido.ToMemory().Span) is not JsonObject respuesta
            || respuesta["choices"] is not JsonArray opciones) return;

        foreach (var opcion in opciones.OfType<JsonObject>())
        {
            if (opcion["message"] is not JsonObject turno || turno["tool_calls"] is not JsonArray llamadas)
                continue;
            foreach (var llamada in llamadas.OfType<JsonObject>())
            {
                if (llamada["id"]?.GetValue<string>() is { } id && llamada["extra_content"] is JsonObject extra)
                    metadatos[id] = extra.DeepClone();
            }
        }
    }
}
