CREATE TABLE karu_user (
 id INTEGER PRIMARY KEY AUTOINCREMENT, subject TEXT NOT NULL COLLATE BINARY UNIQUE,
 display_name TEXT NOT NULL, email TEXT NULL, first_seen_at TEXT NOT NULL, last_seen_at TEXT NOT NULL
);
CREATE TABLE karu_entity_type (id INTEGER PRIMARY KEY AUTOINCREMENT, qualified_name TEXT NOT NULL COLLATE BINARY UNIQUE);
CREATE TABLE karu_approval_definition (
 id INTEGER PRIMARY KEY AUTOINCREMENT, qualified_name TEXT NOT NULL COLLATE BINARY UNIQUE,
 entity_type_id INTEGER NOT NULL REFERENCES karu_entity_type(id)
);
CREATE TABLE karu_approval_request (
 id INTEGER PRIMARY KEY AUTOINCREMENT, definition_id INTEGER NOT NULL REFERENCES karu_approval_definition(id),
 record_id INTEGER NOT NULL, status TEXT NOT NULL CHECK(status IN ('Pending','Approved','Rejected','Cancelled')),
 model_commit TEXT NOT NULL, requested_by INTEGER NOT NULL REFERENCES karu_user(id),
 requested_at TEXT NOT NULL, completed_at TEXT NULL, trigger_field TEXT NOT NULL, trigger_state TEXT NOT NULL
);
CREATE UNIQUE INDEX ux_karu_approval_request_pending ON karu_approval_request(definition_id,record_id) WHERE status='Pending';
CREATE INDEX ix_karu_approval_request_record ON karu_approval_request(definition_id,record_id);
CREATE INDEX ix_karu_approval_request_requested_by ON karu_approval_request(requested_by);
CREATE TABLE karu_approval_step (
 id INTEGER PRIMARY KEY AUTOINCREMENT, request_id INTEGER NOT NULL REFERENCES karu_approval_request(id),
 step_no INTEGER NOT NULL CHECK(step_no > 0), step_name TEXT NOT NULL, rule TEXT NOT NULL CHECK(rule='any' OR rule='all' OR (rule GLOB 'atLeast [1-9]*' AND substr(rule,9) NOT GLOB '*[^0-9]*')),
 status TEXT NOT NULL CHECK(status IN ('Waiting','Active','Approved','Skipped','Cancelled')),
 activated_at TEXT NULL, completed_at TEXT NULL, approver_kind TEXT NOT NULL CHECK(approver_kind IN ('Role','Resolver')),
 approver_role TEXT NULL, CHECK((approver_kind='Role' AND approver_role IS NOT NULL AND length(approver_role)>0) OR (approver_kind='Resolver' AND approver_role IS NULL)),
 UNIQUE(request_id,step_no)
);
CREATE INDEX ix_karu_approval_step_request ON karu_approval_step(request_id);
CREATE TABLE karu_approval_assignment (
 id INTEGER PRIMARY KEY AUTOINCREMENT, step_id INTEGER NOT NULL REFERENCES karu_approval_step(id),
 approver_id INTEGER NOT NULL REFERENCES karu_user(id), status TEXT NOT NULL CHECK(status IN ('Pending','Approved','Rejected','Cancelled')),
 comment TEXT NULL, decided_at TEXT NULL, UNIQUE(step_id,approver_id)
);
CREATE INDEX ix_karu_approval_assignment_pending ON karu_approval_assignment(approver_id,status,step_id);
CREATE INDEX ix_karu_approval_assignment_step ON karu_approval_assignment(step_id);
CREATE TABLE karu_approval_audit (
 id INTEGER PRIMARY KEY AUTOINCREMENT, request_id INTEGER NOT NULL REFERENCES karu_approval_request(id),
 assignment_id INTEGER NULL REFERENCES karu_approval_assignment(id), action TEXT NOT NULL CHECK(action IN ('Requested','StepActivated','StepSkipped','Decided','Completed','Cancelled','CommandExecuted','RecordCreated','RecordUpdated','RecordDeleted')),
 actor_id INTEGER NULL REFERENCES karu_user(id), actor_kind TEXT NOT NULL CHECK(actor_kind IN ('User','System')),
 command_name TEXT NULL, target_entity_type_id INTEGER NULL REFERENCES karu_entity_type(id), target_record_id INTEGER NULL,
 comment TEXT NULL, request_model_commit TEXT NOT NULL, execution_model_commit TEXT NOT NULL, occurred_at TEXT NOT NULL,
 CHECK((target_entity_type_id IS NULL)=(target_record_id IS NULL))
);
CREATE INDEX ix_karu_approval_audit_request ON karu_approval_audit(request_id);
