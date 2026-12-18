# NeighborParking

Live, shared parking maps for residential communities and offices. Members see which spots are free, check in when they park and check out when they leave, and everyone's map updates instantly. Administrators design the lot on a grid, approve members and can override check-ins.

**Grid sizes are fully customizable.** When you create a community you pick a preset (Small 5×8, Medium 8×12, Large 14×20, Huge 24×32) or any custom size up to 50 × 50, and optionally a starting layout (Rows & aisles, Basement, Street parking). A live preview shows the result. Later, the designer can add or remove rows and columns at any edge, using the toolbar's size menu or the **+** bars beside the grid.

This is the ASP.NET Core + Angular rewrite of the earlier Go version. It keeps the same product idea, but the data model, concurrency handling, security and UI were built from scratch.

| Layer | Technology |
|---|---|
| API | ASP.NET Core 10 (minimal APIs), EF Core 10, Npgsql |
| Realtime | SignalR (WebSockets, falls back automatically) |
| Database | PostgreSQL 17 |
| Client | Angular 22 (standalone, signals, zoneless), Angular CDK |
| Tests | xUnit v3, Testcontainers (real PostgreSQL), SignalR client, Playwright smoke test |
| Deploy | One Docker image (the API serves the built client) + PostgreSQL |

---

## Everything stays in this folder

Caches, packages, tools and database files all live under this directory. Nothing is installed into your user profile:

| Path | Contents |
|---|---|
| `.tools/` | NuGet packages and HTTP cache, `dotnet` CLI home, npm cache (git-ignored) |
| `.data/postgres/` | PostgreSQL data files from `docker compose` (git-ignored) |
| `src/client/node_modules/`, `tests/e2e/node_modules/` | npm packages |

`scripts/env.sh` (bash) and `scripts/env.ps1` (PowerShell) set the environment variables that send these caches into `.tools/`. Every script in `scripts/` loads them for you. If you run `dotnet`/`npm` by hand, load them first:

```bash
source scripts/env.sh          # bash / Git Bash
```
```powershell
. .\scripts\env.ps1            # PowerShell
```

**Machine prerequisites:** .NET SDK 10, Node.js 24 LTS (Angular 22 supports Node `^22.22 || ^24.15 || >=26`; odd-numbered releases such as 25 work but print a warning), and Docker Desktop.

---

## Run it locally

```bash
docker compose up -d db                # 1. PostgreSQL on 127.0.0.1:5434, data in ./.data/postgres
bash scripts/build-client.sh           # 2. build Angular into src/NeighborParking.Api/wwwroot
bash scripts/run-api.sh                # 3. API + client on http://localhost:5080
```

In Development the API applies migrations and loads demo data on startup.

To work on the UI with live reload, run `bash scripts/run-client.sh` (or `.\scripts\run-client.ps1`) as well, then open **http://localhost:4200**. The dev server proxies `/api` and `/hubs` to the API on port 5080.

PowerShell equivalents: `.\scripts\run-api.ps1`, `.\scripts\run-client.ps1`, `.\scripts\test.ps1`.

### Demo accounts

All demo accounts use the password **`DemoPass123!`**.

| Email | Lakeview Residency (`LAKE2026`) | Gulshan Tower Offices (`GULSHAN7`) |
|---|---|---|
| `owner@demo.local` | Owner | Admin, parked |
| `admin@demo.local` | Admin | Owner |
| `member@demo.local` | Member, parked | Member |
| `member2@demo.local` | Member, parked by an admin | — |
| `pending@demo.local` | Join request pending | — |

The sign-in page lists these accounts when you open it on localhost. To reset the database, stop Postgres and delete `.data/postgres`.

### Full stack in Docker

```bash
docker compose --profile app up -d --build      # http://localhost:8080
```

The `app` service reads its settings from `.env`. Copy `.env.example` to `.env` to change them.

---

## Tests

```bash
bash scripts/test.sh            # or .\scripts\test.ps1
```

There are **117 tests**, and they take about 20 seconds. Docker must be running, because the integration tests start their own throwaway PostgreSQL container. Your dev database is never touched. The suite covers:

- **Unit:** input normalization (including Bangla license plates), layout validation, password hashing, community codes, password rules.
- **Integration:** auth and sessions, CSRF/Origin checks, membership workflow and privacy, parking, layout editing, ownership transfer, cross-community isolation, the audit log.
- **Concurrency:** 25 members racing for one spot; one user racing for 10 spots; a check-out landing at the same moment as an admin force check-out; a layout save during a check-in.
- **Realtime:** non-members cannot subscribe; events never leak between communities; removed members receive `ACCESS_REVOKED` and nothing after it.

