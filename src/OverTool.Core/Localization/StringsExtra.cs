namespace OverTool.Core.Localization;

/// <summary>Testi nuovi di OverTool 4 (non presenti in PowerControl 3.4).</summary>
internal static class StringsExtra
{
    internal static readonly Dictionary<string, string> It = new()
    {
        ["sens_search"] = "Cerca sensore...",
        ["st_sensors"] = "Sensori hardware integrati",
        ["st_sensors_d"] = "Legge temperature CPU, ventole e dischi (serve l'avvio come amministratore). La modifica si applica al prossimo avvio.",
        ["st_github"] = "Codice sorgente su GitHub",
        ["opt_ram_result"] = "processi elaborati:",
        ["admin_fail"] = "Impossibile riavviare come amministratore.",
    };

    internal static readonly Dictionary<string, string> En = new()
    {
        ["sens_search"] = "Search sensors...",
        ["st_sensors"] = "Built-in hardware sensors",
        ["st_sensors_d"] = "Reads CPU temperatures, fans and drives (requires running as administrator). Takes effect on next start.",
        ["st_github"] = "Source code on GitHub",
        ["opt_ram_result"] = "processes handled:",
        ["admin_fail"] = "Could not restart as administrator.",
    };

}
