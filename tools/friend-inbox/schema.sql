-- Nixie friend inbox (design: docs/FRIEND-INBOX.md). No names, titles, accounts or IPs.
CREATE TABLE IF NOT EXISTS pack (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  box TEXT NOT NULL,
  body TEXT NOT NULL,
  created INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS pack_box ON pack (box, id);
CREATE TABLE IF NOT EXISTS rate (
  sender TEXT NOT NULL,
  hour INTEGER NOT NULL,
  n INTEGER NOT NULL,
  PRIMARY KEY (sender, hour)
);
