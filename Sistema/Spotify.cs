using System.Diagnostics;

namespace EzioHost.Sistema;

/// <summary>Descobre a música atual pelo título da janela do Spotify.</summary>
public static class Spotify
{
    public static string MusicaAtual()
    {
        try
        {
            // Método 1: busca direta pelo processo Spotify com título de janela
            var spotifyProc = Process.GetProcessesByName("Spotify")
                                     .FirstOrDefault(p => !string.IsNullOrEmpty(p.MainWindowTitle));

            if (spotifyProc != null)
            {
                string title = spotifyProc.MainWindowTitle;
                // Se o título tem um traço (Ex: "Queen - Bohemian Rhapsody"), é música.
                // Se for só "Spotify" ou "Spotify Free", está pausado.
                return title.Contains('-') ? title : "Spotify Pausado";
            }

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

        return "Nenhuma Música";
    }
}
