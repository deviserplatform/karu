-- Record keys (add-record-keys D12): the record columns become text. Five tables are rebuilt with the 0004 pattern; every row keeps its id,
-- the sqlite_sequence value of each table is kept, and every index is re-created with its name. The runner turns foreign keys off around
-- this script (the session hook) and checks them again before the commit.
CREATE TABLE karu_approval_request_new (
 id INTEGER PRIMARY KEY AUTOINCREMENT, definition_id INTEGER NOT NULL REFERENCES karu_approval_definition(id),
 record_key TEXT NOT NULL, status TEXT NOT NULL CHECK(status IN ('Pending','Approved','Rejected','Cancelled')),
 model_commit TEXT NOT NULL, requested_by INTEGER NOT NULL REFERENCES karu_user(id),
 requested_at TEXT NOT NULL, completed_at TEXT NULL, trigger_field TEXT NOT NULL, trigger_state TEXT NOT NULL
);
INSERT INTO karu_approval_request_new (id, definition_id, record_key, status, model_commit, requested_by, requested_at, completed_at, trigger_field, trigger_state)
 SELECT id, definition_id, CAST(record_id AS TEXT), status, model_commit, requested_by, requested_at, completed_at, trigger_field, trigger_state FROM karu_approval_request;
DELETE FROM sqlite_sequence WHERE name = 'karu_approval_request_new';
INSERT INTO sqlite_sequence (name, seq) SELECT 'karu_approval_request_new', seq FROM sqlite_sequence WHERE name = 'karu_approval_request';
DROP TABLE karu_approval_request;
ALTER TABLE karu_approval_request_new RENAME TO karu_approval_request;
CREATE UNIQUE INDEX ux_karu_approval_request_pending ON karu_approval_request(definition_id,record_key) WHERE status='Pending';
CREATE INDEX ix_karu_approval_request_record ON karu_approval_request(definition_id,record_key);
CREATE INDEX ix_karu_approval_request_requested_by ON karu_approval_request(requested_by);

CREATE TABLE karu_approval_audit_new (
 id INTEGER PRIMARY KEY AUTOINCREMENT, request_id INTEGER NOT NULL REFERENCES karu_approval_request(id),
 assignment_id INTEGER NULL REFERENCES karu_approval_assignment(id), action TEXT NOT NULL CHECK(action IN ('Requested','StepActivated','StepSkipped','Decided','Completed','Cancelled','CommandExecuted','RecordCreated','RecordUpdated','RecordDeleted','Escalated')),
 actor_id INTEGER NULL REFERENCES karu_user(id), actor_kind TEXT NOT NULL CHECK(actor_kind IN ('User','System')),
 command_name TEXT NULL, target_entity_type_id INTEGER NULL REFERENCES karu_entity_type(id), target_record_key TEXT NULL,
 comment TEXT NULL, request_model_commit TEXT NOT NULL, execution_model_commit TEXT NOT NULL, occurred_at TEXT NOT NULL,
 CHECK((target_entity_type_id IS NULL)=(target_record_key IS NULL))
);
INSERT INTO karu_approval_audit_new (id, request_id, assignment_id, action, actor_id, actor_kind, command_name, target_entity_type_id, target_record_key, comment, request_model_commit, execution_model_commit, occurred_at)
 SELECT id, request_id, assignment_id, action, actor_id, actor_kind, command_name, target_entity_type_id, CAST(target_record_id AS TEXT), comment, request_model_commit, execution_model_commit, occurred_at FROM karu_approval_audit;
DELETE FROM sqlite_sequence WHERE name = 'karu_approval_audit_new';
INSERT INTO sqlite_sequence (name, seq) SELECT 'karu_approval_audit_new', seq FROM sqlite_sequence WHERE name = 'karu_approval_audit';
DROP TABLE karu_approval_audit;
ALTER TABLE karu_approval_audit_new RENAME TO karu_approval_audit;
CREATE INDEX ix_karu_approval_audit_request ON karu_approval_audit(request_id);

