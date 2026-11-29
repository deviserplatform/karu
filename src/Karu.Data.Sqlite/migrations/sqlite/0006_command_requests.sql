CREATE TABLE karu_command_request (
 id INTEGER PRIMARY KEY AUTOINCREMENT,
 entity_type_id INTEGER NOT NULL REFERENCES karu_entity_type(id), record_id INTEGER NOT NULL CHECK(record_id > 0),
 command_name TEXT NOT NULL COLLATE BINARY CHECK(length(command_name) > 0),
 request_key TEXT NOT NULL COLLATE BINARY CHECK(length(request_key) > 0),
 actor_id INTEGER NULL REFERENCES karu_user(id), input_hash TEXT NOT NULL CHECK(length(input_hash) = 64), created_at TEXT NOT NULL,
 UNIQUE (entity_type_id, record_id, command_name, request_key)
);
