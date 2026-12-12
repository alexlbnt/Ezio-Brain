using System.Diagnostics;
using Ezio.Contratos;

namespace EzioHost.Sistema;

/// <summary>Descobre a música atual pelo título da janela do Spotify.</summary>
public static class Spotify
{
    /// <summary>Texto do /api/status para o relógio.</summary>
    public static string MusicaAtual()
    {
        string? title = TituloDaJanela();
        if (title == null) return "Nenhuma Música";

        // Se o título tem um traço (Ex: "Queen - Bohemian Rhapsody"), é música.
        // Se for só "Spotify" ou "Spotify Free", está pausado.
        return title.Contains('-') ? title : "Spotify Pausado";
    }

    /// <summary>Versão estruturada, para o canal de eventos.</summary>
    public static InfoMusica Atual() => Interpretar(TituloDaJanela());

    /// <summary>
    /// <paramref name="tituloJanela"/> é o título da janela do Spotify, ou null se ele não está aberto.
    /// Divide só no primeiro " - ": o nome da faixa pode conter outros (ex.: "... - Remastered 2011").
    /// </summary>
    public static InfoMusica Interpretar(string? tituloJanela)
    {
        if (tituloJanela == null) return new InfoMusica(null, null, false, false);

        int separador = tituloJanela.IndexOf(" - ", StringComparison.Ordinal);
        if (separador < 0) return new InfoMusica(null, null, false, true);

        return new InfoMusica(tituloJanela[..separador], tituloJanela[(separador + 3)..], true, true);
    }

    // Busca única usada por MusicaAtual() e Atual(): título da janela do Spotify, ou null.
    private static string? TituloDaJanela()
    {
        try
        {
            // Método 1: busca direta pelo processo Spotify com título de janela
            var porNome = Process.GetProcessesByName("Spotify");
            try
            {
                var spotifyProc = porNome.FirstOrDefault(p => !string.IsNullOrEmpty(p.MainWindowTitle));
                if (spotifyProc != null) return spotifyProc.MainWindowTitle;
            }
            finally { foreach (var p in porNome) p.Dispose(); }

            // Método 2 (backup): varredura geral, caso o nome do processo seja diferente.
            // Roda a cada 2 s, então todo Process não devolvido é liberado (senão vaza handles).
            var todos = Process.GetProcesses();
            try
            {
                foreach (var p in todos)
                {
                    // Nome primeiro: ler MainWindowTitle de todo processo, a cada 2 s, é caro.
                    if (p.ProcessName.Contains("spotify", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrEmpty(p.MainWindowTitle)
                        && p.MainWindowTitle.Contains('-'))
                    {
                        return p.MainWindowTitle;
                    }
                }
            }
            finally { foreach (var p in todos) p.Dispose(); }
        }
        catch { } // chamado a cada poucos segundos pelo relógio: falhar em silêncio é o esperado

        return null;
    }
}
