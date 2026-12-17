-- Karu platform tables, current shape (version 7): PostgreSQL scripts 0001-0007 folded together (add-sqlserver-provider D13).
-- Every table is written $(karu_schema).<name>; the provider replaces the placeholder after the checksum is taken.
-- Text columns use the binary collation; every index key fits 1,700 bytes (900 for the clustered primary key of the user-role table).

CREATE TABLE $(karu_schema).karu_user (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_user PRIMARY KEY,
  "subject" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT uq_karu_user_subject UNIQUE,
  "display_name" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "email" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "first_seen_at" datetimeoffset(3) NOT NULL,
  "last_seen_at" datetimeoffset(3) NOT NULL
);

CREATE TABLE $(karu_schema).karu_entity_type (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_entity_type PRIMARY KEY,
  "qualified_name" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT uq_karu_entity_type_qualified_name UNIQUE
);

CREATE TABLE $(karu_schema).karu_approval_definition (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_approval_definition PRIMARY KEY,
  "qualified_name" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT uq_karu_approval_definition_qualified_name UNIQUE,
  "entity_type_id" bigint NOT NULL CONSTRAINT fk_karu_approval_definition_entity_type_id REFERENCES $(karu_schema).karu_entity_type("id")
);

CREATE TABLE $(karu_schema).karu_approval_request (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_approval_request PRIMARY KEY,
  "definition_id" bigint NOT NULL CONSTRAINT fk_karu_approval_request_definition_id REFERENCES $(karu_schema).karu_approval_definition("id"),
  "record_key" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "status" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_approval_request_status CHECK ("status" IN ('Pending','Approved','Rejected','Cancelled')),
  "model_commit" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "requested_by" bigint NOT NULL CONSTRAINT fk_karu_approval_request_requested_by REFERENCES $(karu_schema).karu_user("id"),
  "requested_at" datetimeoffset(3) NOT NULL,
  "completed_at" datetimeoffset(3) NULL,
  "trigger_field" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "trigger_state" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL
);
CREATE UNIQUE INDEX ux_karu_approval_request_pending ON $(karu_schema).karu_approval_request("definition_id", "record_key") WHERE "status" = 'Pending';
CREATE INDEX ix_karu_approval_request_record ON $(karu_schema).karu_approval_request("definition_id", "record_key");
CREATE INDEX ix_karu_approval_request_requested_by ON $(karu_schema).karu_approval_request("requested_by");

CREATE TABLE $(karu_schema).karu_approval_step (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_approval_step PRIMARY KEY,
  "request_id" bigint NOT NULL CONSTRAINT fk_karu_approval_step_request_id REFERENCES $(karu_schema).karu_approval_request("id"),
  "step_no" int NOT NULL CONSTRAINT ck_karu_approval_step_step_no CHECK ("step_no" > 0),
  "step_name" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "rule" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL
    CONSTRAINT ck_karu_approval_step_rule CHECK ("rule" = 'any' OR "rule" = 'all' OR ("rule" LIKE 'atLeast [1-9]%' AND SUBSTRING("rule", 9, 4000) NOT LIKE '%[^0-9]%')),
  "status" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_approval_step_status CHECK ("status" IN ('Waiting','Active','Approved','Skipped','Cancelled')),
  "activated_at" datetimeoffset(3) NULL,
  "completed_at" datetimeoffset(3) NULL,
  "approver_kind" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_approval_step_approver_kind CHECK ("approver_kind" IN ('Role','Resolver')),
  "approver_role" nvarchar(256) COLLATE Latin1_General_100_BIN2 NULL,
  "escalate_after" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "escalate_role" nvarchar(256) COLLATE Latin1_General_100_BIN2 NULL,
  "escalate_at" datetimeoffset(3) NULL,
  "escalated_at" datetimeoffset(3) NULL,
  CONSTRAINT ck_karu_approval_step_escalate_role CHECK (("escalate_role" IS NULL AND "escalate_after" IS NULL) OR ("escalate_role" IS NOT NULL AND "escalate_after" IS NOT NULL)),
  CONSTRAINT ck_karu_approval_step_escalate_at CHECK (("escalate_at" IS NULL AND "escalate_after" IS NULL) OR ("escalate_at" IS NOT NULL AND "escalate_after" IS NOT NULL)),
  CONSTRAINT ck_karu_approval_step_escalated_at CHECK ("escalated_at" IS NULL OR "escalate_at" IS NOT NULL),
  CONSTRAINT ck_karu_approval_step_approver CHECK (("approver_kind" = 'Role' AND "approver_role" IS NOT NULL AND DATALENGTH("approver_role") > 0) OR ("approver_kind" = 'Resolver' AND "approver_role" IS NULL)),
  CONSTRAINT uq_karu_approval_step_request_step UNIQUE ("request_id", "step_no")
);
CREATE INDEX ix_karu_approval_step_request ON $(karu_schema).karu_approval_step("request_id");
CREATE INDEX ix_karu_approval_step_due ON $(karu_schema).karu_approval_step("status", "escalated_at", "escalate_at");

