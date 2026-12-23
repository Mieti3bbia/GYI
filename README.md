# Get Your Itinerary 

ASP.NET Core controller-based API backed by PostgreSQL on Supabase.

## Structure

- Application startup and dependency registration. [Program.cs](Backend/Program.cs)
- HTTP endpoints, request validation, and response mapping. [Controllers](Backend/src/controllers/)
- Demo accounts and role-scoped identities. [Security](Backend/src/security/)
- PostgreSQL queries, transactions, configuration, and schema initialization. [Database](Backend/src/database/)
- Domain models populated from PostgreSQL. [Data models](Backend/src/dataModels/)
- MSTest projects for the backend. [Tests](Backend/tests/)

### Backend and Sprint 1 diagrams

The [backend class diagram](Documents/Sprint1/class%20diagram/backend/class_diagram%20%28backend%29.pdf)
describes the controller dependencies. Controllers validate HTTP input and
project results through the [API contracts](Backend/src/controllers/Contracts/).
`SecurityManager` resolves each authenticated actor. `DemoEditor` supplies
the same identities to development sign-in and database initialization.

| Store interface | Implementation | Responsibilities |
| --- | --- | --- |
| `IItineraryStore` | [PostgresDBService](Backend/src/database/PostgresDBService.cs) | Fixed stops, editor-owned changes and public catalog |
| `IEconomicStopStore` | [EconomicStopsService](Backend/src/database/EconomicStopsService.cs) | Opportunity search, proposals, reviews, approved experiences and notification inbox |
| `ISharedRouteStore` | [SharedRouteStore](Backend/src/database/SharedRouteStore.cs) | Expiring references and consistent reads of a saved selection |

The three [sequence diagrams](Documents/Sprint1/sequence%20diagram/Sprint1_sequence_diagrams.pdf)
describe workflows behind these interfaces.

- **Editor.** [ItineraryService](Backend/src/database/Itineraries/ItineraryService.cs)
  checks ownership and coordinates changes to the draft.
  [RouteService](Backend/src/database/Itineraries/RouteService.cs) replaces the
  ordered stops. The PostgreSQL view `fyi.itinerary_segments` derives adjacent
  pairs in the same order as `Itinerary.GetSegments()`.
  [CatalogService](Backend/src/database/Itineraries/CatalogService.cs) publishes
  a valid draft by changing its status from `pending` to `confirmed`.
  Permanent deletion and the diagram's withdrawal are distinct. The current
  API supports deletion and recognizes stored `withdrawn` routes on reads.
- **Tourist.** [ShareService](Backend/src/database/Sharing/ShareService.cs)
  checks publication before loading the itinerary.
  [ExperienceService](Backend/src/database/EconomicStops/ExperienceService.cs)
  requires approval and a current directed segment for both public and
  shared routes. The diagram's map and cost steps run in
  [RouteMap](Frontend/src/app/map/route-map.ts) and
  [VisitPlan](Frontend/src/app/home/visit-plan.ts) with the returned coordinates
  and current prices.
- **Operator.** [ItineraryService](Backend/src/database/Itineraries/ItineraryService.Participation.cs)
  searches open segments and locks participation before a proposal changes.
  [ProposalService](Backend/src/database/EconomicStops/ProposalService.cs)
  records the reviewed version through [AuditStore](Backend/src/database/EconomicStops/AuditStore.cs)
  before [NotificationService](Backend/src/database/EconomicStops/NotificationService.cs)
  delivers the decision. The [database triggers](Backend/src/database/init.sql)
  archive the previous state and notify matching operators when participation opens.
  Failed writes roll back the entire transaction, including these effects.
  Economic proposals may include a duration in whole minutes and weekly availability
  with multiple non-overlapping same-day time ranges. If availability is specified,
  days without ranges are closed; otherwise availability is unspecified. These details
  are preserved in proposal history and shown to editors and visitors.
  The API represents availability as `[{ "day": 1, "start": "09:00", "end": "12:00" }]`,
  with Monday = 1 and Sunday = 7; `null` means unspecified and `[]` means closed all week.
  The optional `durationMinutes` is a positive integer.
  An operator can copy any owned proposal to a different segment on a published,
  open itinerary. The API copies the source's current data unchanged and creates
  a pending proposal; the original is untouched. `copiedFromId` and `copiedAt`
  identify the source and creation time, even if the original is later deleted.
  Copy using `POST /api/economic-stops/mine/{id}/copy` with `itineraryId`,
  `departureStopId`, and `arrivalStopId`.

