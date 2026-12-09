---
title: Ru Agent
description: A native Windows coding agent that reads your project, edits files and runs your checks while you watch every step. Your model, your keys, no account.
template: home.html
hide:
  - navigation
  - toc
---

<section class="hero" aria-labelledby="hero-title">
<div class="hero__copy">
<p class="hero__kicker"><span class="dot" aria-hidden="true"></span> Preview &middot; Windows x64 &middot; MIT</p>
<h1 id="hero-title" class="hero__title">The coding agent that lives <em>on your desktop.</em></h1>
<p class="hero__lede">A native Windows app that reads your project, edits files and runs your checks while you watch every step. Your model, your API key, no account.</p>
<div class="hero__actions">
<a class="btn btn--go" href="https://github.com/OniAntou/Ru-Agent/releases">Download for Windows</a>
<a class="hero__alt" href="#install">or install the CLI</a>
</div>
</div>
<div class="window window--hero ra-host" data-ru-app="live">
<noscript><img src="_manual/shots/desktop-steps.png" width="1584" height="992" alt="The Ru desktop app working on a task."></noscript>
</div>
<p class="hero__demo">Try it: type a prompt, press New Chat, open another session, fold the panels. It is a scripted demo, so nothing runs.</p>
</section>

<section class="facts" aria-label="At a glance">
<dl>
<div><dt>Native Windows app</dt><dd>WinUI 3 on Windows x64, plus a full-screen terminal UI.</dd></div>
<div><dt>Your model, your key</dt><dd>Keys live in Windows Credential Manager. No Ru account.</dd></div>
<div><dt>You set the limits</dt><dd>Three permission modes, workspace trust and per-action approvals.</dd></div>
<div><dt>Open source</dt><dd>MIT licence. Preview builds, unsigned, from GitHub releases.</dd></div>
</dl>
</section>

<section class="replay" aria-labelledby="replay-title">
<h2 id="replay-title" class="visually-hidden">One real task, start to finish</h2>
<div class="replay__stage">
<figure class="window window--stage">
<div class="ra-host" data-ru-app="play" role="img" aria-label="The Ru desktop app replaying a real run: the prompt is typed and sent, steps stream into the activity feed, and the finished, checked reply lands."></div>
<div class="replay__progress" aria-hidden="true"><span></span></div>
</figure>
</div>
<ol class="replay__steps">
<li class="beat" id="ask" data-phase="0">
<p class="beat__label">Ask</p>
<h3>Say what you want, in plain words.</h3>
<p>Open a project folder, type the change and press Enter. The model is the one you picked from your own provider: OpenAI, Anthropic, any Models.dev provider such as OpenRouter or OpenCode, or an OpenAI-compatible endpoint you run yourself.</p>
</li>
<li class="beat" id="watch" data-phase="1">
<p class="beat__label">Watch</p>
<h3>Every step happens in the open.</h3>
<p>Ru reads the files it needs, makes the edit, writes a scratch check and runs it. Each read, edit and command lands in the activity feed as it happens, under the permission mode you chose for the session.</p>
</li>
<li class="beat" id="done" data-phase="2">
<p class="beat__label">Done</p>
<h3>Finished, checked, and accounted for.</h3>
<p>The reply says what changed and how it was verified, the edited files are listed under the turn, and the session panel keeps the totals. You review the work, not a wall of text.</p>
</li>
<li class="replay__caption">Rebuilt in HTML to match the current desktop app. The prompt, steps and reply are from a real Ru 0.1.3 Preview run on a demo project, sped up; the real task took about a minute.</li>
</ol>
</section>

<section class="features" aria-labelledby="features-title">
<h2 id="features-title" class="band-title">What it does while you watch.</h2>

