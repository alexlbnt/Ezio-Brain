using System.Diagnostics;

namespace EzioHost.Sistema;

/// <summary>
/// Leitura de CPU e RAM pelos contadores de desempenho do Windows. Só o coletor amostra
/// (<see cref="Amostrar"/>); quem consulta lê o último valor guardado.
/// </summary>
public sealed class MonitorSistema
{
    private readonly PerformanceCounter _cpu = new("Processor", "% Processor Time", "_Total");
    private readonly PerformanceCounter _ram = new("Memory", "Available MBytes");
    private readonly object _trava = new();

    // Guardados em campos voláteis: leitores (Kestrel, executor) não esperam pela amostragem.
    private volatile int _ultimaCpu;
    private volatile int _ultimaRam;

    public MonitorSistema()
    {
        _cpu.NextValue(); // a primeira leitura sempre vem 0
    }

    /// <summary>
    /// "% Processor Time" é um contador de taxa: cada leitura cobre o tempo desde a anterior. Se vários
    /// chamadores lessem o contador, cada um veria uma janela diferente (às vezes de milissegundos) e a
    /// CPU do relógio ficaria saltitante. Por isso só o coletor chama isto, num ritmo fixo.
    /// </summary>
    public void Amostrar()
    {
        lock (_trava)
        {
            _ultimaCpu = (int)_cpu.NextValue();
            _ultimaRam = (int)_ram.NextValue();
        }
    }

    public int CpuPercentual() => _ultimaCpu;
    public int RamLivreMb() => _ultimaRam;
}
