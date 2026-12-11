-- Record keys (add-record-keys D12): the record columns become text. ALTER ... TYPE rewrites each table and rebuilds its indexes under an
-- ACCESS EXCLUSIVE lock; the index names do not mention the column, so they stay. The both-or-neither checks follow the rename.
-- The auto-named unique constraint of karu_command_request carries the old column name, so it is renamed.
ALTER TABLE karu_approval_request RENAME COLUMN record_id TO record_key;
ALTER TABLE karu_approval_request ALTER COLUMN record_key TYPE text COLLATE "C" USING CAST(record_key AS text);
ALTER TABLE karu_approval_audit RENAME COLUMN target_record_id TO target_record_key;
ALTER TABLE karu_approval_audit ALTER COLUMN target_record_key TYPE text COLLATE "C" USING CAST(target_record_key AS text);
ALTER TABLE karu_audit_entry RENAME COLUMN record_id TO record_key;
ALTER TABLE karu_audit_entry ALTER COLUMN record_key TYPE text COLLATE "C" USING CAST(record_key AS text);
ALTER TABLE karu_notification RENAME COLUMN record_id TO record_key;
ALTER TABLE karu_notification ALTER COLUMN record_key TYPE text COLLATE "C" USING CAST(record_key AS text);
ALTER TABLE karu_command_request DROP CONSTRAINT karu_command_request_record_id_check;
ALTER TABLE karu_command_request RENAME COLUMN record_id TO record_key;
ALTER TABLE karu_command_request ALTER COLUMN record_key TYPE text COLLATE "C" USING CAST(record_key AS text);
ALTER TABLE karu_command_request ADD CONSTRAINT karu_command_request_record_key_check CHECK (record_key <> '');
ALTER TABLE karu_command_request RENAME CONSTRAINT karu_command_request_entity_type_id_record_id_command_name__key TO karu_command_request_entity_type_id_record_key_command_name_key;
