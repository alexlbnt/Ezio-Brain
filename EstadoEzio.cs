namespace EzioHost;

/// <summary>Estado compartilhado entre a voz e a API do relógio.</summary>
public sealed class EstadoEzio
{
    private long _ultimaInteracaoTicks = DateTime.MinValue.Ticks;

    public DateTime UltimaInteracaoVoz
    {
        get => new(Interlocked.Read(ref _ultimaInteracaoTicks));
        set => Interlocked.Exchange(ref _ultimaInteracaoTicks, value.Ticks);
    }

    /// <summary>Houve comando de voz nos últimos 10 segundos?</summary>
    public bool InteracaoRecente => (DateTime.Now - UltimaInteracaoVoz).TotalSeconds < 10;
}
