
# GYI

Applicazione per la gestione degli itinerari. Il branch corrente comprende la creazione e la
consultazione delle bozze, le loro tappe geolocalizzate e l'autenticazione dei tre ruoli previsti:
`Editor`, `EconomicOperator` e `Tourist`. Le aree dedicate agli ultimi due ruoli non sono ancora
implementate.

## Requisiti e configurazione

Servono .NET SDK 11, Node.js e PostgreSQL. Il backend usa lo schema `gyi`; all'avvio esegue
`Backend/src/managers/Database/init.sql` e `Backend/src/managers/Database/roles.sql` nella stessa
transazione. Lo script dei ruoli è ripetibile e non crea utenti.

Configurare localmente una stringa di connessione Npgsql in `ConnectionStrings__Postgres`, oppure
un URL PostgreSQL in `url`. In Development si può usare `Backend/appsettings.Development.json`;
in alternativa, `Backend/.env`. Entrambi sono esclusi da Git. Non inserire credenziali nel codice
o in `launchSettings.json`. In produzione usare HTTPS per proteggere password e cookie in transito.

## Creazione utenti

Non esiste registrazione pubblica. Dalla directory `Backend`, con la connessione al database
configurata, eseguire in un terminale interattivo:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --no-launch-profile -- --create-user
```

Il comando inizializza schema e ruoli, poi richiede nome, cognome, email, ruolo e password.
La password, di almeno 12 caratteri, viene acquisita senza mostrarla e salvata come hash tramite
ASP.NET Core Identity. L'email è univoca indipendentemente da maiuscole e spazi esterni. Creare
almeno un editor per accedere all'area editor: il precedente utente demo non viene eliminato, ma
le sue credenziali demo non funzionano più.

Per creare in una sola operazione un account per ciascun ruolo, eseguire invece:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --no-launch-profile -- --create-default-users
```

Il comando richiede e conferma una password di almeno 12 caratteri per ogni account mancante:
`editor@gyi.local` (Editor), `operator@gyi.local` (EconomicOperator) e `tourist@gyi.local`
(Tourist). Gli account già presenti non vengono modificati; se un'email appartiene a un ruolo
diverso, il comando si interrompe. Se interrotto, può essere rieseguito per creare quelli mancanti.

Se il database contiene già email o nomi ruolo duplicati dopo la normalizzazione, l'inizializzazione
si interrompe senza modificare i dati: occorre risolvere manualmente i duplicati prima di riprovare.

## Avvio

Da `Backend`, configurare la connessione al database, poi eseguire:

```powershell
dotnet run --launch-profile GYI
```

In JetBrains Rider aprire `Backend/GYI.csproj` e scegliere il profilo `GYI`, che usa Development.
La directory di lavoro deve essere `Backend`. Il backend ascolta
su `http://127.0.0.1:5080`; il frontend in `Frontend` usa il proxy `/api` verso tale indirizzo.
Per avviare il frontend, eseguire `npm ci` e poi `npm start` dalla directory `Frontend`.

La sessione usa un cookie HttpOnly valido al massimo un'ora; non serve configurare JWT. Il logout
rimuove il cookie dal browser, ma una copia già acquisita resta valida fino alla scadenza. Anche
un cambio di ruolo diventa effettivo al successivo accesso.

Un editor può aggiungere e modificare nome, descrizione e coordinate delle tappe delle proprie
bozze. La mappa usa le immagini di OpenStreetMap: per visualizzarle occorre una connessione e il
browser richiede al servizio le porzioni di mappa corrispondenti alle coordinate visualizzate.
