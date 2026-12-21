<p align="center"><img src="assets/logo.png" alt="OverTool" width="520"></p>

<p align="center">
  <b>Monitor hardware · Ottimizzazione di Windows · Overclock GPU · Controllo ventole</b><br>
  C# · .NET 8 · WPF · Windows 10/11 x64
</p>

---

## Cos'è

OverTool è l'evoluzione in C# di *PowerControl 3.4*: un'unica app per tenere sotto controllo il PC,
renderlo più reattivo in modo **sicuro e reversibile** e, se vuoi, spingere la GPU.

| Sezione | Cosa fa |
|---|---|
| **Panoramica** | Stato di salute del sistema, carichi, temperature, processi pesanti |
| **CPU / GPU / Memoria / Dischi e rete** | Grafici in tempo reale con cursore, mappa dei core, VRAM, motori GPU, I/O |
| **Gioco / FPS** | FPS, 1% low e frame time tramite [PresentMon](https://github.com/GameTechDev/PresentMon) (opzionale) |
| **Sensori** | Tutti i sensori con min / max / media, ricerca e azzeramento |
| **Ottimizzazione** | "Ottimizza ora" con un clic, 11 impostazioni singole, app all'avvio, pulizia, RAM — tutto ripristinabile |
| **Overclock** | Potenza, offset core / memoria, curva ventola grafica, limite CPU, 3 profili (NVIDIA NVML e AMD ADL Overdrive8) |
| **Overlay** | FPS / CPU / GPU / RAM sempre in primo piano, trascinabile |
| **Impostazioni** | Lingua IT/EN, allarmi, avvio con Windows, report di sistema, registrazione CSV |

## Colori

Giallo del logo `#FFD60A` come colore principale, con sfumature oro `#FFB800`, ambra `#FF9500` e arancio `#FF6A00`;
argento `#D9DBE1` e grafite per le superfici; ghiaccio `#5CC8FF` e menta `#3DDC97` come accenti freddi;
rosso `#FF4D5E` solo per gli allarmi. Vedi `src/OverTool.App/Theme.cs`.

## Requisiti

- Windows 10 / 11 a 64 bit
- Per compilare: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Avvio come amministratore** per temperature CPU, ventole, overclock e le impostazioni di sistema
  (il pulsante *Avvia come admin* riavvia l'app con l'UAC).

## Compilare

```powershell
dotnet build OverTool.sln -c Release
dotnet run --project tests/OverTool.Tests          # test della logica
dotnet run --project src/OverTool.App              # avvia l'app

# eseguibile unico autonomo
dotnet publish src/OverTool.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Il workflow `.github/workflows/build.yml` compila, esegue i test e pubblica `OverTool-win-x64.zip`;
con un tag `vX.Y.Z` crea anche la release su GitHub.

## Struttura

```
src/OverTool.Core   logica senza interfaccia (compila anche su Linux/macOS per i test)
  Hardware/         NVML, ADL Overdrive8, PDH, sensori, curva ventola, controller overclock
  Monitoring/       ciclo di misura, FPS (PresentMon), storico, statistiche, salute, report
  Optimization/     impostazioni di Windows reversibili, pulizia, avvio automatico
  Localization/     IT / EN
src/OverTool.App    interfaccia WPF (tema, controlli disegnati a mano, pagine, overlay)
tests/OverTool.Tests  test della logica (runner senza dipendenze)
```

## Sicurezza

- **L'overclock può danneggiare l'hardware e invalidare la garanzia.** Parti con valori bassi.
- Ogni impostazione di Windows salva il valore originale prima di essere cambiata; *Ripristina originali* li riporta indietro.
- Se la GPU supera la soglia critica con l'overclock attivo, OverTool ripristina i valori di fabbrica e porta le ventole al massimo.
- La ventola ha minimi di sicurezza (≥70 % sopra 75 °C, 100 % sopra 85 °C). Con NVIDIA la curva è eseguita da OverTool
  (se l'app si chiude, le ventole tornano al driver); con AMD è scritta nel firmware della scheda.
- Per default all'uscita tutto viene riportato ai valori di fabbrica (disattivabile).

## Note sui sensori

I sensori sono letti con [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).
La versione indicata nel `csproj` è la 0.9.4; **aggiornala all'ultima stabile**: le versioni recenti usano il driver PawnIO
al posto di WinRing0, che Windows Defender può segnalare come driver vulnerabile. I sensori si possono disattivare
da *Impostazioni → Sensori hardware integrati*.

## Dati dell'utente

`%APPDATA%\OverTool\` (impostazioni, log, report). Per la modalità portatile crea un file `portable.txt` accanto all'eseguibile.

## Licenza

MIT — vedi [LICENSE](LICENSE). Prima di pubblicare, sostituisci `RepoUrl` in `src/OverTool.Core/Infrastructure/AppInfo.cs`
con l'indirizzo del tuo repository.
