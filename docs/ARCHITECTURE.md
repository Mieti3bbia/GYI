# FYI Architecture

This document describes how the FYI API is built today: its composition, startup
sequence, configuration, data model, and the conventions the codebase follows. It
documents the code as it exists, not an intended end state.

## Overview

FYI is a controller-based ASP.NET Core API targeting `net11.0`. It talks to a
PostgreSQL database hosted on Supabase through Npgsql, and reads its connection
URI from a local `.env` file via DotNetEnv. At startup the application composes
itself with dependency injection, initializes the `fyi` schema by running a SQL
script inside a transaction, and then begins serving HTTP requests.

The data model centers on travel itineraries: users hold roles, propose stops
(points of interest), and itineraries assemble stops in a defined order.

## Tech stack

Taken from `FYI.csproj`:

| Component | Version / setting |
| --- | --- |
| SDK | `Microsoft.NET.Sdk.Web` |
| Target framework | `net11.0` |
| ImplicitUsings | enabled |
| Nullable reference types | enabled |
| DotNetEnv | 3.2.0 |
| Npgsql | 10.0.3 |

Two package references drive runtime behavior: `DotNetEnv` loads the `.env` file,
and `Npgsql` provides the PostgreSQL driver and connection-string builder used
throughout the data access code.

## Project structure

```
FYI.csproj                                   Project definition and file-copy rules
Program.cs                                   Composition, startup, and shutdown
FYI.http                                     Sample health-check request
.env                                         Local connection URI (git-ignored)
src/
  UI/Controllers/                            (expected location for controllers; not present yet)
  coordinators/                              (empty placeholder, .gitkeep)
  factories/                                 (empty placeholder, .gitkeep)
  enumerations/                              (empty placeholder, .gitkeep)
  dataModels/
    Entities/                                C# representations of the five tables
    DTOs/                                    (empty placeholder, .gitkeep)
  managers/
    Database/
      DatabaseConfiguration.cs               Builds the Npgsql connection string
      DatabaseInitializer.cs                 Runs init.sql at startup
      init.sql                               Schema definition for the fyi schema
tests/                                       (empty placeholder, .gitkeep)
```

Folder names use the casing shown above; C# namespaces use PascalCase, so for
example `src/dataModels/Entities` maps to the namespace `FYI.DataModels.Entities`.
Folders that are empty in the source tree contain a `.gitkeep` file so git tracks
them. There is no controller, DTO, coordinator, factory, or enumeration type in
the codebase yet; those directories exist to receive them.

## Startup and dependency injection

`Program.cs` runs the application as a top-level program and returns an exit code.

1. **Load environment.** The program opens `.env` in the current working
   directory and loads it with `DotNetEnv` using `clobberExistingVars: false`, so
   real environment variables take precedence over the file. Because the file is
   opened by relative path, the application must be started from the project
   directory (`Program.cs:4-7`).
2. **Create the web host.** `WebApplication.CreateBuilder` is called and
   controllers are registered with `builder.Services.AddControllers()`
   (`Program.cs:9-10`).
3. **Build the connection string.** `DatabaseConfiguration.CreateConnectionString`
   parses the `url` environment variable. If the value is not a valid PostgreSQL
   URL, a `FormatException` is caught, written to standard error, and the program
   returns `1` before the host is built (`Program.cs:12-22`).
4. **Register services.** The resolved connection string is used to create a
   singleton `NpgsqlDataSource`, and `DatabaseInitializer` is registered as a
   singleton (`Program.cs:24-26`). The data source and initializer live for the
   lifetime of the application.
5. **Build the host.** `builder.Build()` produces the running `WebApplication`,
   disposed with `await using` (`Program.cs:28`).
6. **Initialize the database.** The initializer is resolved and awaited. If it
   returns `false`, the program returns `1` without mapping routes or listening
   (`Program.cs:30-34`).
7. **Map controllers and run.** `app.MapControllers()` registers controller
   routes, and `app.RunAsync()` starts the server. On a clean shutdown the program
   returns `0` (`Program.cs:36-39`).

The result is that no HTTP request is accepted until the schema script has been
executed successfully. A database that cannot be reached, or a malformed schema
script, prevents startup rather than surfacing as per-request failures.

## Configuration

The application reads a single environment variable, `url`, which must be a
complete PostgreSQL URI including credentials and a database name. The README
suggests a Supabase connection string; the exact host is not significant to the
code.

`DatabaseConfiguration.CreateConnectionString` (`DatabaseConfiguration.cs:7-33`)
validates and converts it:

