# Patch per il software Weikav D75

🇬🇧 [Read in English](README.md)

Correzioni non ufficiali per il programma di configurazione della tastiera **Weikav D75**
(`D75 Keyboard` 1.0.0.0, Windows). Il software originale ha diversi difetti mai corretti dal
produttore: questa patch li sistema sulla tua copia installata, senza toccare il firmware della
tastiera. Il repository non contiene codice del produttore.

## Perché esiste

Sono italiano e uso la D75 con il **layout americano**, che non ha le lettere accentate
(à, è, é, ì, ò, ù). Per scriverle uso un piccolo programma che aggiunge l'accento quando tengo
premuto l'**Alt destro** e premo una lettera: una soluzione comune per chi scrive in una lingua
europea su una tastiera americana.

La D75 però **non ha un Alt destro**: dopo la spacebar ci sono Fn e CTRL destro, e il software
ufficiale non permette di rimappare il CTRL destro perché non lo mostra nemmeno. Questa patch
rende rimappabile quel tasto, così puoi avere un vero **Alt destro** accanto alla spacebar
(per esempio `Spacebar → Alt destro → Fn`).

---

## Cosa sistema

### 1. Il tasto CTRL destro non si può rimappare

**Il problema:** il software mostra la riga in basso come `Spacebar → Alt → Fn`, ma sulla
tastiera fisica è `Spacebar → Fn → CTRL destro`. Il risultato:

- la casella **"Fn"** del software comanda in realtà il tasto **Fn** fisico (il 1° dopo la spacebar);
- la casella **"Alt"** comanda un tasto che **non esiste** sulla tastiera: qualunque cosa ci imposti, non succede niente;
- il **CTRL destro** (il 2° tasto dopo la spacebar) **non compare proprio**, quindi non si può cambiare.

**La causa:** nel codice del programma la tastiera ha 102 posizioni, ma lo schema a schermo ne
mostra solo 80. La posizione del CTRL destro (la 96) è tra quelle nascoste, mentre la casella
"Alt" punta alla posizione 94, che non corrisponde a nessun tasto fisico.

**La correzione:** la casella **"Alt"** del software comanda ora il **CTRL destro** fisico.

| Casella nel software | Tasto fisico che comanda |
|---|---|
| "Fn"  | 1° tasto dopo la spacebar (FN) |
| "Alt" | 2° tasto dopo la spacebar (CTRL destro) |

Puoi quindi assegnare liberamente Alt, Fn, Ctrl o altro a **entrambi** i tasti, per esempio
`Spacebar → Alt → Fn`.

### 2. Traduzione italiana nascosta e sbagliata

**Il problema:** le traduzioni italiane esistono nel programma, ma:

- l'italiano **non si può scegliere** dalle impostazioni (ci sono solo inglese e cinese);
- **25 voci sono spostate di una posizione**: ogni etichetta mostra la traduzione di quella
  precedente (per esempio il pulsante *Salva* dice "Annulla", *Lingue* dice "Salva");
- **circa 40 voci non sono mai state tradotte** e restano in inglese.

**La correzione:** attiva l'italiano e corregge **81 voci** (quelle spostate, quelle mancanti e
alcune tradotte male, come "Luce solare" invece di "Luce stellare").

### 3. Aggiornamenti automatici (facoltativo)

**Il problema:** il programma controlla gli aggiornamenti verso server di un altro produttore
("Glorious Core") e verso un indirizzo fittizio (`https://www.com/`). Un aggiornamento
cancellerebbe anche queste correzioni.

**La correzione:** aggiunge una regola nel Firewall di Windows,
**"D75 Keyboard - blocca aggiornamenti"**, che impedisce al programma di andare su internet.
La tastiera non ne ha bisogno: la configurazione passa via USB.

---

## Requisiti

- Windows 10 o 11
- **D75 Keyboard** 1.0.0.0 installato in `C:\Program Files (x86)\D75 Keyboard`
- La tastiera deve avere in basso a destra **Spacebar → FN → CTRL destro**.
  Se al posto del CTRL destro c'è un Alt, **non usare la patch**: perderesti quel tasto.
- Permessi da amministratore (Windows mostrerà la richiesta)

## Come si usa

1. Scarica questo repository (pulsante verde **Code** → **Download ZIP**) ed estrailo.
2. Fai doppio clic su **`Patch-D75.bat`** e accetta la richiesta da amministratore.
3. Rispondi alla domanda sul blocco degli aggiornamenti (`S` consigliato).
4. Apri **D75 Keyboard**, imposta i tasti e premi **Salva**.

