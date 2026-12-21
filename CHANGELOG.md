# Changelog

## 4.0.0 — rewrite in C#
- Riscrittura completa di PowerControl 3.4 (Python/Tkinter) in C# / .NET 8 / WPF, ribattezzata **OverTool**.
- Nuovo design scuro con il giallo del logo come colore principale; grafici, indicatori e controlli disegnati a mano.
- Sensori hardware integrati (LibreHardwareMonitorLib): non serve piu' avviare LibreHardwareMonitor a parte.
- Nessun processo PowerShell / nvidia-smi: NVML, ADL, PDH e registro sono chiamati direttamente.
- "Riavvia come amministratore" funziona davvero (UAC); l'avvio con Windows usa un'attivita' pianificata elevata.
- Liberazione RAM reale (EmptyWorkingSet sui processi); la versione Python liberava solo la propria memoria.
- Grafici con cursore che mostra il valore, ricerca nei sensori, scorciatoie Ctrl+1…0, una sola istanza.
- Impostazioni in settings.json tipizzato con scrittura atomica; test automatici della logica.
