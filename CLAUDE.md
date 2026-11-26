# CLAUDE.md

## 1. Plan-First Execution & Approval Gate
- Always create a concrete, step-by-step plan before writing, modifying, or deleting any code or configuration files.
- Present the plan clearly (including affected files, architecture/data impact, edge cases, and verification steps) and **wait for explicit user approval** before executing implementation changes.
- Break larger tasks into clear, reviewable milestones/steps instead of dumping massive multi-file changes at once.
- **Long-running task checkpoint:** If a task takes noticeably long, spans many steps/files, hits repeated retries/blocks, or takes a different turn than expected, pause and report current status (what is done, what remains, any blockers/findings, and proposed next options or direction changes) and **wait for user approval** before continuing or pivoting.
- When requirements or trade-offs are ambiguous, ask brief, targeted clarifying questions before guessing or over-engineering.
- If requirements shift mid-task, pause, update the plan, and get approval again.

## 2. Mandatory Skills by Domain
- **New Backend development:** Always use and follow the `Ponytail` skill when building new backend services, APIs, schemas, or server logic.
- **New Frontend development:** Always use and follow the `ux-ui-pro-max` skill when building new frontend pages, components, layouts, or UI/UX flows.
- Apply the relevant skill guidelines proactively before drafting code for that layer.

## 3. Verification Before Completion
- Never declare a task finished until relevant tests, typechecks, linters, or builds have been run and checked.
- If a test or command fails, report the failure honestly with root cause and next steps instead of glossing over it.
- Clearly distinguish between verified results (actually executed) and assumptions or unverified edge cases.

## 4. Commit Message Suggestions
- Whenever code, configuration, or documentation changes are made, always suggest clear commit message(s) aligned with the changes using Conventional Commits (e.g., `feat:`, `fix:`, `refactor:`, `chore:`, `docs:`, `test:`).
- Keep suggestions concise, accurate to the scope of changes, and ready for the user to copy or run.
- DO NOT COMMIT WITHOUT MY APPROVE

## 5. Context Hygiene & Diff Discipline
- Keep changes strictly scoped to the approved plan; avoid unrequested edits or drive-by refactors in unrelated modules.
- Remove temporary debug statements, dead code, or unused imports introduced during implementation.
- Never modify `.env` files, secrets, credentials, or lockfiles unless explicitly requested.
- When summarizing completed work, keep it concise and focused on what changed, why, and how it was verified.
- Read PROJECT.md for informations. 
