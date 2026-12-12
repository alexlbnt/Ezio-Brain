using System.Diagnostics;
using Ezio.Contratos;
using EzioHost.Eventos;
using EzioHost.Servicos;
using EzioHost.Sistema;
using static EzioHost.Voz.Fala;

namespace EzioHost.Voz;

/// <summary>Executa o comando interno reconhecido pelo <see cref="Ouvido"/>.</summary>
public sealed class ExecutorComandos
{
    private readonly ICerebro _cerebro;
    private readonly Clima _clima;
    private readonly Anotacoes _anotacoes;
    private readonly MonitorSistema _monitor;
    private readonly Ouvido _ouvido;
    private readonly EstadoEzio _estado;
    private readonly ControleRosto _rosto;
    private readonly SessaoConversa _conversa;

    public ExecutorComandos(ICerebro cerebro, Clima clima, Anotacoes anotacoes, MonitorSistema monitor, Ouvido ouvido, EstadoEzio estado, ControleRosto rosto, SessaoConversa conversa)
    {
        _conversa = conversa;
        _cerebro = cerebro;
        _clima = clima;
        _anotacoes = anotacoes;
        _monitor = monitor;
        _ouvido = ouvido;
        _estado = estado;
        _rosto = rosto;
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
                _rosto.AoPensar();
                string dadosClima = await _clima.TemperaturaGoianiaAsync();

                string prompt = $@"
                O Alex acordou o sistema às {agora:HH:mm}.
                Status: CPU {cpu}%. Clima Goiânia: {dadosClima}.
                Instrução: Aja como JARVIS. Seja fluido, natural e levemente sarcástico.
              ";

                await ResponderCerebroAsync(prompt);
                break;
            }
            case "clima":
            {
                _rosto.AoPensar();
                string dadosClima = await _clima.TemperaturaGoianiaAsync();
                await ResponderCerebroAsync($"O usuário quer saber do tempo (Goiânia: {dadosClima}). Fale de forma descontraída.");
                break;
            }
            case "ler_clipboard":
            {
                string conteudo = AreaTransferencia.LerTexto();
                if (string.IsNullOrWhiteSpace(conteudo)) { Responder("Nada copiado."); break; }
                if (conteudo.Length > 2000) conteudo = conteudo.Substring(0, 2000);
                await ResponderCerebroAsync($"Resuma este texto de forma coloquial e fluida em Português: '{conteudo}'");
                break;
            }
            case "conversar":
                // Fora do evento do reconhecedor: a conversa pausa a sessão de comandos e dura minutos.
                _ = Task.Run(_conversa.ConversarAsync);
                break;
            case "anotar":
                // Roda fora do evento do reconhecedor, porque o ditado precisa parar a sessão de comandos.
                _ = Task.Run(AnotarAsync);
                break;
            case "ler_notas":
            {
                string notas = _anotacoes.Ler();
                if (string.IsNullOrWhiteSpace(notas)) Responder("Vazio.");
                else await ResponderCerebroAsync($"Leia essas notas de forma natural, como uma conversa: '{notas}'");
                break;
            }
            case "limpar_notas": _anotacoes.Limpar(); Responder("Limpo."); break;
            case "status":
            {
                var cpu = _monitor.CpuPercentual();
                await ResponderCerebroAsync($"CPU {cpu}%. Dê um status report rápido e fluido.");
                break;
            }
            case "bloquear": Responder("Iniciando bloqueio."); WindowsNativo.BloquearTela(); break;
            case "quem_sou": await ResponderCerebroAsync("Quem é você? Responda curto e natural."); break;

            // RÁPIDOS
            case "volume_mais": WindowsNativo.AumentarVolume(); break;
            case "volume_menos": WindowsNativo.DiminuirVolume(); break;
            case "proxima": WindowsNativo.ProximaMusica(); break;
            case "play_pause": WindowsNativo.TocarPausar(); break;
            case "mudo": WindowsNativo.Mudo(); break;
            case "abrir_chrome": AbrirApp("Google Chrome"); break;
            case "abrir_spotify": AbrirApp("Spotify"); break;
            case "abrir_code": AbrirApp("Visual Studio Code"); break;
            case "abrir_calculadora": AbrirApp("Calculadora"); break;
        }
    }

    // Pensando enquanto o cérebro responde; a resposta é falada como Resposta, e um erro com cara de bravo.
    private async Task ResponderCerebroAsync(string prompt)
    {
        _rosto.AoPensar();
        var resposta = await _cerebro.PerguntarAsync(prompt);
        if (resposta.Falhou) _rosto.AoErro();
        Responder(resposta.Texto, TipoFala.Resposta);
    }

    private async Task AnotarAsync()
    {
        string? texto = await _ouvido.DitarAsync();
        if (texto == null) return; // o Ouvido já avisou o motivo

        _anotacoes.Adicionar(texto);
        Console.WriteLine($"[EZIO] Anotado: '{texto}'");
        Responder("Anotado.");
    }

    /// <summary>Quem abre os aplicativos (no Windows, <see cref="AcoesWindows"/>).</summary>
    public IAcoesPc? Acoes { get; set; }

    private void AbrirApp(string nome)
    {
        if (Acoes == null) return;
        try
        {
            var (abriu, texto) = Acoes.AbrirPrograma(nome);
            Responder(abriu ? $"{nome}." : texto);
        }
        catch (Exception ex) { Console.WriteLine($"[APPS] Falha ao abrir {nome}: {ex.Message}"); }
    }
}