## Backend tests

Install the .NET 11 SDK required by [FYI.csproj](Backend/FYI.csproj). Open a
terminal at the repository root, the directory containing `Backend` and
`Frontend`. Each command below runs one MSTest project. Build artifacts share
`Backend/bin` and `Backend/obj`. Each test project uses its own subdirectories.
The test suites build separate copies of the API so the development backend can
continue running.

Both commands show a case-by-case list and a final summary table. In an
interactive terminal the test run clears the screen before listing names in
blue and marking passing, failing, and skipped cases in green, red, and yellow.

### Run the unit suite

```powershell
dotnet test Backend/tests/tests.csproj
```

This project compiles the sources in [TEST-unit_tests](Backend/tests/TEST-unit_tests/).
It exercises models, request validation, authorization, database configuration,
and how controllers call the persistence interfaces. The controller tests use
in-memory test doubles and run with just the SDK.

To run one unit test class, add `--filter "FullyQualifiedName~ItinerariesControllerTests"`
to this command.

### Run the integration suite

Start Docker with Linux containers enabled, then run this command from the
repository root.

```powershell
dotnet test Backend/tests/TEST-integration_tests/integration_tests.csproj
```

The [integration fixture](Backend/tests/TEST-integration_tests/IntegrationEnvironment.cs) starts its
own `postgres:17` container and ASP.NET Core process on dynamically assigned
loopback ports. Docker pulls the image when it is missing locally. The API uses
the fixture's generated PostgreSQL credentials and initializes the test schema.
MSTest runs the cases sequentially, resets the database before each case, and
disposes the API process and container at the end of the run. Set
`GYI_TEST_POSTGRES_IMAGE` to use another compatible PostgreSQL image.

To run one integration test class, add `--filter "FullyQualifiedName~EconomicLifecycleTests"`
to the integration command. The filtered run uses the same Docker fixture.

| Integration folder | What it covers |
| --- | --- |
| [Security](Backend/tests/TEST-integration_tests/Security/) | Demo login, session cookies, anonymous access, and role enforcement |
| [Stops](Backend/tests/TEST-integration_tests/Stops/) | Fixed stop validation, catalog filters, and persistence |
| [Itineraries](Backend/tests/TEST-integration_tests/Itineraries/) | Drafts, publication, visit order, duplicate detection, revisions, participation, and deletion |
| [EconomicStops](Backend/tests/TEST-integration_tests/EconomicStops/) | Segment eligibility, submission, review, prices, withdrawal, history, and rollback |
| [Notifications](Backend/tests/TEST-integration_tests/Notifications/) | Activity CAPs, notification preferences, delivery, and inbox ownership |
| [PublicItineraries](Backend/tests/TEST-integration_tests/PublicItineraries/) | Visitor projections, anonymous links, current prices, expired links and unavailable experiences |

### Frontend tests

The [Angular suite](Frontend/src/app/app.spec.ts) exercises tourist selection and
ordering, cost calculations, the itinerary summary, and the points passed to the
map. Run it from `Frontend` with `npm test -- --watch=false`.

## Sharing a visit plan (US24)

In `/home`, select the experiences, arrange them within each segment, then open
**Riepilogo itinerario**. The link appears automatically. Use **Copia link**,
WhatsApp, Telegram or Facebook to share it. Instagram copies the URL and opens
the inbox so you can paste it into a message. The public page at
`/riepilogo/{reference}` shows the route on the map and uses the same visit
order, cost calculation and summary as the interactive preview. Changing the selection creates a new plan and
leaves previously issued links valid until expiry.

- `POST /api/itineraries/public/{id}/shares` takes an ordered `experienceIds`
  array. An empty array shares the fixed stops. PostgreSQL checks the entire
  selection against the published route and returns a random UUID and a
  30-day expiry. The link stores no tourist identity.
