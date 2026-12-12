using System.Text.Json.Serialization;

namespace Ezio.Contratos;

public enum Humor { Dormindo, Normal, Ouvindo, Pensando, Falando, Bravo }

// Continuacao: mais uma frase da mesma resposta (o modo conversa fala a resposta frase a frase).
public enum TipoFala { Resposta, Confirmacao, Continuacao }

// Spotify fechado: (null, null, false, false). Aberto e pausado: (null, null, false, true).
public sealed record InfoMusica(string? Artista, string? Titulo, bool Tocando, bool SpotifyAberto);

public sealed record UltimaConversa(string? FraseOuvida, string Resposta, DateTimeOffset Quando);

public sealed record EstadoCompleto(
    Humor Rosto,
    int CpuPercentual,
    int RamLivreMb,
    InfoMusica Musica,
    string? Clima,
    UltimaConversa? Conversa,
    IReadOnlyList<string> Anotacoes);

// O discriminador "tipo" identifica o evento no JSON; por isso EventoFala.Tipo vai como "tipo_fala".
[JsonPolymorphic(TypeDiscriminatorPropertyName = "tipo")]
[JsonDerivedType(typeof(EventoEstado), "estado")]
[JsonDerivedType(typeof(EventoRosto), "rosto")]
[JsonDerivedType(typeof(EventoComando), "comando")]
[JsonDerivedType(typeof(EventoFala), "fala")]
[JsonDerivedType(typeof(EventoFalaFim), "fala_fim")]
[JsonDerivedType(typeof(EventoTelemetria), "telemetria")]
[JsonDerivedType(typeof(EventoMusica), "musica")]
[JsonDerivedType(typeof(EventoClima), "clima")]
[JsonDerivedType(typeof(EventoAnotacoes), "anotacoes")]
public abstract record Evento;

public sealed record EventoEstado(EstadoCompleto Estado) : Evento;

public sealed record EventoRosto(Humor Rosto) : Evento;

public sealed record EventoComando(string Frase, string Comando) : Evento;

public sealed record EventoFala(string Texto, [property: JsonPropertyName("tipo_fala")] TipoFala Tipo) : Evento;

public sealed record EventoFalaFim : Evento;

public sealed record EventoTelemetria(int CpuPercentual, int RamLivreMb) : Evento;

public sealed record EventoMusica(InfoMusica Musica) : Evento;

public sealed record EventoClima(string Temperatura) : Evento;

public sealed record EventoAnotacoes(IReadOnlyList<string> Linhas) : Evento;
