import { useState } from "react";

// What each permission mode does, as the permission guide's table states it. "ask" is "asks first".
const MODES = [
  { id: "plan", blurb: "Explore the project and plan the change with read-only tools." },
  { id: "standard", blurb: "Work in the workspace. Requests beyond the standard policy can ask you first.", base: true },
  { id: "full_access", blurb: "Broader tool access for work you trust, including paths outside the workspace." }
];

const ROWS = [
  { what: "Read the project", plan: "allow", standard: "allow", full_access: "allow" },
  { what: "Edit files in the project", plan: "deny", standard: "allow", full_access: "allow" },
  { what: "Run terminal commands from a project folder", plan: "deny", standard: "allow", full_access: "allow" },
  { what: "Reach outside the project", plan: "ask", standard: "ask", full_access: "allow" }
];

const LABEL = { allow: "Allowed", ask: "Asks first", deny: "Denied" };

export function Modes() {
  const [mode, setMode] = useState("standard");
  const current = MODES.find((m) => m.id === mode);

  return (
    <div className="modes-ui">
      <div className="modes-ui__tabs" role="radiogroup" aria-label="Permission mode">
        {MODES.map((m) => (
          <button
            key={m.id}
            type="button"
            role="radio"
            aria-checked={mode === m.id}
            className={mode === m.id ? "is-on" : ""}
            onClick={() => setMode(m.id)}
          >
            <code>{m.id}</code>
            {m.base && <small>Default</small>}
          </button>
        ))}
      </div>
      <p className="modes-ui__blurb">{current.blurb}</p>
      <ul className="modes-ui__rows" aria-live="polite">
        {ROWS.map((row) => (
          <li key={row.what}>
            <span>{row.what}</span>
            <b className={`tag tag--${row[mode]}`}>{LABEL[row[mode]]}</b>
          </li>
        ))}
      </ul>
      {mode === "full_access" && <p className="modes-ui__foot">Requests that are invalid on their face are still denied.</p>}
    </div>
  );
}
