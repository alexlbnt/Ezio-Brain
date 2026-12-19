using EzioHost.Servicos.Google;

namespace EzioHost.Servicos;

/// <summary>Período em que o Ezio não fala por conta própria. Pode atravessar a meia-noite.</summary>
public sealed record HorarioSilencio(TimeOnly Inicio, TimeOnly Fim)
{
    public static readonly HorarioSilencio Padrao = new(new TimeOnly(22, 0), new TimeOnly(7, 0));

    /// <summary>Lê "22:00" e "07:00"; o que faltar ou não fizer sentido fica como no padrão.</summary>
    public static HorarioSilencio Ler(string? inicio, string? fim) => new(
        TimeOnly.TryParse(inicio, out var i) ? i : Padrao.Inicio,
        TimeOnly.TryParse(fim, out var f) ? f : Padrao.Fim);

    public bool Vale(DateTimeOffset quando) => TimeOnly.FromTimeSpan(quando.TimeOfDay).IsBetween(Inicio, Fim);
}

/// <summary>Guarda em arquivo o último dia em que cada coisa diária foi feita, para um reinício não repeti-la.</summary>
public sealed class FeitosDoDia(string pasta)
{
    private readonly string _arquivo = Path.Combine(pasta, "iniciativa.txt");
    private readonly object _trava = new();

    public bool Feito(string chave, DateOnly dia) { lock (_trava) return Ler().GetValueOrDefault(chave) == $"{dia:yyyy-MM-dd}"; }

    public void Marcar(string chave, DateOnly dia)
    {
        lock (_trava)
        {
            var feitos = Ler();
            feitos[chave] = $"{dia:yyyy-MM-dd}";
            try
            {
                Directory.CreateDirectory(pasta);
                File.WriteAllLines(_arquivo, feitos.Select(f => $"{f.Key}={f.Value}"));
            }
            catch (Exception ex) { Console.WriteLine($"[AVISOS] Não guardei '{chave}': {ex.Message}"); }
        }
    }

    private Dictionary<string, string> Ler()
    {
        try
        {
            return File.Exists(_arquivo)
                ? File.ReadAllLines(_arquivo).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).DistinctBy(p => p[0]).ToDictionary(p => p[0], p => p[1])
                : [];
        }
        catch (IOException) { return []; }
    }
}

/// <summary>
/// Avisos que o Ezio fala sem ser chamado: antes de cada compromisso (10 minutos, ou o lembrete dele) e, no fim da tarde, as tarefas
/// que vencem hoje. No horário de silêncio ou com o Alex ocupado, espera; se o momento passar, desiste.
/// </summary>
/// <param name="ocupado">Conversa em andamento, ditado, ou microfone em uso por outro programa.</param>
public sealed class Avisos(AgendaDoDia agenda, HorarioSilencio silencio, FeitosDoDia feitos, Func<bool> ocupado, Func<string, Task> falar, TimeProvider relogio)
{
    public static readonly TimeSpan Antecedencia = TimeSpan.FromMinutes(10);
    /// <summary>Um lembrete próprio mais longo que isto ("um dia antes") fica só com o Google; o Ezio usa a antecedência normal.</summary>
    private const int MaiorLembrete = 60;
    /// <summary>Um aviso que esperou (chamada, silêncio) ainda vale até este tempo depois do começo.</summary>
    public static readonly TimeSpan Tolerancia = TimeSpan.FromMinutes(5);
    /// <summary>O Google Tarefas só guarda o dia, então o lembrete tem hora fixa, ainda com tempo de resolver.</summary>
    public static readonly TimeOnly HoraDasTarefas = new(17, 0);
    private static readonly TimeSpan ValidadeDoUltimo = TimeSpan.FromMinutes(15);

    // Quando avisar de cada compromisso. Mudou de horário ou de lembrete, é outro aviso.
    private readonly Dictionary<(string Id, DateTimeOffset Inicio, int? Lembrete), DateTimeOffset> _quando = [];
    private readonly HashSet<(string Id, DateTimeOffset Inicio, int? Lembrete)> _avisados = [];
    private DateOnly _dia;
    private volatile Tuple<string, DateTimeOffset>? _ultimo;

    /// <summary>O último aviso, enquanto recente: o Alex pode responder a ele ("adia isso").</summary>
    public string? Recente() => _ultimo is { } u && relogio.GetLocalNow() - u.Item2 < ValidadeDoUltimo ? $"às {u.Item2:HH:mm}, \"{u.Item1}\"" : null;

