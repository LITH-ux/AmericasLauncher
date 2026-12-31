-- Americas Launcher Mod Likes schema for Cloudflare D1 (SQLite)

CREATE TABLE IF NOT EXISTS mod_likes (
    mod_id TEXT PRIMARY KEY,
    count  INTEGER NOT NULL DEFAULT 0 CHECK (count >= 0)
);

CREATE TABLE IF NOT EXISTS mod_votes (
    mod_id     TEXT NOT NULL,
    client_id  TEXT NOT NULL,
    created_at INTEGER NOT NULL,
    PRIMARY KEY (mod_id, client_id)
);

CREATE INDEX IF NOT EXISTS idx_mod_votes_client ON mod_votes (client_id);
