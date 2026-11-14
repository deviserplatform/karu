CREATE TABLE karu_job_run (
 id INTEGER PRIMARY KEY AUTOINCREMENT, job_name TEXT NOT NULL COLLATE BINARY, started_at TEXT NOT NULL,
 finished_at TEXT NULL, status TEXT NOT NULL CHECK(status IN ('Running','Succeeded','Failed')),
 error_summary TEXT NULL CHECK(error_summary IS NULL OR length(error_summary) <= 1000), model_commit TEXT NOT NULL,
 CHECK((status = 'Running') = (finished_at IS NULL)), CHECK(status <> 'Succeeded' OR error_summary IS NULL)
);
CREATE INDEX ix_karu_job_run_job ON karu_job_run(job_name, started_at);
ALTER TABLE karu_approval_step ADD COLUMN escalate_after TEXT NULL;
ALTER TABLE karu_approval_step ADD COLUMN escalate_role TEXT NULL CHECK((escalate_role IS NULL) = (escalate_after IS NULL));
ALTER TABLE karu_approval_step ADD COLUMN escalate_at TEXT NULL CHECK((escalate_at IS NULL) = (escalate_after IS NULL));
ALTER TABLE karu_approval_step ADD COLUMN escalated_at TEXT NULL CHECK(escalated_at IS NULL OR escalate_at IS NOT NULL);
ALTER TABLE karu_approval_assignment ADD COLUMN source TEXT NOT NULL DEFAULT 'Approver' CHECK(source IN ('Approver','Escalation'));
CREATE INDEX ix_karu_approval_step_due ON karu_approval_step(status, escalated_at, escalate_at);
-- karu_approval_audit rebuild: 'Escalated' joins the action CHECK; every row keeps its id. No table references karu_approval_audit.
CREATE TABLE karu_approval_audit_new (
 id INTEGER PRIMARY KEY AUTOINCREMENT, request_id INTEGER NOT NULL REFERENCES karu_approval_request(id),
 assignment_id INTEGER NULL REFERENCES karu_approval_assignment(id), action TEXT NOT NULL CHECK(action IN ('Requested','StepActivated','StepSkipped','Decided','Completed','Cancelled','CommandExecuted','RecordCreated','RecordUpdated','RecordDeleted','Escalated')),
 actor_id INTEGER NULL REFERENCES karu_user(id), actor_kind TEXT NOT NULL CHECK(actor_kind IN ('User','System')),
 command_name TEXT NULL, target_entity_type_id INTEGER NULL REFERENCES karu_entity_type(id), target_record_id INTEGER NULL,
 comment TEXT NULL, request_model_commit TEXT NOT NULL, execution_model_commit TEXT NOT NULL, occurred_at TEXT NOT NULL,
 CHECK((target_entity_type_id IS NULL)=(target_record_id IS NULL))
);
INSERT INTO karu_approval_audit_new (id, request_id, assignment_id, action, actor_id, actor_kind, command_name, target_entity_type_id, target_record_id, comment, request_model_commit, execution_model_commit, occurred_at)
 SELECT id, request_id, assignment_id, action, actor_id, actor_kind, command_name, target_entity_type_id, target_record_id, comment, request_model_commit, execution_model_commit, occurred_at FROM karu_approval_audit;
UPDATE sqlite_sequence SET seq = (SELECT seq FROM sqlite_sequence WHERE name = 'karu_approval_audit') WHERE name = 'karu_approval_audit_new' AND EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = 'karu_approval_audit');
DROP TABLE karu_approval_audit;
ALTER TABLE karu_approval_audit_new RENAME TO karu_approval_audit;
CREATE INDEX ix_karu_approval_audit_request ON karu_approval_audit(request_id);