    public async Task RodarAsync(CancellationToken parada)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        try
        {
            while (await timer.WaitForNextTickAsync(parada))
            {
                try { await VerificarAsync(); }
                catch (Exception ex) { Console.WriteLine($"[AVISOS] Falha: {ex.Message}"); }
            }
        }
        catch (OperationCanceledException) { }
    }

    public async Task VerificarAsync()
    {
        if (!HaAlgo() || silencio.Vale(relogio.GetLocalNow()) || ocupado()) return;

        // Pode ter sido cancelado, adiado ou concluído no celular: confere antes de falar.
        await agenda.AtualizarAsync();
        if (!HaAlgo() || ocupado()) return;

        var agora = relogio.GetLocalNow();
        var hoje = DateOnly.FromDateTime(agora.Date);
        var partes = new List<string>();
        foreach (var c in Compromissos(agora))
        {
            _avisados.Add((c.Id, c.Inicio, c.AvisoMinutos));
            partes.Add(Frase(c, agora));
        }
        if (TarefasPendentes(agora) is { } tarefas)
        {
            feitos.Marcar("tarefas", hoje);
            if (tarefas.Count > 0) partes.Add(Frase(tarefas));
        }
        if (partes.Count == 0) return;

        string texto = "Alex, " + string.Join(" E ", partes);
        _ultimo = Tuple.Create(texto, agora);
        Console.WriteLine($"[AVISOS] {texto}");
        await falar(texto);
    }

    private bool HaAlgo()
    {
        var agora = relogio.GetLocalNow();
        return Compromissos(agora).Count > 0 || TarefasPendentes(agora) != null;
    }

    private List<Compromisso> Compromissos(DateTimeOffset agora)
    {
        if (agenda.Hoje() is not { } hoje) return [];
        // Na primeira olhada do dia (ou depois de ligar o PC), o que está perto é avisado já.
        bool primeiraOlhada = _dia != hoje.Dia;
        if (primeiraOlhada)
        {
            _dia = hoje.Dia;
            _quando.Clear();
            _avisados.Clear();
        }
        var naHora = new List<Compromisso>();
        foreach (var c in hoje.Compromissos.Where(c => !c.DiaInteiro))
        {
            var chave = (c.Id, c.Inicio, c.AvisoMinutos);
            if (!_quando.TryGetValue(chave, out var quando))
            {
                // Marcado em cima da hora ("me lembra daqui a cinco minutos"): ele acabou de marcar, então avisa no começo.
                quando = c.Inicio - (c.AvisoMinutos is { } m and <= MaiorLembrete ? TimeSpan.FromMinutes(m) : Antecedencia);
                if (!primeiraOlhada && agora > quando) quando = c.Inicio;
                _quando[chave] = quando;
            }
            if (agora >= quando && agora < c.Inicio + Tolerancia && !_avisados.Contains(chave)) naHora.Add(c);
        }
        return naHora;
    }

    // null: não é hora ou já foi; vazia: é hora e não há nada pendente.
    private List<Tarefa>? TarefasPendentes(DateTimeOffset agora)
    {
        if (agenda.Hoje() is not { } hoje || TimeOnly.FromTimeSpan(agora.TimeOfDay) < HoraDasTarefas || feitos.Feito("tarefas", hoje.Dia)) return null;
        return hoje.Tarefas.Where(t => t.Prazo == hoje.Dia).ToList();
    }

    private static string Frase(Compromisso c, DateTimeOffset agora)
    {
        int minutos = (int)Math.Ceiling((c.Inicio - agora).TotalMinutes);
        string local = c.Local == null ? "" : $", em {c.Local}";
        return minutos switch
        {
            > 1 => $"{c.Titulo} começa em {minutos} minutos{local}.",
            1 => $"{c.Titulo} começa em um minuto{local}.",
            _ => $"está na hora: {c.Titulo}{local}.",
        };
    }

    private static string Frase(List<Tarefa> tarefas) => tarefas.Count switch
    {
        1 => $"ainda falta uma tarefa que vence hoje: {tarefas[0].Titulo}.",
        <= 3 => $"ainda faltam tarefas que vencem hoje: {string.Join(", ", tarefas.SkipLast(1).Select(t => t.Titulo))} e {tarefas[^1].Titulo}.",
        _ => $"ainda faltam {tarefas.Count} tarefas que vencem hoje. As primeiras são {tarefas[0].Titulo} e {tarefas[1].Titulo}.",
    };
}
