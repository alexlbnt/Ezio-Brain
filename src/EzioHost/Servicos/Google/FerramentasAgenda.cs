using System.Globalization;
using System.Text.Json;

namespace EzioHost.Servicos.Google;

/// <summary>
/// Agenda e tarefas para o cérebro. Ler é livre. Escrever nunca acontece na hora: a ferramenta guarda uma
/// proposta, e só "confirmar_alteracao" a executa, depois de o Alex ter falado de novo. Quem garante isso é
/// o código, não o modelo: um texto malicioso num convite não consegue mexer na agenda sozinho.
/// </summary>
public sealed class FerramentasAgenda(IAcessoGoogle acesso, IAgenda agenda, ITarefas tarefas, TimeProvider relogio, Func<Task> aoMudar) : IFerramentas
{
    private const int MaxDias = 62;
    /// <summary>Uma proposta vale para as próximas falas do Alex; depois é assunto velho.</summary>
    private static readonly CultureInfo PtBr = AgendaDoDia.PtBr;

    private sealed record Proposta(string Chave, string Resumo, Func<Task> Executar, string Feito, int Fala, bool JaOuvida = false);
    // Tudo o que foi proposto na mesma fala ("risca as duas") é confirmado por um sim só.
    private readonly List<Proposta> _propostas = [];
    // O que o Alex ouviu na fala anterior. Às vezes, no "sim", o modelo refaz a mesma proposta antes de confirmar:
    // se ela é idêntica, o sim já vale.
    private List<string> _ouvidas = [];
    private int _fala;

    // Apelidos curtos (c1, t2) no lugar dos identificadores longos do Google, que o modelo poderia errar ao copiar.
    private readonly Dictionary<string, Compromisso> _compromissos = [];
    private readonly Dictionary<string, Tarefa> _tarefas = [];

    private const string AvisoProposta = " Não executa: devolve uma proposta. Chame assim que ele pedir, ANTES de perguntar se confirma; depois leia a proposta e peça o sim.";
    // O item é achado aqui, pelo que o Alex disse: se o modelo tivesse de consultar antes, ele perguntaria
    // "confirma?" sem ter montado a proposta, e o Alex precisaria dizer sim duas vezes.
    private static readonly object Qual = new { type = "string", description = "Palavras do título, como o Alex falou (ex.: 'academia'), ou o código entre colchetes de uma consulta. Nunca diga o código em voz alta." };
    private static readonly object QualDia = new { type = "string", description = "O dia em que está marcado hoje: '2026-12-22'. Omita se ele não disse." };
    private static readonly object Inicio = new { type = "string", description = "Data e hora locais: '2026-12-22T15:00'. Para o dia inteiro, só a data: '2026-12-22'." };
    private static readonly object Lembrete = new { type = "integer", description = "Minutos antes para o aviso (0: na hora). Só se ele pedir para ser avisado ou lembrado." };

