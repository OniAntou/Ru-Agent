import { createRoot } from "react-dom/client";
import { Approval } from "./Approval.jsx";
import { Modes } from "./Modes.jsx";
import "./cover.css";

// Each island replaces the static markup it sits in; without script that markup is what the visitor reads.
function island(name, Component) {
  document.querySelectorAll(`[data-cover="${name}"]`).forEach((host) => {
    host.replaceChildren();
    host.classList.add("is-live");
    createRoot(host).render(<Component />);
  });
}

island("approval", Approval);
island("modes", Modes);
