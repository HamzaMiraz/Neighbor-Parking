# Put NeighborParking online for free

This guide gets you a live site at `https://neighborparking.onrender.com` (or a similar name) without paying anything and without buying a domain.

| Piece | Free service | What it does |
|---|---|---|
| Code | **GitHub** | Stores the code. Render deploys from here. |
| Database | **Neon** (PostgreSQL) | Keeps all users, communities and parking data. |
| App | **Render** (web service) | Builds the Docker image and serves it over HTTPS. |

You need three free accounts. You do not need a credit card. Total time is about 20 minutes, most of it waiting for the first build.

---

## 1. Put the code on GitHub

1. Create an account at <https://github.com> if you don't have one.
2. Click **New repository**. Name it `neighborparking`, choose **Private** (Render can deploy private repos) and do **not** add a README or .gitignore. Click **Create repository**.
3. Copy the repository URL, for example `https://github.com/<you>/neighborparking.git`.
4. Push the code. In this folder, run:
   ```bash
   git init -b main
   git add .
   git commit -m "NeighborParking: initial version"
   git remote add origin https://github.com/<you>/neighborparking.git
   git push -u origin main
   ```
   Git opens a browser window to sign in to GitHub the first time.

`.gitignore` keeps out the local tools, the database files, `node_modules`, build output and `.env`, so no secrets or bulky files are uploaded.

## 2. Create the database on Neon

1. Sign up at <https://neon.tech>. Signing in with GitHub is easiest.
2. Create a project. Name it `neighborparking`, choose PostgreSQL 17, and pick the region closest to your Render region. For Render `singapore`, choose **AWS Asia Pacific (Singapore)**.
3. On the project dashboard, click **Connect**. Turn **Connection pooling off** so you get the direct connection, then copy the connection string. It looks like:
   ```
   postgresql://neondb_owner:xxxxxxxx@ep-something-123456.ap-southeast-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require
   ```
   Keep it secret. It is the password to your data.

The app creates its tables by itself on first start. You don't need to run anything in Neon.

## 3. Deploy on Render

1. Sign up at <https://render.com> with your GitHub account.
2. Click **New → Blueprint** and choose the `neighborparking` repository. If you don't see it, use *Configure GitHub* to give Render access.
3. Render reads `render.yaml` and shows one free web service. It asks for **DATABASE_URL**. Paste the Neon connection string from step 2.
4. Click **Apply** (or **Deploy Blueprint**). The first build takes about 5–10 minutes: it builds the Angular client and the .NET API inside Docker.
5. When the status turns **Live**, open the URL shown at the top, for example `https://neighborparking.onrender.com`.
6. Click **Create account**. The first person to register creates the first community, and that's you.

Every `git push` to `main` redeploys automatically.

> The region in `render.yaml` is `singapore`. If most of your users are elsewhere, change it **before** step 3 (`oregon`, `ohio`, `virginia` or `frankfurt`), and put the Neon database near it.

## What "free" means

- **The app sleeps.** Render stops a free service after 15 minutes without visitors. The next visitor waits about a minute while it starts again. After that it's fast. Open browser tabs reconnect to live updates by themselves.
- **Keeping it awake.** A free monitor such as [cron-job.org](https://cron-job.org) or [UptimeRobot](https://uptimerobot.com) can open `https://neighborparking.onrender.com/health/live` every 10 minutes, so the app never falls asleep. One always-on free service fits inside Render's 750 free hours a month.
- **The database sleeps too.** Neon pauses after a few idle minutes and wakes in under a second. Free storage is about 0.5 GB, far more than this app needs for many communities.
- **Hours.** Render gives 750 free hours a month, enough for one service running all month.
- Free plans and their limits are set by the providers and can change. Check their pricing pages if something stops working.

To avoid the one-minute wake-up, upgrade the Render service to a paid instance (no code changes needed).

## Later: your own domain

When you buy a domain:
1. In Render, open the service, then **Settings → Custom Domains**, and add `parking.yourdomain.com`. Follow the DNS instructions. HTTPS is free and automatic.
2. Add an environment variable `APP_PUBLIC_URL=https://parking.yourdomain.com` and redeploy.

## Troubleshooting

| Symptom | Fix |
|---|---|
| Deploy log says `Missing configuration: … DATABASE_URL` | In Render, open **Environment** and set `DATABASE_URL`, then **Manual Deploy**. |
| Logs show `password authentication failed` or a timeout to `neon.tech` | Copy the connection string from Neon again (direct, not pooled) and paste it into `DATABASE_URL`. |
| "Request origin is not allowed" | You opened the site through a different address than the app knows. Set `APP_PUBLIC_URL` to the exact address in the browser bar. |
| Sign-in works but the page logs you out immediately | Always use the `https://` address. Cookies are marked Secure. |

Back up your data: Neon keeps a short restore history on the free plan. For your own copy, run `pg_dump "<connection string>" > backup.sql` from any machine with PostgreSQL tools.
