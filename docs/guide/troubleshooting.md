# Troubleshooting

Find the message you see, then try the fix.

## A task will not start

| You see | What to do |
| --- | --- |
| The folder asks to be trusted again | It was moved or recreated. Trust it again. |
| `workspace_trust_required` (in scripts) | Add `--trust-workspace`, or run `ru agent trust <run-id> --approve`. |
| `full_access_confirmation_required` | Add `--confirm-full-access`, if you accept that commands run with your full access. |
| A message naming `ru agent cancel <run-id>` | Another run still owns this session. Finish or cancel it. |

## The model does not answer

| You see | What to do |
| --- | --- |
| `provider_quota_exhausted` | Your quota or credit is used up. Top up with your provider. |
| `provider_payment_required` | Fix billing with your provider. |
| `model_not_in_catalog` | Ru still tries. If it fails, pick another model with `/model`. |
| `no text arrived from the model` | Try again, or switch with `/model`. |
| No providers or models listed | Check your connection and API key, then reopen the list. |

After fixing a quota or billing problem, send a new message. Ru keeps your chat and model.

## A task ended with an internal error

Send your request again. If it keeps happening,
[report a bug](https://github.com/OniAntou/Ru-Agent/issues/new?template=bug_report.yml) and include
the error code and the `(at …)` text shown on screen.

## The terminal looks wrong

- **Only plain text:** make the window at least 80 × 24. Redirected output, `NO_COLOR` and
  `TERM=dumb` also turn on plain text.
- **Cannot paste:** the draft would exceed 1,000,000 characters. Save it to a file and attach the file.

## Updates

- **Update will not install:** finish or cancel any running task.
- **`host_version_mismatch`:** two versions of Ru are open. Close one.

## Logs

Logs are in `%LOCALAPPDATA%\Ru\logs`. They do not contain your prompts or file contents, so you can
attach the relevant lines to a bug report. For terminal display problems, set `RU_TUI_DEBUG=1` to
write an extra log to `%TEMP%\ru-tui-debug.log`.

## More

- [What the terminal UI cannot do yet](../operations/tui-known-limitations.md)
- [Logging and diagnostics](../operations/logging.md)
- [Out of quota mid-task? Switch models without surprises](../blog/model-fallback-without-surprises.md)
- [Run a coding agent on Windows with Ollama or LM Studio](../blog/local-models-ollama-lm-studio.md)