- The value must parse as an absolute URI (`Uri.TryCreate`).
- The scheme must be `postgresql` or `postgres`.
- The host must be non-empty.
- The user-info section must contain a `:` separating username and password.
- The path must be longer than `/`, meaning a database name is present.

If any check fails the method throws a `FormatException` with the message "The
'url' must be a complete PostgreSQL URL with credentials and database."

When valid, the URI is translated into an `NpgsqlConnectionStringBuilder`:

| Setting | Value |
| --- | --- |
| Host | URI host |
| Port | URI port, defaulting to `5432` when unspecified |
| Database | URI path without the leading `/`, URL-decoded |
| Username | User-info before `:`, URL-decoded |
| Password | User-info after the first `:`, URL-decoded |
| SslMode | `Require` |
| Timeout | 15 seconds (connect) |
| CommandTimeout | 15 seconds |

Credentials and the database name are URL-decoded so that reserved characters may
be percent-encoded in the URI. `SslMode.Require` encrypts the connection but does
not verify the server certificate; certificate verification is not yet
configured.

The `.env` file is git-ignored (`.gitignore`), and real credentials should never
be committed.

## Database initialization

`DatabaseInitializer` (`DatabaseInitializer.cs`) is a sealed class that receives
an `NpgsqlDataSource` and an `ILogger<DatabaseInitializer>` through its primary
constructor.

`InitializeAsync` (`DatabaseInitializer.cs:9-35`) behaves as follows:

1. Reads `Database/init.sql` relative to `AppContext.BaseDirectory`, that is, from
   the application's output directory rather than the source tree.
2. Opens a connection from the shared data source.
3. Begins a transaction.
4. Executes the entire script as one non-query command on that transaction.
5. Commits the transaction.
6. Logs `"Schema fyi initialized."` and returns `true`.

If an `NpgsqlException` is thrown at any point, the failure is logged with the
error type, SQLSTATE, and inner-exception type, and the method returns `false`.
Other exception types are not caught here and will propagate.

The copy of `init.sql` into the output directory is configured by an
`ItemGroup` in `FYI.csproj` (`FYI.csproj:15-20`): the file is published as
`Database/init.sql` with `CopyToOutputDirectory` and `CopyToPublishDirectory` set
to `PreserveNewest`. This keeps runtime initialization independent of the source
folder layout.

The script itself is idempotent in the sense that every statement uses
`CREATE ... IF NOT EXISTS`, so it runs safely on each startup. It does **not**
migrate existing tables: editing a table definition in `init.sql` has no effect
on a table that already exists. All statements execute atomically in the single
transaction, so a failure partway through leaves the schema unchanged.

## Data model

The schema lives in the `fyi` schema and is created by `init.sql`. It defines five
tables. Every table uses a `uuid` primary key defaulting to
`gen_random_uuid()`, so inserts may omit the ID and let PostgreSQL generate it.

### Tables

**`fyi.roles`**

| Column | Type | Notes |
| --- | --- | --- |
| `id` | uuid | Primary key, default `gen_random_uuid()` |
| `name` | varchar | Not null |

**`fyi.users`**

| Column | Type | Notes |
| --- | --- | --- |
| `id` | uuid | Primary key, default `gen_random_uuid()` |
| `firstname` | varchar | Not null |
| `lastname` | varchar | Not null |
| `email` | varchar | Not null, unique |
| `password` | varchar | Not null; stores password hashes only |
| `role_id` | uuid | Not null, references `fyi.roles(id)` |
| `created_at` | timestamp | Nullable |
| `updated_at` | timestamp | Nullable |

**`fyi.stop`**

| Column | Type | Notes |
| --- | --- | --- |
| `id` | uuid | Primary key, default `gen_random_uuid()` |
| `name` | varchar | Not null, unique |
| `description` | varchar | Not null |
| `status` | varchar | Not null |
| `cap` | numeric | Not null |
| `price` | numeric | Not null, `CHECK (price >= 0)` |
| `coordinatex` | numeric | Not null; unique together with `coordinatey` |
| `coordinatey` | numeric | Not null; unique together with `coordinatex` |
| `proposed_by` | uuid | Not null, references `fyi.users(id)` |
| `created_at` | timestamp | Nullable |
| `updated_at` | timestamp | Nullable |
| `approved_by` | uuid | Nullable, references `fyi.users(id)` |
| `approved_at` | timestamp | Nullable |

A table-level constraint, `stop_coordinates_unique`, enforces that no two stops
share the same coordinate pair.

**`fyi.itinerary`**