<article class="feature">
<div class="feature__text">
<h3>It asks before it goes beyond the mode.</h3>
<p>Outside what the session&rsquo;s permission mode allows, Ru stops and shows the exact command and why it needs approval. Allow it once, allow the folder for the session, always allow that action as a project rule, or deny.</p>
<p><a href="docs/guide/permissions/">Permissions and approvals</a></p>
</div>
<div data-cover="approval" class="approval">
<div class="shot" role="img" aria-label="An approval prompt in the Ru desktop app: Permission required, this terminal command needs network access, the command pip install pytest, and the buttons Allow, Always allow and Deny.">
<div class="appr">
<div class="appr__head"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M8 2.2 14.3 13H1.7z"/><path d="M8 6.4v3.2M8 11.3v.1"/></svg><b>Permission required</b></div>
<p>This terminal command needs network access.</p>
<div class="appr__cmd"><span>$</span><code>pip install pytest</code></div>
<div class="appr__btns"><span class="appr__go"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="m3.5 8.5 3 3 6-7"/></svg>Allow (remember for session)</span><span class="appr__alt">Always allow</span><span class="appr__alt">Deny</span></div>
</div>
</div>
</div>
</article>

<article class="feature">
<div class="feature__text">
<h3>Every change is listed, and you can open it.</h3>
<p>When a turn edits files, the reply ends with the files it changed and their line counts. <em>View changes</em> opens the diff in the side panel, next to the session&rsquo;s background tasks and subagents.</p>
</div>
<div class="shot" role="img" aria-label="The turn summary card in the Ru desktop app: Edited 2 files, with a View changes link and the two file names.">
<div class="ra-files">
<div class="ra-files-h"><b>Edited 2 files</b><span class="ra-add">+58</span><span class="ra-chip">View changes &rsaquo;</span></div>
<div class="ra-frow"><span class="ra-mono">sanitize.py</span></div>
<div class="ra-frow"><span class="ra-mono">_scratch_check.py</span><span class="ra-add">+58</span></div>
</div>
</div>
</article>

<article class="feature">
<div class="feature__text">
<h3>Rewind a turn, and its files with it.</h3>
<p>Hover a message and press Rewind to go back to that point. Ru can also put back the files the rewound turns changed, but only those that still hold what the agent left, and it names every file it skips.</p>
</div>
<div class="shot" role="img" aria-label="A user message in the Ru desktop app with its hover actions: the sent time, Rewind and Copy.">
<div class="bubble">Find where this project handles configuration. Explain it before changing anything.</div>
<div class="acts"><span>22:54</span><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M3.5 6.5h6a3 3 0 0 1 0 6H6"/><path d="M6 4 3.5 6.5 6 9"/></svg><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M5.5 5.5h7v8h-7z"/><path d="M3.5 10.5v-8h7"/></svg></div>
</div>
</article>

<article class="feature">
<div class="feature__text">
<h3>Split the work, keep one conversation.</h3>
<p>Ask the main agent to hand part of a task to a subagent. It works in a private copy of your project, and its edits reach your project only when the main agent applies them through guarded edits. Under the Plan mode it is read-only.</p>
<p><a href="docs/guide/subagents/">Subagents</a></p>
</div>
<div class="shot" role="img" aria-label="A message asking Ru to use a subagent to check parser.cs for boundary errors and summarize what it found.">
<div class="bubble">Use a subagent to check <code>parser.cs</code> for boundary errors, then summarize what it found.</div>
</div>
</article>

<article class="feature">
<div class="feature__text">
<h3>Teach it once, in plain files.</h3>
<p>Conventions go in <code>AGENTS.md</code>, repeatable workflows in a <code>SKILL.md</code> folder. Ru reads them so you do not repeat yourself, and none of them can grant it permission.</p>
<p><a href="docs/guide/teach-ru/">Teach Ru your project</a></p>
</div>
<div class="shot shot--light" role="img" aria-label="Where Ru reads instructions from: your user file, the project files, and a hidden folder in the project.">
<table class="files">
<thead><tr><th scope="col">File</th><th scope="col">Scope</th></tr></thead>
<tbody>
<tr><td><code>~/.ru/AGENTS.md</code></td><td>Your preferences in every project</td></tr>
<tr><td><code>AGENTS.md</code>, <code>CONTEXT.md</code></td><td>This project</td></tr>
<tr><td><code>.ru/AGENTS.md</code></td><td>This project, out of the top level</td></tr>
<tr><td><code>SKILL.md</code></td><td>A workflow you repeat</td></tr>
</tbody>
</table>
</div>
</article>
</section>

