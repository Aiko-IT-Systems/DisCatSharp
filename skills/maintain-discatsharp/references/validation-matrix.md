# Validation matrix

Choose checks from the changed behavior rather than running commands mechanically.

For library code, use the smallest relevant suite or a focused filter. Cover `net10.0` and `net11.0` where targeted and build the affected package when its public API changes. Put agent-authored regressions or diagnostic scenarios in `DisCatSharp.Tests/DisCatSharp.CopilotTests/` and ordinary feature tests in the owning test project.

| Change | Minimum validation |
| --- | --- |
| Core or shared API | Focused tests for changed behavior and the affected package build |
| Application commands | ApplicationCommands tests; trace parsing, validation, localization copies, equality, and synchronization |
| Gateway event or cache | Verify raw payload mapping. Select `SequentialHandlers` or explicitly await concurrent callbacks in tests that inspect them. |
| Configuration or hosting | Configuration/Hosting tests and copy/reconstruction paths |
| Analyzer/code fix | Analyzer package tests with positive, negative, and fix-output cases |
| DocFX site or API docs | Run `docfx DisCatSharp.Docs/docfx.json` and check affected links or search results. Retain generated changes to tracked files. The DocFX manifest determines conceptual search coverage. |
| Search index or Worker | Follow the relevant local checks in `DisCatSharp.Docs/search/README.md`. Run the .NET indexer suite for index changes and typecheck, build, and Worker tests for Worker changes. |
| Agent Skills | Check frontmatter and references. Use the Agent Skills workflow's `gh skill publish --dry-run` validation and its local install checks as applicable. |
| Release workflow | Run release helper unit tests when helpers change and `actionlint` for workflow edits. Use dry runs or fixtures for validation. |

Always finish with `git diff --check`, `git status --short`, and a focused diff review. `git diff --stat` does not include untracked files.