CREATE TABLE $(karu_schema).karu_approval_assignment (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_approval_assignment PRIMARY KEY,
  "step_id" bigint NOT NULL CONSTRAINT fk_karu_approval_assignment_step_id REFERENCES $(karu_schema).karu_approval_step("id"),
  "approver_id" bigint NOT NULL CONSTRAINT fk_karu_approval_assignment_approver_id REFERENCES $(karu_schema).karu_user("id"),
  "status" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_approval_assignment_status CHECK ("status" IN ('Pending','Approved','Rejected','Cancelled')),
  "comment" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "decided_at" datetimeoffset(3) NULL,
  "source" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT df_karu_approval_assignment_source DEFAULT 'Approver' CONSTRAINT ck_karu_approval_assignment_source CHECK ("source" IN ('Approver','Escalation')),
  CONSTRAINT uq_karu_approval_assignment_step_approver UNIQUE ("step_id", "approver_id")
);
CREATE INDEX ix_karu_approval_assignment_pending ON $(karu_schema).karu_approval_assignment("approver_id", "status", "step_id");
CREATE INDEX ix_karu_approval_assignment_step ON $(karu_schema).karu_approval_assignment("step_id");

CREATE TABLE $(karu_schema).karu_approval_audit (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_approval_audit PRIMARY KEY,
  "request_id" bigint NOT NULL CONSTRAINT fk_karu_approval_audit_request_id REFERENCES $(karu_schema).karu_approval_request("id"),
  "assignment_id" bigint NULL CONSTRAINT fk_karu_approval_audit_assignment_id REFERENCES $(karu_schema).karu_approval_assignment("id"),
  "action" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL
    CONSTRAINT ck_karu_approval_audit_action CHECK ("action" IN ('Requested','StepActivated','StepSkipped','Decided','Completed','Cancelled','CommandExecuted','RecordCreated','RecordUpdated','RecordDeleted','Escalated')),
  "actor_id" bigint NULL CONSTRAINT fk_karu_approval_audit_actor_id REFERENCES $(karu_schema).karu_user("id"),
  "actor_kind" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_approval_audit_actor_kind CHECK ("actor_kind" IN ('User','System')),
  "command_name" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "target_entity_type_id" bigint NULL CONSTRAINT fk_karu_approval_audit_target_entity_type_id REFERENCES $(karu_schema).karu_entity_type("id"),
  "target_record_key" nvarchar(450) COLLATE Latin1_General_100_BIN2 NULL,
  "comment" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "request_model_commit" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "execution_model_commit" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "occurred_at" datetimeoffset(3) NOT NULL,
  CONSTRAINT ck_karu_approval_audit_target CHECK (("target_entity_type_id" IS NULL AND "target_record_key" IS NULL) OR ("target_entity_type_id" IS NOT NULL AND "target_record_key" IS NOT NULL))
);
CREATE INDEX ix_karu_approval_audit_request ON $(karu_schema).karu_approval_audit("request_id");