**Full browser walkthrough (18 scenarios).** It runs a real Chrome against a *throwaway* database, `neighborparking_e2e`, on port 5090. Your dev data is never touched:

```bash
bash scripts/e2e.sh                     # screenshots go to .tools/e2e-shots/
```

It covers:
- registration and its validation errors
- creating a community with a custom grid size and template
- the designer: resizing at every edge, the + bars, presets, box fill, rename, drag-to-move, duplicate-name check, undo/redo, renumber, templates, publishing
- the map: suggest a spot, find, zoom/fit, keyboard
- discover and join, with requests appearing live for the owner
- parking: check in/out, live updates, admin override and assign
- the members page: privacy, promote/demote, remove (the member is kicked out live), ban and unban
- the activity and audit log, and settings: edit, transfer ownership, archive
- two admins editing at once (conflict detection) and profile/password/theme
- remote sign-out, the mobile layout, and protected routes

Set `CHROME_PATH` to use Edge or Chromium instead of Chrome.

`tests/e2e/smoke.mjs` is a shorter check that runs against the demo data of a running server (`node smoke.mjs http://localhost:5080`). It changes data, so never point it at production.

---

## Architecture

```
src/
  NeighborParking.Api/
    Domain/            entities and enums (stored as readable text, e.g. 'OCCUPIED')
    Data/              AppDbContext, migrations, demo seeder
    Features/          one folder per area: Auth, Communities, Memberships, Parking, Layout
    Realtime/          SignalR hub, connection registry, ordered event dispatcher
    Security/          sessions, Argon2id hashing, CSRF + security headers
    Infrastructure/    options, errors (RFC 7807), rate limiting, background jobs
  client/src/app/
    core/              API client, auth, realtime, UI services, models
    features/          dashboard, discover, profile, community/{map, members, requests, designer, activity, settings}
    shared/            icons, confirm dialog
tests/
  NeighborParking.Tests/   xUnit (unit + integration)
  e2e/                     browser smoke test
```

### Correctness under concurrency

The old version could double-book a spot. This version has four layers of protection:

1. **One lock order.** Every operation that changes a community first runs `SELECT … FOR UPDATE` on the community row, inside a transaction. Check-ins, check-outs, admin overrides, layout saves and member removals in the same community therefore run one at a time. Different communities never block each other.
2. **Database guarantees.** Partial unique indexes allow only one active occupancy per spot and per user, one owner per community, and unique active spot names and positions. Check constraints keep a spot's status consistent with its occupant. Even a bug in the application code can't corrupt the data.
3. **Versioned map.** Every change increments `map_version`, and each realtime event carries it. The client applies an event only if it is exactly the next version. A gap, such as after a reconnect, triggers a refetch, so the map can't drift.
4. **Optimistic layout editing.** Saves include `layoutVersion`. If another admin published first, the save is refused with `LAYOUT_VERSION_CONFLICT` and the designer offers to reload. Occupied spots can't be moved, renamed or deleted.

Audit entries are written **in the same transaction** as the change they describe, so they can't be lost.

### Realtime

- **Connection:** the hub is at `/hubs/parking`. A client calls `Subscribe(communityId)` and gets back the current map version. The server checks membership on every subscribe.
- **Events:** sent as `Event`. The types are `SLOT_OCCUPIED`, `SLOT_RELEASED`, `LAYOUT_UPDATED`, `MEMBERSHIP_UPDATED`, `COMMUNITY_UPDATED`, `ACCESS_REVOKED` and `SESSION_REVOKED`.
- **Revoking access:** removing, banning or archiving disconnects the affected connections from the community group at once. Signing out or revoking a session closes that session's sockets.
- **Delivery:** events are published after the transaction commits, through a single ordered queue.

### Security

- **Sessions:** server-side, in the `np_session` cookie (`HttpOnly`, `SameSite=Strict`, `Secure` in production). Only a SHA-256 hash of the token is stored. Expiry slides forward with use, and `/auth/refresh` rotates the token. Users can see and revoke every signed-in device.
- **Passwords:** Argon2id (m=19 MiB, t=2, p=1). Unknown emails take the same time to reject as wrong passwords.
- **CSRF:** double-submit cookie (`np_xsrf` ↔ `X-XSRF-TOKEN`) plus an `Origin` check on every unsafe request and on the WebSocket handshake.
- **Headers:** a strict Content-Security-Policy (no inline scripts), `X-Frame-Options: DENY`, `nosniff`, and HSTS outside Development.
- **Rate limits:** per IP for authentication, per user for search, and a global token bucket. All are configurable.
- **Privacy by role:** members see only a person's name and vehicle. Phone, email and plate are visible only to administrators and to the person themselves. Non-members get `404` for a community, so they can't even confirm it exists.
- **Errors:** every response uses RFC 7807 problem details with a stable `code` and a `traceId`. That ID matches the `X-Request-Id` header and the server logs.

