# Streamturn

App per Windows 10 e 11 (x64) che controlla l'audio delle singole applicazioni: volume, muto e uscita. Sposta un'app dalle cuffie agli altoparlanti senza interromperla e senza cambiare l'uscita predefinita di Windows. È un solo file, `Streamturn.exe`, con .NET incluso. Funziona offline, senza account né telemetria.

![Finestra principale](docs/anteprima.png)

*Schermata con app e uscite di esempio.*

*The app is also available in English: [how to switch](#lingua--language).*

## Avvio

1. Scarica [**Streamturn.exe**](https://github.com/jesseaims/Streamturn/releases/latest/download/Streamturn.exe), circa 63 MB. Non c'è nulla da installare e non servono privilegi di amministratore.
2. Spostalo in una cartella tutta sua, per esempio `%LOCALAPPDATA%\Programs\Streamturn`, e aprilo da lì. L'EXE non ha una firma digitale: al primo avvio SmartScreen può mostrare un avviso. Premi **Ulteriori informazioni**, controlla che il nome sia `Streamturn.exe`, poi **Esegui comunque**.

L'app è stata provata su Windows 11. Su Windows 10 dovrebbe funzionare, ma [non è ancora stata provata](#non-provate).

**Aggiornare.** Streamturn non si collega a Internet, quindi non controlla se esiste una versione nuova. Le trovi nelle [release](https://github.com/jesseaims/Streamturn/releases): scegli **Esci** dal menu dell'icona e sostituisci il file. Le preferenze restano.

**Disinstallare.** Per ogni app che hai spostato scegli prima **Segui l'uscita predefinita**. Spegni «Avvia con Windows», scegli **Esci**, poi elimina l'EXE e le cartelle `%LOCALAPPDATA%\JSoundManager` e `%TEMP%\.net\Streamturn` (dopo un aggiornamento da JSound Manager anche `%TEMP%\.net\JSoundManager`).

## Da JSound Manager a Streamturn

Fino alla versione 1.1.0 l'app si chiamava JSound Manager e il file era `JSoundManager.exe`. Per passare a Streamturn scegli **Esci** dal menu dell'icona di JSound Manager, apri `Streamturn.exe` e, se vuoi, elimina il vecchio file. Non c'è altro da fare:

- **Preferenze.** Streamturn usa la stessa cartella, `%LOCALAPPDATA%\JSoundManager`, quindi ritrova app, uscite, volumi, muto, scorciatoie e lingua. Il nome della cartella resta quello vecchio apposta.
- **Uscite delle app.** Windows le ricorda per ogni app, non per JSound Manager: restano dove le avevi messe.
- **Avvia con Windows.** Al primo avvio la voce `JSoundManager` nel Registro diventa `Streamturn` e punta al nuovo file. Se l'avevi disattivata da Gestione attività resta disattivata. Non nascono voci doppie, anche se Streamturn parte più volte.
- **Una sola copia attiva.** JSound Manager e Streamturn si riconoscono: se ne apri una mentre l'altra è già attiva, si apre la finestra di quella attiva e non partono due copie con le stesse scorciatoie.

I vecchi link a `github.com/jesseaims/JSoundManager` portano qui. Per chi ha salvato il link diretto al vecchio file, le release di Streamturn contengono anche `JSoundManager.exe`: è lo stesso programma di `Streamturn.exe`, con il vecchio nome.

## Lingua / Language

L'interfaccia è in italiano e in inglese. Per cambiarla apri **Impostazioni** (`Ctrl+,`) e premi **Italiano** o **English** in cima: vale subito, senza riavviare e senza toccare app, uscite o scorciatoie.

Al primissimo avvio l'app segue la lingua di Windows: italiano se Windows è in italiano, altrimenti inglese. Chi aggiorna dalla 1.0 di JSound Manager resta in italiano finché non sceglie. I nomi delle app e delle uscite restano quelli dati da Windows e dai programmi.

**In English:** open **Impostazioni** (Settings, `Ctrl+,`) and press **English** at the top. It applies right away, without restarting. Apps, outputs and shortcuts are not changed.

## Uso

Al primo avvio mostra le app che hanno l'audio aperto: premine una per aggiungerla. Per le altre usa **Aggiungi app**, poi **Scegli un eseguibile**.

A sinistra le app, a destra le uscite. Ogni app ha un cavo che entra nell'uscita in cui suona. Per spostarla premi un'altra icona nella sua riga: passandoci sopra, l'uscita corrispondente si evidenzia.

Se molte app usano la stessa uscita, il suo riquadro cresce per dare spazio a ogni spinotto. Passando su una riga, o raggiungendola con Tab, il suo cavo resta pieno e gli altri si attenuano.

| Cavo | Icona nella riga | Significato |
|---|---|---|
| Acceso | Accesa | L'app sta suonando lì, secondo le sessioni audio di Windows |
| Grigio | Accesa | Sta suonando lì, ma è in muto |
| Grigio | Fondo grigio | Tace; il prossimo suono è previsto lì |
| Tratteggiato | Contorno tratteggiato | Uscita richiesta, ma l'audio non ci è ancora arrivato |

Un numero distingue le uscite con la stessa icona, ed è lo stesso nelle righe, nel pannello e nelle Impostazioni. Se la finestra è stretta restano solo le righe, con il nome dell'uscita sotto quello dell'app.

**Scorciatoie.** Il pulsante **Scorciatoie** in alto le raccoglie tutte; la tastiera in ogni riga apre quelle della singola app. Ogni app ne ha due, entrambe facoltative: attiva o disattiva mute, e cambia uscita. Premi il campo e poi la combinazione. Serve Ctrl, Alt o Win, oppure un tasto funzione da solo. Se la combinazione è già occupata, il campo dice da chi o che Windows la rifiuta. «Cambia uscita» passa alla successiva fra quelle accese nelle Impostazioni e collegate.

**Impostazioni.** Gli interruttori decidono quali uscite compaiono in Streamturn; in Windows non cambia nulla. «Avvia con Windows» è spento finché non lo accendi.

**Chiudere la finestra** lascia Streamturn nell'area di notifica. Per uscire davvero usa **Esci** nel menu della sua icona.

**Nella finestra:** `Ctrl+N` aggiungi, `Ctrl+K` scorciatoie, `Ctrl+,` impostazioni, `Esc` torna alle app. Tutto si usa anche con Tab, Spazio e frecce.

## Come si comporta

**Quali sessioni finiscono in una riga.** Quelle dei processi con lo stesso percorso completo dell'eseguibile. Il solo nome non basta: Chrome e Helium si chiamano entrambi `chrome.exe`. Le parti del percorso che cambiano con gli aggiornamenti (app dello Store, cartelle `app-1.2.3` come quelle di Discord) non contano, quindi la riga sopravvive a una nuova versione. Un processo avviato da un altro resta separato: un gioco aperto da Steam non è Steam.

**Volume e muto.** Valgono per tutte le sessioni della riga. Windows ricorda un volume diverso per ogni uscita; Streamturn applica quello della riga a ogni nuova sessione, così non cambia spostando l'app o riaprendola. Se lo modifichi dal mixer di Windows, Streamturn adotta il nuovo valore.

**Cambio di uscita.** Dopo la richiesta, Streamturn controlla per un massimo di 2,5 secondi su quale uscita suonano le sessioni. Solo allora accende l'icona.

**Uscita che sparisce.** Windows porta l'audio sulla predefinita e la riga lo mostra. Quando l'uscita torna, Streamturn ci riporta l'app, riprovando per qualche secondo se Windows non è ancora pronto.

## Limiti

- **Meccanismo non documentato.** Windows non ha un'API pubblica per assegnare un'uscita a una singola app. Streamturn usa l'interfaccia interna `Windows.Media.Internal.AudioPolicyConfig`. Un aggiornamento di Windows può cambiarla: in quel caso l'app lo segnala, e volume e muto continuano a funzionare. Sta tutto in [PolicyConfigRouter.cs](src/Streamturn/Audio/PolicyConfigRouter.cs), dietro l'interfaccia `IAppRouter`.
- **Alcune app non si spostano subito.** Chi apre un'uscita e la tiene (verificato con WASAPI su dispositivo fisso e con `waveOut`) cambia solo quando riapre l'audio. Chi ha un'uscita scelta nelle proprie impostazioni può non cambiare mai.
- **Browser: una riga per tutto il browser.** Nel Chromium provato due finestre condividevano una sola sessione audio. Non si possono separare schede o finestre. Anche due profili dello stesso browser condividono l'uscita, perché Windows la assegna all'eseguibile.
- **App basate su WebView2.** Il loro audio esce da `msedgewebview2.exe`, comune a molte app. Streamturn lo attribuisce all'app giusta per volume e muto, ma non ne cambia l'uscita: sposterebbe anche le altre.
- **Rimuovere un'app dall'elenco** non toglie l'uscita assegnata in Windows. Prima usa **Segui l'uscita predefinita**.
- **Cuffie USB su un'altra porta** possono risultare a Windows un dispositivo nuovo, da riconfigurare.
- **Giochi a schermo intero esclusivo** possono coprire il riquadro con l'esito delle scorciatoie.

## Prove eseguite

Su un solo PC: Windows 11 Pro 25H2, build 26200.

### Con audio e dispositivi reali

Cuffie USB (predefinite) e un monitor via HDMI/DisplayPort. Le app di prova emettono toni molto bassi sopra i 17 kHz; la prova ascolta in loopback ciò che Windows manda a ciascuna uscita. L'EXE Release è pilotato con UI Automation e tasti simulati con `SendInput`.

- Due app insieme: si sposta solo quella scelta, l'altra e le uscite predefinite restano ferme. Muto e volume verificati sull'ampiezza misurata. Un flusso con instradamento automatico si è spostato in circa 40 ms.
- Cambio con l'icona, e con la scorciatoia mentre un'altra finestra è in primo piano o Streamturn è nell'area di notifica. Trenta ripetizioni del tasto producono un solo cambio.
- App con due sessioni che non segue il cambio: segnalata come in attesa, poi spostata alla riapertura.
- Chiusura e riapertura di un processo, con sessione audio in ritardo di 5 secondi.
- Uscita disattivata da Windows durante la riproduzione e poi riattivata; uscita esclusa; una sola uscita disponibile.
- Conflitti di scorciatoie, interni e con un altro programma; preferenze conservate dopo l'uscita; voce di avvio automatico creata e tolta.
- Uso da tastiera e finestra larga 420 px.
- Aggiornamento da JSound Manager 1.1.0: la versione pubblicata, con preferenze di prova, sposta un'app sulla seconda uscita e ne abbassa un'altra; Streamturn ritrova routing, volume e scorciatoie per singola app, muta e sposta le app con i tasti, migra la voce di avvio disattivata senza doppioni e non parte accanto alla 1.1.0 né la lascia partire. Cartella dei dati e chiave del Registro sono di prova.
- Passaggio all'inglese e ritorno all'italiano dalle Impostazioni: la finestra si ricrea nello stesso punto, con i comandi tradotti, e la scelta resta salvata.
- Otto minuti con la finestra aperta: memoria stabile intorno a 160 MB, circa l'1% di un core, nessuna connessione di rete.
- Una copia del browser Helium (Chromium, 10 processi) con due finestre che suonano. L'Helium normale, aperto nello stesso momento, non è cambiato.

### Simulate

51 test automatici con un Windows finto: percorsi che cambiano con gli aggiornamenti, app WebView2, routing non supportato o ignorato da Windows, uscita che sparisce a metà cambio, file delle preferenze danneggiato, lingua al primo avvio e per chi aggiorna, messaggi e nomi dei tasti in inglese, passaggio della voce di avvio da JSound Manager a Streamturn ripetuto più volte.

### Non provate

- Windows 10 e altre versioni di Windows 11. Il codice prevede l'identificativo dell'interfaccia usato da Windows 10, ma nessuno l'ha eseguito lì.
- Scollegamento fisico di un cavo e dispositivi Bluetooth: l'uscita è stata disattivata via software.
- Avvio automatico a un vero accesso a Windows. Sono stati provati la voce nel Registro e l'avvio con `--tray`.
- Cambio di uscita su Spotify, giochi, Discord e Firefox.
- App WebView2 che riproducono audio, app avviate come amministratore e app in modalità esclusiva.
- Lettori di schermo.

## Dati locali

In `%LOCALAPPDATA%\JSoundManager`, la cartella di JSound Manager: `config.json` con app, scorciatoie e uscite, la copia precedente `config.json.bak` e, dopo un errore imprevisto, `errori.log`. «Avvia con Windows» aggiunge la voce `Streamturn` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. Al primo avvio .NET estrae alcune librerie in `%TEMP%\.net\Streamturn`.

## Compilare

Serve l'SDK .NET 10 su Windows. La prima volta occorre Internet per i pacchetti NuGet.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Lo script esegue i test simulati e crea `dist\Streamturn.exe`.

Le prove con audio reale richiedono un monitor con audio attivo, diverso dall'uscita predefinita. Usano cartelle dei dati e una chiave del Registro di prova (`HKCU\Software\Streamturn.Prova`), indicate all'app con le variabili `STREAMTURN_TEST_ROOT` e `STREAMTURN_TEST_REGISTRY`. Quella sull'EXE prende il primo piano per circa due minuti e disattiva per qualche secondo l'uscita del monitor: non usare il PC nel frattempo.

```powershell
dotnet build tests/Tone -c Release
dotnet build tests/Prova -c Release
$prova = '.\tests\Prova\bin\Release\net10.0-windows\Prova.exe'
$tone = '.\tests\Tone\bin\Release\net10.0-windows'
& $prova $tone                             # solo il livello audio
& $prova $tone .\dist\Streamturn.exe       # l'app vera
& $prova $tone .\dist\Streamturn.exe C:\vecchio\JSoundManager.exe   # aggiornamento dalla 1.1.0
& $prova browser C:\copia\chrome.exe       # usa una copia: alla fine ne chiude tutti i processi
```

Se cambi `logo.jpg`, rigenera l'icona con `python tools/make_icon.py docs/icona.png` (richiede Pillow) e ricontrolla [le misure piccole](docs/icona.png). Sotto i 64 px l'icona usa il ritaglio della testa, senza deformazioni né ritocchi ai colori.

| Percorso | Contenuto |
|---|---|
| `src/Streamturn/Audio` | Dispositivi e sessioni (API documentate), cambio di uscita (non documentato) |
| `src/Streamturn/Core` | Raggruppamento, verifica dei cambi, scorciatoie, preferenze |
| `src/Streamturn/UI` | Righe, pannello delle uscite, cavi, fogli laterali, area di notifica, tema |
| `tests/Streamturn.Tests` | Test simulati |
| `tests/Prova`, `tests/Tone` | Prove con audio reale e app che emette i toni |

## Aspetto

L'idea è il banco di collegamento di uno studio. Il fondo è un nero appena blu, uguale ovunque; l'unico accento è il chiaro delle stelle di `logo.jpg` e segna solo dove si sente qualcosa. Colori, misure e icone sono in [Theme.xaml](src/Streamturn/UI/Theme.xaml), pannello e cavi in [Desk.cs](src/Streamturn/UI/Desk.cs).

Il carattere è Geist ([SIL OFL](src/Streamturn/Assets/Fonts/OFL-Geist.txt)), preparato con [make_font.py](tools/make_font.py) per restare nitido anche su schermi al 100%. La copia modificata si chiama «Geist JSound», un nome interno che non compare nell'interfaccia. Le icone derivano da Lucide ([licenza ISC](src/Streamturn/Assets/LUCIDE-LICENSE.txt)).

## Licenza

Il codice è distribuito con licenza [MIT](LICENSE). `logo.jpg` e l'icona ricavata da esso non sono coperti da questa licenza.
