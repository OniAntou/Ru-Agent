import { useState } from "react";

const COMMAND = "pip install pytest";

// The approval prompt from the desktop app (AgentApprovalPanelControl), answerable. The rows after an
// answer use the app's own wording: the activity row for a run, and the choice's own label.
export function Approval() {
  const [answer, setAnswer] = useState(null);

  return (
    <div className="approval">
      <div className="shot" aria-live="polite">
        {answer === null ? (
          <div className="appr">
            <div className="appr__head">
              <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M8 2.2 14.3 13H1.7z" /><path d="M8 6.4v3.2M8 11.3v.1" /></svg>
              <b>Permission required</b>
            </div>
            <p>This terminal command needs network access.</p>
            <div className="appr__cmd"><span>$</span><code>{COMMAND}</code></div>
            <div className="appr__btns">
              <button type="button" className="appr__go" onClick={() => setAnswer("session")}>
                <svg viewBox="0 0 16 16" aria-hidden="true"><path d="m3.5 8.5 3 3 6-7" /></svg>
                Allow (remember for session)
              </button>
              <button type="button" className="appr__alt" onClick={() => setAnswer("always")}>Always allow</button>
              <button type="button" className="appr__alt" onClick={() => setAnswer("deny")}>Deny</button>
            </div>
          </div>
        ) : (
          <div className="appr-row">
            <svg viewBox="0 0 16 16" aria-hidden="true">
              {answer === "deny" ? <path d="m4.5 4.5 7 7M11.5 4.5l-7 7" /> : <><path d="M2.8 4.5 6 7.5l-3.2 3" /><path d="M7.5 11h5.5" /></>}
            </svg>
            <span className="appr-row__verb">{answer === "deny" ? "Denied" : "Ran"}</span>
            <span className="appr-row__dot">·</span>
            <code>{COMMAND}</code>
          </div>
        )}
        {answer === "always" && <p className="appr-note">Saved as a project rule: Ru will not ask for this command again.</p>}
        {answer === "session" && <p className="appr-note">Allowed for this chat session.</p>}
      </div>
      <p className="island-hint">
        {answer === null ? (
          "This is the real prompt. Try it."
        ) : (
          <button type="button" className="linklike" onClick={() => setAnswer(null)}>Ask again</button>
        )}
      </p>
    </div>
  );
}
