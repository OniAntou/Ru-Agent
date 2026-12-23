---
date: 2026-12-17
updated: 2026-12-18
seo_title: "How We Test a Coding Agent's UI Without Calling a Model"
description: "How we test a coding agent's real interface without calling an LLM: a scripted model replays fixed steps through the real app and tools, free and repeatable."
---

# How we test a coding agent's UI without calling a model

*17 December 2026 · Engineering notes*

Some bugs in an agent only exist on screen. A panel that never draws. A row that disappears when you
reopen a chat. Every unit test is green, and the product is broken.

The obvious way to catch these is to open the app and give the agent a task. But then every check
costs money, takes a minute, and does something slightly different each time, because the model
decides what happens. "Run it until it happens to call the tool I want to look at" is not a test.

So Ru has a **scripted model**.

## The idea

Replace exactly one component, the model, with a JSON file. Keep everything else real.

![Diagram: the scripted model replaces only the LLM. The desktop app, the Host that runs the agent loop, and the Broker that executes tools on real files stay the same](images/scripted-model.svg)

A script is a list of steps. Each step is some text, a tool call, or both:

```json
[
  { "text": "I'll look at the project first, without changing anything.",
    "tool": { "id": "list", "arguments": { "path": "." } } },
  { "tool": { "id": "read", "arguments": { "path": "src/config.js" } } },
  { "text": "Configuration lives in one file, `src/config.js`." }
]
```

Point an environment variable at it and start the app as usual:

```powershell
$env:RU_SCRIPTED_MODEL = "$env:TEMP\ru-script.json"
```

When the runtime asks the model for its next step, it gets the next entry in the file. A step with a
tool is executed for real, by the same code that would execute it for Claude or GPT. A step without
one ends the turn.

## What it looks like

This is the real desktop app running a five-step script against a two-file demo project:

![Ru's desktop app showing a finished run: a plan update, a directory listing, a file read and a final answer with a table, all produced from a scripted model](images/steps.png)

*Development build. The words came from the script; the directory listing and the file read really
happened.*

The activity rows, the file read, the Markdown table, the elapsed time: all of it went through the
production path. No API request was needed for any of the steps. The other screenshots in
[our walkthrough](your-first-10-minutes-with-ru.md) were made the same way.

## Two rules that keep it safe

**It fails closed.** If the variable is set but the file is missing or does not parse, the Host
refuses to start and names the variable. The tempting alternative, falling back to the real provider,
would mean a typo in a test setup quietly spends your API credit.

**It gets no special permissions.** A scripted tool call goes through the same permission checks as
one from a model. That is a safety property, and it is also the point: approval prompts and denials
are some of the most important screens to test, and they only appear if the checks are real.

## What it is good for

- reproducing a UI bug from a report, then keeping the script as the regression case
- looking at states that are rare with a real model, such as a denied call
- checking that a conversation still renders after restarting the app
- taking screenshots for documentation

## What it cannot tell you

A scripted run proves that **if** the model asks for X, Ru does the right thing. It says nothing about
whether a model **will** ask for X. Prompt quality, tool descriptions, provider quirks, streaming and
token accounting all still need real endpoints.

That split turns out to be useful on its own. When something goes wrong in a live session, "can I
reproduce it with a script?" tells you quickly whether you are looking at a bug in the harness or a
decision by the model.

## Read more

- [Driving Ru without a provider](../operations/scripted-model.md), the reference
- [Architecture](../architecture.md), for what the Host and the Broker each own