<section class="bench" aria-labelledby="bench-title">
<div class="bench__head">
<h2 id="bench-title" class="band-title">Light on your machine.</h2>
<p class="bench__lede">Ru&rsquo;s terminal app has the smallest install of the four by a wide margin and idles in as little memory as the leanest of them, measured side by side on one Windows laptop.</p>
</div>
<div class="bench__charts">
<figure class="bench__chart" aria-labelledby="bench-disk">
<figcaption id="bench-disk"><span class="bench__metric">Install size</span><span class="bench__unit">MB on disk, lower is lighter</span></figcaption>
<ol class="bench__rows">
<li class="is-ru" style="--v:.332" title="Ru: 163 MB, terminal app and Host"><span class="bench__name">Ru</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">163</span></li>
<li style="--v:.569" title="Claude Code: 280 MB"><span class="bench__name">Claude Code</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">280</span></li>
<li style="--v:.875" title="Codex: 430 MB, plus Node.js"><span class="bench__name">Codex</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">430</span></li>
<li style="--v:1" title="OpenCode: 491 MB"><span class="bench__name">OpenCode</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">491</span></li>
</ol>
</figure>
<figure class="bench__chart" aria-labelledby="bench-ram">
<figcaption id="bench-ram"><span class="bench__metric">Memory while idle</span><span class="bench__unit">MB in use, lower is lighter</span></figcaption>
<ol class="bench__rows">
<li class="is-ru" style="--v:.395" title="Ru: 119 MB"><span class="bench__name">Ru</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">119</span></li>
<li style="--v:.551" title="Claude Code: 166 MB"><span class="bench__name">Claude Code</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">166</span></li>
<li style="--v:.429" title="Codex: 129 MB"><span class="bench__name">Codex</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">129</span></li>
<li style="--v:1" title="OpenCode: 301 MB"><span class="bench__name">OpenCode</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">301</span></li>
</ol>
</figure>
<figure class="bench__chart" aria-labelledby="bench-start">
<figcaption id="bench-start"><span class="bench__metric">Time to the input box</span><span class="bench__unit">seconds from launch, lower is faster</span></figcaption>
<ol class="bench__rows">
<li class="is-ru" style="--v:.241" title="Ru: 1.7 s"><span class="bench__name">Ru</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">1.7</span></li>
<li style="--v:.179" title="Claude Code: 1.3 s"><span class="bench__name">Claude Code</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">1.3</span></li>
<li style="--v:.084" title="Codex: 0.6 s"><span class="bench__name">Codex</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">0.6</span></li>
<li style="--v:1" title="OpenCode: 7.0 s"><span class="bench__name">OpenCode</span><span class="bench__track"><span class="bench__fill"></span></span><span class="bench__val">7.0</span></li>
</ol>
</figure>
</div>
<p class="bench__idle">Left alone, all four sit near idle: between 1 and 3% of one CPU core.</p>
<details class="bench__table">
<summary>See every number</summary>
<table>
<thead><tr><th scope="col">Agent</th><th scope="col">Version</th><th scope="col">Install (MB)</th><th scope="col">Idle memory (MB)</th><th scope="col">Input box (s)</th><th scope="col">CPU to start (s)</th><th scope="col">Idle CPU (% of a core)</th></tr></thead>
<tbody>
<tr><th scope="row">Ru</th><td>0.1.3 Preview + fixes, terminal app</td><td>163</td><td>119</td><td>1.70</td><td>1.45</td><td>2.5</td></tr>
<tr><th scope="row">Claude Code</th><td>2.1.304</td><td>280</td><td>166</td><td>1.26</td><td>1.25</td><td>1.2</td></tr>
<tr><th scope="row">Codex</th><td>0.160.0</td><td>430</td><td>129</td><td>0.59</td><td>0.59</td><td>2.5</td></tr>
<tr><th scope="row">OpenCode</th><td>2.3.0</td><td>491</td><td>301</td><td>7.04</td><td>2.98</td><td>1.6</td></tr>
</tbody>
</table>
</details>
<p class="bench__note">Measured on 18 November 2026 on an Intel Core i7-13620H with 16 GB of RAM running Windows 11: median of five launches each, after one warm-up launch, in a fresh two-file project with no prompt sent. Ru is its terminal app from the current development build, which stops the welcome animation after ten seconds untouched; the released 0.1.3 Preview keeps about 10% of one core busy instead. Install counts the files each install puts on disk: for Ru, the terminal app and the Host it bundles; Node.js, which Codex also needs, is not counted. Memory is the private working set of every process the agent starts, 15 seconds after its input box appears. MB here means 1,048,576 bytes. Time to the input box runs from launch until the box is drawn.</p>
</section>