CREATE TABLE karu_audit_entry_new (
 id INTEGER PRIMARY KEY AUTOINCREMENT, entity_type_id INTEGER NOT NULL REFERENCES karu_entity_type(id),
 record_key TEXT NOT NULL, action TEXT NOT NULL CHECK(action IN ('Created','Updated','Deleted','Command')),
 command_name TEXT NULL, actor_kind TEXT NOT NULL CHECK(actor_kind IN ('User','System','Unidentified')),
 actor_id INTEGER NULL REFERENCES karu_user(id), cause_entry_id INTEGER NULL REFERENCES karu_audit_entry(id),
 model_commit TEXT NOT NULL, occurred_at TEXT NOT NULL,
 CHECK(action <> 'Command' OR command_name IS NOT NULL),
 CHECK(actor_kind <> 'User' OR actor_id IS NOT NULL), CHECK(actor_kind <> 'Unidentified' OR actor_id IS NULL)
);
INSERT INTO karu_audit_entry_new (id, entity_type_id, record_key, action, command_name, actor_kind, actor_id, cause_entry_id, model_commit, occurred_at)
 SELECT id, entity_type_id, CAST(record_id AS TEXT), action, command_name, actor_kind, actor_id, cause_entry_id, model_commit, occurred_at FROM karu_audit_entry;
DELETE FROM sqlite_sequence WHERE name = 'karu_audit_entry_new';
INSERT INTO sqlite_sequence (name, seq) SELECT 'karu_audit_entry_new', seq FROM sqlite_sequence WHERE name = 'karu_audit_entry';
DROP TABLE karu_audit_entry;
ALTER TABLE karu_audit_entry_new RENAME TO karu_audit_entry;
CREATE INDEX ix_karu_audit_entry_record ON karu_audit_entry(entity_type_id,record_key,id);
CREATE INDEX ix_karu_audit_entry_actor ON karu_audit_entry(actor_id);
CREATE INDEX ix_karu_audit_entry_cause ON karu_audit_entry(cause_entry_id);

CREATE TABLE karu_notification_new (
 id INTEGER PRIMARY KEY AUTOINCREMENT, definition_id INTEGER NOT NULL REFERENCES karu_notification_definition(id),
 recipient_id INTEGER NOT NULL REFERENCES karu_user(id), entity_type_id INTEGER NULL REFERENCES karu_entity_type(id),
 record_key TEXT NULL, message_key TEXT NOT NULL, message_text TEXT NOT NULL, created_at TEXT NOT NULL, read_at TEXT NULL,
 CHECK((entity_type_id IS NULL) = (record_key IS NULL))
);
INSERT INTO karu_notification_new (id, definition_id, recipient_id, entity_type_id, record_key, message_key, message_text, created_at, read_at)
 SELECT id, definition_id, recipient_id, entity_type_id, CAST(record_id AS TEXT), message_key, message_text, created_at, read_at FROM karu_notification;
DELETE FROM sqlite_sequence WHERE name = 'karu_notification_new';
INSERT INTO sqlite_sequence (name, seq) SELECT 'karu_notification_new', seq FROM sqlite_sequence WHERE name = 'karu_notification';
DROP TABLE karu_notification;
ALTER TABLE karu_notification_new RENAME TO karu_notification;
CREATE INDEX ix_karu_notification_recipient ON karu_notification(recipient_id, id);
CREATE INDEX ix_karu_notification_unread ON karu_notification(recipient_id, read_at);

CREATE TABLE karu_command_request_new (
 id INTEGER PRIMARY KEY AUTOINCREMENT,
 entity_type_id INTEGER NOT NULL REFERENCES karu_entity_type(id), record_key TEXT NOT NULL CHECK(record_key <> ''),
 command_name TEXT NOT NULL COLLATE BINARY CHECK(length(command_name) > 0),
 request_key TEXT NOT NULL COLLATE BINARY CHECK(length(request_key) > 0),
 actor_id INTEGER NULL REFERENCES karu_user(id), input_hash TEXT NOT NULL CHECK(length(input_hash) = 64), created_at TEXT NOT NULL,
 UNIQUE (entity_type_id, record_key, command_name, request_key)
);
INSERT INTO karu_command_request_new (id, entity_type_id, record_key, command_name, request_key, actor_id, input_hash, created_at)
 SELECT id, entity_type_id, CAST(record_id AS TEXT), command_name, request_key, actor_id, input_hash, created_at FROM karu_command_request;
DELETE FROM sqlite_sequence WHERE name = 'karu_command_request_new';
INSERT INTO sqlite_sequence (name, seq) SELECT 'karu_command_request_new', seq FROM sqlite_sequence WHERE name = 'karu_command_request';
DROP TABLE karu_command_request;
ALTER TABLE karu_command_request_new RENAME TO karu_command_request;
