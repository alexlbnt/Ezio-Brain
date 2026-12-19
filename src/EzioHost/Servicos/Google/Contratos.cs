namespace EzioHost.Servicos.Google;

/// <param name="DiaInteiro">Sem hora: <paramref name="Fim"/> é o começo do dia seguinte ao último.</param>
/// <param name="AvisoMinutos">Lembrete próprio do compromisso, em minutos antes; null quando ele usa o padrão da agenda.</param>
public sealed record Compromisso(string Id, string Titulo, DateTimeOffset Inicio, DateTimeOffset Fim, bool DiaInteiro = false, string? Local = null, int? AvisoMinutos = null);

/// <param name="Prazo">O Google Tarefas só guarda o dia, sem hora.</param>
public sealed record Tarefa(string Id, string Titulo, DateOnly? Prazo = null, string? Notas = null);

/// <summary>O que criar ou mudar num compromisso; numa mudança, null é "deixe como está".</summary>
public sealed record DadosCompromisso(string? Titulo = null, DateTimeOffset? Inicio = null, DateTimeOffset? Fim = null,
    bool DiaInteiro = false, string? Local = null, int? LembreteMinutos = null);

public interface IAgenda
{
    /// <summary>Compromissos que tocam o intervalo, em ordem de início.</summary>
    Task<IReadOnlyList<Compromisso>> ListarAsync(DateTimeOffset de, DateTimeOffset ate);
    Task CriarAsync(DadosCompromisso dados);
    Task AlterarAsync(string id, DadosCompromisso dados);
    Task CancelarAsync(string id);
}

public interface ITarefas
{
    /// <summary>Tarefas pendentes; as com prazo primeiro, da mais próxima para a mais distante.</summary>
    Task<IReadOnlyList<Tarefa>> PendentesAsync();
    Task CriarAsync(string titulo, DateOnly? prazo, string? notas);
    Task ConcluirAsync(string id);
}

/// <summary>A autorização do Alex para usar a conta Google dele.</summary>
public interface IAcessoGoogle
{
    bool Conectado { get; }
    /// <summary>Abre o navegador para o Alex autorizar e espera a resposta. Devolve se deu certo.</summary>
    Task<bool> ConectarAsync();
}

/// <summary>Falha com uma mensagem que pode ser dita ao Alex.</summary>
public sealed class FalhaGoogleException(string mensagem) : Exception(mensagem);
