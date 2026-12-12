using System.Diagnostics;

namespace EzioHost.Sistema;

/// <summary>Leitura de CPU e RAM pelos contadores de desempenho do Windows.</summary>
public sealed class MonitorSistema
{
    private readonly PerformanceCounter _cpu = new("Processor", "% Processor Time", "_Total");
    private readonly PerformanceCounter _ram = new("Memory", "Available MBytes");

    public MonitorSistema()
    {
        _cpu.NextValue(); // a primeira leitura sempre vem 0
    }

    public int CpuPercentual() => (int)_cpu.NextValue();
    public int RamLivreMb() => (int)_ram.NextValue();
}
