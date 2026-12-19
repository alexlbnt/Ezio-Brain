using System.Text.Json;

namespace EzioHost.Servicos;

/// <summary>Uma ação que o cérebro pode pedir: nome, para que serve e o esquema JSON das propriedades da entrada.</summary>
public sealed record DefinicaoFerramenta(
    string Nome,
    string Descricao,
    IReadOnlyDictionary<string, JsonElement> Propriedades,
    IReadOnlyList<string> Obrigatorias);

/// <summary>Resultado de uma ação, em texto para o cérebro ler.</summary>
public sealed record ResultadoFerramenta(string Texto, bool Erro = false);

/// <summary>O conjunto de ações que o Ezio oferece ao cérebro durante a conversa.</summary>
public interface IFerramentas
{
    IReadOnlyList<DefinicaoFerramenta> Definicoes { get; }
    Task<ResultadoFerramenta> ExecutarAsync(string nome, IReadOnlyDictionary<string, JsonElement> entrada);
    /// <summary>O Alex acabou de falar: começa um novo turno da conversa.</summary>
    void AoNovaFala() { }
    /// <summary>O que o cérebro precisa saber agora, junto da fala do Alex (ex.: uma proposta esperando o sim).</summary>
    string? Situacao() => null;
}

/// <summary>Vários conjuntos de ações vistos como um só.</summary>
public sealed class FerramentasJuntas(params IFerramentas[] conjuntos) : IFerramentas
{
    public IReadOnlyList<DefinicaoFerramenta> Definicoes { get; } = conjuntos.SelectMany(c => c.Definicoes).ToList();

    public Task<ResultadoFerramenta> ExecutarAsync(string nome, IReadOnlyDictionary<string, JsonElement> entrada) =>
        conjuntos.FirstOrDefault(c => c.Definicoes.Any(d => d.Nome == nome))?.ExecutarAsync(nome, entrada)
        ?? Task.FromResult(new ResultadoFerramenta($"Ferramenta desconhecida: {nome}.", true));

    public void AoNovaFala() { foreach (var c in conjuntos) c.AoNovaFala(); }

    public string? Situacao() =>
        string.Join(" ", conjuntos.Select(c => c.Situacao()).Where(s => !string.IsNullOrEmpty(s))) is { Length: > 0 } tudo ? tudo : null;
}

/// <summary>O que o Ezio sabe fazer no PC (no Windows, <see cref="AcoesWindows"/>; nos testes, um falso).</summary>
public interface IAcoesPc
{
    void TocarPausar();
    /// <summary>Garante que a música está tocando (não pausa se já toca). Devolve o que aconteceu.</summary>
    Task<string> TocarAsync();
    /// <summary>Garante que a música está pausada. Devolve o que aconteceu.</summary>
    Task<string> PausarAsync();
    void ProximaMusica();
    void MusicaAnterior();
    void AumentarVolume(int degraus);
    void DiminuirVolume(int degraus);
    void Mudo();
    /// <summary>Abre um aplicativo do menu Iniciar pelo nome falado. Devolve se abriu e o que dizer.</summary>
    (bool Ok, string Texto) AbrirPrograma(string nome);
    void BloquearTela();
    string MusicaAtual();
    string TextoCopiado();
    (int CpuPercentual, int RamLivreMb) StatusPc();
    Task<string> ClimaAsync();
    void Anotar(string texto);
    string LerAnotacoes();
}

/// <summary>
/// As ferramentas do modo conversa. A lista é fechada: o cérebro só aciona o que está aqui, nunca um
/// comando livre do sistema. Toda entrada é validada, porque vem do modelo.
/// </summary>
public sealed class FerramentasEzio : IFerramentas
{
    private const int MaxTextoCopiado = 4000;

    private readonly IAcoesPc _pc;
    private readonly Memoria? _memoria;

    /// <param name="memoria">Com ela, o cérebro também ganha "lembrar" e "esquecer".</param>
    public FerramentasEzio(IAcoesPc pc, Memoria? memoria = null)
    {
        _pc = pc;
        _memoria = memoria;
        Definicoes = memoria == null ? DoPc : [.. DoPc, .. DaMemoria];
    }

