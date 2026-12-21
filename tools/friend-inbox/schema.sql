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

-- Friend sync (docs/FRIEND-INBOX.md, "Slots"): who may write to a box, and the latest sealed value per (box, writer, tag).
CREATE TABLE IF NOT EXISTS slot_grant (
  box TEXT NOT NULL,
  writer TEXT NOT NULL,
  PRIMARY KEY (box, writer)
) WITHOUT ROWID;
-- A write replaces the row, so it gets a new, higher id: that id is the reader's cursor.
CREATE TABLE IF NOT EXISTS slot (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  box TEXT NOT NULL,
  writer TEXT NOT NULL,
  tag TEXT NOT NULL,
  body TEXT NOT NULL,
  updated INTEGER NOT NULL,
  expires INTEGER NOT NULL,
  UNIQUE (box, writer, tag)
);
CREATE INDEX IF NOT EXISTS slot_box ON slot (box, id);
CREATE INDEX IF NOT EXISTS slot_writer ON slot (writer);
CREATE INDEX IF NOT EXISTS slot_expires ON slot (expires);
CREATE TABLE IF NOT EXISTS slot_rate (
  writer TEXT NOT NULL,
  hour INTEGER NOT NULL,
  n INTEGER NOT NULL,
  PRIMARY KEY (writer, hour)
) WITHOUT ROWID;
