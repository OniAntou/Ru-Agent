---
date: 2026-12-18
updated: 2026-12-24
seo_title: "What Is MCP? The Model Context Protocol, Explained"
description: "A plain explanation of the Model Context Protocol: what an MCP server is, what happens when a model calls one, and how to decide whether you need one at all."
---

# What is MCP, and do you actually need it?

*18 December 2026 · AI coding*

Every AI tool seems to support MCP now, and most explanations of it start with a diagram of boxes
labelled "context". Here is the version with an example.

## The problem it solves

You want your coding agent to look up a ticket in your issue tracker. The model cannot do that; it
produces text. Somebody has to write code that knows the tracker's API.

Without a standard, that code is written once for each AI app: a plugin for this editor, another for
that desktop app, a third for a CLI. With the **Model Context Protocol**, it is written once as an
*MCP server*, and any app that speaks MCP can use it.

![Diagram: without MCP, three AI apps each need their own integration with three services, nine connections. With MCP, the apps and services meet at one protocol](images/mcp-before-after.svg)

## The three words in the spec

- The **host** is the AI app you use. It is in charge of security and of asking you for consent.
- A **client** is the part of the host that holds the connection to one server.
- A **server** is the program that knows how to do something. It can be a process on your PC or a
  service on the internet.

They talk JSON-RPC. That is most of the architecture.

## What a server can offer

| | What it is | Who decides to use it | Example |
| --- | --- | --- | --- |
| **Tools** | Functions that can be called | The model | `create_issue` |
| **Resources** | Read-only data | The application | the contents of a schema file |
| **Prompts** | Ready-made templates | You | "summarize this week's incidents" |

For coding agents, tools are the part you will notice.

## One call, start to finish

![Sequence: you ask a question, the model requests the tool get_issue with id 42, the app checks permission and sends it to the MCP server, the server calls the tracker API, and the result goes back to the model as text](images/mcp-call.svg)

Two details in that picture matter more than the protocol does. The model never talks to the server
directly: it *asks*, and the app decides whether the call happens. And the result comes back as text
in the model's context, which makes it [untrusted input](prompt-injection-coding-agents.md). An issue
description written by a stranger is still written by a stranger after it has passed through MCP.

## Do you need one?

A quick test, in order:

1. **Can the agent already do it in a terminal?** If there is a good CLI, such as `gh` for GitHub or
   `psql` for Postgres, try that first. Nothing to install, and you can run the same command yourself.
2. **Is it something you do once?** Paste the information in.
3. **Is it frequent, without a decent CLI, or behind an API you do not want the agent improvising
   against?** This is where an MCP server earns its place.

And one reason not to collect them: in many apps, every connected tool's name, description and
parameters are sent to the model along with your messages. Twenty servers you use once a month are
context you pay for in every session.

## Before you install one

A local MCP server is a program you run. The official docs for their own filesystem server say it
plainly: it runs with your user account's permissions, so it can do any file operation you can do by
hand. The project's security guide lists arbitrary code execution and data exfiltration among the
risks of a malicious one.

So treat it like any other executable:

- know who publishes it, and pin the version
- read the launch command in the config before you accept it
- give it the narrowest folder and the weakest token that still works
- remove it when you stop using it

## In Ru

Ru reads MCP servers from your own `%USERPROFILE%\.ru\mcp.json`, or from a plugin whose commands you
approved. It never reads them from the project folder, so cloning a repository cannot add one. `plan`
mode refuses MCP calls. Once a server is running, Ru does not confine what it does. Details are in
[Agent tools and policy](../operations/agent-tools.md#mcp-servers).

## Read more

- [Permissions and approvals](../guide/permissions.md), what Ru asks before it acts and where approvals stop
- [Download Ru](https://github.com/OniAntou/Ru-Agent/releases), for Windows x64

## Sources

- Model Context Protocol, [Architecture](https://modelcontextprotocol.io/specification/latest/architecture)
- Model Context Protocol, [Understanding MCP servers](https://modelcontextprotocol.io/docs/learn/server-concepts)
- Model Context Protocol, [Connect to local MCP servers](https://modelcontextprotocol.io/docs/develop/connect-local-servers)
- Model Context Protocol, [Security best practices](https://modelcontextprotocol.io/docs/tutorials/security/security_best_practices)