| Column | Type | Notes |
| --- | --- | --- |
| `id` | uuid | Primary key, default `gen_random_uuid()` |
| `title` | varchar | Not null, unique |
| `description` | varchar | Not null |
| `status` | varchar | Not null |
| `is_customizable` | boolean | Not null |
| `created_by` | uuid | Nullable, references `fyi.users(id)` |
| `updated_by` | uuid | Nullable, references `fyi.users(id)` |
| `created_at` | timestamp | Nullable |
| `updated_at` | timestamp | Nullable |

**`fyi.itinerary_stops`**

| Column | Type | Notes |
| --- | --- | --- |
| `id` | uuid | Primary key, default `gen_random_uuid()` |
| `itinerary_id` | uuid | Not null, references `fyi.itinerary(id)` |
| `stop_id` | uuid | Not null, references `fyi.stop(id)` |
| `"order"` | numeric | Not null; quoted because `order` is a reserved word |
| `created_by` | uuid | Nullable, references `fyi.users(id)` |
| `updated_by` | uuid | Nullable, references `fyi.users(id)` |
| `created_at` | timestamp | Nullable |
| `updated_at` | timestamp | Nullable |

`itinerary_stops` is the join table between itineraries and stops, adding the
`order` in which a stop appears within an itinerary.

### Entity mapping

Each table has a corresponding plain C# class in `src/dataModels/Entities`. These
are POCOs, **not** an Entity Framework model, so query code must map columns
explicitly.

| Table | Entity |
| --- | --- |
| `fyi.roles` | `Role` |
| `fyi.users` | `User` |
| `fyi.stop` | `Stop` |
| `fyi.itinerary` | `Itinerary` |
| `fyi.itinerary_stops` | `ItineraryStop` |

Type conventions:

- PostgreSQL `uuid` maps to `Guid`; nullable foreign keys map to `Guid?`.
- PostgreSQL `numeric` maps to `decimal`.
- PostgreSQL `boolean` maps to `bool`.
- Nullable `timestamp` columns map to `DateTime?`.

Because PostgreSQL `timestamp` has no time zone, values should be written through
Npgsql with `DateTimeKind.Unspecified`.

Snake_case columns map to PascalCase properties, so Npgsql query code must map
names explicitly. For example, `role_id` → `RoleId`, `coordinatex` →
`CoordinateX`, `proposed_by` → `ProposedBy`, `is_customizable` → `IsCustomizable`.
`ItineraryStop.Order` is the C# name for the quoted `"order"` column, and it is
typed `decimal` to match the schema.

Non-nullable strings on the entities are marked `required` (`FirstName`, `Email`,
`Name`, `Title`, and so on), matching the `NOT NULL` constraints. `User.Password`
holds a password hash only; it must never be returned to clients, so API code
should use separate response DTOs rather than serializing the entity.

## Conventions

- Controllers belong in `src/UI/Controllers` and should handle HTTP concerns only,
  delegating SQL and business rules to managers, coordinators, and factories.
- Business logic and persistence code belongs under `src/managers`, with database
  concerns in `src/managers/Database`.
- Request and response models belong in `src/dataModels/DTOs`, and domain enums in
  `src/enumerations`.
- Entities remain plain classes; the project does not use an ORM.
- Namespaces are PascalCase even where folder names are not.

## Build, run, and verify

Prerequisites: a .NET SDK that supports the target framework in `FYI.csproj`, and
a reachable PostgreSQL database.

1. Create a `.env` file in the project directory containing `url`, the PostgreSQL
   connection URI (for example, from Supabase).
2. Run from the project directory so `.env` is found:

   ```powershell
   dotnet run --urls http://localhost:5000
   ```

`FYI.http` provides a sample request against the host address, and the README
documents a `GET /api/health` endpoint. No such controller exists in the codebase
yet, so that endpoint is not currently served; the file and the README entry
anticipate the controllers layer.

## Current state and gaps

- **No controllers.** `src/UI/Controllers` is not present, so the application
  currently serves no routes beyond the framework defaults. The `MapControllers`
  call is wired and ready for them.
- **Empty placeholder layers.** `coordinators`, `factories`, `enumerations`,
  `dataModels/DTOs`, and `tests` contain only `.gitkeep` files.
- **No test project.** `FYI.csproj` excludes `tests/**` from compilation, content,
  and resources, so test projects can be added under `tests/` without affecting
  the API build.
- **No migrations.** Schema changes are applied only through the idempotent
  `init.sql`, which does not alter existing tables.
- **TLS.** Connections require encryption but do not verify certificates.
  Supabase's CA and certificate verification should be configured before
  production.
- **Repository state.** The git repository has no commits yet.
