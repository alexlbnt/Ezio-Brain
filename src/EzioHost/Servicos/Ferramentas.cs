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
}

/// <summary>O que o Ezio sabe fazer no PC (no Windows, <see cref="AcoesWindows"/>; nos testes, um falso).</summary>
public interface IAcoesPc
{
    void TocarPausar();
    void ProximaMusica();
    void MusicaAnterior();
    void AumentarVolume(int degraus);
    void DiminuirVolume(int degraus);
    void Mudo();
    /// <summary>Um dos <see cref="FerramentasEzio.Programas"/>.</summary>
    void AbrirPrograma(string programa);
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
    public static readonly IReadOnlyList<string> Programas = ["chrome", "spotify", "vscode", "calculadora"];
    private const int MaxTextoCopiado = 4000;

    private readonly IAcoesPc _pc;

    public FerramentasEzio(IAcoesPc pc) => _pc = pc;

    public IReadOnlyList<DefinicaoFerramenta> Definicoes { get; } =
    [
        Definir("controlar_musica", "Controla a música que está tocando no PC (Spotify ou outro player).",
            new { acao = Enum("O que fazer.", "tocar_pausar", "proxima", "anterior") }, "acao"),
        Definir("ajustar_volume", "Muda o volume do PC.",
            new
            {
                acao = Enum("Aumentar, diminuir, ou silenciar/voltar o som.", "aumentar", "diminuir", "mudo"),
                intensidade = Enum("Quanto mudar (ignorado em mudo). Use 'pouco' se ele não disser.", "pouco", "medio", "muito"),
            }, "acao"),
        Definir("abrir_programa", "Abre um programa no PC.",
            new { programa = Enum("Qual programa.", [.. Programas]) }, "programa"),
        Definir("musica_atual", "Diz qual música está tocando agora no Spotify.", new { }),
        Definir("ver_clima", "Temperatura atual em Goiânia.", new { }),
        Definir("status_pc", "Uso de CPU e memória RAM livre do PC.", new { }),
        Definir("anotar", "Salva uma anotação para o Alex (lembretes, ideias, tarefas).",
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
                    string? programa = Texto(entrada, "programa");
                    if (programa == null || !Programas.Contains(programa)) break;
                    _pc.AbrirPrograma(programa);
                    return Ok($"Abrindo {programa}.");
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

    private static DefinicaoFerramenta Definir(string nome, string descricao, object propriedades, params string[] obrigatorias)
    {
        var props = JsonSerializer.SerializeToElement(propriedades).EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone());
        return new DefinicaoFerramenta(nome, descricao, props, obrigatorias);
    }
}
