using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace EzioHost.Sistema;

/// <summary>Um aplicativo do menu Iniciar: nome mostrado e o AppID que o Windows usa para abri-lo.</summary>
public sealed record AppInstalado(string Nome, string AppId);

/// <summary>Resultado de procurar um aplicativo pelo nome falado.</summary>
public sealed record BuscaApp(AppInstalado? Encontrado, IReadOnlyList<string> Parecidos);

/// <summary>
/// Abre os aplicativos do menu Iniciar (os mesmos de um clique lá: Store, instalados, atalhos),
/// pelo AppID via <c>shell:AppsFolder</c>. Só abre o que está na lista; nunca roda um comando livre.
/// </summary>
public sealed class Aplicativos
{
    private static readonly TimeSpan Validade = TimeSpan.FromMinutes(10);

    // Jeitos comuns de falar o nome que não batem com o nome do menu.
    private static readonly Dictionary<string, string> Apelidos = new()
    {
        ["vscode"] = "visual studio code",
        ["vs code"] = "visual studio code",
        ["code"] = "visual studio code",
        ["chrome"] = "google chrome",
        ["navegador"] = "google chrome",
        ["calculadora"] = "calculadora",
        ["configuracoes"] = "configuracoes",
        ["zap"] = "whatsapp",
    };

    // Desinstaladores e afins aparecem no menu Iniciar, mas o Ezio não os abre.
    private static readonly string[] Bloqueados = ["desinstalar", "uninstall", "remover"];

    private readonly Func<IReadOnlyList<AppInstalado>> _listar;
    private readonly object _trava = new();
    private IReadOnlyList<AppInstalado> _cache = [];
    private DateTime _lidoEm = DateTime.MinValue;

    /// <param name="listar">Quem lista os aplicativos (padrão: Get-StartApps do Windows).</param>
    public Aplicativos(Func<IReadOnlyList<AppInstalado>>? listar = null) => _listar = listar ?? ListarDoWindows;

    /// <summary>Procura o aplicativo; com a lista velha e sem achar, relê a lista (pode ter sido instalado agora).</summary>
    public BuscaApp Procurar(string pedido)
    {
        var busca = Buscar(pedido, Lista(false));
        if (busca.Encontrado == null && busca.Parecidos.Count == 0) busca = Buscar(pedido, Lista(true));
        return busca;
    }

    /// <summary>Abre pelo AppID, como um clique no menu Iniciar.</summary>
    public static void Abrir(AppInstalado app) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"shell:AppsFolder\\{app.AppId}\"") { UseShellExecute = false });

    private IReadOnlyList<AppInstalado> Lista(bool forcar)
    {
        lock (_trava)
        {
            if (forcar || DateTime.Now - _lidoEm > Validade)
            {
                try
                {
                    _cache = _listar().Where(a => !Bloqueados.Any(b => Normalizar(a.Nome).Contains(b))).ToList();
                    _lidoEm = DateTime.Now;
                }
                catch (Exception ex) { Console.WriteLine($"[APPS] Falha ao listar aplicativos: {ex.Message}"); }
            }
            return _cache;
        }
    }

    /// <summary>
    /// Nome igual ganha; senão, os que contêm o pedido como palavra; senão, os que contêm o texto.
    /// Mais de um candidato no mesmo nível é ambíguo: volta a lista para o Alex escolher.
    /// </summary>
    public static BuscaApp Buscar(string pedido, IReadOnlyList<AppInstalado> apps)
    {
        string alvo = Normalizar(pedido);
        if (alvo.Length == 0) return new(null, []);
        if (Apelidos.TryGetValue(alvo, out var apelido)) alvo = apelido;

        var porNome = apps.Select(a => (App: a, Nome: Normalizar(a.Nome))).ToList();
        var iguais = porNome.Where(a => a.Nome == alvo).ToList();
        if (iguais.Count > 0) return new(iguais[0].App, []);

        foreach (var nivel in new Func<string, bool>[]
                 {
                     n => $" {n} ".Contains($" {alvo} "),
                     n => n.Contains(alvo),
                 })
        {
            var candidatos = porNome.Where(a => nivel(a.Nome)).Select(a => a.App).DistinctBy(a => a.Nome).ToList();
            if (candidatos.Count == 1) return new(candidatos[0], []);
            if (candidatos.Count > 1) return new(null, candidatos.Select(c => c.Nome).OrderBy(n => n.Length).Take(6).ToList());
        }
        return new(null, []);
    }

    public static string Normalizar(string texto)
    {
        var sb = new StringBuilder();
        foreach (char c in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static IReadOnlyList<AppInstalado> ListarDoWindows()
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell",
            Arguments = "-NoProfile -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; Get-StartApps | Select-Object Name, AppID | ConvertTo-Json -Compress\"",
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        using var processo = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell não abriu.");
        var leitura = processo.StandardOutput.ReadToEndAsync();
        if (!processo.WaitForExit(15000)) { processo.Kill(); throw new TimeoutException("Get-StartApps demorou demais."); }
        string json = leitura.Result.Trim();
        if (json.Length == 0) return [];
        using var doc = JsonDocument.Parse(json);
        var itens = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        return itens
            .Select(e => new AppInstalado(e.GetProperty("Name").GetString() ?? "", e.GetProperty("AppID").GetString() ?? ""))
            .Where(a => a.Nome.Length > 0 && a.AppId.Length > 0)
            .ToList();
    }
}
