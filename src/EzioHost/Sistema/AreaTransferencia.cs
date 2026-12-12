using System.Diagnostics;

namespace EzioHost.Sistema;

/// <summary>Lê o texto da área de transferência (via PowerShell, sem precisar de thread STA).</summary>
public static class AreaTransferencia
{
    public static string LerTexto()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = "-NoProfile -Command \"Get-Clipboard | Out-String\"",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi);
            if (process == null) return "";
            var leitura = process.StandardOutput.ReadToEndAsync(); // ler antes de esperar evita travar com textos grandes
            if (!process.WaitForExit(3000)) { process.Kill(); return ""; }
            return leitura.Result.Trim();
        }
        catch (Exception ex) { Console.WriteLine($"[CLIPBOARD] Falha: {ex.Message}"); return ""; }
    }
}
