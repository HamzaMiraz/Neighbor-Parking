# NeighborParking

Real-time shared parking system for housing colonies, residential communities and offices.

**Live site: https://neighborparking.onrender.com**

> The site is hosted on a free server. After a period of inactivity, the first load can take up to a minute; subsequent requests are fast.

---

## Background

In many housing colonies there are more cars than parking spots. Residents arriving in the evening often drive around looking for a space, and drivers end up knocking on doors to find out whose car is blocking theirs.

A second problem is visibility. The spots near the entrance fill up first, and once they do, the whole area appears full from outside. Free spots further inside go unnoticed, and drivers park on the road instead. NeighborParking shows the exact location of every free spot before the driver even enters.

Each colony or office creates a community, draws its parking layout once and shares an invite code. Members tap a spot when they park and tap again when they leave. The change appears on every other member's screen immediately, without a page refresh.

## Screenshots

**Live parking map:** free spots are shown in green. Occupied spots show an icon for the vehicle parked there: car, motorcycle, bicycle, CNG and others.

![Live parking map](docs/screenshots/live-map.png)

**Find a community:** open communities allow instant joining; others require approval from an administrator.

![Find a community](docs/screenshots/find-community.png)

**Grid designer:** administrators draw the parking layout (spots, roads, gates and pillars) on a grid of up to 50 × 50.

![Grid designer](docs/screenshots/layout-designer.png)

## Features

- **Communities:** created for a colony, housing society or office. Others find a community by name or invite code and request to join; the owner or an administrator approves each request.
- **Open communities:** for places such as free public lots, the owner can make a community open. Anyone can then join instantly without approval.
- **Discovery:** the Find a community page lists up to 10 random communities, both open and approval-based. Sample communities with fictional residents are created on first start so that new visitors see a working system.
- **Parking map:** occupied spots show the vehicle type (car, SUV, microbus, motorcycle, bicycle, CNG or pickup). Check-in and check-out take one tap. "Suggest a spot" selects the free spot closest to the entrance, and spots can be searched by number or driver name.
- **Layout designer:** preset or custom grid sizes, brush and box-fill tools for spots, roads, gates, walls and pillars, renaming, drag-and-drop, and undo/redo. Occupied spots are locked so the layout cannot change underneath a parked vehicle.
- **Roles:** owner, administrator and member. Administrators can approve, remove or ban members, check in on behalf of a member, or release a spot.
- **Privacy:** members see only a neighbor's name and vehicle. Phone numbers, email addresses and license plates are visible to administrators only.
- **Live updates:** every change appears on all connected screens instantly. Concurrent layout edits by two administrators are detected, so neither silently overwrites the other.
- **Account:** profile and vehicle details, password changes, and a list of active sessions that can be signed out remotely.
- Light and dark themes, a mobile-friendly layout and full keyboard support.

## Built with

| Part | Technology |
|---|---|
| Backend | ASP.NET Core (.NET 10), Entity Framework Core |
| Frontend | Angular 22 |
| Database | PostgreSQL 17 |
| Live updates | SignalR (WebSockets) |
| Hosting | Docker on Render, database on Neon |

---

## Running locally

Requirements: .NET 10 SDK, Node.js 24 and Docker Desktop.

```bash
docker compose up -d db          # starts PostgreSQL
bash scripts/build-client.sh     # builds the Angular app
bash scripts/run-api.sh          # starts everything on http://localhost:5080
```

On Windows PowerShell, use the matching `.ps1` scripts, for example `.\scripts\run-api.ps1`.

All downloaded dependencies (NuGet packages, npm cache and database files) are kept inside the project folder under `.tools/` and `.data/`. Nothing is installed into the user profile.

In local development the database is filled with demo data. All demo accounts use the password `DemoPass123!`:

| Email | Role |
|---|---|
| `owner@demo.local` | Owner of Lakeview Residency |
| `admin@demo.local` | Owner of Gulshan Tower Offices |
| `member@demo.local` | Normal member, currently parked |
| `pending@demo.local` | Waiting for approval |

These accounts exist only in local development. The live site requires a new account.

For frontend development with instant reload, also run `bash scripts/run-client.sh` and open http://localhost:4200.

## Tests

```bash
bash scripts/test.sh     # 130 backend tests, about 20 seconds (Docker must be running)
bash scripts/e2e.sh      # full walkthrough in a real Chrome browser, 18 scenarios
```

The backend tests run against a real PostgreSQL instance in a temporary container. Some tests have 25 users compete for the same spot at the same moment to confirm that only one succeeds. The browser test walks through the entire application, including the mobile layout. Both suites use a separate throwaway database, so development data is never affected.

To refresh the screenshots in this README, start `bash scripts/e2e-server.sh` on a fresh database and run `node tests/e2e/screenshots.mjs` from `tests/e2e`.

## Deployment

The live site runs on Render's free tier, with the database hosted on Neon. The full procedure is documented in [DEPLOY.md](DEPLOY.md), and `render.yaml` contains the service configuration. Every push to `main` triggers a redeploy.

For self-hosting on a VPS, `docker compose --profile app up -d --build` starts the application and database together, with Caddy or nginx in front for HTTPS. Settings are described in `.env.example`.

---

## Notes for developers

<details>
<summary>Preventing double booking</summary>

<br>

Every change to a community (check-in, check-out, layout save, member removal) first locks that community's row in the database. Changes within one community are therefore applied one at a time, while different communities never wait for each other. In addition, database constraints reject a second active parking on the same spot or a second active parking for the same person, so the data stays consistent even if application code fails.

Each change also increments a version number that is sent with every live update. A client that misses an update, for example after a brief loss of signal, detects the gap and reloads the map instead of showing stale data.

</details>

<details>
<summary>Security</summary>

<br>

- Sessions are stored on the server. The cookie is `HttpOnly`, `SameSite=Strict`, and `Secure` on the live site. Other devices can be signed out from the profile page.
- Passwords are hashed with Argon2id.
- CSRF protection uses a double-submit token plus an Origin check, also on the WebSocket connection.
- Strict Content-Security-Policy, rate limits on sign-in and search, and non-members receive a plain 404 for a community.

</details>

<details>
<summary>Project layout</summary>

<br>

```
src/
  NeighborParking.Api/     ASP.NET Core backend
    Features/              Auth, Communities, Memberships, Parking, Layout
    Realtime/              SignalR hub and live events
    Security/              sessions, password hashing, CSRF
    Data/                  database context, migrations, demo data
  client/                  Angular frontend
tests/
  NeighborParking.Tests/   backend unit and integration tests
  e2e/                     browser tests and the screenshot script
scripts/                   run, build and test helpers (bash and PowerShell)
```

</details>

<details>
<summary>Configuration</summary>

<br>

| Setting | What it does |
|---|---|
| `DATABASE_URL` or `ConnectionStrings__Default` | Where the PostgreSQL database is |
| `APP_PUBLIC_URL` | Public address of the site when a custom domain is used |
| `App__CookieSecure` | Must be `true` on a live (HTTPS) site |
| `App__TrustForwardedHeaders` | `true` when running behind a proxy like Render, Caddy or nginx |
| `Database__MigrateOnStartup` | Create or upgrade the tables when the app starts |
| `RateLimits__AuthPerMinute` | How many sign-in attempts are allowed per minute (default 10) |

</details>

<details>
<summary>API</summary>

<br>

The API lives under `/api/v1`: auth, profile, communities, memberships, parking and layout. Live updates come through the SignalR hub at `/hubs/parking`. Health checks are at `/health/live` and `/health/ready`. In local development, the full OpenAPI description is available at `/openapi/v1.json`.

</details>
