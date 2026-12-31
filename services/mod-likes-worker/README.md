# Americas Launcher — Mod Likes Worker (Cloudflare Workers + D1)

Free serverless backend for global mod likes in Americas Launcher.

## Setup (one time)

1. Install Wrangler and log in:
   ```bash
   npx wrangler login
   ```
2. Create the D1 database:
   ```bash
   npx wrangler d1 create americas-mod-likes
   ```
3. Copy the returned `database_id` into `wrangler.toml`.
4. Apply the schema:
   ```bash
   npx wrangler d1 execute americas-mod-likes --remote --file=schema.sql
   ```
5. Deploy the Worker:
   ```bash
   npx wrangler deploy
   ```
6. Paste your deployed URL (e.g. `https://americas-launcher-mod-likes.<subdomain>.workers.dev`) into `ModLikesService.Endpoint` in `src/AmericasLauncher/Services/ModLikesService.cs`.
