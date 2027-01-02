# AGENTS.md

Guidance for working in this repo. Architecture and deployment are documented in
`README.md` — this file focuses on how to build/test/run and the conventions and
gotchas that aren't obvious from the code.

## What this is

A GLP-1 dose tracking app, forked from a weight-tracking app (`me-tracker`). It
records doses per user (time taken, medication, amount in mg, notes), estimates
how much of each drug remains in the body (numbers and charts), and shows when the
next dose is due. GLP-1 medications may be injected or taken orally, so "dose" is
the preferred domain term — not "injection". The structure and tooling are
inherited from the original app — treat it as production software. Clean,
reusable patterns (test scaffolding, clear layering) are valued.

## Layout

- `code/dotnet/` — ASP.NET Core Web API (`Api/`) + xUnit tests (`Tests/`), `me-glipper.sln`.
- `code/angular/` — Angular PWA frontend.
- `code/tests/rest/` — `.http` files for hitting the API by hand.
- `code/tests/jest/` — Jest setup (frontend).

## Toolchain (current)

- **.NET 10** (`net10.0`) — both `Api` and `Tests`.
- **Angular 22**, **TypeScript ~5.9**. Uses the `@angular/build` application builder.
- **Node**: Angular 22 requires Node ≥ 22.22.3 (or ≥24.15.0 / ≥26). The frontend image builds with `node:22`.
- **`@angular/build` must track the Angular major** — after `ng update` it can get
  pinned to a newer major than core (e.g. 22 while on 19); fix it to match.

## Common commands

Backend (from `code/dotnet/`):
```bash
dotnet build
dotnet test                     # xUnit
dotnet run --project Api        # local API on http://localhost:5200
```

Frontend (from `code/angular/`):
```bash
npm start                       # ng serve on http://localhost:4200
npm run build                   # output to dist/me-glipper/browser
npx ng test --watch=false --browsers=ChromeHeadless
```

Local dev: the API's `appsettings.json` uses a local SQLite file and an API key
of `apikey` (user `ApiUser`). The Angular app's `apiUrl` and UI git hash are
build-time constants (`ng build --define API_URL=… --define GIT_HASH=…`, see
`src/build-constants.d.ts`). Without them, as in local dev, it uses
`http://localhost:5200` and `local`.
New app versions are announced by an update banner (`AppUpdateService`, via
`SwUpdate`), which also checks for updates when the app returns to the foreground.
The service worker is off in `ng serve`, so the banner never shows in local dev.

## Testing conventions

- **xUnit + AwesomeAssertions** (a FluentAssertions fork — do **not** add
  FluentAssertions) + **NSubstitute** for mocks.
- **Integration tests** use `Tests/Integration/ApiTestFactory.cs` — a
  `WebApplicationFactory<Program>` that runs the API in-process against a
  throwaway temp SQLite file, with test API keys for users `alice`/`bob`. Reuse
  it for any endpoint/auth/per-user-scoping test. `Program` is a non-static
  class specifically so it can be the factory's entry point.
- **Repository tests** (`Tests/DataAccess/`) run against a temp SQLite file per
  test class.
- **Push in tests:** `ApiTestFactory` always swaps in `FakePushDelivery` (it records what
  would be sent and can be told to answer Expired/Failed per endpoint), so tests never reach a
  real push service. It also sets `Reminders:Enabled=false`, so the background reminder
  service doesn't run; job tests call `DoseReminderJob.RunOnceAsync(nowUtc)` with a fixed time.
- Angular: the default CLI scaffold specs were removed. There are currently **no**
  Angular specs, so `ng test` errors with `TS18003` until a real spec is added.
  There's no CI: the frontend is only compiled when the box builds its Docker image.

## Domain / API notes

- **Medications are reference data** in the `Medications` table, seeded and changed only
  by migrations (the shared defaults and pharmacokinetic values are not editable from the
  app, and the `Medications` table itself is not in backups). Doses refer to them by
  `MedicationId` (a foreign key); the API and backup JSON use the medication's **name**,
  resolved server-side ignoring case, and an unknown name is a `400`. Foreign keys are
  enforced because every repository adds `Foreign Keys=True` to its connection string
  (`ConnectionStrings.WithForeignKeys`). Values, sources and how to change them:
  `docs/medications.md`.
- **Dosing intervals can be overridden per user** in `UserMedications`, keyed by
  `(UserId, MedicationId)` with a nullable `DosingIntervalDays`. Overrides are positive whole
  days; `NULL` explicitly means use `Medications.DefaultDosingIntervalDays`. The details page
  saves through `PUT /api/medications/{medicationName}/dosing-interval`, and `GET
  /api/medications` includes the current user's override as `dosingIntervalDays`. Next-dose
  calculations use the override when non-null, otherwise the default. The optional
  `userMedications` backup section preserves these settings (including explicit nulls).