<section class="native" aria-labelledby="native-title">
<h2 id="native-title" class="band-title">Built for Windows. <span>Not ported to it.</span></h2>
<dl class="native__list">
<div><dt>A native WinUI 3 interface</dt><dd>A real Windows app with the system's own controls, keyboard, theme and window behaviour. Not an Electron shell around a web page.</dd></div>
<div><dt>Keys in Credential Manager</dt><dd>Your API keys are stored by Windows, not in a config file. No Ru account and no hosted Ru service between you and your provider.</dd></div>
<div><dt>A terminal that knows PowerShell</dt><dd>Commands run as you, in your workspace, with output streamed into the conversation and long jobs moved to the background.</dd></div>
<div><dt>Your history stays home</dt><dd>Sessions, run history and workspace state live on your machine. Prompts and tool results go to the provider you select; web search and fetch make their own requests when you use them.</dd></div>
</dl>
</section>

<section class="providers" aria-labelledby="providers-title">
<h2 id="providers-title" class="band-title">Bring the model you already use.</h2>
<p class="providers__lede">Ru has no model of its own. Pick a provider in Settings, add your key, and choose a model beside the message box.</p>
<ul class="providers__list">
<li><b>OpenAI</b><span>API key</span></li>
<li><b>Anthropic</b><span>API key</span></li>
<li><b>ChatGPT plan</b><span>Sign in with ChatGPT</span></li>
<li><b>Models.dev catalog</b><span>OpenRouter, OpenCode and the rest</span></li>
<li><b>Custom endpoint</b><span>Any OpenAI-compatible server, keyless works</span></li>
</ul>
<p class="providers__note">Ru never switches provider, model, key or reasoning effort on its own. If a request fails, the run ends with a named error.</p>
</section>

<section class="modes" aria-labelledby="modes-title">
<h2 id="modes-title" class="band-title">You decide how far it reaches.</h2>
<p class="modes__lede">Every session runs under a permission mode. Workspace trust and explicit approvals sit on top; instructions and skills guide Ru but never grant it more.</p>
<div data-cover="modes">
<ol class="modes__dial">
<li><code>plan</code><p>Explore the project and plan the change with read-only tools.</p></li>
<li class="is-default"><code>standard</code><p>Work in the workspace. Requests beyond the standard policy can ask you first.</p></li>
<li><code>full_access</code><p>Broader tool access for work you trust, including paths outside the workspace.</p></li>
</ol>
</div>
<p class="limits"><strong>Know the limits.</strong> Terminal commands run as your Windows user without an OS filesystem or network sandbox, in every mode that allows them. Ru is a Preview and its installers are unsigned. <a href="docs/operations/agent-tools/">Read the tool policy</a>.</p>
</section>

<section class="terminal" aria-labelledby="terminal-title">
<div class="terminal__copy">
<h2 id="terminal-title" class="band-title">Prefer the terminal? <span>It is there too.</span></h2>
<p>The same agent runs as a full-screen terminal UI: <code>ru</code> opens it, with session history, model selection, slash commands, subagents and a multiline composer. A stdio RPC bridge and a TypeScript SDK let you script it.</p>
<a class="btn btn--line" href="backend-dotnet/RuAgent.Cli/">Terminal guide</a>
</div>
<figure class="window window--term">
<div class="term__bar" aria-hidden="true"><span>ru</span></div>
<pre class="term__body"><code>&gt; Delegate a subagent (agent_spawn) to review a.py for bugs, wait for it with agent_wait, then summarize in two lines.
<span class="t-dim">◐</span> subagent agent·893a67 started
<span class="t-ok">✓</span> subagent agent·893a67 finished  ·  /subagents agent_893a67bd803a12f38d96893f39197927 result</code></pre>
<figcaption>Subagent lines from a real terminal session.</figcaption>
</figure>
</section>

