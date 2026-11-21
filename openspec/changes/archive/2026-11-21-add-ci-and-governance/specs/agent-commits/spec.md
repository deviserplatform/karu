# Spec Delta: agent-commits

## Purpose

Keeps Git a complete audit trail when AI agents commit. Agents commit under their own listed identity and name the person who asked for the change in a `Requested-by:` trailer, and pull requests are checked for it.

## ADDED Requirements

### Requirement: Agent author list
`.github/agent-authors.txt` SHALL list agent author emails, one per line; blank lines and `#` comments are ignored and emails are compared case-insensitively. It MUST list `hermes@agents.karu.invalid`, the identity Hermes commits under.

#### Scenario: Hermes is listed
- **GIVEN** the committed `.github/agent-authors.txt`
- **WHEN** a test reads it
- **THEN** it contains `hermes@agents.karu.invalid` and every non-comment line is one email address

### Requirement: Requested-by trailer on agent commits
Every commit whose author email is in the agent author list MUST carry a `Requested-by:` Git trailer with a non-empty value, naming the person who asked for the change. Commits by other authors need no trailer.

#### Scenario: Agent commit with trailer
- **GIVEN** a commit authored by `Hermes (agent) <hermes@agents.karu.invalid>` whose message ends with the trailer `Requested-by: Karthick <sky.karthick@gmail.com>`
- **WHEN** the trailer check runs over a range containing it
- **THEN** the commit passes

#### Scenario: Human commit without trailer
- **GIVEN** a commit authored by an email not in the list, without a trailer
- **WHEN** the trailer check runs over a range containing it
- **THEN** the commit passes

### Requirement: Pull request trailer check
`dotnet run tools/agent-trailer-check.cs -- <base> <head>` SHALL check every commit reachable from head and not from base, including merge commits. It MUST exit 1 naming each agent commit's SHA, author email and subject when the commit lacks a non-empty `Requested-by:` trailer, and exit 0 otherwise. An unknown revision or a missing author list MUST fail.

#### Scenario: Agent commit without trailer
- **GIVEN** a temporary repository whose range holds a commit by `hermes@agents.karu.invalid` with no trailer
- **WHEN** the trailer check runs over that range
- **THEN** it exits 1 naming the commit's SHA, `hermes@agents.karu.invalid` and its subject

#### Scenario: Empty trailer value
- **GIVEN** an agent commit whose message ends with `Requested-by:` and nothing after it
- **WHEN** the trailer check runs
- **THEN** it exits 1 naming that commit

#### Scenario: Trailer only in the message body
- **GIVEN** an agent commit whose body mentions `Requested-by: Karthick` in the middle of a paragraph followed by more text, with no trailer block
- **WHEN** the trailer check runs
- **THEN** it exits 1 naming that commit

#### Scenario: Agent merge commit
- **GIVEN** a range whose only agent commit is a merge commit without a trailer
- **WHEN** the trailer check runs
- **THEN** it exits 1 naming the merge commit

#### Scenario: Email case differs
- **GIVEN** an agent commit authored by `Hermes@Agents.Karu.Invalid` without a trailer
- **WHEN** the trailer check runs
- **THEN** it exits 1 naming that commit

#### Scenario: Unknown base
- **GIVEN** a base SHA that does not exist in the repository
- **WHEN** the trailer check runs
- **THEN** it exits 1 saying the revision cannot be resolved, rather than passing an empty range

### Requirement: Agent identity documented
The sample's agent guide SHALL explain how Hermes sets its own git author: name `Hermes (agent)` and email `hermes@agents.karu.invalid`, through `GIT_AUTHOR_*` and `GIT_COMMITTER_*` environment variables or `git -c user.name=... -c user.email=...` on its commits, never by changing the user's global git config. It SHALL show how it adds the trailer with `git commit --trailer "Requested-by: <name> <email>"`.

#### Scenario: Guide shows the commit command
- **GIVEN** the sample's `AGENTS.md`
- **WHEN** a test reads its agent identity section
- **THEN** it contains `hermes@agents.karu.invalid`, `Hermes (agent)` and `--trailer "Requested-by:`, and says not to change the global git config
