# GYI — US01

Questa prova contiene solo accesso editor e creazione, elenco e riapertura di itinerari in bozza.
Le bozze sono private e vengono salvate con stato `pending`.

## Avvio locale

Serve un database PostgreSQL dedicato alla prova. Lo schema utilizzato si chiama `gyi`;
lo script di inizializzazione non è una migrazione.
Impostare `ConnectionStrings__Postgres` con una stringa di connessione Npgsql valida, senza
commettere credenziali, poi avviare il backend dalla cartella `Backend`:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --urls http://127.0.0.1:5080
```

In JetBrains Rider, aprire `Backend/GYI.csproj` e avviare il profilo `GYI` di
`Backend/Properties/launchSettings.json`. Configurare `ConnectionStrings__Postgres`
nelle variabili d'ambiente locali della configurazione Rider, oppure usare un file
`Backend/.env` con la variabile `url`; non inserire credenziali nel profilo condiviso.
La directory di lavoro deve essere `Backend`.

In Development è disponibile il solo editor demo `editor` / `editor`; la password può essere
modificata con `Demo__EditorPassword`. L'autenticazione demo e le route sono abilitate solo in
Development e non sono adatte alla produzione.

Da `Frontend`, eseguire `npm install` e `npm start`; il server locale inoltra `/api` al backend
sulla porta 5080.