### Cosa fa lo script, passo per passo

1. Chiude D75 Keyboard se è aperto.
2. Controlla che `resources\app.asar` sia **esattamente la versione prevista** (SHA-256).
   Se è diverso, si ferma senza modificare nulla.
3. Crea una copia di backup: `resources\app.asar.bak`.
4. Applica la correzione del CTRL destro e le traduzioni italiane.
5. Imposta l'italiano come lingua del programma.
6. Facoltativo: aggiunge la regola del firewall.

Puoi rilanciarlo senza problemi: riconosce il backup esistente e riparte dall'originale.
Lo script **non cambia nessun tasto** della tastiera.

### Opzioni

Da un prompt dei comandi nella cartella estratta:

| Comando | Effetto |
|---|---|
| `Patch-D75.bat -BlockUpdates` | aggiunge la regola del firewall senza chiedere |
| `Patch-D75.bat -NoBlockUpdates` | salta la regola del firewall senza chiedere |
| `Patch-D75.bat -NoItalian` | non cambia la lingua (le traduzioni vengono comunque corrette) |
| `Patch-D75.bat -Restore` | annulla tutto (vedi sotto) |

## Dopo la patch: come impostare i tasti

1. Apri **D75 Keyboard**.
2. Clicca la casella del tasto da cambiare nello schema della tastiera.
3. Scegli la nuova funzione dall'elenco sotto (schede *Funzione*, *Multimedia*, *Sistema*…).
4. Premi **Salva** (l'icona a dischetto sotto il titolo).
   **Senza questo passaggio le modifiche non arrivano alla tastiera.**

Quale Alt scegliere:

- **RAlt (Alt destro)**: serve ai programmi per gli accenti che usano Alt destro + lettera. Con il
  **layout americano** funziona anche come Alt normale. Con il layout italiano Windows lo
  trasforma in **AltGr** (serve per `[ ] @ #`) e non funziona più per Alt+Tab o Alt+F4.
- **LAlt (Alt sinistro)**: è sempre un Alt normale (Alt+Tab, Alt+F4…).

## Come tornare indietro

Avvia **`Patch-D75.bat -Restore`**: rimette l'`app.asar` originale dal backup e rimuove la
regola del firewall.

A mano: chiudi D75 Keyboard, poi in `C:\Program Files (x86)\D75 Keyboard\resources` cancella
`app.asar` e rinomina `app.asar.bak` in `app.asar`. Elimina la regola
"D75 Keyboard - blocca aggiornamenti" da *Windows Defender Firewall → Impostazioni avanzate →
Regole connessioni in uscita*.

I tasti già salvati nella tastiera restano come sono finché non li cambi.

## Problemi noti del programma originale

- **Resta bloccato sulla rotellina di caricamento**, di solito dopo una chiusura forzata.
  Chiudilo, cancella la cartella `%APPDATA%\D75 Keyboard\GPUCache` e riaprilo.
  Se gira ancora, apri `%APPDATA%\D75_3M_Series\data\DeviceDB.db` e imposta
  `"fnModeindex"` a `0` e il primo `"fnBtnStatus"` a `[false,false]`.
- **Chiudendo la finestra con la X il programma non si chiude**: resta attivo in background.
  Per riaprirlo usa l'icona vicino all'orologio.
- **Non c'è nessun messaggio di conferma** quando premi Salva: è normale. Prova direttamente i tasti.

## Come funziona (dettagli tecnici)

Il software è un'app Electron 4. Lo script modifica `resources\app.asar` della tua installazione:

- `backend/others/SKLocation.js`: nella tabella `Matrix_KEYCode` del D75 vengono scambiate le
  voci delle posizioni 94 (`AltRight`) e 96 (`ControlRight`). L'interfaccia collega ogni
  casella a una posizione della matrice tramite il nome, quindi la casella "Alt" ora scrive
  sulla posizione 96. La modifica ha la stessa lunghezza in byte.
- `components/i18n_Localization.js`: vengono sostituiti solo i valori `IT` elencati nello
  script. Il nuovo file viene aggiunto in fondo all'archivio e la voce nell'intestazione
  dell'asar viene aggiornata.
- `%APPDATA%\D75_3M_Series\data\AppSettingDB.db`: `onUsingLangindex` viene impostato a `3` (italiano).

---

*Patch non ufficiale, non collegata a Weikav. Usala a tuo rischio: tieni sempre il backup.*
