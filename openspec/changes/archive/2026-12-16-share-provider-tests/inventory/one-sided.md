# One-sided tests (share-provider-tests)

Keys (`Class.Method`, `Specific` suffix removed) listed in only one of `Karu.Data.Sqlite.Tests` (S) and
`Karu.Data.PostgreSql.Tests` (P), before or after the change, with the reason (design D10). Seeded from the
`before/` lists; the project each key was listed in is given in brackets.

Reasons: `specific` (database-specific by design D6), `no database`, `finding` (design D9, with the failure line),
`counterpart` (now listed in both projects), `todo` (not yet decided). Format read by `compare-tests.py`:
`## <Class>` headings and `- <Method>: <reason>` bullets (`- *: <reason>` for a whole class).

## AggregateRuleInputTests

- A_child_rule_gets_the_child_record_without_its_owner: no database (design Non-Goals: builds rule inputs without opening a database; S only) [S]
- A_null_value_field_is_JSON_null_and_reads_as_no_value_object: no database (design Non-Goals: builds rule inputs without opening a database; S only) [S]
- A_root_rule_gets_the_root_fields_and_no_collections: no database (design Non-Goals: builds rule inputs without opening a database; S only) [S]

## AlterDdlTests

- Added_columns_fill_existing_rows_then_set_not_null: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Alter_ddl_for_product_matches_golden_byte_for_byte_without_a_server: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Alter_product_matches_golden_byte_for_byte: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Cast_using_expressions: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Copy_expressions_follow_the_d7_table: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Decimal_widening_casts_and_review_kinds_are_refused_by_the_using_table: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Dropped_column_and_unique_only_change: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Dropped_column_is_left_out_of_the_copy: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Dropped_unique_index_is_dropped_without_a_rebuild: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Index_only_change_emits_only_the_index_statements: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Narrower_decimal_rebuilds_through_a_placeholder_although_the_storage_stays_real: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Optional_to_required_fills_enum_default_and_sets_not_null: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Reference_column_renamed_renames_column_index_and_constraint: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Required_field_added_without_a_default_fills_through_a_placeholder: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Review_conversion_shape_enum_category_to_ref_category_id: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Same_name_reference_review_renames_the_constraint_of_the_new_column: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Same_name_review_uses_karu_new_column_and_renames_it: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Same_storage_beside_a_new_index_emits_only_the_index: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Same_storage_emits_only_the_comment: specific (design D6: AlterDdlTests stays whole in each project) [S]
- Statement_order_is_D8s_whatever_the_column_list_order: specific (design D6: AlterDdlTests stays whole in each project) [P]
- Storage_neutral_change_renders_only_the_summary: specific (design D6: AlterDdlTests stays whole in each project) [P]

## AlterExecutionTests

- Converted_to_string: specific (design D6: AlterExecutionTests stays whole in each project) [S]
- Converted_to_string_with_session_time_zone_Europe_Berlin: specific (design D6: AlterExecutionTests stays whole in each project) [P]
- Golden_alter_product_applies_to_the_sample_catalogue_and_keeps_rows: specific (design D6: AlterExecutionTests stays whole in each project) [P]
- Null_kept_in_a_conversion: specific (design D6: AlterExecutionTests stays whole in each project) [S]
- Rebuild_keeps_soft_deleted_rows_ids_and_references_from_another_table: specific (design D6: AlterExecutionTests stays whole in each project) [S]
- Reference_column_renamed_keeps_values_index_and_enforced_foreign_key: specific (design D6: AlterExecutionTests stays whole in each project) [P]
- Renamed_column_keeps_its_values: specific (design D6: AlterExecutionTests stays whole in each project) [S]
- Review_conversion_selects_the_old_column_through_the_placeholder_and_is_refused_until_replaced: specific (design D6: AlterExecutionTests stays whole in each project) [S]

## AlterRoundTripTests

