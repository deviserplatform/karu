// Every test that uses a server creates and drops logins, schemas and tables in one shared database. SQL Server resolves names
// and creates schemas through the same catalog rows, so DDL of one test deadlocks with the queries of another when the test classes
// run in parallel (error 1205, a random victim). One test at a time keeps the catalog free of such cycles; a test that needs
// concurrency (the write gate, the first sign-in, the initialization lock) starts its own tasks.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