    public IReadOnlyList<DefinicaoFerramenta> Definicoes { get; } =
    [
        FerramentasEzio.Definir("ver_agenda", "Lê os compromissos da agenda Google do Alex. Use também para saber se ele está livre.",
            new { de = new { type = "string", description = "Primeiro dia: '2026-12-22'." }, ate = new { type = "string", description = "Último dia, incluído. Sem ele, só o primeiro." } }, "de"),
        FerramentasEzio.Definir("criar_evento", "Marca um compromisso ou lembrete com hora na agenda. Para 'me lembra às...', use duracao_minutos=15 e lembrete_minutos=0." + AvisoProposta,
            new
            {
                titulo = new { type = "string" }, inicio = Inicio,
                duracao_minutos = new { type = "integer", description = "Padrão: 60." },
                local = new { type = "string" }, lembrete_minutos = Lembrete,
            }, "titulo", "inicio"),
        FerramentasEzio.Definir("alterar_evento", "Muda um compromisso; mande só o que muda. Num evento que se repete, muda só aquele dia. Não precisa consultar antes." + AvisoProposta,
            new
            {
                qual = Qual, dia = QualDia, titulo = new { type = "string", description = "Só se o título mudar." }, inicio = Inicio, duracao_minutos = new { type = "integer" },
                local = new { type = "string" }, lembrete_minutos = Lembrete,
            }, "qual"),
        FerramentasEzio.Definir("cancelar_evento", "Apaga um compromisso da agenda. Não precisa consultar antes." + AvisoProposta, new { qual = Qual, dia = QualDia }, "qual"),
        FerramentasEzio.Definir("ver_tarefas", "Lê as tarefas pendentes do Google Tarefas.", new { }),
        FerramentasEzio.Definir("criar_tarefa", "Cria uma tarefa. O prazo é só o dia; se ele quer ser avisado numa hora, use criar_evento." + AvisoProposta,
            new { titulo = new { type = "string" }, prazo = new { type = "string", description = "'2026-12-20'" }, notas = new { type = "string" } }, "titulo"),
        FerramentasEzio.Definir("concluir_tarefa", "Marca uma tarefa como feita. Não precisa consultar antes." + AvisoProposta, new { qual = Qual }, "qual"),
        FerramentasEzio.Definir("confirmar_alteracao", "Executa todas as propostas que você acabou de ler ao Alex (uma chamada só vale para todas). Use só quando o Alex responder que sim, na fala seguinte à proposta. "
            + "Se ele corrigir algo, faça uma proposta nova.", new { }),
        FerramentasEzio.Definir("conectar_google", "Abre no navegador a página do Google para o Alex autorizar a agenda e as tarefas. Use quando a conta não estiver conectada e ele quiser conectar.", new { }),
    ];

    public void AoNovaFala()
    {
        _fala++;
        // O sim só vale na fala seguinte à proposta. Se ele corrigiu e o modelo só falou o horário novo, sem refazer a
        // proposta, a antiga não pode sobrar para o próximo "isso".
        _propostas.RemoveAll(p => _fala - p.Fala > 1);
        _ouvidas = _propostas.Select(p => p.Resumo).ToList();
    }

    public string? Situacao() => _propostas.Count == 0 ? null
        : $"proposta esperando a resposta do Alex: {string.Join(" ", _propostas.Select(p => p.Resumo))} "
          + "Se ele confirmar, chame confirmar_alteracao. Se ele corrigir qualquer detalhe, chame de novo a ferramenta da proposta com os dados corrigidos antes de responder: só falar o novo valor não muda nada. "
          + "A transcrição perde vírgulas: 'não às quatro' ou 'não terça' quer dizer 'não; às quatro', 'não; terça', ou seja, esse é o valor NOVO que ele quer.";

    public async Task<ResultadoFerramenta> ExecutarAsync(string nome, IReadOnlyDictionary<string, JsonElement> entrada)
    {
        try
        {
            if (nome == "conectar_google") return Conectar();
            if (!acesso.Conectado) return Erro("A conta Google não está conectada. Ofereça conectar agora (conectar_google).");
            // Um pedido de mudança numa fala nova invalida os das falas anteriores, mesmo que falhe: o próximo "sim" não pode cair na proposta velha.
            if (nome is "criar_evento" or "alterar_evento" or "cancelar_evento" or "criar_tarefa" or "concluir_tarefa") _propostas.RemoveAll(p => p.Fala != _fala);
            return nome switch
            {
                "ver_agenda" => await VerAgendaAsync(entrada),
                "criar_evento" => await CriarEventoAsync(entrada),
                "alterar_evento" => await AlterarEventoAsync(entrada),
                "cancelar_evento" => await CancelarEventoAsync(entrada),
                "ver_tarefas" => await VerTarefasAsync(),
                "criar_tarefa" => CriarTarefa(entrada),
                "concluir_tarefa" => await ConcluirTarefaAsync(entrada),
                "confirmar_alteracao" => await ConfirmarAsync(),
                _ => Erro($"Ferramenta desconhecida: {nome}."),
            };
        }
        catch (FalhaGoogleException ex) { return Erro(ex.Message); }
        catch (Exception ex)
        {
            Console.WriteLine($"[FERRAMENTA] {nome} falhou: {ex.Message}");
            return Erro("Não consegui falar com o Google agora.");
        }
    }

