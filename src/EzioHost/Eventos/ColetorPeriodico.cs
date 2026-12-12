using Ezio.Contratos;
using EzioHost.Servicos;
using EzioHost.Sistema;

namespace EzioHost.Eventos;

/// <summary>
/// Publica no barramento o que muda sozinho: telemetria a cada 2 s, música e anotações só quando
/// mudam, clima a cada 15 min.
/// </summary>
public sealed class ColetorPeriodico
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan IntervaloClima = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan IntervaloClimaAposFalha = TimeSpan.FromMinutes(1);
    private const string ClimaSemDados = "sem dados";
    private const int LinhasDeAnotacoes = 5;

    private readonly BarramentoEventos _barramento;
    private readonly MonitorSistema _monitor;
    private readonly Clima _clima;
    private readonly Anotacoes _anotacoes;
    private readonly TimeProvider _relogio;

    private InfoMusica? _ultimaMusica;
    private IReadOnlyList<string>? _ultimasAnotacoes;
    private string? _ultimoClima;
    private DateTimeOffset _proximoClima;
    private Task _consultaClima = Task.CompletedTask;

    public ColetorPeriodico(BarramentoEventos barramento, MonitorSistema monitor, Clima clima,
        Anotacoes anotacoes, TimeProvider relogio)
    {
        _barramento = barramento;
        _monitor = monitor;
        _clima = clima;
        _anotacoes = anotacoes;
        _relogio = relogio;
    }

    public async Task RodarAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Intervalo, _relogio);
        _proximoClima = _relogio.GetUtcNow();
        try
        {
            do
            {
                // Uma volta ruim (Spotify, disco, contador de CPU) não pode derrubar a coleta inteira.
                try { Volta(); }
                catch (Exception ex) { Console.WriteLine($"[COLETOR] Falha na volta: {ex.Message}"); }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { }
    }

    private void Volta()
    {
        _monitor.Amostrar(); // único amostrador: /api/status e o executor leem o valor guardado
        _barramento.Publicar(new EventoTelemetria(_monitor.CpuPercentual(), _monitor.RamLivreMb()));

        var musica = Spotify.Atual();
        if (!musica.Equals(_ultimaMusica))
        {
            _ultimaMusica = musica;
            _barramento.Publicar(new EventoMusica(musica));
        }

        var linhas = _anotacoes.UltimasLinhas(LinhasDeAnotacoes);
        if (_ultimasAnotacoes == null || !linhas.SequenceEqual(_ultimasAnotacoes))
        {
            _ultimasAnotacoes = linhas;
            _barramento.Publicar(new EventoAnotacoes(linhas));
        }

        // O clima roda à parte: uma consulta lenta (timeout de 30 s) não pode atrasar a telemetria.
        if (_relogio.GetUtcNow() >= _proximoClima && _consultaClima.IsCompleted)
        {
            _proximoClima = _relogio.GetUtcNow() + IntervaloClima; // ajustado em AtualizarClimaAsync se falhar
            _consultaClima = AtualizarClimaAsync();
        }
    }

    private async Task AtualizarClimaAsync()
    {
        try
        {
            string temperatura = await _clima.TemperaturaGoianiaAsync();

            // Falha não pode deixar a ilha 15 min sem clima (ex.: rede ainda subindo na inicialização):
            // tenta de novo em 1 min. Sucesso mantém os 15 min.
            if (temperatura == ClimaSemDados) _proximoClima = _relogio.GetUtcNow() + IntervaloClimaAposFalha;

            if (temperatura != _ultimoClima)
            {
                _ultimoClima = temperatura;
                _barramento.Publicar(new EventoClima(temperatura));
            }
        }
        catch (Exception ex) { Console.WriteLine($"[COLETOR] Falha no clima: {ex.Message}"); }
    }
}