- **Auth** (`ApiKeyAuthFilter`): an `X-API-Key` header if one is sent (keys come from the
  `ApiKeys` config value), otherwise the session cookie from a Keycloak sign-in
  (`OidcLogin.cs`, `AuthController`). Every request is scoped to the caller's `UserId`.
  Keys are for scripts and local dev; a blank key, in config or in a request, is no key.
  Sign-in is only on when `Oidc:Authority` is set, so not in local dev; the frontend offers it
  only when it shares the API's origin (`AuthService.canSignIn`), and otherwise sends the
  `apikey` from `appsettings.json` (`api.interceptor.ts`).
- **Sign-in routes** are all under `/api/auth/`, because the proxy sends only `/api/*` to the
  API. `ngsw-config.json` must keep `!/api/**` in `navigationUrls`, or the service worker answers
  the login link with the cached app. The callback URLs carry `?ngsw-bypass=1` so it stays out of
  them altogether: on Android it answered Keycloak's POST with a 504. The URLs allowed in
  `hosted-keycloak`'s `realm/main.tf` must match exactly.
- **Users and Keycloak**: `Users.OidcSubject` (migration 0015) is the token's `sub`, set at the
  first sign-in by matching the username (`UserRepository.LinkOidcSubjectAsync`). Backups include
  it; older ones without it keep the current links.
- **Users and admins.** A `Users` row (`UserId`, `IsAdmin`) is created the first time a
  user authenticates. `GET /api/me` returns the caller. Admins also get
  `GET /api/users` and `PUT /api/users/{userId}` (the admin flag; `AdminFilter` answers 403
  to anyone else); an admin can't remove their own admin flag. The first admin comes from
  `Admin__InitialUser`, applied at startup after the migrations, only while no user is an
  admin (`InitialAdmin.cs`). Backups include `isAdmin`; older backups without it keep the
  current flags. Everyone gets the `me` page (`components/me-page/`): their own details,
  their dosing intervals (read-only) and "Reminders on this device" (see Web Push reminders
  below). Admins also get an 8th page after it, `admin` (`components/admin-page/`).
  Users can't be created from the UI; that needs a Keycloak user or an API key in config. Same design
  as me-tracker. `GET /api/backup` and `POST /api/backup/restore` are admin-only too.
- **"Manages" relationships** (`Manages` table, migration 0012: `ManagerUserId`,
  `ManagedUserId`, cascading on user delete) are set by an admin on the Users page via
  `PUT`/`DELETE /api/users/{managerId}/manages/{managedId}` (idempotent; managing yourself
  is a 400). `/api/me` and `/api/users` return each user's `manages` and `managedBy`.
  Backups include them; older backups without `manages` keep the current relationships, and
  a restore drops pairs whose users aren't in the backup.
