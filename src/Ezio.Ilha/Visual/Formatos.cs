using System.Globalization;
using Ezio.Contratos;
using Ezio.Ilha.Estado;

namespace Ezio.Ilha.Visual;

// Textos que a ilha mostra, separados dos conversores para poderem ser testados sem WPF.
public static class Formatos
{
    private static readonly CultureInfo PtBr = new("pt-BR");

    public static string NomeDoCartao(Cartao cartao) => cartao switch
    {
        Cartao.Inicio => "Início",
        Cartao.Musica => "Música",
        Cartao.MeuPc => "Meu PC",
        Cartao.Conversa => "Conversa",
        Cartao.Anotacoes => "Anotações",
        _ => cartao.ToString(),
    };

    public static string HaQuantoTempo(DateTimeOffset quando, DateTimeOffset agora)
    {
        var passado = agora - quando;
        if (passado < TimeSpan.FromMinutes(1))
            return "agora";
        if (passado < TimeSpan.FromHours(1))
            return $"há {(int)passado.TotalMinutes} min";
        return $"há {(int)passado.TotalHours} h";
    }

    // O núcleo manda títulos nulos tanto com o Spotify pausado quanto fechado; SpotifyAberto desempata.
    public static string TextoDaMusica(InfoMusica musica) =>
        musica.Titulo ?? (musica.SpotifyAberto ? "Pausado" : "Nenhuma música");

    public static string RamLivre(int megabytes) =>
        string.Create(PtBr, $"{megabytes / 1024.0:0.0} GB");

    /// O que passa ao lado dos olhos na pílula fechada: a fala em andamento ou o aviso de escuta.
    public static string? TextoAoLadoDosOlhos(string? fala, Humor? rosto) =>
        fala is not null ? $"“{fala}”"
        : rosto == Humor.Ouvindo ? "ouvindo…"
        : null;
}