- Placeholder_replaced: specific (design D6: Migrations/* stay in each project) [S]

## ApprovalTransactionTests

- No_collaborator_record_path_remains_usable: counterpart (was S only; shared from group 9)

## AuditWriterTests

- Platform_tables_doc_names_every_audit_column_and_actor_kind: counterpart (was S only; shared from group 17)

## ComputedDdlTests

- Adding_stored_premium_adds_a_nullable_column_and_fills_no_value: specific (design D6: ComputedDdlTests stays whole in each project) [P]
- Adding_stored_premium_rebuilds_without_label_and_keeps_rows_with_null: specific (design D6: ComputedDdlTests stays whole in each project) [S]
- Ddl_executes_and_the_table_has_a_nullable_premium_and_no_label: specific (design D6: ComputedDdlTests stays whole in each project) [S]

## ConnectionTests

- Each_call_returns_a_new_connection: counterpart (was S only; shared from group 4)
- File_opens_for_writing_from_a_second_connection_right_after_a_unit_of_work: specific (S ConnectionTestsSpecific: SQLite file locking, foreign_keys pragma, type handlers) [S]
- Foreign_keys_are_on: specific (S ConnectionTestsSpecific: SQLite file locking, foreign_keys pragma, type handlers) [S]
- RegisterTypeHandlers_is_idempotent_and_round_trips_guid_and_utc_datetime: specific (S ConnectionTestsSpecific: SQLite file locking, foreign_keys pragma, type handlers) [S]

## DdlTests

- Column_types_per_field_type: specific (design D6: DdlTests stays whole in each project) [P]
- Composite_key_create_table_has_a_primary_key_on_both_columns: specific (design D6: DdlTests stays whole in each project) [S]
- Composite_key_create_table_has_a_primary_key_on_both_columns_without_a_server: specific (design D6: DdlTests stays whole in each project) [P]
- Connection_string_never_appears_in_messages_or_ToString: specific (design D6: DdlTests stays whole in each project) [P]
- Create_product_matches_golden_byte_for_byte: specific (design D6: DdlTests stays whole in each project) [S]
- Create_product_matches_golden_byte_for_byte_without_a_server: specific (design D6: DdlTests stays whole in each project) [P]
- Ddl_executes_on_a_temp_database_and_unique_index_is_enforced: specific (design D6: DdlTests stays whole in each project) [S]
- Deleted_sku_can_be_reused_because_the_unique_index_is_partial: specific (design D6: DdlTests stays whole in each project) [S]
- Enum_is_text_and_decimal_carries_precision_and_scale: specific (design D6: DdlTests stays whole in each project) [P]
- Journal_and_insert_sql: specific (design D6: DdlTests stays whole in each project) [P]
- Optional_fields_are_nullable: specific (design D6: DdlTests stays whole in each project) [S]
- Platform_deletedAt_is_nullable_text_and_optional_reference_has_no_not_null: specific (design D6: DdlTests stays whole in each project) [S]
- Platform_deletedAt_is_nullable_timestamptz_and_optional_reference_has_no_not_null: specific (design D6: DdlTests stays whole in each project) [P]
- Provider_without_connection_string_renders_but_refuses_to_connect: specific (design D6: DdlTests stays whole in each project) [P]
- Reference_ddl_executes_and_index_exists: specific (design D6: DdlTests stays whole in each project) [S]

## DeclaredIdDdlTests

- A_reference_to_a_uuid_or_string_key_has_the_target_type_without_a_server: specific (DeclaredIdDdlTestsSpecific: DDL goldens and column types) [P]
- A_reference_to_a_uuid_or_string_key_is_a_text_column_that_references_the_target: specific (DeclaredIdDdlTestsSpecific: DDL goldens and column types) [S]
- Each_form_matches_its_golden: specific (DeclaredIdDdlTestsSpecific: DDL goldens and column types) [S]
- Each_form_matches_its_golden_without_a_server: specific (DeclaredIdDdlTestsSpecific: DDL goldens and column types) [P]
- References_have_the_matching_column_type_and_work_on_a_real_database: specific (DeclaredIdDdlTestsSpecific: DDL goldens and column types) [P]

## DeliveryStoreTests

- A_claim_waiting_on_an_uncommitted_claim_loses_without_the_writer_gate: specific (P DeliveryStoreTestsSpecific: a PostgreSQL row lock makes the waiting claim lose without the writer gate) [P]

## GoldenSqlTests

- Text_match_folds_ascii_only_and_binds_the_lowered_pattern: specific (P GoldenSqlTestsSpecific: the ASCII-lowered LIKE parameter is PostgreSQL text matching) [P]

## HandlerDataTests

- Caught_nested_failure_still_prevents_commit: counterpart (was S only; shared from group 8)
- Handler_refusal_rolls_back_nested_writes: counterpart (was S only; shared from group 8)
- Nested_create_is_visible_to_queries_before_commit: counterpart (was S only; shared from group 8)
- Recursive_commands_stop_at_five_levels: counterpart (was S only; shared from group 8)
- Typed_date_parameters_and_reference_values_round_trip: counterpart (was S only; shared from group 8)
- Undeclared_operations_are_refused: counterpart (was S only; shared from group 8)

## JobRunStoreTests

- Same_history_on_every_provider: specific (P JobRunStoreTestsSpecific: compares both provider types in one test) [P]

## JournalTests

- Create_insert_and_select_run_on_a_fresh_schema: specific (design D6: JournalTests stays whole in each project) [P]
- Create_insert_and_select_run_on_a_temp_database: specific (design D6: JournalTests stays whole in each project) [S]

## MappedDdlTests

- Bigint_key_flag_soft_delete_and_smallint_reference: specific (design D6: MappedDdlTests stays whole in each project) [P]
- Every_golden_executes_and_behaves: specific (design D6: MappedDdlTests stays whole in each project) [P]
- Every_golden_executes_and_key_and_soft_delete_behave: specific (design D6: MappedDdlTests stays whole in each project) [S]
- Flag_soft_delete_and_smallint_reference: specific (design D6: MappedDdlTests stays whole in each project) [S]
- Managed_note_references_a_mapped_order: specific (design D6: MappedDdlTests stays whole in each project) [S]
- Managed_note_references_a_schema_qualified_mapped_order: specific (design D6: MappedDdlTests stays whole in each project) [P]
- Sequence_key_defaults_to_nextval: specific (design D6: MappedDdlTests stays whole in each project) [P]
- Smallint_identity_key_is_integer_primary_key: specific (design D6: MappedDdlTests stays whole in each project) [S]
- Smallint_identity_key_with_schema: specific (design D6: MappedDdlTests stays whole in each project) [P]
- Timestamp_soft_delete_is_nullable: specific (design D6: MappedDdlTests stays whole in each project) [S]
- Timestamp_soft_delete_without_schema: specific (design D6: MappedDdlTests stays whole in each project) [P]

## MappedKeyTypeCheckTests

- A_reference_to_a_uuid_key_needs_a_text_column: specific (design D6: MappedKeyTypeCheckTests stays whole in each project) [S]
- A_reference_to_a_uuid_key_needs_a_uuid_column: specific (design D6: MappedKeyTypeCheckTests stays whole in each project) [P]
- A_string_key_on_a_uuid_or_integer_column_is_an_error: specific (design D6: MappedKeyTypeCheckTests stays whole in each project) [P]
- A_string_key_on_an_integer_column_is_an_error: specific (design D6: MappedKeyTypeCheckTests stays whole in each project) [S]
- A_uuid_key_on_a_char_36_column_has_no_error: specific (design D6: MappedKeyTypeCheckTests stays whole in each project) [S]
- A_uuid_key_on_a_text_column_has_no_error_on_sqlite: specific (design D6: MappedKeyTypeCheckTests stays whole in each project) [S]
- A_uuid_key_on_a_text_column_is_an_error_saying_it_needs_a_uuid_column: specific (design D6: MappedKeyTypeCheckTests stays whole in each project) [P]
- A_uuid_key_on_a_uuid_column_has_no_error: specific (design D6: MappedKeyTypeCheckTests stays whole in each project) [P]

## MappedRecordTests

- Sequence_key: specific (per-project wrapper, design Non-Goals: sequence keys exist on PostgreSQL only) [P]

## MappedSchemaCheckTests

- Declared_type_differs: specific (design D6: MappedSchemaCheckTests stays whole in each project) [P]
- Declared_type_is_ignored_on_another_dialect: specific (design D6: MappedSchemaCheckTests stays whole in each project) [S]
- Existing_sequence_is_found: specific (design D6: MappedSchemaCheckTests stays whole in each project) [P]
- Missing_sequence: specific (design D6: MappedSchemaCheckTests stays whole in each project) [P]
- Undeclared_timestamp_column: specific (design D6: MappedSchemaCheckTests stays whole in each project) [P]
- Undeclared_timestamp_needs_no_type_on_sqlite: specific (design D6: MappedSchemaCheckTests stays whole in each project) [S]

## MappedValueTests

- A_32_bit_int_field_out_of_range_is_refused: specific (MappedValueTestsSpecific: value conversion and error mapping of mapped columns) [P]
- Default_error_mapper_does_not_map_foreign_keys: counterpart (was S only; shared from group 10)
- Foreign_key_violation_is_mapped_and_a_unique_violation_is_not: specific (MappedValueTestsSpecific: value conversion and error mapping of mapped columns) [P]
- Foreign_key_violation_of_a_hard_delete_is_mapped_and_a_unique_violation_is_not: specific (MappedValueTestsSpecific: value conversion and error mapping of mapped columns) [S]
- Narrow_integers_widen_on_read_without_a_server: specific (MappedValueTestsSpecific: value conversion and error mapping of mapped columns) [P]
- Short_int_and_long_ids_references_and_ints_are_read_from_a_server: specific (MappedValueTestsSpecific: value conversion and error mapping of mapped columns) [P]
- Timestamp_physical_type_binds_unspecified_utc_wall_time_and_reads_utc: specific (MappedValueTestsSpecific: value conversion and error mapping of mapped columns) [P]
- Timestamp_without_time_zone_round_trips_utc_whatever_the_session_time_zone: specific (MappedValueTestsSpecific: value conversion and error mapping of mapped columns) [P]
- Writes_run_against_a_mapped_table_with_identity_sequence_flag_and_timestamp_columns: specific (MappedValueTestsSpecific: value conversion and error mapping of mapped columns) [P]

## MappedWriteGoldenSqlTests

- Insert_sequence: specific (MappedWriteGoldenSqlTestsSpecific: sequence and none keys, which each database refuses or supports differently) [P]
- Key_none_is_refused_and_unqualified_names_stay_unqualified: specific (MappedWriteGoldenSqlTestsSpecific: sequence and none keys, which each database refuses or supports differently) [P]
- Sequence_and_none_keys_are_refused_on_sqlite: specific (MappedWriteGoldenSqlTestsSpecific: sequence and none keys, which each database refuses or supports differently) [S]

## MigrationRunnerTests

- Database_that_cannot_be_opened_fails_cleanly: specific (design D6: Migrations/* stay in each project) [S]
- Fresh_migrate_creates_database_table_and_journal: specific (design D6: Migrations/* stay in each project) [S]
- Fresh_migrate_creates_table_and_journal: specific (design D6: Migrations/* stay in each project) [P]

## MigrationSessionTests

- Broken_references_are_grouped_by_table_in_first_seen_order: specific (design D6: Migrations/* stay in each project) [S]
- Every_unreviewed_script_gets_one_line_with_its_lines: specific (design D6: Migrations/* stay in each project) [S]
- Journalled_script_with_a_placeholder_is_not_scanned_again: specific (design D6: Migrations/* stay in each project) [S]
- Rebuild_of_a_referenced_table_fails_with_enforcement_on: specific (design D6: Migrations/* stay in each project) [S]
- Rebuild_of_a_referenced_table_is_applied_and_references_stay_enforced: specific (design D6: Migrations/* stay in each project) [S]
- Script_breaking_a_reference_fails_per_statement_and_is_rolled_back: specific (design D6: Migrations/* stay in each project) [P]
- Script_breaking_a_reference_is_rolled_back_not_journalled_and_stops_the_run: specific (design D6: Migrations/* stay in each project) [S]
- Session_sql_is_null: specific (design D6: Migrations/* stay in each project) [P]
- Session_sql_turns_enforcement_off_checks_and_turns_it_back_on: specific (design D6: Migrations/* stay in each project) [S]

## MigrationStatusTests

- Crlf_checkout_of_applied_script_is_not_drift: specific (design D6: Migrations/* stay in each project) [S]
- Edited_applied_script_reports_changed_checksum: specific (design D6: Migrations/* stay in each project) [S]
- Existing_database_without_journal_table_reports_pending: specific (design D6: Migrations/* stay in each project) [S]
- Journalled_script_without_file_reports_unknown_script: specific (design D6: Migrations/* stay in each project) [S]
- Migrated_database_with_matching_snapshot_has_no_problems: specific (design D6: Migrations/* stay in each project) [S]
- Missing_database_file_is_reported_and_not_created: specific (design D6: Migrations/* stay in each project) [S]
- Model_changed_without_migration_reports_snapshot_mismatch: specific (design D6: Migrations/* stay in each project) [S]
- Snapshot_of_another_format_reports_regenerate_and_recreate: specific (design D6: Migrations/* stay in each project) [S]
- Sqlite_database_that_cannot_be_opened_is_unreachable_and_skips_the_journal: specific (design D6: Migrations/* stay in each project) [S]
- Unapplied_script_is_reported_by_name: specific (design D6: Migrations/* stay in each project) [S]
- Unknown_script_message_is_dialect_aware: specific (design D6: Migrations/* stay in each project) [S]
- Unreachable_message_names_the_data_source: specific (design D6: Migrations/* stay in each project) [S]

## NotificationDocsTests

- Platform_tables_doc_names_every_notification_table_column_check_and_index: no database (design D6: checks the notification docs against the catalog; S only) [S]

## PgSchemaTests

- Opens_a_connection_in_a_fresh_empty_schema_that_is_dropped_afterwards: specific (tests the PostgreSQL project's own PgSchema fixture) [P]

## PlatformMigration7Tests

- A_broken_reference_on_a_platform_table_fails_the_migration_and_rolls_the_rebuilds_back: specific (design D6: PlatformMigration7Tests stays whole in each project) [S]
- A_business_view_over_a_parenthesized_join_does_not_stop_the_rebuilds: specific (design D6: PlatformMigration7Tests stays whole in each project) [S]
- A_failing_script_rolls_every_alteration_back_and_leaves_version_6: specific (design D6: PlatformMigration7Tests stays whole in each project) [P]
- A_pending_approval_on_a_char_5_keyed_entity_is_listed_and_uuid_and_bigint_targets_match_too: specific (design D6: PlatformMigration7Tests stays whole in each project) [P]
- A_script_failing_after_the_first_rebuild_exits_with_the_platform_error_leaves_version_6_and_foreign_keys_on: specific (design D6: PlatformMigration7Tests stays whole in each project) [S]
- The_pending_approval_comparison_casts_the_target_key_to_text_for_integer_and_text_keys: specific (design D6: PlatformMigration7Tests stays whole in each project) [S]
- Upgrade_from_version_6_with_rows_keeps_every_row_with_key_42: specific (design D6: PlatformMigration7Tests stays whole in each project) [P]
- Upgrade_from_version_6_with_rows_keeps_every_row_with_key_42_and_the_sequences: specific (design D6: PlatformMigration7Tests stays whole in each project) [S]
- Upgrade_in_a_platform_schema_changes_only_the_platform_tables_and_journals_there: specific (design D6: PlatformMigration7Tests stays whole in each project) [P]

## PlatformMigrationSessionTests

- Dangling_reference_fails_naming_the_script_and_table_and_commits_nothing: specific (design D6: PlatformMigrationSessionTests stays whole in each project) [S]
- Dangling_reference_in_a_business_table_does_not_stop_startup: specific (design D6: PlatformMigrationSessionTests stays whole in each project) [S]
- Existing_dangling_reference_is_found_on_a_start_that_runs_no_script: specific (design D6: PlatformMigrationSessionTests stays whole in each project) [S]
- Rebuilding_a_referenced_table_succeeds_and_keeps_foreign_keys_on: specific (design D6: PlatformMigrationSessionTests stays whole in each project) [S]
- Script_that_throws_after_a_rebuild_leaves_the_journal_and_table_unchanged: specific (design D6: PlatformMigrationSessionTests stays whole in each project) [S]
- Startup_without_the_hook_keeps_the_journal_and_checksums: specific (design D6: PlatformMigrationSessionTests stays whole in each project) [P]
- Startup_without_the_hook_keeps_the_journal_and_checksums_with_a_platform_schema: specific (design D6: PlatformMigrationSessionTests stays whole in each project) [P]

## PlatformMigrationTests

- Callback_and_failed_script_roll_back_schema_journal_and_registry_changes: specific (design D6: PlatformMigrationTests stays whole in each project) [P]
- Concurrent_initializers_serialize_without_duplicate_journal_entries: specific (design D6: PlatformMigrationTests stays whole in each project) [S]
- Concurrent_initializers_share_one_platform_migration: specific (design D6: PlatformMigrationTests stays whole in each project) [P]
- Failed_script_rolls_back_its_schema_and_platform_journal: specific (design D6: PlatformMigrationTests stays whole in each project) [S]
- Initialization_is_idempotent_and_callback_shares_rollback_boundary: specific (design D6: PlatformMigrationTests stays whole in each project) [S]
- Platform_initialization_runs_transactionally_and_repeats_on_real_postgresql: specific (design D6: PlatformMigrationTests stays whole in each project) [P]
- Platform_schema_enforces_pending_uniqueness_and_preserves_bigint_and_trigger_snapshot: specific (design D6: PlatformMigrationTests stays whole in each project) [S]

## PlatformSchemaGuardTests

- A_current_schema_without_platform_tables_passes_and_a_view_is_not_a_table: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- A_platform_schema_equal_to_the_current_schema_is_refused_because_application_tables_would_share_it: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- A_platform_schema_named_like_the_role_is_refused_when_the_search_path_starts_with_user_and_nothing_is_created: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- A_postgresql_provider_without_a_schema_never_opens_a_command: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- A_role_named_like_the_platform_schema_passes_when_an_existing_schema_comes_first_in_the_search_path: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- A_search_path_naming_the_not_yet_created_platform_schema_first_is_refused: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- A_sqlite_provider_never_opens_a_command: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- Another_schema_holding_platform_tables_is_ignored: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- Applying_the_printed_steps_makes_the_guard_pass_and_keeps_the_history: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- Existing_install_opting_in_is_refused_with_the_steps_and_nothing_is_created_in_the_platform_schema: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- Platform_tables_in_both_schemas_name_both_and_give_no_steps: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- Search_path_entries_are_split_unquoted_and_folded: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]
- The_data_source_name_defaults_to_default_in_the_message: specific (design D6: PostgreSQL PlatformSchemaGuardTests, catalog checks) [P]

## PlatformSchemaTests

- Fresh_and_repeated_startup_creates_the_platform_tables_and_journal_in_the_platform_schema: specific (design D6: PostgreSQL PlatformSchemaTests, catalog checks) [P]
- Journal_and_platform_statements_are_qualified_and_create_the_schema: specific (design D6: PostgreSQL PlatformSchemaTests, catalog checks) [P]
- Migrate_creates_the_application_journal_in_the_platform_schema_and_status_reads_a_missing_schema_as_nothing_applied: specific (design D6: PostgreSQL PlatformSchemaTests, catalog checks) [P]
- Pending_approval_query_is_qualified_with_the_platform_schema_golden: specific (design D6: PostgreSQL PlatformSchemaTests, catalog checks) [P]
- Search_path_does_not_leak_after_initialization_commits: specific (design D6: PostgreSQL PlatformSchemaTests, catalog checks) [P]

## PlatformSqlTests

- Platform_queries_are_allowlisted_parameterized_and_inserts_return_generated_ids: specific (design D6: PlatformSqlTests stays whole in each project) [S]
- Platform_query_compilation_uses_fixed_tables_and_bound_values: specific (design D6: PlatformSqlTests stays whole in each project) [P]

## ProjectBoundaryTests

- A_second_project_listed_for_a_package_is_allowed_with_its_own_asset_rule: no database (design open question 2: checks .csproj references; S only) [S]
- Accepts_private_assets_all_or_as_a_child_element: no database (design open question 2: checks .csproj references; S only) [S]
- Detects_OpenIddict_in_another_project: no database (design open question 2: checks .csproj references; S only) [S]
- Detects_a_sqlkata_reference_added_to_an_engine_project: no database (design open question 2: checks .csproj references; S only) [S]
- Detects_an_allowed_reference_without_private_compile_assets: no database (design open question 2: checks .csproj references; S only) [S]
- Detects_the_OpenIdConnect_handler_in_another_project: no database (design open question 2: checks .csproj references; S only) [S]
- Detects_the_postgresql_driver_added_to_the_sqlite_provider: no database (design open question 2: checks .csproj references; S only) [S]
- No_project_references_the_JWT_library_itself: no database (design open question 2: checks .csproj references; S only) [S]
- Only_the_development_identity_server_references_OpenIddict: no database (design open question 2: checks .csproj references; S only) [S]
- Only_the_development_identity_server_tests_reference_the_development_identity_server: no database (design open question 2: checks .csproj references; S only) [S]
- Only_the_owning_project_references_each_driver_or_query_library: no database (design open question 2: checks .csproj references; S only) [S]
- Only_the_runtime_references_the_OpenIdConnect_handler: no database (design open question 2: checks .csproj references; S only) [S]
- Quartz_companion_packages_are_refused_everywhere: no database (design open question 2: checks .csproj references; S only) [S]
- Quartz_is_allowed_in_the_model_project_with_private_compile_assets: no database (design open question 2: checks .csproj references; S only) [S]
- Quartz_is_refused_in_other_projects: no database (design open question 2: checks .csproj references; S only) [S]

## QueryAndWriteTests

- Insert_sql_quotes_identifiers_and_returns_id: specific (S QueryAndWriteTestsSpecific: compiled SQL text; PostgreSQL adds NULLS LAST and its own paging form) [S]
- No_value_literal_appears_in_compiled_sql: specific (S QueryAndWriteTestsSpecific: compiled SQL text; PostgreSQL adds NULLS LAST and its own paging form) [S]
- Paged_sorted_list_orders_by_name_desc_then_id_with_parameterised_paging: specific (S QueryAndWriteTestsSpecific: compiled SQL text; PostgreSQL adds NULLS LAST and its own paging form) [S]
- Soft_deleted_sku_can_be_reused: counterpart (was P only; shared from group 4)
- Two_inserts_get_distinct_increasing_ids: counterpart (was P only; shared from group 4)
- Two_inserts_get_increasing_ids: counterpart (was S only; shared from group 4)
- Unique_violation_of_another_entity_maps_to_null: counterpart (was P only; shared from group 4)

## ReadOnlySessionTests

- A_failed_statement_leaves_the_session_disposable_and_no_transaction_open: specific (ReadOnlySessionTestsSpecific: PRAGMA query_only, SET TRANSACTION, SQLSTATE) [P]
- A_failed_statement_leaves_the_session_disposable_and_the_file_unlocked: specific (ReadOnlySessionTestsSpecific: PRAGMA query_only, SET TRANSACTION, SQLSTATE) [S]
- Attaching_another_file_does_not_make_it_writable: specific (ReadOnlySessionTestsSpecific: PRAGMA query_only, SET TRANSACTION, SQLSTATE) [S]
- Set_transaction_read_write_after_a_query_does_not_make_the_session_writable: specific (ReadOnlySessionTestsSpecific: PRAGMA query_only, SET TRANSACTION, SQLSTATE) [P]
- Set_transaction_read_write_is_refused_even_before_any_query: specific (ReadOnlySessionTestsSpecific: PRAGMA query_only, SET TRANSACTION, SQLSTATE) [P]
- The_session_reads_under_the_deferred_transaction_with_foreign_keys_on: specific (ReadOnlySessionTestsSpecific: PRAGMA query_only, SET TRANSACTION, SQLSTATE) [S]
- Turning_query_only_off_does_not_make_the_session_writable: specific (ReadOnlySessionTestsSpecific: PRAGMA query_only, SET TRANSACTION, SQLSTATE) [S]
- Turning_transaction_read_only_off_is_refused: specific (ReadOnlySessionTestsSpecific: PRAGMA query_only, SET TRANSACTION, SQLSTATE) [P]

## RecordKeyReadTests

- A_string_key_is_text_and_a_char_n_key_is_trimmed_on_read: specific (per-project wrapper, design Non-Goals: key storage types and collation differ per database) [P]
- A_string_key_is_text_as_it_is: specific (per-project wrapper, design Non-Goals: key storage types and collation differ per database) [S]
- A_uuid_key_binds_as_a_guid_and_reads_back_as_lowercase_text: specific (per-project wrapper, design Non-Goals: key storage types and collation differ per database) [P]
- A_uuid_key_is_text_both_ways_and_reads_back_lowercase: specific (per-project wrapper, design Non-Goals: key storage types and collation differ per database) [S]
- A_uuid_key_refuses_a_number: specific (per-project wrapper, design Non-Goals: key storage types and collation differ per database) [P]
- A_uuid_key_refuses_a_number_and_a_stored_number: specific (per-project wrapper, design Non-Goals: key storage types and collation differ per database) [S]
- SQLite_never_adds_a_collation_to_a_key_sort: specific (per-project wrapper, design Non-Goals: key storage types and collation differ per database) [S]
- The_collation_tie_break_appears_for_string_keys_only: specific (per-project wrapper, design Non-Goals: key storage types and collation differ per database) [P]

## ReferenceQueryTests

- Reference_path_join_has_one_left_join_per_prefix_and_maps_output_names_to_paths: specific (S ReferenceQueryTestsSpecific: compiled SQL join text) [S]

## ReferenceRecordServiceTests

- Nulls_sort_first_ascending_and_last_descending_as_on_sqlite: counterpart (was P only; shared from group 5)
- Text_sorts_in_byte_order_as_on_sqlite: counterpart (was P only; shared from group 5)

## SampleMigrationTests

- Sample_add_premium_script_adds_only_the_nullable_column: specific (design D6: Migrations/* stay in each project; PostgreSQL sample migration scripts) [P]
- Sample_add_price_change_script_creates_only_the_price_change_table: specific (design D6: Migrations/* stay in each project; PostgreSQL sample migration scripts) [P]
- Sample_add_tax_number_script_adds_only_the_nullable_column: specific (design D6: Migrations/* stay in each project; PostgreSQL sample migration scripts) [P]
- Sample_postgresql_script_applies_to_a_fresh_schema_and_is_journalled: specific (design D6: Migrations/* stay in each project; PostgreSQL sample migration scripts) [P]
- Sample_postgresql_script_equals_the_golden_byte_for_byte: specific (design D6: Migrations/* stay in each project; PostgreSQL sample migration scripts) [P]
- Sample_postgresql_script_uses_the_postgresql_types: specific (design D6: Migrations/* stay in each project; PostgreSQL sample migration scripts) [P]

## SaveScopeTests

- A_core_never_commits: counterpart (was S only; shared from group 5)
- A_scope_rolled_back_after_a_successful_core_create_leaves_no_row: counterpart (was S only; shared from group 5)
- A_unique_violation_is_an_invalid_outcome_and_the_scope_can_still_roll_back: counterpart (was S only; shared from group 5)
- Nested_scope_shares_connection_transaction_caller_and_pipeline_one_level_deeper: counterpart (was S only; shared from group 5)
- Two_creates_in_one_scope_commit_together: counterpart (was S only; shared from group 5)

## SchemaIntrospectorTests

- A_named_second_schema_is_read_on_request_only: specific (design D6: SchemaIntrospectorTests stays whole in each project) [P]
- Column_details_and_families: specific (design D6: SchemaIntrospectorTests stays whole in each project) [S]
- Composite_key_partial_index_check_and_trigger: specific (design D6: SchemaIntrospectorTests stays whole in each project) [S]
- Declared_types_map_by_affinity: specific (design D6: SchemaIntrospectorTests stays whole in each project) [S]
- Partial_index_check_trigger_and_sequence: specific (design D6: SchemaIntrospectorTests stays whole in each project) [P]
- Postgresql_identity_and_numeric: specific (design D6: SchemaIntrospectorTests stays whole in each project) [P]
- Read_only_session_returns_the_schema: specific (design D6: SchemaIntrospectorTests stays whole in each project) [P]
- Read_only_session_returns_the_schema_and_leaves_the_file_unchanged: specific (design D6: SchemaIntrospectorTests stays whole in each project) [S]
- Same_families_as_the_sqlite_fixture: specific (design D6: SchemaIntrospectorTests stays whole in each project) [P]
- Sqlite_rowid_key: specific (design D6: SchemaIntrospectorTests stays whole in each project) [S]
- Tables_filter_narrows_the_result: specific (design D6: SchemaIntrospectorTests stays whole in each project) [S]

## ScriptWriterTests

- Catalogue_order_creates_brand_then_category_then_product: specific (design D6: Migrations/* stay in each project) [S]
- First_migration_for_the_pilot_matches_golden_byte_for_byte: specific (design D6: Migrations/* stay in each project) [S]
- Golden_is_the_committed_sample_script: specific (design D6: Migrations/* stay in each project) [S]
- No_change_and_unsupported_produce_no_script: specific (design D6: Migrations/* stay in each project) [S]
- Number_is_max_existing_plus_one_and_name_can_be_overridden: specific (design D6: Migrations/* stay in each project) [S]
- Plan_all_with_nothing_changed_gives_no_scripts: specific (design D6: Migrations/* stay in each project) [S]
- Plan_all_with_only_sqlite_matches_plan: specific (design D6: Migrations/* stay in each project) [S]

## SqlColumnCheckTests

- A_name_that_differs_only_in_case_gets_the_write_as_hint: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [S]
- A_syntax_error_is_a_problem_with_the_database_message: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [S]
- A_syntax_error_is_reported_with_the_line_in_the_file: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [P]
- An_unnamed_expression_column_gets_the_add_as_hint: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [S]
- An_unquoted_alias_is_folded_and_gets_the_quote_it_hint: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [P]
- Line_at_server_position_maps_a_position_to_a_line: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [P]
- Schema_only_does_not_execute_the_statement: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [P]
- The_check_prepares_without_executing_the_statement: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [S]
- The_line_counts_parameters_that_Npgsql_rewrites_and_skips_strings_and_comments: specific (SqlColumnCheckTestsSpecific: prepare-without-execute, identifier case folding, database error messages) [P]

## SqlQueryServiceTests

- A_data_modifying_cte_is_refused_and_every_brand_is_still_there: specific (SqlQueryServiceTestsSpecific: database types, typed nulls, write refusal and error texts) [P]
- A_statement_that_writes_is_refused_and_the_table_is_unchanged: specific (SqlQueryServiceTestsSpecific: database types, typed nulls, write refusal and error texts) [S]
- An_omitted_parameter_of_every_type_is_a_typed_null: specific (SqlQueryServiceTestsSpecific: database types, typed nulls, write refusal and error texts) [P]
- Datetime_and_bool_parameters_compare_as_stored: specific (SqlQueryServiceTestsSpecific: database types, typed nulls, write refusal and error texts) [S]
- Datetime_bool_int_and_ref_parameters_compare_as_stored: specific (SqlQueryServiceTestsSpecific: database types, typed nulls, write refusal and error texts) [P]
- Optional_parameter_left_out_binds_a_typed_null: specific (SqlQueryServiceTestsSpecific: database types, typed nulls, write refusal and error texts) [P]
- Optional_parameter_left_out_binds_null: specific (SqlQueryServiceTestsSpecific: database types, typed nulls, write refusal and error texts) [S]
- The_average_of_100_00_and_200_02_is_150_01: specific (SqlQueryServiceTestsSpecific: database types, typed nulls, write refusal and error texts) [P]

## SqliteTypeHandlerIsolationTests

- Postgres_insert_with_a_datetime_succeeds_after_sqlite_registered_its_type_handlers: specific (PostgreSQL project only: SQLite type handlers registered in the same process must not break PostgreSQL inserts) [P]

## StorageRoundTripTests

- Datetime_is_stored_and_read_in_utc: specific (P storage round trip: numeric scale and timestamptz) [P]
- Decimal_keeps_its_scale: specific (P storage round trip: numeric scale and timestamptz) [P]
- Large_decimal_beyond_sqlite_limit_round_trips_exactly: specific (P storage round trip: numeric scale and timestamptz) [P]

## TextMatchTests

- Ascii_letters_ignore_case: counterpart (was P only; shared from group 4)
- Non_ascii_letters_keep_case: counterpart (was P only; shared from group 4)
- Non_ascii_query_letter_does_not_match_other_case: counterpart (was P only; shared from group 4)
- Underscore_and_backslash_are_literal: counterpart (was P only; shared from group 4)
- Wildcards_are_literal: counterpart (was P only; shared from group 4)

## ValueConverterTests

- A_fixed_length_string_is_read_without_trailing_spaces_only: specific (design D6: ValueConverterTests stays whole in each project) [P]
- A_managed_entity_keeps_trailing_spaces_on_PostgreSQL: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Bool_binds_and_reads_as_bool: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Date_binds_as_DateOnly_and_reads_from_DateOnly_or_DateTime: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Datetime_binds_as_offset_zero_DateTimeOffset_and_reads_as_utc_DateTime: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Datetime_is_stored_as_fixed_width_utc_text: specific (design D6: ValueConverterTests stays whole in each project) [S]
- Decimal_binds_as_decimal_and_reads_at_scale: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Decimal_of_precision_28_round_trips_exactly: specific (design D6: ValueConverterTests stays whole in each project) [P]
- DeletedAt_uses_the_datetime_rule: specific (design D6: ValueConverterTests stays whole in each project) [S]
- Enum_values_are_not_trimmed_and_writes_are_unchanged: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Id_and_reference_bind_and_read_as_long: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Int_binds_as_checked_int_and_reads_from_int: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Integer_150_reads_as_150_00: specific (design D6: ValueConverterTests stays whole in each project) [S]
- Large_price_round_trips_through_a_real_column: specific (design D6: ValueConverterTests stays whole in each project) [S]
- Other_strings_keep_their_spaces: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Other_types_round_trip: specific (design D6: ValueConverterTests stays whole in each project) [S]
- Price_sort_is_numeric: specific (design D6: ValueConverterTests stays whole in each project) [S]
- Reference_converts_like_id: specific (design D6: ValueConverterTests stays whole in each project) [S]
- String_and_enum_are_text_and_enum_values_are_checked: specific (design D6: ValueConverterTests stays whole in each project) [P]
- Values_within_precision_and_scale_are_accepted: specific (design D6: ValueConverterTests stays whole in each project) [S]

## ValueFieldWriteBuilderTests

- Insert_and_update_write_part_columns: counterpart (was S only; shared from group 2)