    public IReadOnlyList<DefinicaoFerramenta> Definicoes { get; }

    private static readonly IReadOnlyList<DefinicaoFerramenta> DaMemoria =
    [
        Definir("lembrar", "Guarda um fato duradouro sobre o Alex na sua memória permanente, para saber nas próximas conversas "
            + "(preferências, rotina, projetos, pessoas, datas). Use quando ele pedir para você lembrar de algo, ou quando contar algo "
            + "importante sobre si que valha além desta conversa. Não é para tarefas a ler depois: isso é 'anotar'.",
            new { fato = new { type = "string", description = "O fato, curto e em terceira pessoa. Ex.: 'A reunião de segunda do Alex é às 9h.'" } }, "fato"),
        Definir("esquecer", "Apaga da memória os fatos que contêm o trecho. Use quando ele pedir para esquecer algo, ou para corrigir "
            + "um fato (apague o errado e guarde o certo com 'lembrar').",
            new { trecho = new { type = "string", description = "Parte do texto do fato a apagar, como está na memória." } }, "trecho"),
    ];

    private static readonly IReadOnlyList<DefinicaoFerramenta> DoPc =
    [
        Definir("controlar_musica", "Controla a música do PC (Spotify ou outro player). Use 'tocar' para dar play e 'pausar' para pausar: "
            + "eles conferem o estado antes e não invertem o que já está certo. Logo depois de abrir o Spotify, 'tocar' espera ele carregar.",
            new { acao = Enum("O que fazer.", "tocar", "pausar", "proxima", "anterior") }, "acao"),
        Definir("ajustar_volume", "Muda o volume do PC.",
            new
            {
                acao = Enum("Aumentar, diminuir, ou silenciar/voltar o som.", "aumentar", "diminuir", "mudo"),
                intensidade = Enum("Quanto mudar (ignorado em mudo). Use 'pouco' se ele não disser.", "pouco", "medio", "muito"),
            }, "acao"),
        Definir("abrir_programa", "Abre um aplicativo instalado no PC (os do menu Iniciar: Spotify, Chrome, Discord, VS Code, WhatsApp, Calculadora...). "
            + "Se vier uma lista de parecidos, pergunte ao Alex qual deles.",
            new { nome = new { type = "string", description = "O nome do aplicativo, como o Alex falou. Ex.: 'Spotify', 'Google Chrome'." } }, "nome"),
        Definir("musica_atual", "Diz qual música está tocando agora no Spotify.", new { }),
        Definir("ver_clima", "Temperatura atual em Goiânia.", new { }),
        Definir("status_pc", "Uso de CPU e memória RAM livre do PC.", new { }),
        Definir("anotar", "Salva uma anotação livre para o Alex (ideias, recados). Compromissos e tarefas vão para a agenda e as tarefas, se houver ferramentas para isso.",
            new { texto = new { type = "string", description = "O texto da anotação, como o Alex quer lembrar." } }, "texto"),
        Definir("ler_anotacoes", "Lê as anotações salvas.", new { }),
        Definir("ler_area_transferencia", "Lê o texto que o Alex copiou (Ctrl+C), para resumir, explicar ou comentar.", new { }),
        Definir("bloquear_tela", "Bloqueia a tela do Windows. Antes, pergunte se ele tem certeza e só chame com confirmado=true depois que ele disser que sim.",
            new { confirmado = new { type = "boolean", description = "true só depois de o Alex confirmar na conversa." } }, "confirmado"),
    ];