- `GET /api/itineraries/shared/{reference}` requires no session. It resolves
  current public stops and prices in one consistent snapshot. Only selected
  experiences that are still approved and on the route count toward the cost.
  The last public names saved at creation identify unavailable experiences.
- Unknown and expired references return the same 404 response. A withdrawn
  or unpublished itinerary returns 410. Neither response includes route data.
  Expiry is checked on every read. New shares clean up expired rows.

## Data models

The database service maps rows directly to the itinerary and stop models. UUIDs use `Guid`,
numeric columns use `decimal`, and nullable timestamps use `DateTime?`.
PostgreSQL `timestamp` values have no time zone; use `DateTimeKind.Unspecified`
when writing them through Npgsql. UUIDs are generated by PostgreSQL when inserts
omit the ID column.

Npgsql queries map `coordinatex` to `Longitude` and `coordinatey` to `Latitude`.
Stop weekly schedules are stored as JSONB. An unspecified schedule defaults to
open every day; an empty schedule means closed every day. Schedule values are
preserved when an itinerary's private stops are copied.
The users table stores password hashes. [Schema](Backend/src/database/init.sql)

## Run

Install the .NET SDK matching the target framework in [FYI.csproj](Backend/FYI.csproj).

### Local development with the existing demo database

Start Docker Desktop, then run this from the repository root in PowerShell.

```powershell
.\Backend\start-local.ps1
```

The launcher starts the existing `gyi-us01-demo` container if needed, waits for
PostgreSQL, and configures the API to use that container for this run. If the
container is unavailable, the launcher stops with an error so the API cannot
start with a different database. The container holds the demo itineraries.

In a second terminal at the repository root, start Angular with Node.js 22 LTS
(22.12.0 or newer in the 22.x line).

```powershell
Set-Location Frontend
npm ci
npm start
```

If you run `npm start` from Rider, select a compatible **Node runtime** in the
npm run configuration too. Rider can use a different Node version from the
terminal; older versions can fail to load Vite with `ERR_REQUIRE_ESM`.

Open `http://localhost:4200/` to see the published itineraries. The editor area
also shows drafts. You can check the public list at
`http://localhost:5000/api/itineraries/public`.

### Run or debug the backend with Docker PostgreSQL

The `Docker` environment loads [appsettings.Docker.json](Backend/appsettings.Docker.json)
and connects only to PostgreSQL at `127.0.0.1:5432` with database and user
`postgres`; it does not fall back to Supabase. Start the `gyi-us01-demo`
container first (`podman start gyi-us01-demo` or `docker start gyi-us01-demo`,
depending on your setup). This configuration does not start the container.
Like Development, the Docker environment enables the API routes and provisions
the demo accounts and configured seed data.

Create `Backend/.pgpass` with the following line, replacing the placeholder
with the container's PostgreSQL password. Escape any `:` or `\` in the
password with a backslash. This file is ignored by Git.

```text
127.0.0.1:5432:postgres:postgres:<local PostgreSQL password>
```

From the repository root, run the backend without applying a launch profile:

```powershell
Set-Location Backend
dotnet run --no-launch-profile -- --environment Docker --urls http://localhost:5000
```

The API listens at `http://localhost:5000`. Start Angular separately as above.

### Run against Supabase

Create a `.env` file in the `Backend` directory containing `url`, the PostgreSQL
connection URI from Supabase. Never commit real credentials.

```powershell
Set-Location Backend
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --no-launch-profile --urls http://localhost:5000
```

`GET http://localhost:5000/api/itineraries/public` lists the published itineraries.

Startup loads `.env` without overwriting existing environment variables and
executes [init.sql](Backend/src/database/init.sql) in a
transaction before accepting HTTP requests. Run from the project directory so
the `.env` file can be found.
The SQL script is copied to `Database/init.sql` in build and publish output so
runtime initialization does not depend on the source folder layout.

The script preserves existing tables and data; editing a table definition does
not migrate an existing table. Password columns must contain hashes, not plaintext.
TLS currently requires encryption without certificate verification; configure the
Supabase CA and certificate verification before production.
