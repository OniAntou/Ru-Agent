<div align="center">

<img src="docs/assets/wordmark-clean.svg" width="394" alt="ru agent" />

[![Windows x64](https://img.shields.io/badge/Windows-x64-0078D4?style=flat-square)](#quick-start) [![C# / .NET](https://img.shields.io/badge/C%23-.NET%2010-512BD4?style=flat-square)](CONTRIBUTING.md) [![CI](https://github.com/OniAntou/Ru-Agent/actions/workflows/ci.yml/badge.svg?branch=dev)](https://github.com/OniAntou/Ru-Agent/actions/workflows/ci.yml) [![MIT](https://img.shields.io/badge/License-MIT-00a85a?style=flat-square)](LICENSE)

[**Get started**](#quick-start) · [**Terminal guide**](backend-dotnet/RuAgent.Cli/README.md) · [**Discuss**](https://github.com/OniAntou/Ru-Agent/discussions) · [**Contribute**](CONTRIBUTING.md)

</div>

# Ru Agent

**A coding agent built for Windows. Pick your AI provider, add your API key, and work from a desktop
app or your terminal.**

Describe a change. Ru reads your project, edits files, runs commands and shows you each step. Your
project and chats stay on your PC; your prompts and the results Ru collects go to the provider you
choose.

> **Early development.** Ru is a Preview, so expect rough edges. Bug reports help a lot.

## Why Ru?

| | What you get |
| --- | --- |
| **A real Windows app** | Chat, file changes and a built-in terminal in one window. |
| **A terminal version** | Full-screen chat with history and slash commands. |
| **Your provider and keys** | No Ru account. Windows stores your API keys safely. |
| **Work you can follow** | See what Ru reads, edits and runs. |
| **Reusable workflows** | Teach Ru your project's rules once. |

Ru runs on your PC, but the AI model usually does not: you need a provider, or a local model server
such as Ollama.

## Install

**Desktop app:** download the installer from the
[Releases page](https://github.com/OniAntou/Ru-Agent/releases/tag/v0.1.7-preview.1).

**Terminal:** run this in Command Prompt, then open a new terminal and type `ru`:

```cmd
powershell -NoProfile -ExecutionPolicy Bypass -Command "& ([scriptblock]::Create((irm 'https://raw.githubusercontent.com/OniAntou/Ru-Agent/dev/scripts/install.ps1'))) -Channel Preview"
```

The installers are not signed yet, so Windows may warn you. More in [Install Ru](docs/guide/install.md).

## Quick start

1. Open Ru and add your provider and API key in **Settings**.
2. Open your project folder and choose whether to trust it.
3. Ask for something small:

    > Find where this project handles configuration. Explain it before changing anything.

See [Run your first task](docs/guide/first-task.md) for the full walkthrough.

### Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Git, then run:

```powershell
git clone https://github.com/OniAntou/Ru-Agent.git
cd Ru-Agent
.\build.bat
.\start_dev.bat
```

See the [contributor guide](CONTRIBUTING.md#development-environment) for details.

## You choose the permissions

| Mode | What Ru may do |
| --- | --- |
| `plan` | Read and plan only. |
| `standard` | Work in your project; asks before going beyond it. |
| `full_access` | Do anything without asking. |

**Commands Ru runs have the same access as your Windows user. There is no sandbox**, so even in
`standard` a command can reach outside your project. See
[Permissions](docs/guide/permissions.md).

## Help build Ru

Use Ru on a small project and tell us what worked or broke. A short reproduction
helps us improve the next version.

- [Report a bug](https://github.com/OniAntou/Ru-Agent/issues/new?template=bug_report.yml): include the surface, commit/version and reproduction steps.
- [Suggest a feature](https://github.com/OniAntou/Ru-Agent/issues/new?template=feature_request.yml): describe the workflow you want to improve.
- [Start a discussion](https://github.com/OniAntou/Ru-Agent/discussions): share a use case, ask a question or compare workflows.
- [Contribute code or docs](CONTRIBUTING.md): keep changes scoped and verify the behavior you touched.

If Ru is useful to you, a star helps other developers discover the project.
Security reports belong in [private advisories](SECURITY.md), not public issues.

## Documentation

| Start here | Go deeper |
| --- | --- |
| [Install Ru](docs/guide/install.md) | [Documentation index](docs/README.md) |
| [Your first task](docs/guide/first-task.md) | [Architecture](docs/architecture.md) |
| [Terminal UI guide](docs/guide/terminal-ui.md) | [Tool policy](docs/operations/agent-tools.md) |
| [Troubleshooting](docs/guide/troubleshooting.md) | [Domain language](CONTEXT.md) |
| [Updates and release channels](docs/operations/distribution-and-updates.md) | [Verification evidence](docs/operations/verification.md) |
| [Contributing](CONTRIBUTING.md) | [Security policy](SECURITY.md) |

## License

[MIT](LICENSE). Use, modify and distribute Ru, including commercially, while
keeping the license notice.
