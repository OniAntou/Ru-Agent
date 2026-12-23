# Install Ru

Ru runs on 64-bit Windows 10 or newer (build 17763+). There are two versions: the **desktop app** and
the **terminal UI** (CLI). Install either one, or both.

> [!IMPORTANT]
> Ru is still a Preview and its installers are not signed, so Windows may warn you before running
> them.

## Desktop app

1. Download `Ru-Desktop-VERSION-win-x64-Setup.exe` from the
   [Releases page](https://github.com/OniAntou/Ru-Agent/releases).
2. Run it. You do not need administrator rights.
3. Open **Ru Agent** from the Start menu.

## Terminal UI

1. Open Command Prompt or PowerShell.
2. Run:

    ```cmd
    powershell -NoProfile -ExecutionPolicy Bypass -Command "& ([scriptblock]::Create((irm 'https://raw.githubusercontent.com/OniAntou/Ru-Agent/dev/scripts/install.ps1'))) -Channel Preview"
    ```

3. Open a new terminal and type `ru`.

The script downloads Ru, checks that the file is intact, installs it and adds `ru` to your `PATH`.

Want to read the script first?

```powershell
Invoke-WebRequest https://raw.githubusercontent.com/OniAntou/Ru-Agent/dev/scripts/install.ps1 -OutFile .\install.ps1
# Inspect install.ps1 before running it.
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -Channel Preview
```

You can also download the CLI installer or a portable ZIP from the Releases page. If `ru` opens the
wrong copy, `where.exe ru` shows which one is running.

## Update

**Desktop:** open **Settings → About → Updates**, choose **Preview**, then **Check for updates**. Ru
also checks on its own, but never installs without you.

**Terminal:**

```text
ru update --check
ru update --channel preview
ru update --yes
```

Finish or cancel any running task before updating.

## Uninstall

For the CLI, close other CLI windows, run `ru uninstall` and follow the steps.

Your chats, settings and API keys stay on your PC when you update or uninstall. They live in
`%LOCALAPPDATA%\Ru` and Windows Credential Manager.

## Next

[Connect a provider and run your first task](first-task.md).

Running a model on your own PC instead? [Use a coding agent on Windows with Ollama or LM Studio](../blog/local-models-ollama-lm-studio.md).
