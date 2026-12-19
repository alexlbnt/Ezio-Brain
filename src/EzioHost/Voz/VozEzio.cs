namespace EzioHost.Voz;

/// <summary>
/// Escolhe quem gera o áudio: a voz principal (Azure) e, se ela falhar, a do Windows. Depois de uma
/// falha, a principal fica de lado por <see cref="Descanso"/> para não atrasar cada frase tentando de novo.
/// <see cref="Preparar"/> começa a gerar o áudio de uma frase antes da hora de falá-la.
/// </summary>
public sealed class VozEzio
{
    public static readonly TimeSpan Descanso = TimeSpan.FromMinutes(2);
    private const int MaxPreparadas = 20;

    private readonly ISintetizador? _principal;
    private readonly ISintetizador _reserva;
    private readonly TimeProvider _relogio;
    private readonly object _trava = new();
    private readonly Dictionary<string, Task<byte[]>> _preparadas = new();
    private DateTimeOffset _principalVoltaEm = DateTimeOffset.MinValue;

    public VozEzio(ISintetizador? principal, ISintetizador reserva, TimeProvider relogio)
    {
        _principal = principal;
        _reserva = reserva;
        _relogio = relogio;
    }

    /// <summary>Começa a gerar o áudio de <paramref name="texto"/> em segundo plano.</summary>
    public void Preparar(string texto)
    {
        lock (_trava)
        {
            if (_preparadas.ContainsKey(texto)) return;
            if (_preparadas.Count >= MaxPreparadas) _preparadas.Clear(); // preparadas e nunca faladas (ex.: erro no meio)
            _preparadas[texto] = GerarAsync(texto);
        }
    }

    /// <summary>Áudio WAV de <paramref name="texto"/>; usa o preparado, se houver.</summary>
    public Task<byte[]> ObterAudioAsync(string texto)
    {
        lock (_trava)
        {
            if (_preparadas.Remove(texto, out var pronta)) return pronta;
        }
        return GerarAsync(texto);
    }

    private async Task<byte[]> GerarAsync(string texto)
    {
        if (_principal != null && PrincipalDisponivel())
        {
            try { return await _principal.SintetizarAsync(texto); }
            catch (Exception ex)
            {
                lock (_trava) _principalVoltaEm = _relogio.GetUtcNow() + Descanso;
                Console.WriteLine($"[VOZ] {_principal.Nome} falhou ({ex.Message}); usando a voz do Windows por {Descanso.TotalMinutes:0} min.");
            }
        }
        return await _reserva.SintetizarAsync(texto);
    }

    private bool PrincipalDisponivel()
    {
        lock (_trava) return _relogio.GetUtcNow() >= _principalVoltaEm;
    }
}
