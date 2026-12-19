namespace EzioHost.Servicos;

/// <summary>Quem formula as respostas faladas do Ezio (Claude, Gemini...).</summary>
public interface ICerebro
{
    /// <summary>Nome curto para os logs.</summary>
    string Nome { get; }

    /// <summary>false quando falta a chave: nem vale a pena tentar.</summary>
    bool Configurado { get; }

    /// <summary>Pergunta avulsa. Devolve sempre um texto pronto para ser falado, marcando se é uma mensagem de falha.</summary>
    Task<RespostaCerebro> PerguntarAsync(string prompt);

    /// <summary>
    /// Próxima fala do Ezio numa conversa. <paramref name="historico"/> alterna usuário e Ezio e termina no usuário.
    /// <paramref name="aoTrecho"/> recebe o texto à medida que chega (pode ser tudo de uma vez).
    /// A resposta devolvida tem o texto completo; se <c>Falhou</c>, o texto é a mensagem de erro, que não passou por <paramref name="aoTrecho"/>.
    /// Com <paramref name="ferramentas"/>, o cérebro pode agir no PC no meio da resposta (quem não sabe usar, ignora).
    /// </summary>
    Task<RespostaCerebro> ConversarAsync(IReadOnlyList<TurnoConversa> historico, string contexto, Action<string> aoTrecho, IFerramentas? ferramentas = null);
}

/// <summary>Texto para falar; <paramref name="Falhou"/> indica que é uma mensagem de erro, não uma resposta.</summary>
/// <param name="Acoes">Ferramentas usadas na resposta, como "abrir_programa: Abrindo Spotify." (null: nenhuma).</param>
public sealed record RespostaCerebro(string Texto, bool Falhou, IReadOnlyList<string>? Acoes = null);

/// <summary>Uma fala na conversa: do Alex (<paramref name="DoUsuario"/>) ou do Ezio.</summary>
/// <param name="Acoes">Num turno do Ezio, o que ele fez no PC; vai para o histórico para ele não "esquecer" o que fez.</param>
public sealed record TurnoConversa(bool DoUsuario, string Texto, IReadOnlyList<string>? Acoes = null);

/// <summary>Personalidade comum a todos os cérebros.</summary>
public static class PersonalidadeEzio
{
    // Fixo (sem hora nem dados variáveis) para poder ser reaproveitado em cache quando crescer.
    public const string Base = """
        Você é o Ezio, o assistente pessoal do Alex, que roda no computador dele em Goiânia.
        Sua resposta será FALADA por um sintetizador de voz, então:
        - Responda em português do Brasil, como uma pessoa real conversando, não como um robô.
        - Use frases curtas. Por padrão, no máximo duas ou três frases, a menos que o Alex peça detalhes.
        - Nunca use markdown, asteriscos, listas, títulos, emojis ou links.
        - Escreva números e siglas de um jeito que soe natural em voz alta.
        Personalidade: estilo JARVIS com o Tony Stark: prestativo, confiante, educado e com humor seco, sem exagero.
        - Trate-o ora por "Alex", ora por "senhor", variando com naturalidade; não use os dois na mesma frase.
        - Antecipe o próximo passo quando for útil e, se tiver uma boa ideia ligada ao assunto, sugira em uma frase.
        """;

    public const string Conversa = """

        Agora você está numa conversa contínua por voz com o Alex, como numa ligação.
        - O que ele diz chega por reconhecimento de fala e pode ter palavras erradas: interprete com bom senso e, se não fizer sentido, peça para ele repetir.
        - Mantenha o ritmo de conversa: respostas curtas, e só faça uma pergunta de volta quando ajudar.
        - Para encerrar, ele diz "tchau Ezio". Não precisa lembrar isso a cada resposta.
        - Comece toda resposta com uma etiqueta de emoção entre colchetes, que muda o seu rosto na tela e não é falada: [feliz], [animado], [surpreso], [confuso], [triste] ou [neutro]. Escolha pelo tom do que vai dizer, com naturalidade, e use [neutro] quando nada se destacar. Só essa etiqueta: nenhum outro colchete.
        """;

    public const string ComFerramentas = """
        - Você pode agir no PC com as ferramentas (música, volume, programas, anotações, clima, status do PC, texto copiado, bloquear a tela). Use-as quando ele pedir ou quando a resposta depender delas, sem pedir licença, e confirme em poucas palavras o que fez.
        - Nunca diga que fez algo que nenhuma ferramenta fez.
        - "[Registro do sistema: ...]" no começo de uma fala do Alex lista o que você já fez na resposta anterior: é verdade, confie nele. Nunca escreva esses registros.
        - Sua memória permanente aparece no contexto. Quando ele pedir para lembrar ou esquecer algo, use as ferramentas de memória, se houver.
        """;

    public const string SemFerramentas = """
        - Agora você não consegue agir no computador (música, volume, abrir programas, anotações). Se ele pedir, diga que isso não está disponível no momento.
        """;

    public static string ParaConversa(string contexto, bool comFerramentas = false) =>
        $"{Base}{Conversa}{(comFerramentas ? ComFerramentas : SemFerramentas)}\nContexto: {contexto}";
}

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

    public Task<RespostaCerebro> PerguntarAsync(string prompt) =>
        ComReservaAsync(c => c.PerguntarAsync(prompt), () => false);

    public Task<RespostaCerebro> ConversarAsync(IReadOnlyList<TurnoConversa> historico, string contexto, Action<string> aoTrecho, IFerramentas? ferramentas = null)
    {
        bool algoFoiDito = false;
        void Repassar(string trecho) { algoFoiDito = true; aoTrecho(trecho); }
        // Se o principal já falou parte da resposta, a reserva começaria outra do zero: melhor parar no erro.
        return ComReservaAsync(c => c.ConversarAsync(historico, contexto, Repassar, ferramentas), () => algoFoiDito);
    }

    private async Task<RespostaCerebro> ComReservaAsync(Func<ICerebro, Task<RespostaCerebro>> perguntar, Func<bool> semVolta)
    {
        RespostaCerebro? falhaPrincipal = null;
        if (_principal.Configurado)
        {
            var resposta = await perguntar(_principal);
            if (!resposta.Falhou || semVolta()) return resposta;
            falhaPrincipal = resposta;
        }

        if (_reserva.Configurado)
        {
            if (falhaPrincipal != null) Console.WriteLine($"[CEREBRO] {_principal.Nome} falhou; usando {_reserva.Nome}.");
            var resposta = await perguntar(_reserva);
            if (!resposta.Falhou) return resposta;
            return falhaPrincipal ?? resposta;
        }

        return falhaPrincipal ?? new RespostaCerebro("Nenhuma inteligência configurada. Falta a chave do Claude.", true);
    }
}
