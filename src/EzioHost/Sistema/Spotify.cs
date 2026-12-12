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
            var spotifyProc = Process.GetProcessesByName("Spotify")
                                     .FirstOrDefault(p => !string.IsNullOrEmpty(p.MainWindowTitle));

            if (spotifyProc != null) return spotifyProc.MainWindowTitle;

            // Método 2 (backup): varredura geral, caso o nome do processo seja diferente
            foreach (var p in Process.GetProcesses())
            {
                if (!string.IsNullOrEmpty(p.MainWindowTitle)
                    && p.MainWindowTitle.Contains('-')
                    && p.ProcessName.ToLower().Contains("spotify"))
                {
                    return p.MainWindowTitle;
                }
            }
        }
        catch { } // chamado a cada poucos segundos pelo relógio: falhar em silêncio é o esperado

        return null;
    }
}