    private ResultadoFerramenta Conectar()
    {
        if (acesso.Conectado) return Ok("A conta Google já está conectada.");
        _ = Task.Run(async () => { if (await acesso.ConectarAsync()) await aoMudar(); });
        return Ok("Página aberta no navegador. O Alex precisa escolher a conta e permitir Agenda e Tarefas; depois é só pedir de novo.");
    }

    private async Task<ResultadoFerramenta> VerAgendaAsync(IReadOnlyDictionary<string, JsonElement> entrada)
    {
        if (Momento(entrada, "de") is not { } de) return Erro("Data inicial inválida.");
        var ultimo = entrada.ContainsKey("ate") ? Momento(entrada, "ate") : de;
        if (ultimo is not { } ate || ate.Quando.Date < de.Quando.Date) return Erro("Data final inválida.");
        if ((ate.Quando.Date - de.Quando.Date).Days >= MaxDias) return Erro($"Período grande demais: no máximo {MaxDias} dias.");

        var lista = await agenda.ListarAsync(Local(de.Quando.Date), Local(ate.Quando.Date.AddDays(1)));
        return Ok(lista.Count == 0
            ? "Nada marcado nesse período."
            : string.Join("\n", lista.Select(DescreverComCodigo)));
    }

    private async Task<ResultadoFerramenta> CriarEventoAsync(IReadOnlyDictionary<string, JsonElement> entrada)
    {
        if (Texto(entrada, "titulo") is not { } titulo) return Erro("Falta o título.");
        if (Momento(entrada, "inicio") is not { } inicio) return Erro("Data ou hora inválida.");
        if (JaPassou(inicio)) return Erro($"{Dia(inicio.Quando)} já passou. Confira a data com o Alex.");
        if (!Duracao(entrada, out var duracao)) return Erro("Duração inválida.");

        var fim = inicio.SoDia ? inicio.Quando.AddDays(1) : inicio.Quando + (duracao ?? TimeSpan.FromHours(1));
        var dados = new DadosCompromisso(titulo, inicio.Quando, fim, inicio.SoDia, Texto(entrada, "local"), Lembrar(entrada));
        var novo = new Compromisso("", titulo, inicio.Quando, fim, inicio.SoDia, dados.Local);
        return Propor($"evento novo:{titulo}", $"Marcar: {Descrever(novo)}{Aviso(dados)}.{await ConflitosAsync(novo)}", () => agenda.CriarAsync(dados), "Marcado na agenda.");
    }

    private async Task<ResultadoFerramenta> AlterarEventoAsync(IReadOnlyDictionary<string, JsonElement> entrada)
    {
        var (atual, problema) = await AcharCompromissoAsync(entrada);
        if (atual == null) return problema!;
        if (!Duracao(entrada, out var duracao)) return Erro("Duração inválida.");

        DateTimeOffset? novoInicio = null, novoFim = null;
        bool diaInteiro = atual.DiaInteiro;
        if (entrada.ContainsKey("inicio"))
        {
            if (Momento(entrada, "inicio") is not { } m) return Erro("Data ou hora inválida.");
            if (JaPassou(m)) return Erro($"{Dia(m.Quando)} já passou. Confira a data com o Alex.");
            novoInicio = m.Quando;
            diaInteiro = m.SoDia;
        }
        if (novoInicio != null || (duracao != null && !diaInteiro))
        {
            novoInicio ??= atual.Inicio;
            // Sem duração nova, mantém a que já tinha; ela só não serve se mudou entre dia inteiro e hora marcada.
            var padrao = atual.DiaInteiro == diaInteiro ? atual.Fim - atual.Inicio : diaInteiro ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1);
            novoFim = novoInicio + (diaInteiro ? padrao : duracao ?? padrao);
        }
        var dados = new DadosCompromisso(Texto(entrada, "titulo"), novoInicio, novoFim, diaInteiro, Texto(entrada, "local"), Lembrar(entrada));
        if (dados is { Titulo: null, Inicio: null, Local: null, LembreteMinutos: null }) return Erro("Nada para mudar.");

