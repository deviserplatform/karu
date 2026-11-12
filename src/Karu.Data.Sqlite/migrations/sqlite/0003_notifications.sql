CREATE TABLE karu_notification_channel (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL COLLATE BINARY UNIQUE);
CREATE TABLE karu_notification_definition (id INTEGER PRIMARY KEY AUTOINCREMENT, qualified_name TEXT NOT NULL COLLATE BINARY UNIQUE);
CREATE TABLE karu_notification (
 id INTEGER PRIMARY KEY AUTOINCREMENT, definition_id INTEGER NOT NULL REFERENCES karu_notification_definition(id),
 recipient_id INTEGER NOT NULL REFERENCES karu_user(id), entity_type_id INTEGER NULL REFERENCES karu_entity_type(id),
 record_id INTEGER NULL, message_key TEXT NOT NULL, message_text TEXT NOT NULL, created_at TEXT NOT NULL, read_at TEXT NULL,
 CHECK((entity_type_id IS NULL) = (record_id IS NULL))
);
CREATE INDEX ix_karu_notification_recipient ON karu_notification(recipient_id, id);
CREATE INDEX ix_karu_notification_unread ON karu_notification(recipient_id, read_at);
CREATE TABLE karu_notification_delivery (
 id INTEGER PRIMARY KEY AUTOINCREMENT, notification_id INTEGER NOT NULL REFERENCES karu_notification(id),
 channel_id INTEGER NOT NULL REFERENCES karu_notification_channel(id),
 status TEXT NOT NULL CHECK(status IN ('Pending','Sent','Failed')), attempts INTEGER NOT NULL DEFAULT 0 CHECK(attempts >= 0),
 last_error TEXT NULL, next_attempt_at TEXT NULL, sent_at TEXT NULL,
 CHECK((status = 'Sent') = (sent_at IS NOT NULL)), CHECK(status <> 'Pending' OR next_attempt_at IS NOT NULL),
 UNIQUE(notification_id, channel_id)
);
CREATE INDEX ix_karu_notification_delivery_due ON karu_notification_delivery(status, next_attempt_at);
