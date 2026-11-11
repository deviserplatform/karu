CREATE TABLE karu_audit_entry (
 id INTEGER PRIMARY KEY AUTOINCREMENT, entity_type_id INTEGER NOT NULL REFERENCES karu_entity_type(id),
 record_id INTEGER NOT NULL, action TEXT NOT NULL CHECK(action IN ('Created','Updated','Deleted','Command')),
 command_name TEXT NULL, actor_kind TEXT NOT NULL CHECK(actor_kind IN ('User','System','Unidentified')),
 actor_id INTEGER NULL REFERENCES karu_user(id), cause_entry_id INTEGER NULL REFERENCES karu_audit_entry(id),
 model_commit TEXT NOT NULL, occurred_at TEXT NOT NULL,
 CHECK(action <> 'Command' OR command_name IS NOT NULL),
 CHECK(actor_kind <> 'User' OR actor_id IS NOT NULL), CHECK(actor_kind <> 'Unidentified' OR actor_id IS NULL)
);
CREATE INDEX ix_karu_audit_entry_record ON karu_audit_entry(entity_type_id,record_id,id);
CREATE INDEX ix_karu_audit_entry_actor ON karu_audit_entry(actor_id);
CREATE INDEX ix_karu_audit_entry_cause ON karu_audit_entry(cause_entry_id);
CREATE TABLE karu_audit_change (
 id INTEGER PRIMARY KEY AUTOINCREMENT, entry_id INTEGER NOT NULL REFERENCES karu_audit_entry(id),
 field_name TEXT NOT NULL COLLATE BINARY, old_value TEXT NULL, new_value TEXT NULL, erased_at TEXT NULL,
 CHECK(erased_at IS NULL OR (old_value IS NULL AND new_value IS NULL)), UNIQUE(entry_id,field_name)
);