CREATE TABLE $(karu_schema).karu_audit_entry (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_audit_entry PRIMARY KEY,
  "entity_type_id" bigint NOT NULL CONSTRAINT fk_karu_audit_entry_entity_type_id REFERENCES $(karu_schema).karu_entity_type("id"),
  "record_key" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "action" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_audit_entry_action CHECK ("action" IN ('Created','Updated','Deleted','Command')),
  "command_name" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "actor_kind" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_audit_entry_actor_kind CHECK ("actor_kind" IN ('User','System','Unidentified')),
  "actor_id" bigint NULL CONSTRAINT fk_karu_audit_entry_actor_id REFERENCES $(karu_schema).karu_user("id"),
  "cause_entry_id" bigint NULL CONSTRAINT fk_karu_audit_entry_cause_entry_id REFERENCES $(karu_schema).karu_audit_entry("id"),
  "model_commit" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "occurred_at" datetimeoffset(3) NOT NULL,
  CONSTRAINT ck_karu_audit_entry_command CHECK ("action" <> 'Command' OR "command_name" IS NOT NULL),
  CONSTRAINT ck_karu_audit_entry_user CHECK ("actor_kind" <> 'User' OR "actor_id" IS NOT NULL),
  CONSTRAINT ck_karu_audit_entry_unidentified CHECK ("actor_kind" <> 'Unidentified' OR "actor_id" IS NULL)
);
CREATE INDEX ix_karu_audit_entry_record ON $(karu_schema).karu_audit_entry("entity_type_id", "record_key", "id");
CREATE INDEX ix_karu_audit_entry_actor ON $(karu_schema).karu_audit_entry("actor_id");
CREATE INDEX ix_karu_audit_entry_cause ON $(karu_schema).karu_audit_entry("cause_entry_id");

CREATE TABLE $(karu_schema).karu_audit_change (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_audit_change PRIMARY KEY,
  "entry_id" bigint NOT NULL CONSTRAINT fk_karu_audit_change_entry_id REFERENCES $(karu_schema).karu_audit_entry("id"),
  "field_name" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "old_value" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "new_value" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "erased_at" datetimeoffset(3) NULL,
  CONSTRAINT ck_karu_audit_change_erased CHECK ("erased_at" IS NULL OR ("old_value" IS NULL AND "new_value" IS NULL)),
  CONSTRAINT uq_karu_audit_change_entry_field UNIQUE ("entry_id", "field_name")
);

CREATE TABLE $(karu_schema).karu_notification_channel (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_notification_channel PRIMARY KEY,
  "name" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT uq_karu_notification_channel_name UNIQUE
);

CREATE TABLE $(karu_schema).karu_notification_definition (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_notification_definition PRIMARY KEY,
  "qualified_name" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT uq_karu_notification_definition_qualified_name UNIQUE
);

CREATE TABLE $(karu_schema).karu_notification (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_notification PRIMARY KEY,
  "definition_id" bigint NOT NULL CONSTRAINT fk_karu_notification_definition_id REFERENCES $(karu_schema).karu_notification_definition("id"),
  "recipient_id" bigint NOT NULL CONSTRAINT fk_karu_notification_recipient_id REFERENCES $(karu_schema).karu_user("id"),
  "entity_type_id" bigint NULL CONSTRAINT fk_karu_notification_entity_type_id REFERENCES $(karu_schema).karu_entity_type("id"),
  "record_key" nvarchar(450) COLLATE Latin1_General_100_BIN2 NULL,
  "message_key" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "message_text" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "created_at" datetimeoffset(3) NOT NULL,
  "read_at" datetimeoffset(3) NULL,
  CONSTRAINT ck_karu_notification_record CHECK (("entity_type_id" IS NULL AND "record_key" IS NULL) OR ("entity_type_id" IS NOT NULL AND "record_key" IS NOT NULL))
);
CREATE INDEX ix_karu_notification_recipient ON $(karu_schema).karu_notification("recipient_id", "id");
CREATE INDEX ix_karu_notification_unread ON $(karu_schema).karu_notification("recipient_id", "read_at");

