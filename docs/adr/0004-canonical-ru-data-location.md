---
status: accepted
date: 2026-08-13
---

# Store current Ru business data under LocalAppData

The canonical Windows location for settings, sessions, history, and activity
is `%LOCALAPPDATA%\Ru`. Migration from `~/.minigpt` must copy, validate, hash,
atomically activate, and prove readability before legacy data or credentials
are removed.

Executed 2026-08-17: the transactional migration ran with preflight recheck,
SHA-256 verification of all 22 records, store-level readability proofs, and
credential presence moved from service `mini_gpt` to `Ru`. The legacy
directory was retired to `.minigpt.migrated-2026-08-17` and temporary
compatibility code was removed.

Amendment (2026-12-10): the follow-up startup imports that 0.1.6 still carried
(provider keys under old Credential Manager accounts, and the settings, sessions
and activity JSON files from before the SQLite store) were removed. Every user
runs 0.1.6, which completed them on its first start; an upgrade from an older
build must pass through 0.1.6.