- **Acting as a managed user.** An `X-Act-As: <userId>` header makes `ApiKeyAuthFilter` set
  `Items["UserId"]` to that user (and `Items["RealUserId"]` to the caller) if the caller
  manages them; otherwise 403. So every endpoint works as the managed user, read and write.
  Only the caller's own relationships count (no chains), and `AdminFilter` refuses all admin
  endpoints while `RealUserId` is set. `/api/me` adds `realUserId` (null unless acting as
  someone) and `canActAs` (the real user's managed users). Frontend: `ActAsService` keeps
  `act_as` in localStorage and reloads on switch; the interceptor sends the header; a people
  icon opposite π (`components/act-as/`) switches; an amber "Viewing as … · Stop" bar shows
  while acting as someone (with the non-admin pages only), and a 403 from `/api/me` then
  switches back. Same design as me-tracker.
- **Web Push reminders.** Devices subscribe for dose-day notifications through the Angular
  service worker (`PushService`, wrapping `SwPush`; not available under `ng serve`, where the
  service worker is off).
  - *Config:* the `Vapid` section (`PublicKey`, `PrivateKey`, `Subject`), checked at startup
    (`VapidSettings`). Production's private key comes from KeePassXC via `deploy.sh`; a
    dev-only pair is in `appsettings.Development.json`. Changing the pair invalidates every
    subscription.
  - *Subscriptions:* `PushSubscriptions` (migration 0013), one row per device keyed by
    endpoint, cascading on user delete. Not in backups, but restore keeps the rows of users it
    restores. Expired endpoints (404/410 from the push service) are deleted when a send finds
    them (`PushSender`); delivery itself is behind `IPushDelivery` (`WebPushDelivery`, using
    Lib.Net.Http.WebPush).
  - *Endpoints* (`PushController`): `GET /api/push/public-key`, `POST`/`DELETE
    /api/push/subscriptions`, `POST /api/push/test`, `GET`/`PUT /api/push/reminder-time`. All
    act for the **real** user, also with `X-Act-As`: the device, and its reminder time, belong
    to whoever holds it. The Me page hides the reminders section while acting as someone.
  - *Daily reminders:* `DoseReminderService` runs `DoseReminderJob` at startup and every
    5 minutes. A user with at least one device gets one notification a day, once their
    reminder time has passed: their own doses and those of the users they manage that are due
    today, or were due yesterday and still aren't logged; paused medications are skipped
    (the pure rules are in `DoseReminderPlanner`; due dates come from `NextDoseService`, shared
    with `/api/levels/next-doses`). The `Reminders` config section gives `DefaultTime`
    (08:00) and `TimeZone` (Europe/London); days and times are local to it. `Users.ReminderTime`
    (`"HH:mm"`, null = default) and `Users.ReminderLastSentOn` (local date, so a day is never
    sent twice) come from migration 0014; a missed run sends late the same day. If every
    device fails, the job tries again on the next run. `ReminderTime` is in backups;
    `ReminderLastSentOn` isn't.
- **Per-user isolation** is a real invariant — repositories filter by `userId`;
  one user must never read another's data. Keep it covered by tests.
- **Doses are soft-deleted** (a `Deleted` flag); normal reads exclude them, the
  backup endpoint reads everything.
- **A dose carries optional free-text `Notes`** — nullable, capped at
  200 chars (via `[MaxLength]` on the request records; `[ApiController]` turns that
  into an automatic `400`), with empty/whitespace normalised to `NULL` in the
  repository. Set it on create, or edit it later via `PUT /api/dose/{id}`. Use the
  name **`Notes`** consistently (entity/column/request/API/service/UI) — never `Comment`.
- **Vials** (`Vials` table): a user can have many vials of a medication over time, but at most
  one active (`FinishedOn IS NULL`), enforced by a partial unique index on
  `(UserId, MedicationId)`. Each has `InitialAmountMg` (medication in it) and
  `InitialVolumeMl` (liquid it was made up with), both `> 0`, `RemainingMg`, `StartedOn`,
  `FinishedOn`, two optional free-text fields: `Notes` (same rules as a dose's) and
  `Description` (to help identify the vial, e.g. "Blue Pep Pen"; need not be unique), both
  carried on the vial's `Started`/`Corrected` history events, and an `Ineffective` flag.
  Doses drawn from an ineffective vial are left out of `GET /api/levels/series` (so they don't
  count in the charts); next-dose due and reminders still count them. The flag can be toggled
  on any vial, active or finished, via `PUT /api/vials/{vialId}/ineffective`.
  - *Endpoints* (`VialsController`): `GET /api/vials` (active ones only), `GET
    /api/vials/history` (all, with their events), `POST /api/vials` (start; 409 if one is
    active), and by id `PUT /api/vials/{vialId}` (correct), `POST …/finish` and `POST
    …/reopen` (undo a finish; 409 if another vial of the medication is active).
  - *Dates:* `StartedOn` and `FinishedOn` are calendar dates (`DateOnly`, stored as
    `yyyy-MM-dd`), not instants, so the UTC rule below doesn't apply to them. The UI doesn't
    allow a future start date (the API can't tell the user's "today").
  - *Doses:* a new dose is taken off the medication's active vial and linked to it
    (`Doses.VialId`, null if there was none). `RemainingMg` may go below zero that way, but
    can't be set below zero by hand. Deleting a dose always puts its amount back, even into a
    finished vial. Doses logged while no vial was active stay unlinked, also after a reopen.
  - *Remaining amount:* the Current vial page takes it in mg or ml (a remembered choice), but
    it is always sent and stored as mg; the page converts at the vial's concentration.
  - *History:* `VialEvents` (migration 0010) gets a row per change, written in the same
    transaction as the change. An undo deletes the row rather than adding one: deleting a dose
    removes its `DoseDrawn` event, reopening a vial its `Finished` event. The remaining amount
    after each event isn't stored; the frontend works it out (`remainingAfterEachEvent`).
  - *Backups:* the `vials` and `vialEvents` sections are optional, so older backups still
    restore.
- **Schema changes are DbUp migrations** — numbered SQL scripts in `Api/Migrations/`
  (`0002_AddSomething.sql`, …), embedded in the assembly and run in filename order on
  startup by `DataAccess.DatabaseMigrator` (also in the integration and repository
  tests). Applied scripts are recorded in the `SchemaVersions` table. **Never edit a
  script once it has been deployed** — add a new one. Startup fails if a script fails,
  so a bad migration fails the deploy's health check. SQLite's `ALTER TABLE` can only
  add, rename and drop columns; changing a column's type or constraints needs a table
  rebuild (create new table, copy rows, drop old, rename). `0001_InitialSchema.sql` is
  the pre-DbUp baseline (`IF NOT EXISTS`, so a no-op on databases created before DbUp).
- **Dates are stored/returned as UTC** regardless of server timezone (there's a
  regression test guarding this) — preserve that when touching the data layer.
- SQLite persistence stores dates as ISO `"O"` and decimals with `InvariantCulture`.

## Conventions

- The `TODO` file at the repo root tracks ongoing work and known issues.
