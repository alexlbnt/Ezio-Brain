using System.Diagnostics;
using EzioHost.Servicos;
using EzioHost.Sistema;
using static EzioHost.Voz.Fala;

namespace EzioHost.Voz;

/// <summary>Executa o comando interno reconhecido pelo <see cref="Ouvido"/>.</summary>
public sealed class ExecutorComandos
{
    private readonly Gemini _gemini;
    private readonly Clima _clima;
    private readonly Anotacoes _anotacoes;
    private readonly MonitorSistema _monitor;
    private readonly Ouvido _ouvido;
    private readonly EstadoEzio _estado;

    public ExecutorComandos(Gemini gemini, Clima clima, Anotacoes anotacoes, MonitorSistema monitor, Ouvido ouvido, EstadoEzio estado)
    {
        _gemini = gemini;
        _clima = clima;
        _anotacoes = anotacoes;
        _monitor = monitor;
        _ouvido = ouvido;
        _estado = estado;
    }

    public async Task ExecutarAsync(string comando)
    {
        _estado.UltimaInteracaoVoz = DateTime.Now;

        switch (comando)
        {
            case "acordar":
            {
                var agora = DateTime.Now;
                var cpu = _monitor.CpuPercentual();
                string dadosClima = await _clima.TemperaturaGoianiaAsync();

                string prompt = $@"
                O Alex acordou o sistema às {agora:HH:mm}.
                Status: CPU {cpu}%. Clima Goiânia: {dadosClima}.
                Instrução: Aja como JARVIS. Seja fluido, natural e levemente sarcástico.
              ";

                Responder(await _gemini.PerguntarAsync(prompt));
                break;
            }
            case "clima":
            {
                string dadosClima = await _clima.TemperaturaGoianiaAsync();
                Responder(await _gemini.PerguntarAsync($"O usuário quer saber do tempo (Goiânia: {dadosClima}). Fale de forma descontraída."));
                break;
            }
            case "ler_clipboard":
            {
                string conteudo = AreaTransferencia.LerTexto();
                if (string.IsNullOrWhiteSpace(conteudo)) { Responder("Nada copiado."); break; }
                if (conteudo.Length > 2000) conteudo = conteudo.Substring(0, 2000);
                Responder(await _gemini.PerguntarAsync($"Resuma este texto de forma coloquial e fluida em Português: '{conteudo}'"));
                break;
            }
            case "anotar":
                // Roda fora do evento do reconhecedor, porque o ditado precisa parar a sessão de comandos.
                _ = Task.Run(AnotarAsync);
                break;
            case "ler_notas":
            {
                string notas = _anotacoes.Ler();
                if (string.IsNullOrWhiteSpace(notas)) Responder("Vazio.");
                else Responder(await _gemini.PerguntarAsync($"Leia essas notas de forma natural, como uma conversa: '{notas}'"));
                break;
            }
            case "limpar_notas": _anotacoes.Limpar(); Responder("Limpo."); break;
            case "status":
            {
                var cpu = _monitor.CpuPercentual();
                Responder(await _gemini.PerguntarAsync($"CPU {cpu}%. Dê um status report rápido e fluido."));
                break;
            }
            case "bloquear": Responder("Iniciando bloqueio."); WindowsNativo.BloquearTela(); break;
            case "quem_sou": Responder(await _gemini.PerguntarAsync("Quem é você? Responda curto e natural.")); break;

            // RÁPIDOS
            case "volume_mais": WindowsNativo.AumentarVolume(); break;
            case "volume_menos": WindowsNativo.DiminuirVolume(); break;
            case "proxima": WindowsNativo.ProximaMusica(); break;
            case "play_pause": WindowsNativo.TocarPausar(); break;
            case "mudo": WindowsNativo.Mudo(); break;
            case "abrir_chrome": Responder("Chrome."); Process.Start("explorer", "chrome.exe"); break;
            case "abrir_spotify": Responder("Spotify."); Process.Start("explorer", "spotify.exe"); break;
            case "abrir_code": Responder("VS Code."); try { Process.Start("explorer", "code"); } catch { } break;
            case "abrir_calculadora": Process.Start("calc.exe"); break;
        }
    }

    private async Task AnotarAsync()
    {
        string? texto = await _ouvido.DitarAsync();
        if (texto == null) return; // o Ouvido já avisou o motivo

        _anotacoes.Adicionar(texto);
        Console.WriteLine($"[EZIO] Anotado: '{texto}'");
        Responder("Anotado.");
    }
}