CREATE TABLE $(karu_schema).karu_notification_delivery (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_notification_delivery PRIMARY KEY,
  "notification_id" bigint NOT NULL CONSTRAINT fk_karu_notification_delivery_notification_id REFERENCES $(karu_schema).karu_notification("id"),
  "channel_id" bigint NOT NULL CONSTRAINT fk_karu_notification_delivery_channel_id REFERENCES $(karu_schema).karu_notification_channel("id"),
  "status" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_notification_delivery_status CHECK ("status" IN ('Pending','Sent','Failed')),
  "attempts" int NOT NULL CONSTRAINT df_karu_notification_delivery_attempts DEFAULT 0 CONSTRAINT ck_karu_notification_delivery_attempts CHECK ("attempts" >= 0),
  "last_error" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL,
  "next_attempt_at" datetimeoffset(3) NULL,
  "sent_at" datetimeoffset(3) NULL,
  CONSTRAINT ck_karu_notification_delivery_sent CHECK (("status" = 'Sent' AND "sent_at" IS NOT NULL) OR ("status" <> 'Sent' AND "sent_at" IS NULL)),
  CONSTRAINT ck_karu_notification_delivery_pending CHECK ("status" <> 'Pending' OR "next_attempt_at" IS NOT NULL),
  CONSTRAINT uq_karu_notification_delivery_notification_channel UNIQUE ("notification_id", "channel_id")
);
CREATE INDEX ix_karu_notification_delivery_due ON $(karu_schema).karu_notification_delivery("status", "next_attempt_at");

CREATE TABLE $(karu_schema).karu_job_run (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_job_run PRIMARY KEY,
  "job_name" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL,
  "started_at" datetimeoffset(3) NOT NULL,
  "finished_at" datetimeoffset(3) NULL,
  "status" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_job_run_status CHECK ("status" IN ('Running','Succeeded','Failed')),
  "error_summary" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL CONSTRAINT ck_karu_job_run_error_summary CHECK ("error_summary" IS NULL OR DATALENGTH("error_summary") <= 2000),
  "model_commit" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
  CONSTRAINT ck_karu_job_run_finished CHECK (("status" = 'Running' AND "finished_at" IS NULL) OR ("status" <> 'Running' AND "finished_at" IS NOT NULL)),
  CONSTRAINT ck_karu_job_run_succeeded CHECK ("status" <> 'Succeeded' OR "error_summary" IS NULL)
);
CREATE INDEX ix_karu_job_run_job ON $(karu_schema).karu_job_run("job_name", "started_at");

CREATE TABLE $(karu_schema).karu_user_role (
  "user_id" bigint NOT NULL CONSTRAINT fk_karu_user_role_user_id REFERENCES $(karu_schema).karu_user("id"),
  "role" nvarchar(256) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_user_role_role CHECK (DATALENGTH("role") > 0 AND "role" <> 'System'),
  CONSTRAINT pk_karu_user_role PRIMARY KEY ("user_id", "role")
);
CREATE INDEX ix_karu_user_role_role ON $(karu_schema).karu_user_role("role", "user_id");

CREATE TABLE $(karu_schema).karu_command_request (
  "id" bigint IDENTITY(1,1) NOT NULL CONSTRAINT pk_karu_command_request PRIMARY KEY,
  "entity_type_id" bigint NOT NULL CONSTRAINT fk_karu_command_request_entity_type_id REFERENCES $(karu_schema).karu_entity_type("id"),
  "record_key" nvarchar(450) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_command_request_record_key CHECK (DATALENGTH("record_key") > 0),
  "command_name" nvarchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_command_request_command_name CHECK (DATALENGTH("command_name") > 0),
  "request_key" nvarchar(256) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_command_request_request_key CHECK (DATALENGTH("request_key") > 0),
  "actor_id" bigint NULL CONSTRAINT fk_karu_command_request_actor_id REFERENCES $(karu_schema).karu_user("id"),
  "input_hash" nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL CONSTRAINT ck_karu_command_request_input_hash CHECK (DATALENGTH("input_hash") = 128),
  "created_at" datetimeoffset(3) NOT NULL,
  CONSTRAINT uq_karu_command_request_key UNIQUE ("entity_type_id", "record_key", "command_name", "request_key")
);