    public async Task<ResultadoFerramenta> ExecutarAsync(string nome, IReadOnlyDictionary<string, JsonElement> entrada)
    {
        try
        {
            switch (nome)
            {
                case "controlar_musica":
                    switch (Texto(entrada, "acao"))
                    {
                        case "tocar": return Ok(await _pc.TocarAsync());
                        case "pausar": return Ok(await _pc.PausarAsync());
                        case "tocar_pausar": _pc.TocarPausar(); return Ok("Tocar/pausar acionado.");
                        case "proxima": _pc.ProximaMusica(); return Ok("Passou para a próxima música.");
                        case "anterior": _pc.MusicaAnterior(); return Ok("Voltou para a música anterior.");
                    }
                    break;
                case "ajustar_volume":
                {
                    int degraus = Texto(entrada, "intensidade") switch { "muito" => 15, "medio" => 8, _ => 4 };
                    switch (Texto(entrada, "acao"))
                    {
                        case "aumentar": _pc.AumentarVolume(degraus); return Ok("Volume aumentado.");
                        case "diminuir": _pc.DiminuirVolume(degraus); return Ok("Volume diminuído.");
                        case "mudo": _pc.Mudo(); return Ok("Som silenciado (ou de volta, se já estava mudo).");
                    }
                    break;
                }
                case "abrir_programa":
                {
                    string? app = Texto(entrada, "nome")?.Trim();
                    if (string.IsNullOrEmpty(app)) break;
                    var (abriu, texto) = _pc.AbrirPrograma(app);
                    return new ResultadoFerramenta(texto, !abriu);
                }
                case "musica_atual": return Ok(_pc.MusicaAtual());
                case "ver_clima": return Ok($"Goiânia agora: {await _pc.ClimaAsync()}.");
                case "status_pc":
                {
                    var (cpu, ram) = _pc.StatusPc();
                    return Ok($"CPU em {cpu}%, {ram} MB de RAM livres.");
                }
                case "anotar":
                {
                    string? texto = Texto(entrada, "texto")?.Trim();
                    if (string.IsNullOrEmpty(texto)) break;
                    _pc.Anotar(texto);
                    return Ok("Anotado.");
                }
                case "ler_anotacoes":
                {
                    string notas = _pc.LerAnotacoes();
                    return Ok(string.IsNullOrWhiteSpace(notas) ? "Não há anotações." : notas);
                }
                case "ler_area_transferencia":
                {
                    string copiado = _pc.TextoCopiado();
                    if (string.IsNullOrWhiteSpace(copiado)) return Ok("A área de transferência está vazia.");
                    return Ok(copiado.Length > MaxTextoCopiado ? copiado[..MaxTextoCopiado] + " [cortado]" : copiado);
                }
                case "lembrar" when _memoria != null:
                {
                    string? fato = Texto(entrada, "fato");
                    if (fato == null) break;
                    var r = _memoria.Lembrar(fato);
                    return new ResultadoFerramenta(r.Texto, !r.Ok);
                }
                case "esquecer" when _memoria != null:
                {
                    string? trecho = Texto(entrada, "trecho");
                    if (trecho == null) break;
                    var r = _memoria.Esquecer(trecho);
                    return new ResultadoFerramenta(r.Texto, !r.Ok);
                }
                case "bloquear_tela":
                    if (!entrada.TryGetValue("confirmado", out var c) || c.ValueKind != JsonValueKind.True)
                        return Ok("Não bloqueado: confirme com o Alex antes.");
                    _pc.BloquearTela();
                    return Ok("Tela bloqueada.");
                default:
                    return new ResultadoFerramenta($"Ferramenta desconhecida: {nome}.", true);
            }
            return new ResultadoFerramenta($"Entrada inválida para {nome}.", true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FERRAMENTA] {nome} falhou: {ex.Message}");
            return new ResultadoFerramenta($"Falhou: {ex.Message}", true);
        }
    }

    private static ResultadoFerramenta Ok(string texto) => new(texto);

    private static string? Texto(IReadOnlyDictionary<string, JsonElement> entrada, string chave) =>
        entrada.TryGetValue(chave, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;

    private static object Enum(string descricao, params string[] valores) => new { type = "string", @enum = valores, description = descricao };

    internal static DefinicaoFerramenta Definir(string nome, string descricao, object propriedades, params string[] obrigatorias)
    {
        var props = JsonSerializer.SerializeToElement(propriedades).EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone());
        return new DefinicaoFerramenta(nome, descricao, props, obrigatorias);
    }
}
