using System.IO;

namespace Ezio.Ilha.Sistema;

// A ilha é WinExe: sem console, um erro sem log some sem rastro. Arquivos diários na mesma pasta
// do log do núcleo, para achar tudo num lugar só. Nunca lança: falhar ao logar não derruba nada.
public static class LogIlha
{
    public static readonly string Pasta = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ezio", "logs");

    private static readonly Lock Trava = new();

    /// Caminho do arquivo do dia, ex.: nucleo-2026-12-12.log.
    public static string ArquivoDoDia(string prefixo) =>
        Path.Combine(Pasta, $"{prefixo}-{DateTime.Now:yyyy-MM-dd}.log");

    public static void Escrever(string mensagem) => Acrescentar("ilha", mensagem);

    public static void Erro(string onde, Exception erro) => Escrever($"ERRO ({onde}): {erro}");

    /// Uma linha com hora no arquivo do dia do prefixo. Abre e fecha a cada linha: o volume é baixo
    /// e assim a virada do dia troca de arquivo sozinha.
    public static void Acrescentar(string prefixo, string linha)
    {
        try
        {
            lock (Trava)
            {
                Directory.CreateDirectory(Pasta);
                File.AppendAllText(ArquivoDoDia(prefixo), $"{DateTime.Now:HH:mm:ss} {linha}{Environment.NewLine}");
            }
        }
        catch
        {
            // Disco cheio ou pasta bloqueada: o log é ajuda, não requisito.
        }
    }
}
