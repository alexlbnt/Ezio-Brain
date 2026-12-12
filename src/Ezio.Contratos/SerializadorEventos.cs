using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ezio.Contratos;

public static class SerializadorEventos
{
    private static readonly JsonSerializerOptions Opcoes = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
        // O discriminador nem sempre vem primeiro quando o JSON é escrito por outro cliente.
        AllowOutOfOrderMetadataProperties = true,
    };

    // Serializa pelo tipo base para que o discriminador "tipo" sempre seja escrito.
    public static string Serializar(Evento evento) =>
        JsonSerializer.Serialize<Evento>(evento, Opcoes);

    // Mensagem malformada ou de tipo desconhecido não deve derrubar quem escuta o canal.
    public static Evento? Desserializar(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<Evento>(json, Opcoes);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return null;
        }
    }
}