<section class="steps" aria-labelledby="steps-title">
<h2 id="steps-title" class="band-title">From download to first task.</h2>
<ol class="steps__list">
<li><h3>Install</h3><p>Run the Desktop installer, or the one-line CLI install below. The .NET SDK is only needed to build from source.</p><a href="docs/guide/install/">Install Ru</a></li>
<li><h3>Connect a provider</h3><p>Settings &rsaquo; Models &amp; Providers: pick the provider, paste the key, test the connection.</p><a href="docs/guide/first-task/">Connect a provider</a></li>
<li><h3>Open a project and ask</h3><p>Open a folder, review the workspace trust prompt, and start small: ask Ru to explain how the project handles configuration before changing anything.</p><a href="docs/guide/first-task/">Run your first task</a></li>
</ol>
</section>

<section class="install" id="install" aria-labelledby="install-title">
<h2 id="install-title" class="band-title">Get Ru on your machine.</h2>
<div class="install__grid">
<div class="install__card install__card--main">
<p class="install__label">Desktop app</p>
<h3>Download the installer</h3>
<p>Per-user Windows x64 installer with its own backend. No .NET install needed; updates from Settings, About.</p>
<p class="install__note">Preview build. The installer is unsigned, so Windows may warn before it runs.</p>
<a class="btn btn--go" href="https://github.com/OniAntou/Ru-Agent/releases">Open releases</a>
</div>
<div class="install__card">
<p class="install__label">Command line</p>
<h3>One command in Command Prompt</h3>
<pre class="install__cmd"><code>powershell -NoProfile -ExecutionPolicy Bypass -Command "&amp; ([scriptblock]::Create((irm 'https://raw.githubusercontent.com/OniAntou/Ru-Agent/dev/scripts/install.ps1'))) -Channel Preview"</code></pre>
<button class="copy" type="button" data-copy=".install__cmd code">Copy command</button>
<p class="install__after">Then open a new terminal and run <code>ru</code>.</p>
</div>
</div>
<p class="install__next">First time? <a href="docs/guide/install/">Install</a>, <a href="docs/guide/first-task/">connect a provider and run your first task</a>, then read <a href="docs/guide/permissions/">permissions and approvals</a>. Building from source: <a href="overview/#quick-start">Quick start</a>.</p>
</section>

<section class="faq" aria-labelledby="faq-title">
<h2 id="faq-title" class="band-title">Questions people ask first.</h2>
<div class="faq__list">
<details><summary>Where does my code go?</summary><p>Your project and conversation storage stay on your machine. Prompts and tool results go to the provider you select, and web search and fetch make their own requests when you use them. Ru runs no hosted service in between.</p></details>
<details><summary>Do commands run in a sandbox?</summary><p>No. Terminal commands run as your Windows user, without an operating-system filesystem or network sandbox, in every mode that allows them. Use the Plan mode when commands must not run.</p></details>
<details><summary>Why does Windows warn about the installer?</summary><p>Ru is a Preview and its installers are unsigned, so Windows may warn before they run.</p></details>
<details><summary>Do I need an account, or a local model?</summary><p>No Ru account. You bring your own key or sign in with your ChatGPT plan. Local-first here means your project and history stay local; it does not mean offline inference or a bundled model.</p></details>
<details><summary>Will it quietly switch models if a request fails?</summary><p>No. Provider, model, key and reasoning effort stay as you set them for the whole run, and a failure ends the run with a named error.</p></details>
</div>
</section>

<section class="closer" aria-labelledby="closer-title">
<div class="closer__inner">
<h2 id="closer-title" class="closer__title">Your next change, done on your desktop.</h2>
<p class="closer__lede">Download Ru, point it at a project and watch the work happen.</p>
<div class="closer__actions">
<a class="btn btn--ink" href="https://github.com/OniAntou/Ru-Agent/releases">Download for Windows</a>
<a class="closer__alt" href="#install">or install the CLI</a>
</div>
</div>
</section>
