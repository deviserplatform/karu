---
name: karu-apply-delegated
description: Implement an approved OpenSpec change by delegating its task groups to subagents in isolated worktrees, then merge, test and tick tasks.md.
---

# Delegated apply

Input: a change name under openspec/changes/<change>/.

1. Run `openspec validate <change>`. Stop and report on any error.
2. Read proposal.md, design.md, the delta specs and tasks.md.
3. Plan waves: a wave holds every task group whose dependencies are done.
4. For each wave, call delegate_task with one task per group:
   - goal: "Implement task group <n> of OpenSpec change <change>"
   - context: the repository path; the change folder path; the group's task
     text verbatim; the files it touches; its test command; and these rules:
     read proposal.md, design.md and the relevant specs before editing;
     follow AGENTS.md; never edit files under openspec/; run the test
     command until it passes; commit with the message "<change>: group <n>".
   - output_schema: an object with group (integer), tests_passed (boolean),
     files_changed (array of strings) and notes (string); require group
     and tests_passed.
5. When the wave returns, check each result:
   - tests_passed false, schema_valid false or no commits on the worktree
     branch: re-dispatch that group once with the failure output in context,
     or fix it yourself if the fix is a few lines.
   - otherwise merge its worktree branch into the change branch, in group order,
     resolving conflicts yourself.
6. After each wave, run the full build and test commands from AGENTS.md.
   Do not start the next wave while anything is red.
7. Tick the finished tasks in tasks.md and commit.
8. After the last wave, run /openspec-verify-change <change> and report the
   result, every re-dispatch and anything you fixed yourself.