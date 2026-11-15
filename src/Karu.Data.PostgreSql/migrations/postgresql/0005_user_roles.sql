CREATE TABLE karu_user_role (
 user_id BIGINT NOT NULL REFERENCES karu_user(id),
 role TEXT COLLATE "C" NOT NULL CHECK(length(role) > 0 AND role <> 'System'),
 PRIMARY KEY (user_id, role)
);
CREATE INDEX ix_karu_user_role_role ON karu_user_role(role, user_id);
