namespace EzioHost.Servicos;

/// <summary>Quem formula as respostas faladas do Ezio (Claude, Gemini...).</summary>
public interface ICerebro
{
    /// <summary>Nome curto para os logs.</summary>
    string Nome { get; }

    /// <summary>false quando falta a chave: nem vale a pena tentar.</summary>
    bool Configurado { get; }

    /// <summary>Devolve sempre um texto pronto para ser falado, marcando se é uma mensagem de falha.</summary>
    Task<RespostaCerebro> PerguntarAsync(string prompt);
}

/// <summary>Texto para falar; <paramref name="Falhou"/> indica que é uma mensagem de erro, não uma resposta.</summary>
public sealed record RespostaCerebro(string Texto, bool Falhou);

/// <summary>
/// Pergunta ao cérebro principal e, se ele não estiver configurado ou falhar, ao de reserva.
/// Se os dois falharem, fala o erro do principal (é o que interessa consertar).
/// </summary>
public sealed class CerebroComReserva : ICerebro
{
    private readonly ICerebro _principal;
    private readonly ICerebro _reserva;

    public CerebroComReserva(ICerebro principal, ICerebro reserva)
    {
        _principal = principal;
        _reserva = reserva;
    }

    public string Nome => $"{_principal.Nome}+{_reserva.Nome}";
    public bool Configurado => _principal.Configurado || _reserva.Configurado;

    public async Task<RespostaCerebro> PerguntarAsync(string prompt)
    {
        RespostaCerebro? falhaPrincipal = null;
        if (_principal.Configurado)
        {
            var resposta = await _principal.PerguntarAsync(prompt);
            if (!resposta.Falhou) return resposta;
            falhaPrincipal = resposta;
        }

        if (_reserva.Configurado)
        {
            if (falhaPrincipal != null) Console.WriteLine($"[CEREBRO] {_principal.Nome} falhou; usando {_reserva.Nome}.");
            var resposta = await _reserva.PerguntarAsync(prompt);
            if (!resposta.Falhou) return resposta;
            return falhaPrincipal ?? resposta;
        }

        return falhaPrincipal ?? new RespostaCerebro("Nenhuma inteligência configurada. Falta a chave do Claude.", true);
    }
}
