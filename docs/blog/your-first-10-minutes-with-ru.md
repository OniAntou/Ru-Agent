---
date: 2026-12-17
updated: 2026-12-18
seo_title: "Your First 10 Minutes With a Coding Agent on Windows"
description: "Your first session with Ru Agent on Windows: connect a model, open a folder, decide whether to trust it and ask a question that changes nothing."
---

# Your first 10 minutes with a coding agent on Windows

*17 December 2026 · Ru 0.1.7 Preview*

The first time you point an AI agent at your code, the interesting question is not "can it write
code?". It is "what is it about to do, and can I see it?". This walkthrough is built around that. By
the end you will have had Ru explain part of a real project, without letting it change a single file.

> [!NOTE]
> The screenshots come from a development build of Ru, so small details may differ from 0.1.7. They
> were taken on a two-file demo project with a [scripted model](testing-an-agent-without-a-model.md),
> which is why the answer is so tidy. A real model will word things its own way.

## 1. Install and connect a model

[Download Ru](https://github.com/OniAntou/Ru-Agent/releases) and run the desktop installer. It installs
for your user only. The Preview installers are unsigned, so Windows SmartScreen may warn you.

Ru has no account and no model of its own. Open **Settings → Models & Providers** and pick one of:

- an **API key** from a provider you already use;
- **Sign in with OpenRouter**, which gets a key for you and offers some free models;
- a **local model** in [Ollama or LM Studio](local-models-ollama-lm-studio.md), if your PC can run one.

## 2. Open a folder and write a boring first prompt

Add your project as a workspace and pick a model beside the message box. Then ask for something that
needs reading but no writing:

> Find where this project handles configuration. Explain it before changing anything.

![The Ru desktop app with the todo-app workspace selected and a prompt asking where the project handles configuration](images/first-prompt.png)

This is a good first prompt for three reasons. You already know the answer, so you can tell whether
the model is bluffing. It exercises the file tools. And if anything about the setup is wrong, nothing
is damaged while you find out.

## 3. Read the trust prompt

The first time a run starts in a folder, Ru stops and asks.

![Ru asking "Trust this workspace?" and showing the full folder path, with Cancel and Approve buttons](images/trust.png)

Look at the path. It should be the project you meant, not your home folder or the root of a drive.
Trust matters because in the default **Standard** mode Ru can edit files in the workspace and run
terminal commands there without asking each time, and those commands
[run as your Windows user](why-we-removed-our-sandbox.md).

If you want a session where edits and commands are refused outright, switch to **Plan** in
**Settings → Permissions** before you send anything.

## 4. Read the answer

![Ru's answer: configuration lives in src/config.js, with a table of two environment variables and their defaults, and a note that nothing was changed](images/result.png)

Now check it against the code. Open the file it names. Are the variables right? Are the defaults
right? Five seconds of checking on the first task tells you a lot about how much to check on the
tenth.

## 5. Open the steps

The line above the answer, **Worked for 21s**, expands.

![The same answer with its steps expanded: updated the plan, listed 2 items, read config.js, updated the plan](images/steps.png)

This is the part worth building a habit around. You can see that Ru listed the folder and read
`config.js`, and that it did nothing else: no edits, no commands. When an answer looks suspicious,
this is usually where you find out why. A confident explanation of a file the agent never opened is
a guess.

## 6. Then give it something small to change

Once the read-only task looks right, ask for a change you could review in under a minute:

> Make the app exit with a clear error if `PORT` is not a number. Show me the diff and run the tests.

Small first changes are not about distrust. They teach you how this particular model behaves on this
particular codebase, which no benchmark will tell you.

## Where to go next

- [What can a coding agent do on your PC?](what-ru-can-do-on-your-pc.md), for the permission modes
- [Stop repeating yourself](teach-ru-your-project.md), for `AGENTS.md`, skills and commands
- [When the context window fills up](when-the-context-window-fills-up.md), for longer sessions