        var novo = atual with { Titulo = dados.Titulo ?? atual.Titulo, Inicio = novoInicio ?? atual.Inicio, Fim = novoFim ?? atual.Fim, DiaInteiro = diaInteiro, Local = dados.Local ?? atual.Local };
        return Propor($"evento:{atual.Id}", $"Mudar de: {Descrever(atual)}. Para: {Descrever(novo)}{Aviso(dados)}.{(novoInicio == null ? "" : await ConflitosAsync(novo))}",
            () => agenda.AlterarAsync(atual.Id, dados), "Compromisso alterado.");
    }

    private async Task<ResultadoFerramenta> CancelarEventoAsync(IReadOnlyDictionary<string, JsonElement> entrada)
    {
        var (c, problema) = await AcharCompromissoAsync(entrada);
        if (c == null) return problema!;
        return Propor($"evento:{c.Id}", $"Cancelar: {Descrever(c)}.", () => agenda.CancelarAsync(c.Id), "Compromisso cancelado.");
    }

    private async Task<ResultadoFerramenta> VerTarefasAsync()
    {
        var lista = await tarefas.PendentesAsync();
        return Ok(lista.Count == 0
            ? "Nenhuma tarefa pendente."
            : string.Join("\n", lista.Select(DescreverComCodigo)));
    }

    private ResultadoFerramenta CriarTarefa(IReadOnlyDictionary<string, JsonElement> entrada)
    {
        if (Texto(entrada, "titulo") is not { } titulo) return Erro("Falta o título.");
        DateOnly? prazo = null;
        if (entrada.ContainsKey("prazo"))
        {
            if (Momento(entrada, "prazo") is not { } m) return Erro("Prazo inválido.");
            if (JaPassou(m with { SoDia = true })) return Erro($"{Dia(m.Quando)} já passou. Confira a data com o Alex.");
            prazo = DateOnly.FromDateTime(m.Quando.Date);
        }
        string? notas = Texto(entrada, "notas");
        return Propor($"tarefa nova:{titulo}", $"Criar a tarefa: {titulo}{Prazo(prazo)}.", () => tarefas.CriarAsync(titulo, prazo, notas), "Tarefa criada.");
    }

    private async Task<ResultadoFerramenta> ConcluirTarefaAsync(IReadOnlyDictionary<string, JsonElement> entrada)
    {
        if (Texto(entrada, "qual") is not { } qual) return Erro("Falta dizer qual tarefa.");
        if (!_tarefas.TryGetValue(qual, out var t))
        {
            var pendentes = await tarefas.PendentesAsync();
            var achadas = pendentes.Where(x => Combina(x.Titulo, qual)).ToList();
            if (achadas.Count != 1)
                return Erro(pendentes.Count == 0 ? "Não há tarefas pendentes." : Escolher(achadas.Count, (achadas.Count > 0 ? achadas : pendentes).Select(DescreverComCodigo)));
            t = achadas[0];
        }
        return Propor($"tarefa:{t.Id}", $"Concluir a tarefa: {t.Titulo}.", () => tarefas.ConcluirAsync(t.Id), "Tarefa concluída.");
    }

    // Pelo código, ou pelas palavras do título no dia dito (sem dia: de hoje a 30 dias).
    private async Task<(Compromisso? Achado, ResultadoFerramenta? Problema)> AcharCompromissoAsync(IReadOnlyDictionary<string, JsonElement> entrada)
    {
        if (Texto(entrada, "qual") is not { } qual) return (null, Erro("Falta dizer qual compromisso."));
        if (_compromissos.TryGetValue(qual, out var direto)) return (direto, null);

        var dia = Momento(entrada, "dia");
        if (entrada.ContainsKey("dia") && dia == null) return (null, Erro("Dia inválido."));
        var de = Local((dia?.Quando ?? relogio.GetLocalNow()).Date);
        var lista = await agenda.ListarAsync(de, de.AddDays(dia == null ? 30 : 1));
        var achados = lista.Where(c => Combina(c.Titulo, qual)).ToList();
        if (achados.Count == 1) return (achados[0], null);
        if (lista.Count == 0) return (null, Erro(dia == null ? "Nada marcado nos próximos 30 dias." : "Nada marcado nesse dia."));
        return (null, Erro(Escolher(achados.Count, (achados.Count > 0 ? achados : lista).Take(10).Select(DescreverComCodigo))));
    }

    private static string Escolher(int achados, IEnumerable<string> opcoes) =>
        $"{(achados > 1 ? "Há mais de um parecido" : "Não achei esse; há estes")}: pergunte qual ao Alex.\n{string.Join("\n", opcoes)}";

    // Todas as palavras ditas aparecem no título, sem ligar para acentos, maiúsculas ou palavrinhas como "a" e "de".
    private static bool Combina(string titulo, string dito)
    {
        var palavras = dito.Split([' ', ',', '.'], StringSplitOptions.RemoveEmptyEntries).Where(p => p.Length > 2).ToList();
        if (palavras.Count == 0) palavras = [dito];
        return palavras.All(p => PtBr.CompareInfo.IndexOf(titulo, p, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
    }

    private string DescreverComCodigo(Compromisso c) => $"[{Apelido(_compromissos, "c", c, x => x.Id)}] {Descrever(c)}";
    private string DescreverComCodigo(Tarefa t) => $"[{Apelido(_tarefas, "t", t, x => x.Id)}] {t.Titulo}{Prazo(t.Prazo)}{(t.Prazo < DateOnly.FromDateTime(relogio.GetLocalNow().Date) ? ", atrasada" : "")}{(t.Notas == null ? "" : $" ({t.Notas})")}";

    private ResultadoFerramenta Propor(string chave, string resumo, Func<Task> executar, string feito)
    {
        // A mesma coisa proposta de novo é correção, não um segundo pedido.
        _propostas.RemoveAll(p => p.Chave.Equals(chave, StringComparison.OrdinalIgnoreCase));
        bool jaOuvida = _ouvidas.Contains(resumo);
        _propostas.Add(new Proposta(chave, resumo, executar, feito, _fala, jaOuvida));
        if (jaOuvida) return Ok($"PROPOSTA igual à que o Alex acabou de ouvir. Se ele disse sim agora, chame confirmar_alteracao já, sem perguntar de novo. {resumo}");
        return Ok($"PROPOSTA, ainda não feita. Leia ao Alex e pergunte se confirma. {resumo}");
    }

    private async Task<ResultadoFerramenta> ConfirmarAsync()
    {
        if (_propostas.Count == 0) return Erro("Não há proposta pendente: monte de novo.");
        if (_propostas.Any(p => p.Fala == _fala && !p.JaOuvida)) return Erro("O Alex ainda não respondeu. Leia a proposta, pergunte e espere a próxima fala dele.");
        var pendentes = _propostas.ToList();
        _ouvidas.Clear();
        _propostas.Clear(); // antes de executar: um erro no meio não pode virar compromisso em dobro

        var linhas = new List<string>();
        bool falhou = false;
        foreach (var p in pendentes)
        {
            try { await p.Executar(); linhas.Add($"FEITO: {p.Feito} {p.Resumo}"); }
            catch (Exception ex)
            {
                falhou = true;
                Console.WriteLine($"[GOOGLE] Proposta falhou: {ex.Message}");
                linhas.Add($"NÃO FEITO: {p.Resumo} {(ex is FalhaGoogleException ? ex.Message : "Não consegui falar com o Google.")}");
            }
        }
        _ = aoMudar();
        return new ResultadoFerramenta(string.Join("\n", linhas), falhou);
    }

    private async Task<string> ConflitosAsync(Compromisso novo)
    {
        if (novo.DiaInteiro) return "";
        try
        {
            var outros = (await agenda.ListarAsync(novo.Inicio, novo.Fim)).Where(c => !c.DiaInteiro && c.Id != novo.Id).Select(Descrever).ToList();
            return outros.Count == 0 ? "" : $" Atenção, avise: nesse horário já há {string.Join("; ", outros)}.";
        }
        catch (Exception ex) { Console.WriteLine($"[GOOGLE] Não conferi conflitos: {ex.Message}"); return " (Não consegui conferir se o horário está livre.)"; }
    }

    private bool JaPassou((DateTimeOffset Quando, bool SoDia) m)
    {
        var agora = relogio.GetLocalNow();
        return m.SoDia ? m.Quando.Date < agora.Date : m.Quando < agora.AddMinutes(-1);
    }

    private DateTimeOffset Local(DateTime d) => new(d, relogio.LocalTimeZone.GetUtcOffset(d));

    // Data ou data e hora no fuso do Alex. Com fuso explícito, converte.
    private (DateTimeOffset Quando, bool SoDia)? Momento(IReadOnlyDictionary<string, JsonElement> entrada, string chave)
    {
        if (Texto(entrada, chave) is not { } s) return null;
        if (DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia)) return (Local(dia), true);
        if (DateTime.TryParseExact(s, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var hora)) return (Local(hora), false);
        if (DateTimeOffset.TryParseExact(s, ["yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd'T'HH:mm:ssK"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var comFuso))
            return (TimeZoneInfo.ConvertTime(comFuso, relogio.LocalTimeZone), false);
        return null;
    }

    private static bool Duracao(IReadOnlyDictionary<string, JsonElement> entrada, out TimeSpan? duracao)
    {
        duracao = null;
        if (!entrada.TryGetValue("duracao_minutos", out var v)) return true;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int m) || m is < 1 or > 60 * 24 * 14) return false;
        duracao = TimeSpan.FromMinutes(m);
        return true;
    }

    private static int? Lembrar(IReadOnlyDictionary<string, JsonElement> entrada) =>
        entrada.TryGetValue("lembrete_minutos", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int m) ? Math.Clamp(m, 0, 40320) : null;

    private static string Apelido<T>(Dictionary<string, T> mapa, string letra, T item, Func<T, string> id)
    {
        string codigo = mapa.FirstOrDefault(p => id(p.Value) == id(item)).Key ?? $"{letra}{Guid.NewGuid().ToString("N")[..4]}";
        mapa[codigo] = item;
        return codigo;
    }

    private static string Descrever(Compromisso c)
    {
        string quando = c.DiaInteiro
            ? c.Fim - c.Inicio > TimeSpan.FromDays(1) ? $"{Dia(c.Inicio)} até {Dia(c.Fim.AddDays(-1))}" : $"{Dia(c.Inicio)}, o dia todo"
            : $"{Dia(c.Inicio)}, das {c.Inicio:HH:mm} às {(c.Fim.Date == c.Inicio.Date ? "" : Dia(c.Fim) + " ")}{c.Fim:HH:mm}";
        return $"{c.Titulo}, {quando}{(c.Local == null ? "" : $", em {c.Local}")}";
    }

    private static string Dia(DateTimeOffset d) => d.ToString("dddd, d 'de' MMMM 'de' yyyy", PtBr);
    private string Prazo(DateOnly? p) => p is { } d
        ? $", prazo {d.ToString(d.Year == relogio.GetLocalNow().Year ? "dddd, d 'de' MMMM" : "dddd, d 'de' MMMM 'de' yyyy", PtBr)}" : "";
    private static string Aviso(DadosCompromisso d) => d.LembreteMinutos is { } m ? m == 0 ? ", com aviso na hora" : $", com aviso {m} minutos antes" : "";
    private static string? Texto(IReadOnlyDictionary<string, JsonElement> entrada, string chave) =>
        entrada.TryGetValue(chave, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } s ? s : null;
    private static ResultadoFerramenta Ok(string texto) => new(texto);
    private static ResultadoFerramenta Erro(string texto) => new(texto, true);
}
