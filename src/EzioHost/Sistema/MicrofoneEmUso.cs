using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace EzioHost.Sistema;

/// <summary>Diz se outro programa está usando o microfone agora, como numa chamada do Discord ou do Meet.</summary>
public static class MicrofoneEmUso
{
    // A escuta de comandos do próprio Ezio roda neste processo do Windows, então ele está sempre ativo.
    private const string FalaDoWindows = "SpeechRuntime";

    /// <summary>Nome do programa que está usando o microfone, sem contar o Ezio; null se ninguém estiver.</summary>
    /// <param name="ezio">Processo do Ezio (por padrão, este).</param>
    public static string? PorQuem(int? ezio = null)
    {
        try
        {
            using var dispositivos = new MMDeviceEnumerator();
            foreach (var dispositivo in dispositivos.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (dispositivo)
                {
                    var sessoes = dispositivo.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessoes.Count; i++)
                    {
                        using var sessao = sessoes[i];
                        if (sessao.State.ToString() == "AudioSessionStateActive" && !sessao.IsSystemSoundsSession && Outro((int)sessao.GetProcessID, ezio ?? Environment.ProcessId) is { } nome)
                            return nome;
                    }
                }
            }
        }
        catch (Exception ex) { Console.WriteLine($"[AVISOS] Não consegui ver quem usa o microfone: {ex.Message}"); }
        return null;
    }

    private static string? Outro(int processo, int ezio)
    {
        if (processo == 0 || processo == ezio) return null;
        try
        {
            using var p = Process.GetProcessById(processo);
            return p.ProcessName.Equals(FalaDoWindows, StringComparison.OrdinalIgnoreCase) ? null : p.ProcessName;
        }
        catch (ArgumentException) { return null; } // já fechou
    }
}
