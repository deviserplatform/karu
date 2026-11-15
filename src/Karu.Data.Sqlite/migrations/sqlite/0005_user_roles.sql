CREATE TABLE karu_user_role (
 user_id INTEGER NOT NULL REFERENCES karu_user(id),
 role TEXT NOT NULL COLLATE BINARY CHECK(length(role) > 0 AND role <> 'System'),
 PRIMARY KEY (user_id, role)
);
CREATE INDEX ix_karu_user_role_role ON karu_user_role(role, user_id);