---

## API overview (`/api/v1`)

| Area | Endpoints |
|---|---|
| Auth | `GET auth/session`, `GET auth/csrf`, `POST auth/register`, `POST auth/login`, `POST auth/refresh`, `POST auth/logout` |
| Profile | `GET/PATCH me`, `POST me/password`, `GET me/sessions`, `DELETE me/sessions/{id}`, `POST me/sessions/revoke-others`, `GET me/occupancies` |
| Dashboard | `GET dashboard`, `GET memberships/requests/mine`, `GET communities/search?q=` |
| Communities | `POST communities`, `GET/PATCH communities/{id}`, `POST communities/{id}/archive` |
| Membership | `POST/DELETE …/join-requests[/mine]`, `GET …/join-requests`, `POST …/join-requests/{mid}/approve\|reject`, `GET …/members?status=`, `POST …/members/{mid}/remove\|ban\|unban`, `PATCH …/members/{mid}/role`, `POST …/ownership/transfer`, `POST …/leave` |
| Parking | `GET …/map`, `GET …/slots/{sid}`, `POST …/slots/{sid}/check-in\|check-out\|force-check-in\|force-check-out`, `GET …/occupancies/active`, `GET …/occupancies/history`, `GET …/audit` |
| Layout | `GET/PUT …/layout` |
| Health | `GET /health/live`, `GET /health/ready` (checks the database) |

In Development, the OpenAPI document is served at `/openapi/v1.json`.

---

## Configuration

Settings use standard ASP.NET Core configuration. In environment variables, `__` separates sections.

| Setting | Default | Purpose |
|---|---|---|
| `ConnectionStrings__Default` | — (required) | PostgreSQL connection string |
| `DATABASE_URL` | — | Alternative to the above: a `postgresql://user:pass@host/db?sslmode=require` URI, as hosting platforms provide |
| `APP_PUBLIC_URL` / `RENDER_EXTERNAL_URL` | — | The public URL. It is added to the allowed origins automatically |
| `App__AllowedOrigins__0`, `__1`, … | — | Exact public origins, e.g. `https://parking.example.com` |
| `App__CookieSecure` | `true` | Must be `true` in Production; the app refuses to start otherwise |
| `App__SessionLifetimeDays` | `14` | Sliding session lifetime |
| `App__TrustForwardedHeaders` | `false` | Honor `X-Forwarded-For/Proto` from a reverse proxy |
| `App__KnownProxies__0` | private ranges | Proxy IPs to trust when the above is on |
| `Database__MigrateOnStartup` | `false` | Apply EF Core migrations at startup |
| `Database__SeedDemoData` | `false` | Load the demo communities (development only) |
| `RateLimits__AuthPerMinute` / `SearchPerMinute` / `GeneralPerMinute` | `10` / `40` / `600` | Request limits |

One-off commands: `dotnet NeighborParking.Api.dll migrate` applies migrations and exits. `… seed` also loads demo data, and it refuses to touch a Production database unless you add `--allow-production`.

---

## Free hosting (Render + Neon)

To put the app online for free with an `https://….onrender.com` address, follow **[DEPLOY.md](DEPLOY.md)**. The service is described in `render.yaml`.

## Deploying to your own server

1. Install Docker on a Linux VPS. Copy this folder to the server, or clone it once it's in git.
2. `cp .env.example .env` and set a strong `POSTGRES_PASSWORD`, your `APP_PUBLIC_ORIGIN`, `APP_ENVIRONMENT=Production`, `APP_COOKIE_SECURE=true` and `APP_TRUST_FORWARDED_HEADERS=true`.
3. `docker compose --profile app up -d --build`. The app listens on `127.0.0.1:8080` and applies migrations on start.
4. Put an HTTPS reverse proxy in front of it. With Caddy, which gets certificates automatically:
   ```
   parking.example.com {
       reverse_proxy 127.0.0.1:8080
   }
   ```
   With nginx, also pass the WebSocket upgrade headers (`Upgrade`, `Connection`) for `/hubs/`, plus `X-Forwarded-For` and `X-Forwarded-Proto`.
5. Back up the database regularly, e.g. a daily `docker compose exec db pg_dump -U neighborparking neighborparking | gzip > backup.sql.gz`.

The image runs as a non-root user, has a built-in health check, and logs JSON to stdout.

**Scaling beyond one server:** SignalR groups live in memory, so a single app instance is assumed. To run several instances behind a load balancer, add the SignalR Redis backplane (or Azure SignalR Service) and enable sticky sessions.
