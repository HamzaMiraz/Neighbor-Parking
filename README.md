# NeighborParking

Real-time shared parking system for housing colonies, residential communities and offices.

**Live site: https://neighborparking.onrender.com**

> It runs on a free server, so if nobody has used it for a while the first load can take up to a minute. After that it's quick.

---

## Why I built this

In our colony there are more cars than parking spots, and every evening people drive in, circle around, and then knock on doors asking whose car is blocking whom. I wanted a simple board on the phone that shows which spots are free right now.

So that's what this is. You make a community for your colony or office, draw the parking area once, and share the invite code. When someone parks they tap their spot, and when they leave they tap again. Everyone else sees it change on their screen right away, without refreshing.

I first wrote this in Go, but that version had too many bugs (two people could end up in the same spot, for example). This is a full rewrite in ASP.NET Core and Angular.

## Screenshots

**Live parking map:** green spots are free, red ones are taken. Gates, roads and pillars are drawn too, so the map looks like the real place.

![Live parking map](docs/screenshots/live-map.png)

**Grid designer:** the admin draws the layout here. You can pick any grid size (up to 50 × 50), start from a template, and add or remove rows and columns later.

![Grid designer](docs/screenshots/layout-designer.png)

**Dashboard:** all your communities in one place, and where you're parked right now.

![Dashboard](docs/screenshots/dashboard.png)

<table>
  <tr>
    <td width="68%"><b>Dark mode</b><br><img src="docs/screenshots/live-map-dark.png" alt="Live map in dark mode"></td>
    <td width="32%"><b>On a phone</b><br><img src="docs/screenshots/mobile-map.png" alt="Live map on a phone"></td>
  </tr>
</table>

**Activity log:** who parked where and when, plus a record of every admin action.

![Activity log](docs/screenshots/activity.png)

## What it can do

- **Communities:** create one for your colony or office. Others find it by name or invite code and ask to join. The owner or an admin approves them.
- **Open communities:** for places like a free public lot, the owner can make the community open. Anyone who finds it joins straight away, no approval needed.
- **Find a community:** the page shows up to 10 random communities, open ones and ones that need approval, so there's always something to look at. A few sample communities with made-up residents are created on first start, so the app never looks empty.
- **Parking map:** taken spots show an icon for the kind of vehicle parked there (car, SUV, microbus, motorcycle, bicycle, CNG or pickup). Check in and check out with one tap. "Suggest a spot" picks the free spot closest to the entrance. You can search for a spot number or a driver's name.
- **Layout designer:** choose a grid size or type your own. Brush or box-fill spots, roads, gates, walls and pillars. Rename and drag spots around, with undo and redo. Spots that someone is parked in are locked, so the map can't change under them.
- **Roles:** owner, admin and member. Admins can approve, remove or ban people, park a car for someone, or clear a spot.
- **Privacy:** members only see a neighbor's name and car. Phone numbers, emails and plate numbers are visible only to admins.
- **Live updates:** everything changes on every screen instantly. If two admins edit the layout at the same time, the second one is told instead of silently overwriting the first.
- **Account:** edit your profile and vehicle, change your password, and see or sign out of your other devices.
- Light and dark theme, phone-friendly, and usable with the keyboard.

## Built with

| Part | Technology |
|---|---|
| Backend | ASP.NET Core (.NET 10), Entity Framework Core |
| Frontend | Angular 22 |
| Database | PostgreSQL 17 |
| Live updates | SignalR (WebSockets) |
| Hosting | Docker on Render, database on Neon |

---

## Running it on your own computer

You need the .NET 10 SDK, Node.js 24 and Docker Desktop.

```bash
docker compose up -d db          # starts PostgreSQL
bash scripts/build-client.sh     # builds the Angular app
bash scripts/run-api.sh          # starts everything on http://localhost:5080
```

On Windows PowerShell, use `.\scripts\run-api.ps1` and so on.

Everything the project downloads (NuGet packages, npm cache, the database files) stays inside this folder, under `.tools/` and `.data/`. Nothing gets installed into your user profile.

Locally the app fills itself with demo data. Every demo account uses the password `DemoPass123!`:

| Email | Role |
|---|---|
| `owner@demo.local` | Owner of Lakeview Residency |
| `admin@demo.local` | Owner of Gulshan Tower Offices |
| `member@demo.local` | Normal member, currently parked |
| `pending@demo.local` | Waiting for approval |

(These accounts only exist on your own computer. On the live site, create your own account.)

If you want to change the UI and see it reload instantly, also run `bash scripts/run-client.sh` and open http://localhost:4200.

## Tests

```bash
bash scripts/test.sh     # 124 backend tests, about 20 seconds (Docker must be running)
bash scripts/e2e.sh      # full walkthrough in a real Chrome browser, 18 scenarios
```

The backend tests use a real PostgreSQL in a temporary container. Some of them have 25 people race for the same spot at the same moment, to make sure only one of them gets it. The browser test clicks through the whole app like a person would, including the phone layout. Both use their own throwaway database, so your data is safe.

To refresh the screenshots in this README, run `node tests/e2e/screenshots.mjs` against a server with demo data.

## Putting it online

The live site runs for free on Render, with the database on Neon. Every step is written down in [DEPLOY.md](DEPLOY.md), and `render.yaml` holds the server settings. Every push to `main` redeploys the site.

To run it on your own VPS instead, `docker compose --profile app up -d --build` starts the app and database together. Put Caddy or nginx in front of it for HTTPS. The settings are explained in `.env.example`.

---

## Notes for developers

<details>
<summary>How it keeps two people out of the same spot</summary>

<br>

Every change to a community (check-in, check-out, layout save, removing a member) first locks that community's row in the database. So changes inside one community happen one after another, while different communities never wait for each other. On top of that, the database itself refuses a second active parking on the same spot, or a second active parking for the same person. Even if the code had a bug, the data would stay correct.

Each change also bumps a version number, which is sent with every live update. If a phone misses an update (say it lost signal for a moment), it notices the gap and reloads the map instead of showing something wrong.

</details>

<details>
<summary>Security</summary>

<br>

- Sessions are stored on the server. The cookie is `HttpOnly`, `SameSite=Strict`, and `Secure` on the live site. You can sign out other devices from your profile.
- Passwords are hashed with Argon2id.
- CSRF protection uses a double-submit token plus an Origin check, also on the WebSocket connection.
- Strict Content-Security-Policy, rate limits on sign-in and search, and people outside a community get a plain 404 for it.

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
| `APP_PUBLIC_URL` | The site's public address, if you use your own domain |
| `App__CookieSecure` | Must be `true` on a live (HTTPS) site |
| `App__TrustForwardedHeaders` | `true` when running behind a proxy like Render, Caddy or nginx |
| `Database__MigrateOnStartup` | Create or upgrade the tables when the app starts |
| `RateLimits__AuthPerMinute` | How many sign-in attempts are allowed per minute (default 10) |

</details>

<details>
<summary>API</summary>

<br>

The API lives under `/api/v1`: auth, profile, communities, memberships, parking and layout. Live updates come through the SignalR hub at `/hubs/parking`. Health checks are at `/health/live` and `/health/ready`. When running locally, the full OpenAPI description is at `/openapi/v1.json`.

</details>
