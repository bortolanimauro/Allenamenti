# Allenamenti

Applicazione Blazor Server per gestione allenamenti tiro con l'arco con:
- autenticazione e ruoli (Admin, Coach, Athlete)
- gestione atleti e programmi (salvati/pubblicati)
- catalogo esercizi con categorie e media
- generazione programmi con Gemini usando fonti locali

## Stack tecnico

- .NET 10
- ASP.NET Core Blazor Server (interactive server components)
- Entity Framework Core + PostgreSQL
- ASP.NET Core Identity
- PostgreSQL 16 (Docker, tramite docker-compose)

## Prerequisiti

- .NET 10 SDK
- Docker + Docker Compose
- chiave API Gemini (opzionale se non usi la generazione AI)

## Configurazione database

La configurazione DB applicativa e in:
- App_Data/db-config.json

Esempio:

```json
{
  "Host": "localhost",
  "Port": 5432,
  "DatabaseName": "Allenamenti",
  "Username": "postgres",
  "Password": "TestGemini@2024!",
  "IsComplete": true
}
```

Avvio PostgreSQL container:

```bash
docker compose up -d
```

## Avvio applicazione

```bash
dotnet run
```

Default locale:
- http://127.0.0.1:5294

## Funzionalita principali

### Setup e accesso
- wizard /setup per configurazione iniziale
- login/logout con Identity
- autorizzazioni per ruolo su pagine e azioni

### Coach dashboard
- gestione atleti associati
- gestione programmi salvati (assegna/modifica/elimina)
- gestione programmi pubblicati (apri/modifica/archivia)
- modifica inline frecce + cambio esercizi per riga

### Catalogo esercizi
- categorie esercizi
- CRUD esercizi per categoria
- upload media foto/video per esercizio
- hub categorie con popup filtro e ricerca

### Planner home
- configurazione vincoli ciclo (date, frecce, meso/microcicli, gare)
- modalita distribuzione frecce (source-driven, fissa, per fase)
- generazione piano AI
- salvataggio o pubblicazione piano

### Vista atleta
- visualizzazione programmi pubblicati
- grafico andamento frecce
- dettaglio sessione/esercizio

## Specifiche database

Il file completo di creazione schema e disponibile in:
- scripts/create_all_tables.sql

Tabelle create dallo script:
- AspNetRoles
- AspNetUsers
- AspNetRoleClaims
- AspNetUserClaims
- AspNetUserLogins
- AspNetUserRoles
- AspNetUserTokens
- CoachAthleteLinks
- CoachSettings
- SavedPlans
- PublishedPlans
- ExerciseCategories
- Exercises
- ExerciseMedia

## Script creazione tabelle

Generato dal modello EF Core corrente.

Path:
- scripts/create_all_tables.sql

Uso tipico:

```bash
docker compose exec -T postgres psql \
  -U postgres -d Allenamenti \
  -f scripts/create_all_tables.sql
```

Nota: lo script contiene CREATE TABLE/INDEX/FK per schema completo Identity + dominio applicativo.

## Export esercizi da DB

File aggiornato con i dati correnti del database (sovrascrittura completa):
- App_Data/source-documents/esercizi.txt

Formato scelto (reimportabile):
- sezione [CATEGORIES]
- sezione [EXERCISES]
- record pipe-delimited
- campi testuali JSON-escaped tramite STRING_ESCAPE

Schema righe:

```text
CAT|Id|Slug|Name|SortOrder
EX|Id|CategoryId|CategorySlug|Code|Title|MinArrows|SortOrder|ExtendedDescription
```

Esempio:

```text
CAT|1|FORZA|Forza e Potenza|1
EX|1|1|FORZA|01|SPT 1 ...|1|1|Portare l'arco ...
```

## Reimport suggerito (da esercizi.txt)

Per riportare i dati su un DB nuovo:
1. applica scripts/create_all_tables.sql
2. importa prima [CATEGORIES]
3. importa poi [EXERCISES] collegando CategoryId/CategorySlug
4. interpreta i campi testuali come stringhe JSON escaped

## Configurazione Gemini

In appsettings.json, sezione Gemini:
- ApiKey
- Model
- LocalStoreFolder
- MaxDocumentsPerRequest
- MaxFileSizeMb
- AllowedExtensions

Chiave API in locale (alternativa consigliata):

```bash
dotnet user-secrets set "Gemini:ApiKey" "LA_TUA_CHIAVE"
```

Oppure variabile ambiente:

```bash
export Gemini__ApiKey="LA_TUA_CHIAVE"
```

## Note operative

- alcune pagine sono protette da ruolo
- i programmi persistono in JSON (PlanJson) con riferimenti ExerciseId
- la risoluzione titolo esercizio avviene da tabella Exercises via lookup ID
