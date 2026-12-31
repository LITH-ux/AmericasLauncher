// SPDX-License-Identifier: GPL-2.0-only
// Cloudflare Worker + D1 API for Americas Launcher global mod likes.
// Routes:
//   GET  /likes  -> { "<modId>": <count>, ... }
//   POST /like   -> body: { "modId": "...", "clientId": "...", "action": "like" | "unlike" }
//                   returns: { "modId": "...", "count": <int>, "liked": <bool> }

const CORS_HEADERS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "GET, POST, OPTIONS",
  "Access-Control-Allow-Headers": "Content-Type",
};

const MOD_ID_RE = /^[a-z0-9][a-z0-9_-]{1,63}$/;
const CLIENT_ID_RE = /^[a-zA-Z0-9-]{8,64}$/;

function json(data, status = 200, extraHeaders = {}) {
  return new Response(JSON.stringify(data), {
    status,
    headers: {
      "Content-Type": "application/json; charset=utf-8",
      ...CORS_HEADERS,
      ...extraHeaders,
    },
  });
}

export default {
  async fetch(request, env) {
    if (request.method === "OPTIONS") {
      return new Response(null, { status: 204, headers: CORS_HEADERS });
    }

    const url = new URL(request.url);

    if (request.method === "GET" && url.pathname === "/likes") {
      const { results } = await env.DB.prepare(
        "SELECT mod_id, count FROM mod_likes"
      ).all();
      const counts = {};
      for (const row of results || []) {
        counts[row.mod_id] = Number(row.count) || 0;
      }
      return json(counts, 200, { "Cache-Control": "public, max-age=15" });
    }

    if (request.method === "POST" && url.pathname === "/like") {
      let body;
      try {
        body = await request.json();
      } catch {
        return json({ error: "Invalid JSON body" }, 400);
      }

      const modId = String(body?.modId ?? "").trim().toLowerCase();
      const clientId = String(body?.clientId ?? "").trim();
      const action = String(body?.action ?? "").trim().toLowerCase();

      if (!MOD_ID_RE.test(modId)) {
        return json({ error: "Invalid modId" }, 400);
      }
      if (!CLIENT_ID_RE.test(clientId)) {
        return json({ error: "Invalid clientId" }, 400);
      }
      if (action !== "like" && action !== "unlike") {
        return json({ error: "Invalid action (expected 'like' or 'unlike')" }, 400);
      }

      const now = Date.now();
      if (action === "like") {
        await env.DB.batch([
          env.DB.prepare(
            "INSERT OR IGNORE INTO mod_votes (mod_id, client_id, created_at) VALUES (?, ?, ?)"
          ).bind(modId, clientId, now),
          env.DB.prepare(
            "INSERT INTO mod_likes (mod_id, count) VALUES (?, (SELECT COUNT(*) FROM mod_votes WHERE mod_id = ?)) ON CONFLICT(mod_id) DO UPDATE SET count = (SELECT COUNT(*) FROM mod_votes WHERE mod_id = ?)"
          ).bind(modId, modId, modId),
        ]);
      } else {
        await env.DB.batch([
          env.DB.prepare(
            "DELETE FROM mod_votes WHERE mod_id = ? AND client_id = ?"
          ).bind(modId, clientId),
          env.DB.prepare(
            "UPDATE mod_likes SET count = (SELECT COUNT(*) FROM mod_votes WHERE mod_id = ?) WHERE mod_id = ?"
          ).bind(modId, modId),
        ]);
      }

      const row = await env.DB.prepare(
        "SELECT count FROM mod_likes WHERE mod_id = ?"
      )
        .bind(modId)
        .first();

      return json({
        modId,
        count: Number(row?.count ?? 0),
        liked: action === "like",
      });
    }

    return json({ error: "Not found" }, 404);
  },
};
