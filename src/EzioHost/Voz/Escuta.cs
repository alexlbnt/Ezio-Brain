using Ezio.Contratos;

namespace EzioHost.Voz;

/// <summary>O microfone, visto pelo modo conversa (o <see cref="Ouvido"/>; nos testes, um falso).</summary>
public interface IEscuta
{
    /// <summary>Para os comandos de voz; cada pausa precisa de um <see cref="RetomarAsync"/>.</summary>
    Task PausarAsync();
    Task RetomarAsync();
    Task<ResultadoEscuta> OuvirLivreAsync(TimeSpan silencioInicial);

    /// <summary>Transcreve um áudio já gravado (PCM 16 kHz, 16 bits, mono): o "Ezio, ..." dito de uma vez.</summary>
    Task<ResultadoEscuta> TranscreverAsync(byte[] audio) => Task.FromResult(ResultadoEscuta.NaoEntendido);
}

/// <summary>A voz do Ezio, vista pelo modo conversa (a <see cref="Fala"/>; nos testes, uma falsa).</summary>
public interface IFalante
{
    /// <summary>Fala e só retorna quando terminar.</summary>
    Task FalarAsync(string texto, TipoFala tipo);

    /// <summary>Adianta a geração do áudio de uma frase que vem logo depois.</summary>
    void Preparar(string texto) { }

    /// <summary>Som curto de "estou ouvindo".</summary>
    Task BiparAsync() => Task.CompletedTask;
}

public sealed class FalaDoEzio : IFalante
{
    public Task FalarAsync(string texto, TipoFala tipo) => Fala.FalarAsync(texto, tipo);
    public void Preparar(string texto) => Fala.Preparar(texto);
    public Task BiparAsync() => Fala.BiparAsync();
}

/// <summary>Silencio: ninguém falou. NaoEntendido: houve som, mas o reconhecimento não tirou uma frase dele.</summary>
public enum DesfechoEscuta { Frase, Silencio, NaoEntendido, Erro }

/// <summary>O que a escuta livre captou. <c>Erro</c> traz uma mensagem pronta para ser falada.</summary>
public sealed record ResultadoEscuta(DesfechoEscuta Desfecho, string? Texto = null, string? Erro = null)
{
    public static readonly ResultadoEscuta Silencio = new(DesfechoEscuta.Silencio);
    public static readonly ResultadoEscuta NaoEntendido = new(DesfechoEscuta.NaoEntendido);
    public static ResultadoEscuta DeFrase(string texto) => new(DesfechoEscuta.Frase, Texto: texto);
    public static ResultadoEscuta Falha(string mensagem) => new(DesfechoEscuta.Erro, Erro: mensagem);
}
