/*
 * A faithful HTML rebuild of the Ru desktop window (dark theme tokens from gui-winui3/App.xaml), driven
 * by the content of one real run on a demo project: the prompt, the activity feed and the final reply.
 * It renders crisp at any size and can play the run: the prompt is typed and sent, steps stream into the
 * feed, the counters move, the feed folds into "Worked" and the reply lands.
 *
 *   RuApp.mount(element, { mode: "final" })        a still of the finished run (the hero)
 *   RuApp.mount(element, { mode: "play", onPhase }) the run as a loop; returns { play, pause, seek, at }
 *   RuApp.mount(element, { mode: "live" })         a scripted, clickable copy: sessions, New Chat, panels, a
 *                                                  composer that answers with one fixed reply. Nothing runs.
 */
(function () {
  "use strict";

  var PROMPT =
    "Implement sanitize(value) in src/sanitize.py so our structured logs never leak secrets. Redact the values " +
    "of password, secret, token, api_key and access_token keys (case-insensitive, ignore surrounding spaces) " +
    "with \"[REDACTED]\". Recurse through nested dicts, lists and tuples, keep keys, order, tuple shape and " +
    "scalar types, and never mutate the input. Verify it with a quick scratch check, then remove the scratch file.";

  // The activity feed of the run, in order. Kinds: think, say, find, list, read, edit, write, run, delete.
  var STEPS = [
    { k: "think", t: "Thought", d: "6.4s" },
    { k: "say", t: "I'll inspect the workspace and target file first." },
    { k: "find", t: "Found files", d: "1 item" },
    { k: "list", t: "Listed", d: "3 items" },
    { k: "think", t: "Thought", d: "3.3s" },
    { k: "read", t: "Read", d: "sanitize.py" },
    { k: "read", t: "Read", d: "README.md" },
    { k: "think", t: "Thought", d: "17.9s" },
    { k: "say", t: "Now I'll implement the function with recursive redaction." },
    { k: "edit", t: "Edited", d: "sanitize.py", file: 1 },
    { k: "think", t: "Thought", d: "6.5s" },
    { k: "say", t: "I'll verify with a scratch script covering all stated rules, then remove it." },
    { k: "write", t: "Wrote", d: "_scratch_check.py", add: 58, file: 2 },
    { k: "think", t: "Thought", d: "4.8s" },
    { k: "say", t: "I'll run the scratch check." },
    { k: "run", t: "Ran", d: "python _scratch_check.py", ms: "73ms" },
    { k: "think", t: "Thought", d: "3.9s" },
    { k: "delete", t: "Deleted", d: "_scratch_check.py" }
  ];

  var REPLY =
    '<p>Implemented <code>sanitize(value)</code> in <code>src/sanitize.py</code>.</p>' +
    '<p><b>What it does:</b></p>' +
    '<ul><li>Redacts values for <code>password</code>, <code>secret</code>, <code>token</code>, <code>api_key</code>, ' +
    '<code>access_token</code> keys — matched case-insensitively with surrounding spaces ignored.</li>' +
    '<li>Recurses through nested dicts, lists, and tuples.</li>' +
    '<li>Preserves keys, insertion order, tuple shape, and scalar types; returns a fresh detached structure so the input is never mutated.</li></ul>' +
    '<p><b>Verification:</b> A scratch script exercised all five keys (case/space variations), nested structures, tuple shape, ' +
    'scalar-type preservation, non-string keys, and input immutability — all checks passed. The scratch file was then removed, confirmed absent.</p>';

  // The disclosure's recap as the app words it (AgentActivitySummaryProjection): the three most counted
  // kinds of work, then "and more" past three kinds.
  var RECAP = "Read 2 files, edited 2 files, searched for files and more";

  var TITLE = "Implement sanitize(value) in src/sanitize.py so our structured logs never leak secrets";

  var ICON = {
    think: '<path d="M8 2.5a4 4 0 0 0-2.4 7.2c.4.3.6.7.6 1.2V12h3.6v-1.1c0-.5.2-.9.6-1.2A4 4 0 0 0 8 2.5Z"/><path d="M6.3 13.8h3.4"/>',
    find: '<path d="M2.5 4.5h4l1.2 1.4h5.8v6.6h-11z"/>',
    list: '<path d="M2.5 4.5h4l1.2 1.4h5.8v6.6h-11z"/>',
    read: '<path d="M4 2.5h5l3 3v8H4z"/><path d="M9 2.5v3h3"/>',
    edit: '<path d="M3 13l.6-2.6 7-7 2 2-7 7z"/><path d="M9.6 4.4l2 2"/>',
    write: '<path d="M3 13l.6-2.6 7-7 2 2-7 7z"/><path d="M9.6 4.4l2 2"/>',
    run: '<path d="M2.8 4.5 6 7.5l-3.2 3"/><path d="M7.5 11h5.5"/>',
    delete: '<path d="M3.5 4.5h9"/><path d="M6 4.5V3h4v1.5"/><path d="M4.8 4.5l.6 9h5.2l.6-9"/>',
    folder: '<path d="M2.5 4.5h4l1.2 1.4h5.8v6.6h-11z"/>',
    pencil: '<path d="M3 13l.6-2.6 7-7 2 2-7 7z"/>',
    chev: '<path d="M4.5 6.5 8 10l3.5-3.5"/>',
    up: '<path d="M4.5 9.5 8 6l3.5 3.5"/>',
    plus: '<path d="M8 3.5v9M3.5 8h9"/>',
    gear: '<circle cx="8" cy="8" r="2"/><path d="M8 2.5v1.6M8 11.9v1.6M2.5 8h1.6M11.9 8h1.6M4.1 4.1l1.1 1.1M10.8 10.8l1.1 1.1M4.1 11.9l1.1-1.1M10.8 5.2l1.1-1.1"/>',
    clock: '<circle cx="8" cy="8" r="5.5"/><path d="M8 5v3.2l2 1.3"/>',
    grid: '<path d="M3 3h4v4H3zM9 3h4v4H9zM3 9h4v4H3zM9 9h4v4H9z"/>',
    people: '<circle cx="6" cy="6" r="2"/><path d="M2.5 12.5c.5-2 1.8-3 3.5-3s3 1 3.5 3"/><circle cx="11" cy="6.5" r="1.6"/><path d="M10.5 9.6c1.6 0 2.6.9 3 2.9"/>',
    tasks: '<path d="M3 3.5h7v7H3z"/><path d="M6 13h7V6"/>',
    side: '<path d="M2.5 3.5h11v9h-11z"/><path d="M6 3.5v9"/>',
    arrow: '<path d="M3 8h9M8.5 4.5 12 8l-3.5 3.5"/>',
    send: '<path d="M3.5 3.5 13 8l-9.5 4.5L5.5 8z"/>',
    right: '<path d="M6.5 4.5 10 8l-3.5 3.5"/>',
    ring: '<circle cx="8" cy="8" r="5.5"/>',
    term: '<path d="M2.8 5 5.6 7.6 2.8 10.2"/><path d="M7 10.5h4"/>'
  };

  function icon(name, cls) {
    return '<svg class="ra-i' + (cls ? " " + cls : "") + '" viewBox="0 0 16 16" aria-hidden="true">' + ICON[name] + "</svg>";
  }

  function esc(text) {
    return String(text).replace(/[&<>"]/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c];
    });
  }

  function stepHtml(step) {
    if (step.k === "say") return '<div class="ra-say">' + esc(step.t) + "</div>";
    var tail = "";
    if (step.k === "think") tail = '<span class="ra-mono">' + esc(step.d) + "</span>";
    else tail = '<span class="ra-target">' + esc(step.d) + "</span>";
    if (step.add) tail += ' <span class="ra-add">+' + step.add + '</span> <span class="ra-del">&minus;0</span>';
    if (step.ms) tail += ' <span class="ra-mono ra-dim">' + esc(step.ms) + "</span>";
    return '<div class="ra-step">' + icon(step.k) + "<span>" + esc(step.t) + '</span><span class="ra-dot">&middot;</span>' + tail + "</div>";
  }

  var SHELL =
    '<div class="ra" data-state="empty">' +
      '<div class="ra-titlebar">' +
        '<span class="ra-tb-left">' + icon("side") + '<svg class="ra-i ra-nav-i" viewBox="0 0 16 16"><path d="M10 3.5 5.5 8l4.5 4.5"/></svg><svg class="ra-i ra-nav-i ra-off" viewBox="0 0 16 16"><path d="M6 3.5 10.5 8 6 12.5"/></svg></span>' +
        '<span class="ra-caps"><i></i><i></i><i></i></span>' +
      "</div>" +
      '<aside class="ra-side">' +
        '<div class="ra-new">' + icon("plus") + "New Chat</div>" +
        '<div class="ra-nav">' + icon("pencil") + "Customize</div>" +
        '<div class="ra-sec">' + icon("grid") + "<span>Workspaces</span>" + icon("plus", "ra-r") + "</div>" +
        '<div class="ra-ws">' + icon("folder") + "<span>log-redactor</span>" + icon("plus", "ra-r") + icon("up", "ra-r") + "</div>" +
        '<div class="ra-sess"><span class="ra-sess-t">New Session</span><span class="ra-mono ra-dim">22:54</span></div>' +
        '<div class="ra-sec">' + icon("clock") + "<span>Recents</span>" + icon("chev", "ra-r") + icon("plus") + "</div>" +
        '<div class="ra-empty">No recent sessions</div>' +
        '<div class="ra-sec">' + icon("term") + "<span>CLI sessions</span>" + icon("chev", "ra-r") + "</div>" +
        '<div class="ra-empty">No CLI sessions</div>' +
        '<div class="ra-settings">' + icon("gear") + "Settings</div>" +
      "</aside>" +
      '<main class="ra-main">' +
        '<div class="ra-crumb">' + icon("folder") + '<span class="ra-dim">log-redactor</span><span class="ra-dim">&rsaquo;</span>' +
          '<b class="ra-title">' + esc(TITLE) + '</b><span class="ra-mode"><i></i>Standard</span>' +
          '<span class="ra-working"><i></i>Working</span>' + icon("side", "ra-crumb-r") + "</div>" +
        '<div class="ra-hello"><div class="ra-path"><i></i>D:\\projects\\log-redactor</div>Hello. Where should we start today?</div>' +
        '<div class="ra-scroll"><div class="ra-thread">' +
          '<div class="ra-user"></div>' +
          '<div class="ra-turn">' +
            '<div class="ra-worked">' + icon("up", "ra-open") + icon("think", "ra-shut") + '<span class="ra-worked-t">Working&hellip;</span><span class="ra-worked-meta ra-dim"><span class="ra-meta-recap"></span><b class="ra-count">0</b> steps</span></div>' +
            '<div class="ra-steps"></div>' +
            '<div class="ra-reply">' + REPLY +
              '<div class="ra-files"><div class="ra-files-h"><b>Edited 2 files</b><span class="ra-add">+58</span><span class="ra-chip">View changes &rsaquo;</span></div>' +
              '<div class="ra-frow"><span class="ra-mono">sanitize.py</span></div><div class="ra-frow"><span class="ra-mono">_scratch_check.py</span><span class="ra-add">+58</span></div></div>' +
            "</div>" +
          "</div>" +
        "</div></div>" +
        '<div class="ra-wschip">' + icon("folder") + "log-redactor" + icon("chev") + "</div>" +
        '<div class="ra-composer"><div class="ra-input"><span class="ra-typed"></span><span class="ra-caret"></span><span class="ra-ph">Message Ru&hellip;</span></div>' +
          '<div class="ra-bar">' + icon("plus") + '<span class="ra-pick">hy4-flash ' + icon("chev") + "</span>" +
          '<span class="ra-sep"></span><span class="ra-pick">default ' + icon("chev") + '</span>' + icon("ring", "ra-ring") + '<span class="ra-send">' + icon("send") + "</span></div></div>" +
      "</main>" +
      '<div class="ra-panel">' +
        '<div class="ra-panel-h"><b>Session</b>' + icon("right") + "</div>" +
        '<div class="ra-prow">' + icon("pencil") + '<span class="ra-files-n">No file changes</span><span class="ra-diff"><span class="ra-add">+<b class="ra-adds">0</b></span> <span class="ra-del">&minus;0</span></span></div>' +
        '<div class="ra-prow">' + icon("people") + "<span>Subagents<small>No subagents yet</small></span></div>" +
        '<div class="ra-prow">' + icon("tasks") + "<span>Background tasks<small>Tasks appear here while a run is active.</small></span></div>" +
      "</div>" +
    "</div>";

  function q(root, sel) {
    return root.querySelector(sel);
  }

  // ---------------------------------------------------------------- live (scripted, clickable) mode

  var LIVE_SHELL =
    '<div class="ra ra-live" data-state="done">' +
      '<div class="ra-titlebar">' +
        '<span class="ra-tb-left"><span class="ra-hit" data-act="side" role="button" tabindex="0" aria-label="Toggle sidebar">' + icon("side") + "</span>" +
          '<svg class="ra-i ra-nav-i" viewBox="0 0 16 16"><path d="M10 3.5 5.5 8l4.5 4.5"/></svg><svg class="ra-i ra-nav-i ra-off" viewBox="0 0 16 16"><path d="M6 3.5 10.5 8 6 12.5"/></svg></span>' +
        '<span class="ra-caps"><i></i><i></i><i></i></span>' +
      "</div>" +
      '<aside class="ra-side"></aside>' +
      '<main class="ra-main">' +
        '<div class="ra-crumb"></div>' +
        '<div class="ra-hello"><div class="ra-path"><i></i><span class="ra-hello-path"></span></div>Hello. Where should we start today?</div>' +
        '<div class="ra-scroll"><div class="ra-thread"></div></div>' +
        '<div class="ra-wschip"></div>' +
        '<div class="ra-composer"><div class="ra-input"><textarea rows="2" placeholder="Message Ru\u2026" aria-label="Message Ru"></textarea></div>' +
          '<div class="ra-bar">' + icon("plus") + '<span class="ra-pick" data-act="toast" data-msg="Your provider and model come from Settings in the real app." role="button" tabindex="0">hy4-flash ' + icon("chev") + "</span>" +
          '<span class="ra-sep"></span><span class="ra-pick" data-act="toast" data-msg="Reasoning effort is chosen here in the real app." role="button" tabindex="0">default ' + icon("chev") + "</span>" + icon("ring", "ra-ring") +
          '<span class="ra-send" data-act="send" role="button" tabindex="0" aria-label="Send">' + icon("send") + "</span></div></div>" +
      "</main>" +
      '<div class="ra-panel"></div>' +
      '<div class="ra-toast" role="status" aria-live="polite"></div>' +
    "</div>";

  function html(items) {
    return items.join("");
  }

  var NOTE_REPLY =
    "<p>This is a scripted demo, so nothing was read or changed.</p>" +
    "<p>In the desktop app Ru would work through your project here, show every step, and ask before anything risky. " +
    '<a href="https://github.com/OniAntou/Ru-Agent/releases">Download Ru</a> to try it on your own code.</p>';

  var NOTE_STEPS = [
    { k: "think", t: "Thought", d: "2.1s" },
    { k: "say", t: "I'll start by looking at the project." },
    { k: "find", t: "Found files", d: "1 item" },
    { k: "read", t: "Read", d: "README.md" },
    { k: "say", t: "That is as far as this demo goes." }
  ];

  function seedSessions() {
    return [
      {
        id: "a", ws: "log-redactor", time: "22:54", title: TITLE,
        turns: [{ prompt: PROMPT, steps: STEPS, reply: REPLY, dur: "1m 2s", recap: RECAP, count: 18,
          files: [{ n: "sanitize.py", add: 0, del: 0 }, { n: "_scratch_check.py", add: 58, del: 0 }], agents: 0 }]
      },
      {
        id: "b", ws: "log-redactor", time: "21:30", title: "Find where this project handles configuration",
        turns: [{
          prompt: "Find where this project handles configuration. Explain it before changing anything.",
          steps: [
            { k: "think", t: "Thought", d: "4.1s" },
            { k: "say", t: "I'll look at how the project is laid out." },
            { k: "list", t: "Listed", d: "4 items" },
            { k: "read", t: "Read", d: "README.md" },
            { k: "read", t: "Read", d: "sanitize.py" },
            { k: "think", t: "Thought", d: "5.2s" }
          ],
          reply:
            "<p>This project has no configuration layer yet.</p><ul>" +
            "<li>The only tunable behaviour, the list of sensitive keys, is a constant at the top of <code>src/sanitize.py</code>.</li>" +
            "<li><code>README.md</code> documents the function but mentions no config file or environment variables.</li></ul>" +
            "<p>If you want it configurable, the smallest change is an optional <code>keys</code> argument. I have not changed anything.</p>",
          dur: "24s", recap: "Listed 1 folder and read 2 files", files: [], agents: 0
        }]
      },
      {
        id: "c", ws: "log-redactor", time: "20:12", title: "Add tests for sanitize covering nested data",
        turns: [{
          prompt: "Add tests for sanitize covering nested data and tuples. Run them.",
          steps: [
            { k: "think", t: "Thought", d: "3.0s" },
            { k: "read", t: "Read", d: "sanitize.py" },
            { k: "say", t: "I'll write the tests next to the source, then run them." },
            { k: "write", t: "Wrote", d: "tests/test_sanitize.py", add: 42 },
            { k: "run", t: "Ran", d: "python -m pytest", ms: "0.9s" },
            { k: "think", t: "Thought", d: "2.2s" }
          ],
          reply:
            "<p>Added <code>tests/test_sanitize.py</code> with six tests: each sensitive key, case and spacing, nested dicts, lists, tuples and input immutability.</p>" +
            "<p><b>Result:</b> all six pass.</p>",
          dur: "38s", recap: "Read 1 file, edited 1 file and ran 1 command",
          files: [{ n: "tests/test_sanitize.py", add: 42, del: 0 }], agents: 0
        }]
      },
      {
        id: "d", ws: "log-redactor", time: "18:05", title: "Have a subagent review sanitize.py",
        turns: [{
          prompt: "Have a subagent review src/sanitize.py for edge cases, then summarize in two lines.",
          steps: [
            { k: "think", t: "Thought", d: "2.8s" },
            { k: "people", t: "Started subagent", d: "general" },
            { k: "people", t: "Waited for subagent", d: "general \u00b7 finished" },
            { k: "think", t: "Thought", d: "1.9s" }
          ],
          reply:
            "<p>The subagent found no bugs in the redaction rules.</p>" +
            "<p>One edge case worth a test: keys that are not strings (for example integers) are passed through untouched.</p>",
          dur: "51s", recap: "Started 1 subagent", files: [], agents: 1
        }]
      },
      {
        id: "e", ws: "billing-service", time: "Yesterday", title: "Why does the invoice export time out?",
        turns: [{
          prompt: "Why does the invoice export time out? Don't change anything yet.",
          steps: [
            { k: "think", t: "Thought", d: "5.5s" },
            { k: "find", t: "Found files", d: "3 items" },
            { k: "read", t: "Read", d: "invoices/export.py" },
            { k: "read", t: "Read", d: "db/queries.py" },
            { k: "think", t: "Thought", d: "7.3s" }
          ],
          reply:
            "<p>The export builds the whole CSV in memory and runs one query per invoice.</p><ul>" +
            "<li><code>invoices/export.py</code> loops over invoices and calls <code>fetch_lines()</code> for each one.</li>" +
            "<li>Joining the lines in one query and streaming rows to the file would remove both the delay and the memory spike.</li></ul>" +
            "<p>No files were changed.</p>",
          dur: "42s", recap: "Searched for files and read 2 files", files: [], agents: 0
        }]
      },
      {
        id: "f", ws: "billing-service", time: "Yesterday", title: "Rename cfg keys to snake_case",
        turns: [{
          prompt: "Rename the camelCase keys in the service config to snake_case everywhere.",
          steps: [
            { k: "think", t: "Thought", d: "4.4s" },
            { k: "find", t: "Found files", d: "3 items" },
            { k: "edit", t: "Edited", d: "settings.py", add: 9, del: 9 },
            { k: "edit", t: "Edited", d: "loader.py", add: 6, del: 6 },
            { k: "edit", t: "Edited", d: "README.md", add: 4, del: 4 },
            { k: "run", t: "Ran", d: "python -m pytest", ms: "1.4s" }
          ],
          reply: "<p>Renamed the keys in three files and updated the README to match. The test run passed.</p>",
          dur: "1m 9s", recap: "Searched for files, edited 3 files and ran 1 command",
          files: [{ n: "settings.py", add: 9, del: 9 }, { n: "loader.py", add: 6, del: 6 }, { n: "README.md", add: 4, del: 4 }], agents: 0
        }]
      }
    ];
  }

  function liveStepHtml(step) {
    if (step.k === "say") return '<div class="ra-say">' + esc(step.t) + "</div>";
    var tail = step.k === "think" ? '<span class="ra-mono">' + esc(step.d) + "</span>" : '<span class="ra-target">' + esc(step.d) + "</span>";
    if (step.add) tail += ' <span class="ra-add">+' + step.add + '</span> <span class="ra-del">&minus;' + (step.del || 0) + "</span>";
    if (step.ms) tail += ' <span class="ra-mono ra-dim">' + esc(step.ms) + "</span>";
    return '<div class="ra-step">' + icon(step.k) + "<span>" + esc(step.t) + '</span><span class="ra-dot">&middot;</span>' + tail + "</div>";
  }

  function mountLive(host) {
    host.innerHTML = LIVE_SHELL;
    host.setAttribute("role", "group");
    host.setAttribute("aria-label", "Interactive demo of the Ru desktop app. Everything in it is scripted and nothing runs.");
    var root = host.firstChild;
    var side = q(root, ".ra-side");
    var crumb = q(root, ".ra-crumb");
    var thread = q(root, ".ra-thread");
    var scroll = q(root, ".ra-scroll");
    var panel = q(root, ".ra-panel");
    var chip = q(root, ".ra-wschip");
    var input = q(root, "textarea");
    var toastEl = q(root, ".ra-toast");

    var sessions = seedSessions();
    var active = "a";
    var closed = { "w:billing-service": true };
    var panelOff = false, panelMin = false, filesOpen = false, mode = 0, nextId = 1, toastTimer = 0;
    var MODES = ["Standard", "Plan", "Full access"];
    var workspaces = ["log-redactor", "billing-service"];

    function cur() {
      return sessions.filter(function (s) { return s.id === active; })[0];
    }
    function running(s) {
      var last = s.turns[s.turns.length - 1];
      return !!last && !last.done && last.shown !== undefined;
    }
    function tools(turn, n) {
      return turn.steps.slice(0, n).filter(function (x) { return x.k !== "say"; }).length;
    }

    function toast(msg) {
      toastEl.textContent = msg;
      toastEl.classList.add("is-on");
      window.clearTimeout(toastTimer);
      toastTimer = window.setTimeout(function () { toastEl.classList.remove("is-on"); }, 2600);
    }

    function sessRow(s) {
      return '<div class="ra-sess' + (s.id === active ? " is-on" : "") + '" data-act="open" data-id="' + s.id + '" role="button" tabindex="0">' +
        '<span class="ra-sess-t">' + esc(s.title) + '</span><span class="ra-mono ra-dim">' + (running(s) ? "\u2026" : esc(s.time)) + "</span></div>";
    }

    function sec(key, ic, label) {
      return '<div class="ra-sec' + (closed[key] ? " is-closed" : "") + '" data-act="fold" data-key="' + key + '" role="button" tabindex="0">' +
        icon(ic) + "<span>" + label + "</span>" + icon("chev", "ra-r ra-fold") + "</div>";
    }

    function renderSide() {
      var parts = ['<div class="ra-new" data-act="new" role="button" tabindex="0">' + icon("plus") + "New Chat</div>",
        '<div class="ra-nav" data-act="toast" data-msg="Skills and AGENTS.md are managed under Customize in the real app." role="button" tabindex="0">' + icon("pencil") + "Customize</div>",
        sec("sec:ws", "grid", "Workspaces")];
      if (!closed["sec:ws"]) {
        workspaces.forEach(function (w) {
          var key = "w:" + w;
          parts.push('<div class="ra-ws' + (closed[key] ? " is-closed" : "") + '" data-act="fold" data-key="' + key + '" role="button" tabindex="0">' + icon("folder") +
            "<span>" + w + '</span><span class="ra-hit ra-r" data-act="new" data-ws="' + w + '" role="button" tabindex="0" aria-label="New chat in ' + w + '">' + icon("plus") + "</span>" + icon("up", "ra-r ra-fold") + "</div>");
          if (!closed[key]) {
            var list = sessions.filter(function (s) { return s.ws === w; });
            parts.push(list.length ? list.map(sessRow).join("") : '<div class="ra-empty">No sessions</div>');
          }
        });
      }
      parts.push(sec("sec:recent", "clock", "Recents"));
      if (!closed["sec:recent"]) parts.push(sessions.slice(0, 4).map(sessRow).join(""));
      parts.push(sec("sec:cli", "term", "CLI sessions"));
      if (!closed["sec:cli"]) parts.push('<div class="ra-empty">No CLI sessions</div>');
      parts.push('<div class="ra-settings" data-act="toast" data-msg="Settings are not part of this demo." role="button" tabindex="0">' + icon("gear") + "Settings</div>");
      side.innerHTML = parts.join("");
    }

    function filesCard(turn) {
      if (!turn.files.length) return "";
      var n = turn.files.length;
      var total = turn.files.reduce(function (a, f) { return a + f.add; }, 0);
      return '<div class="ra-files"><div class="ra-files-h"><b>Edited ' + n + " file" + (n === 1 ? "" : "s") + "</b>" +
        (total ? '<span class="ra-add">+' + total + "</span>" : "") +
        '<span class="ra-chip" data-act="toast" data-msg="In the app this opens the diff in the side panel." role="button" tabindex="0">View changes &rsaquo;</span></div>' +
        turn.files.map(function (f) {
          return '<div class="ra-frow"><span class="ra-mono">' + esc(f.n) + "</span>" + (f.add ? '<span class="ra-add">+' + f.add + "</span>" : "") + "</div>";
        }).join("") + "</div>";
    }

    function turnHtml(turn, i) {
      var live = !turn.done && turn.shown !== undefined;
      var shown = turn.done || turn.shown === undefined ? turn.steps.length : turn.shown;
      var cls = "ra-turn" + (live ? " is-working" : "") + (turn.open ? " is-open" : "");
      return '<div class="ra-user">' + esc(turn.prompt) + "</div>" +
        '<div class="' + cls + '" data-t="' + i + '">' +
          '<div class="ra-worked" data-act="worked" role="button" tabindex="0">' + icon("up", "ra-open") + icon("think", "ra-shut") +
            '<span class="ra-worked-t">' + (live ? "Working\u2026" : "Worked for " + turn.dur) + "</span>" +
            '<span class="ra-worked-meta ra-dim"><span class="ra-meta-recap">' + (live ? "\u00b7 " : esc(turn.recap) + " \u00b7 ") + '</span><b class="ra-count">' + (turn.count && !live ? turn.count : tools(turn, shown)) + "</b> steps</span></div>" +
          '<div class="ra-steps">' + turn.steps.slice(0, shown).map(liveStepHtml).join("") + "</div>" +
          (live ? "" : '<div class="ra-reply">' + turn.reply + filesCard(turn) + "</div>") +
        "</div>";
    }

    function aggregate(s) {
      var files = {}, order = [], agents = 0;
      s.turns.forEach(function (t) {
        agents += t.agents || 0;
        t.files.forEach(function (f) {
          if (!files[f.n]) { files[f.n] = { n: f.n, add: 0, del: 0 }; order.push(f.n); }
          files[f.n].add += f.add;
          files[f.n].del += f.del;
        });
      });
      return { files: order.map(function (n) { return files[n]; }), agents: agents };
    }

    function renderPanel(s) {
      var a = aggregate(s);
      var adds = a.files.reduce(function (x, f) { return x + f.add; }, 0);
      var dels = a.files.reduce(function (x, f) { return x + f.del; }, 0);
      var n = a.files.length;
      root.classList.toggle("has-diff", n > 0);
      var rows = "";
      if (!panelMin) {
        rows =
          '<div class="ra-prow" data-act="files" role="button" tabindex="0">' + icon("pencil") + '<span class="ra-files-n">' +
            (n === 0 ? "No file changes" : n === 1 ? "1 file changed" : n + " files changed") + "</span>" +
            '<span class="ra-diff"><span class="ra-add">+<b class="ra-adds">' + adds + '</b></span> <span class="ra-del">&minus;' + dels + "</span></span></div>" +
          (filesOpen && n ? '<div class="ra-pfiles">' + a.files.map(function (f) {
            return '<div><span class="ra-mono">' + esc(f.n) + '</span><span class="ra-add">+' + f.add + "</span></div>";
          }).join("") + "</div>" : "") +
          '<div class="ra-prow">' + icon("people") + "<span>Subagents<small>" + (a.agents ? a.agents + " general \u00b7 finished" : "No subagents yet") + "</small></span></div>" +
          '<div class="ra-prow">' + icon("tasks") + "<span>Background tasks<small>" + (running(s) ? "1 run active" : "Tasks appear here while a run is active.") + "</small></span></div>";
      }
      panel.classList.toggle("is-min", panelMin);
      panel.innerHTML = '<div class="ra-panel-h" data-act="panelmin" role="button" tabindex="0"><b>Session</b>' + icon("right") + "</div>" + rows;
    }

    function renderMain(keepBottom) {
      var s = cur();
      var empty = s.turns.length === 0;
      var work = running(s);
      root.dataset.state = empty ? "empty" : work ? "working" : "done";
      root.classList.toggle("panel-off", panelOff);
      crumb.innerHTML = icon("folder") + '<span class="ra-dim">' + s.ws + '</span><span class="ra-dim">&rsaquo;</span><b class="ra-title">' + esc(s.title) +
        '</b><span class="ra-mode" data-act="mode" role="button" tabindex="0"><i></i>' + MODES[mode] + "</span>" +
        '<span class="ra-working"><i></i>Working</span><span class="ra-hit ra-crumb-r" data-act="panel" role="button" tabindex="0" aria-label="Toggle session panel">' + icon("side") + "</span>";
      q(root, ".ra-hello-path").textContent = "D:\\projects\\" + s.ws;
      chip.innerHTML = icon("folder") + s.ws + icon("chev");
      thread.innerHTML = s.turns.map(turnHtml).join("");
      renderPanel(s);
      if (keepBottom) scroll.scrollTop = scroll.scrollHeight;
      else scroll.scrollTop = 0;
    }

    function render(keepBottom) {
      renderSide();
      renderMain(keepBottom);
    }

    function newChat(ws) {
      var here = cur();
      var target = ws || here.ws;
      var existing = sessions.filter(function (s) { return s.ws === target && s.turns.length === 0; })[0];
      if (existing) {
        active = existing.id;
      } else {
        var now = new Date();
        var hh = ("0" + now.getHours()).slice(-2) + ":" + ("0" + now.getMinutes()).slice(-2);
        var s = { id: "n" + nextId++, ws: target, time: hh, title: "New Session", turns: [] };
        sessions.unshift(s);
        active = s.id;
      }
      closed["w:" + target] = false;
      closed["sec:ws"] = false;
      render(false);
      try { input.focus({ preventScroll: true }); } catch (e) { input.focus(); }
    }

    function send() {
      var text = input.value.replace(/^\s+|\s+$/g, "");
      var s = cur();
      if (!text || running(s)) return;
      input.value = "";
      if (!s.turns.length) s.title = text.length > 64 ? text.slice(0, 61) + "\u2026" : text;
      var turn = { prompt: text, steps: NOTE_STEPS, reply: NOTE_REPLY, dur: "", recap: "Searched for files and read 1 file", files: [], agents: 0, shown: 0, done: false, t0: Date.now() };
      s.turns.push(turn);
      render(true);
      function tick() {
        if (turn.shown < turn.steps.length) {
          turn.shown += 1;
          window.setTimeout(tick, 560);
        } else {
          turn.done = true;
          turn.dur = Math.max(2, Math.round((Date.now() - turn.t0) / 1000)) + "s";
          delete turn.shown;
          turn.shown = undefined;
        }
        renderSide();
        if (cur() === s) renderMain(!turn.done);
      }
      window.setTimeout(tick, 700);
    }

    var acts = {
      new: function (el) { newChat(el.dataset.ws); },
      open: function (el) { active = el.dataset.id; render(false); },
      fold: function (el) { closed[el.dataset.key] = !closed[el.dataset.key]; renderSide(); },
      side: function () { root.classList.toggle("side-off"); },
      panel: function () { panelOff = !panelOff; renderMain(false); },
      panelmin: function () { panelMin = !panelMin; renderPanel(cur()); },
      files: function () { filesOpen = !filesOpen; renderPanel(cur()); },
      mode: function () { mode = (mode + 1) % MODES.length; renderMain(true); },
      worked: function (el) {
        var t = cur().turns[Number(el.parentNode.dataset.t)];
        if (t && t.done !== false) { t.open = !t.open; renderMain(true); }
      },
      toast: function (el) { toast(el.dataset.msg); },
      send: send
    };

    root.addEventListener("click", function (event) {
      var el = event.target.closest("[data-act]");
      if (!el || !root.contains(el)) return;
      event.preventDefault();
      acts[el.dataset.act](el);
    });
    root.addEventListener("keydown", function (event) {
      var el = event.target.closest("[data-act]");
      if (el && (event.key === "Enter" || event.key === " ") && event.target !== input) {
        event.preventDefault();
        acts[el.dataset.act](el);
      }
    });
    input.addEventListener("keydown", function (event) {
      if (event.key === "Enter" && !event.shiftKey) {
        event.preventDefault();
        send();
      }
    });

    render(false);
    return { play: function () {}, pause: function () {}, seek: function () {} };
  }

  function mount(host, options) {
    if (options && options.mode === "live") return mountLive(host);
    host.innerHTML = SHELL;
    var root = host.firstChild;
    var stepsEl = q(root, ".ra-steps");
    var scroll = q(root, ".ra-scroll");
    var typed = q(root, ".ra-typed");
    var count = q(root, ".ra-count");
    var adds = q(root, ".ra-adds");
    var filesN = q(root, ".ra-files-n");
    q(root, ".ra-user").textContent = PROMPT;

    function setFiles(n, add) {
      filesN.textContent = n === 0 ? "No file changes" : n === 1 ? "1 file changed" : n + " files changed";
      root.classList.toggle("has-diff", n > 0);
      adds.textContent = String(add);
    }

    var rendered = 0;
    function render(state, shown) {
      root.dataset.state = state;
      // Append only the new steps so each one animates in once; rebuild when the loop restarts.
      if (shown < rendered) {
        stepsEl.innerHTML = "";
        rendered = 0;
      }
      if (shown > rendered) {
        stepsEl.insertAdjacentHTML("beforeend", STEPS.slice(rendered, shown).map(stepHtml).join(""));
        rendered = shown;
      }
      var tools = STEPS.slice(0, shown).filter(function (s) { return s.k !== "say"; }).length;
      count.textContent = String(state === "done" ? 18 : tools);
      var files = 0, add = 0;
      STEPS.slice(0, shown).forEach(function (s) {
        if (s.file) files = Math.max(files, s.file);
        if (s.add) add += s.add;
      });
      setFiles(files, add);
      q(root, ".ra-worked-t").textContent = state === "done" ? "Worked for 1m 2s" : "Working\u2026";
      q(root, ".ra-meta-recap").textContent = state === "done" ? RECAP + " \u00b7 " : "\u00b7 ";
    }

    function bottom() {
      scroll.scrollTop = scroll.scrollHeight;
    }

    if (!options || options.mode !== "play") {
      typed.textContent = "";
      render("done", STEPS.length);
      return { play: function () {}, pause: function () {}, seek: function () {} };
    }

    // The run as a timeline (ms). Phases: 0 ask, 1 watch, 2 done.
    var T_TYPE = 4200, T_SEND = 4900, T_STEP0 = 5600, STEP_GAP = 620;
    var T_FOLD = T_STEP0 + STEPS.length * STEP_GAP + 500;
    var T_END = T_FOLD + 6500;
    var PHASES = [0, T_SEND, T_FOLD];
    var start = 0, offset = 0, raf = 0, running = false, lastShown = -1, lastState = "";
    var onPhase = options.onPhase || function () {};
    var lastPhase = -1;

    function frame(now) {
      if (!running) return;
      var t = offset + (now - start);
      if (t > T_END) {
        offset = 0;
        start = now;
        t = 0;
      }
      draw(t);
      raf = window.requestAnimationFrame(frame);
    }

    function draw(t) {
      var state, shown = 0;
      root.classList.toggle("is-sending", t >= T_SEND - 260 && t < T_SEND + 120);
      if (t < T_SEND) {
        state = "typing";
        var n = Math.round(PROMPT.length * Math.min(1, Math.max(0, (t - 500) / T_TYPE)));
        if (typed.textContent.length !== n) typed.textContent = PROMPT.slice(0, n);
      } else if (t < T_FOLD) {
        state = "working";
        shown = Math.min(STEPS.length, Math.floor((t - T_STEP0) / STEP_GAP) + 1);
        if (t < T_STEP0) shown = 0;
      } else {
        state = "done";
        shown = STEPS.length;
      }
      if (state !== "typing" && typed.textContent) typed.textContent = "";
      if (state !== lastState || shown !== lastShown) {
        render(state, shown);
        if (state === "done") scroll.scrollTop = 0;
        else bottom();
        lastState = state;
        lastShown = shown;
      }
      var p = t < PHASES[1] ? 0 : t < PHASES[2] ? 1 : 2;
      var span = p === 0 ? [0, PHASES[1]] : p === 1 ? [PHASES[1], PHASES[2]] : [PHASES[2], T_END];
      onPhase(p, (t - span[0]) / (span[1] - span[0]), t / T_END);
      lastPhase = p;
    }

    var api = {
      duration: T_END,
      phases: PHASES,
      play: function () {
        if (running) return;
        running = true;
        start = performance.now();
        raf = window.requestAnimationFrame(frame);
      },
      pause: function () {
        if (!running) return;
        offset += performance.now() - start;
        running = false;
        window.cancelAnimationFrame(raf);
      },
      // Draws the run as it stands t ms in, without playing (used to check frames).
      at: function (t) {
        lastState = "";
        draw(t);
      },
      seek: function (phase) {
        offset = PHASES[phase] + (phase === 0 ? 0 : 1);
        start = performance.now();
        lastState = "";
        draw(offset);
      }
    };
    root.classList.add("is-playing");
    draw(0);
    return api;
  }

  window.RuApp = { mount: mount };
})();
