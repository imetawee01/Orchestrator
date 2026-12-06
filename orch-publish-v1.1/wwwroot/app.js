const state = {
  token: localStorage.getItem("orch_token") || "",
  displayName: localStorage.getItem("orch_display_name") || "",
  agents: [],
  selected: null,
  sessionId: null,
  orchestrator: null,
  turnLogs: [],
  lastAnswerAt: 0,
  idleTimer: null,
  lastAnswerSource: "",
  pendingContinuationMessage: null,
  pendingContinuationPrompt: null,
  lastCreatedApiKey: "",
  apiDocs: [],
  roles: [],
  features: [],
  featureCatalog: [],
  roleCatalog: [],
  accessUsers: [],
  accessGroups: [],
};

const $ = (sel) => document.querySelector(sel);
const toastEl = $("#toast");

function toast(message, kind = "ok") {
  toastEl.hidden = false;
  toastEl.className = `toast ${kind}`;
  toastEl.textContent = message;
  clearTimeout(toast._t);
  toast._t = setTimeout(() => { toastEl.hidden = true; }, 3200);
}

async function api(path, options = {}) {
  const headers = {
    Accept: "application/json",
    ...(options.headers || {}),
  };
  if (options.body != null && !headers["Content-Type"] && !(options.body instanceof FormData)) {
    headers["Content-Type"] = "application/json";
  }
  if (state.token) headers.Authorization = `Bearer ${state.token}`;

  // When a parent AbortSignal is provided, rely on it — do not stack a shorter
  // default timeout (chat agents often take 15–60s; 12s made the UI look frozen).
  const timeoutMs = options.timeoutMs !== undefined
    ? options.timeoutMs
    : (options.signal ? null : 12_000);
  const ac = new AbortController();
  const timer = timeoutMs != null ? setTimeout(() => ac.abort(), timeoutMs) : null;
  const parentSignal = options.signal;
  const onAbort = () => ac.abort();
  if (parentSignal) {
    if (parentSignal.aborted) ac.abort();
    else parentSignal.addEventListener("abort", onAbort, { once: true });
  }

  try {
    const { timeoutMs: _t, signal: _s, skipAuthRedirect: _a, ...rest } = options;
    const res = await fetch(path, { ...rest, headers, signal: ac.signal });
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { data = text; }

    if (res.status === 401 && !options.skipAuthRedirect) {
      clearAuth();
      showLogin("Your session expired. Please sign in again.");
      throw new Error("Unauthorized");
    }

    if (!res.ok) {
      const msg =
        data?.message ||
        data?.error ||
        (Array.isArray(data?.errors) ? data.errors.join("; ") : null) ||
        (typeof data === "string" ? data : null) ||
        res.statusText;
      throw new Error(msg || `HTTP ${res.status}`);
    }
    return data;
  } catch (err) {
    if (err?.name === "AbortError")
      throw new Error(`Request timed out (${path})`);
    throw err;
  } finally {
    if (timer != null) clearTimeout(timer);
    if (parentSignal) parentSignal.removeEventListener("abort", onAbort);
  }
}

function persistAuth(token, displayName) {
  state.token = token || "";
  state.displayName = displayName || "";
  if (state.token) localStorage.setItem("orch_token", state.token);
  else localStorage.removeItem("orch_token");
  if (state.displayName) localStorage.setItem("orch_display_name", state.displayName);
  else localStorage.removeItem("orch_display_name");
}

function clearAuth() {
  persistAuth("", "");
}

function showLogin(errorMessage) {
  const gate = $("#loginGate");
  const shell = $("#appShell");
  const logoutBtn = $("#logoutBtn");
  if (gate) gate.hidden = false;
  if (shell) shell.hidden = true;
  if (logoutBtn) logoutBtn.hidden = true;
  const err = $("#loginError");
  if (err) {
    if (errorMessage) {
      err.hidden = false;
      err.textContent = errorMessage;
    } else {
      err.hidden = true;
      err.textContent = "";
    }
  }
  const user = $("#loginUsername");
  if (user) user.focus();
}

function showApp(displayName) {
  const gate = $("#loginGate");
  const shell = $("#appShell");
  const logoutBtn = $("#logoutBtn");
  const status = $("#sessionStatus");
  if (gate) gate.hidden = true;
  if (shell) shell.hidden = false;
  if (logoutBtn) logoutBtn.hidden = false;
  if (status) status.textContent = displayName ? `${displayName} · signed in` : "Signed in";
  applyFeatureVisibility();
}

function hasFeature(id) {
  return (state.features || []).some((f) => String(f).toLowerCase() === id);
}

function activatePanel(name) {
  document.querySelectorAll(".tab").forEach((b) => {
    const on = b.dataset.tab === name;
    b.classList.toggle("is-active", on);
    b.setAttribute("aria-selected", on ? "true" : "false");
  });
  document.querySelectorAll(".panel").forEach((p) => {
    const on = p.id === `panel-${name}`;
    p.classList.toggle("is-active", on);
    p.hidden = !on;
  });
}

function applyFeatureVisibility() {
  document.querySelectorAll("[data-feature]").forEach((el) => {
    el.hidden = !hasFeature(el.dataset.feature);
  });
  const active = document.querySelector(".tab.is-active");
  if (active && !active.hidden) {
    activatePanel(active.dataset.tab);
    return;
  }
  const first = [...document.querySelectorAll(".tab")].find((t) => !t.hidden);
  if (first) first.click();
  else activatePanel("none");
}

async function ensureSession() {
  const status = $("#sessionStatus");
  if (status) status.textContent = "Connecting…";

  if (!state.token) {
    showLogin();
    return;
  }

  try {
    const me = await api("/auth/me", { timeoutMs: 8000, skipAuthRedirect: true });
    const name = me?.display_name || state.displayName || me?.employee_id || "User";
    state.roles = me?.roles || [];
    state.features = me?.features || [];
    persistAuth(state.token, name);
    showApp(name);
  } catch (err) {
    clearAuth();
    // Stale/expired JWT is common after restart — show a clean sign-in prompt.
    showLogin("Please sign in to continue.");
  }
}

async function loginWithPassword(username, password) {
  const res = await fetch("/auth/login", {
    method: "POST",
    headers: { Accept: "application/json", "Content-Type": "application/json" },
    body: JSON.stringify({ username, password }),
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) {
    throw new Error(data?.error || data?.message || `HTTP ${res.status}`);
  }
  state.roles = data.roles || [];
  state.features = data.features || [];
  persistAuth(data.token || "", data.display_name || username);
  showApp(state.displayName || username);
}

async function logout() {
  try {
    if (state.token) {
      await api("/auth/logout", { method: "POST", timeoutMs: 5000, skipAuthRedirect: true });
    }
  } catch {
    // Client-side logout still proceeds.
  }
  clearAuth();
  state.sessionId = null;
  showLogin();
}

$("#loginForm")?.addEventListener("submit", async (e) => {
  e.preventDefault();
  const err = $("#loginError");
  const submit = $("#loginSubmit");
  if (err) { err.hidden = true; err.textContent = ""; }
  if (submit) submit.disabled = true;
  try {
    await loginWithPassword(
      $("#loginUsername")?.value?.trim() || "",
      $("#loginPassword")?.value || "");
    if ($("#loginPassword")) $("#loginPassword").value = "";
  } catch (ex) {
    if (err) {
      err.hidden = false;
      let msg = ex.message || "Sign-in failed.";
      if (/invalid username or password/i.test(msg)) {
        msg += " Check username or work email and password (8+ chars). Admins: Access → Users → Edit → Update password.";
      }
      err.textContent = msg;
    }
  } finally {
    if (submit) submit.disabled = false;
  }
});

$("#logoutBtn")?.addEventListener("click", () => {
  void logout();
});

/* Tabs */
document.querySelectorAll(".tab").forEach((btn) => {
  btn.addEventListener("click", () => {
    if (btn.hidden) return;
    activatePanel(btn.dataset.tab);
    if (btn.dataset.tab === "model") loadModel();
    if (btn.dataset.tab === "agents") loadAgents();
    if (btn.dataset.tab === "quotas") loadQuotas();
    if (btn.dataset.tab === "prompt") loadPrompt();
    if (btn.dataset.tab === "logs") renderTurnLogs();
    if (btn.dataset.tab === "api") loadApiPanel();
    if (btn.dataset.tab === "access") loadAccessPanel();
  });
});

/* Chat */
function addBubble(role, text, meta) {
  if (role === "status" || !meta) {
    const el = document.createElement("div");
    el.className = `bubble ${role}`;
    el.textContent = text;
    $("#transcript").appendChild(el);
    el.scrollIntoView({ behavior: "smooth", block: "end" });
    return el;
  }

  const wrap = document.createElement("div");
  wrap.className = `bubble-wrap ${role}`;
  if (meta) {
    const metaEl = document.createElement("div");
    const source = meta.answer_source || meta.answerSource || "";
    const kind = source.startsWith("agent:") ? "agent" : (source || "orchestrator");
    metaEl.className = `bubble-meta source-${kind === "agent" ? "agent" : "orchestrator"}`;
    metaEl.textContent = formatSourceLabel(source, meta.outcome);
    wrap.appendChild(metaEl);
  }
  const el = document.createElement("div");
  el.className = `bubble ${role}`;
  if (role === "assistant") {
    el.classList.add("rich");
    setAssistantContent(el, text || "");
  } else {
    el.textContent = text;
  }
  wrap.appendChild(el);
  const cites = renderCitations(meta);
  if (cites) wrap.appendChild(cites);
  if (role === "assistant" && meta) {
    const feedback = renderFeedbackActions(meta);
    if (feedback) wrap.appendChild(feedback);
  }
  $("#transcript").appendChild(wrap);
  wrap.scrollIntoView({ behavior: "smooth", block: "end" });
  return el;
}

function looksRtl(text) {
  return /[\u0600-\u06FF]/.test(text || "");
}

function inlineMd(text) {
  let s = escapeHtml(text);
  s = s.replace(/\*\*(.+?)\*\*/g, "<strong>$1</strong>");
  s = s.replace(/`([^`]+)`/g, "<code>$1</code>");
  return s;
}

/** "1. **Label:** value" / "- **Label:** value" / "Label: value" → structured sheet. */
const FACT_ROW_RE =
  /^\s*(?:(?:\d+)[.)]|[-*•])\s+(?:\*\*)?([^*\n:]+?)(?:\*\*)?\s*:\s*(.+?)\s*$/;
const BARE_FACT_RE = /^\s*(?:\*\*)?([A-Za-z\u0600-\u06FF][^*\n:]{1,80}?)(?:\*\*)?\s*:\s*(.+?)\s*$/;

function parseFactRow(line) {
  const t = line.trim();
  if (!t) return null;
  let m = t.match(FACT_ROW_RE);
  if (m) return { label: m[1].trim(), value: m[2].trim() };
  // Avoid treating long prose sentences with a colon as facts.
  m = t.match(BARE_FACT_RE);
  if (m && t.length < 220 && !t.includes(". ")) return { label: m[1].trim(), value: m[2].trim() };
  return null;
}

function isSectionLabel(line) {
  const t = line.trim();
  if (!t || t.length > 90) return false;
  if (/^#{1,3}\s+\S/.test(t)) return true;
  if (/[:：]\s*$/.test(t) && !parseFactRow(t)) return true;
  return /^(key components|overview|summary|details|المكونات|الملخص|التفاصيل)/i.test(t);
}

function extractPolicyTitle(text) {
  const named = text.match(
    /(?:document name|policy(?:\s+name)?|عنوان(?:\s+الوثيقة)?)\s*[:：]\s*\*?\*?([^*\n]+)/i
  );
  if (named?.[1]) return named[1].trim();
  const corp = text.match(/\b(Corporate[\w\s]+Policy)\b/i);
  if (corp?.[1]) return corp[1].trim();
  const ar = text.match(/\b(سياسة[\w\sء-ي]{3,40})/);
  if (ar?.[1]) return ar[1].trim();
  return null;
}

function renderDocSheet(factRows, title) {
  const headTitle =
    title ||
    (factRows[0]?.label?.toLowerCase().includes("document name")
      ? factRows[0].value
      : null);
  const skipFirst = Boolean(
    headTitle &&
      factRows[0] &&
      factRows[0].label.toLowerCase().includes("document name")
  );
  let html = `<div class="doc-sheet">`;
  if (headTitle) {
    html += `<div class="doc-sheet-head"><span class="doc-badge">Policy</span><h3>${inlineMd(headTitle)}</h3></div>`;
  }
  html += `<dl class="doc-facts">`;
  for (let k = 0; k < factRows.length; k++) {
    if (skipFirst && k === 0) continue;
    const row = factRows[k];
    html += `<div class="doc-fact"><dt>${inlineMd(row.label)}</dt><dd>${inlineMd(row.value)}</dd></div>`;
  }
  html += `</dl></div>`;
  return html;
}

function setAssistantContent(el, text) {
  const raw = text || "";
  el.dataset.raw = raw;
  if (!raw.trim()) {
    el.innerHTML = "";
    el.removeAttribute("dir");
    return;
  }
  if (looksRtl(raw)) el.setAttribute("dir", "rtl");
  else el.removeAttribute("dir");
  el.innerHTML = formatAssistantHtml(raw);
}

function formatAssistantHtml(text) {
  const lines = String(text).replace(/\r\n/g, "\n").split("\n");
  const parts = [];
  let i = 0;
  const policyTitle = extractPolicyTitle(text);
  let sheetEmitted = false;

  while (i < lines.length) {
    while (i < lines.length && !lines[i].trim()) i++;
    if (i >= lines.length) break;

    const factRows = [];
    let j = i;
    while (j < lines.length) {
      const t = lines[j].trim();
      if (!t) break;
      const row = parseFactRow(t);
      if (!row) break;
      factRows.push(row);
      j++;
    }

    // Two+ Label:value rows → sheet. A solitary row must still advance `i`
    // or the loop never moves (browser freeze when the agent answer arrives).
    if (factRows.length >= 2) {
      parts.push(renderDocSheet(factRows, sheetEmitted ? null : policyTitle));
      sheetEmitted = true;
      i = j;
      continue;
    }
    if (factRows.length === 1) {
      const row = factRows[0];
      parts.push(
        `<p class="md-p"><strong>${inlineMd(row.label)}:</strong> ${inlineMd(row.value)}</p>`
      );
      i = j;
      continue;
    }

    // Bullet / numbered list — promote label:value lists to the sheet.
    if (/^\s*([-*•]|\d+[.)])\s+\S/.test(lines[i])) {
      const listLines = [];
      while (i < lines.length && /^\s*([-*•]|\d+[.)])\s+\S/.test(lines[i])) {
        listLines.push(lines[i]);
        i++;
      }
      const asFacts = listLines.map((l) => parseFactRow(l));
      if (asFacts.length >= 2 && asFacts.every(Boolean)) {
        parts.push(renderDocSheet(asFacts, sheetEmitted ? null : policyTitle));
        sheetEmitted = true;
      } else {
        const ordered = /^\s*\d+[.)]/.test(listLines[0]);
        const tag = ordered ? "ol" : "ul";
        parts.push(`<${tag} class="md-list">`);
        for (const line of listLines) {
          const item = line.replace(/^\s*([-*•]|\d+[.)])\s+/, "");
          parts.push(`<li>${inlineMd(item)}</li>`);
        }
        parts.push(`</${tag}>`);
      }
      continue;
    }

    if (isSectionLabel(lines[i])) {
      const h = lines[i].trim().replace(/^#{1,3}\s+/, "").replace(/[:：]\s*$/, "");
      parts.push(`<h4 class="md-h">${inlineMd(h)}</h4>`);
      i++;
      continue;
    }

    const start = i;
    const para = [];
    while (i < lines.length && lines[i].trim()) {
      if (parseFactRow(lines[i]) || /^\s*([-*•]|\d+[.)])\s+\S/.test(lines[i]) || isSectionLabel(lines[i]))
        break;
      para.push(lines[i]);
      i++;
    }
    if (para.length) {
      const body = inlineMd(para.join(" ").replace(/\s+/g, " ").trim());
      parts.push(
        parts.length === 0 && policyTitle
          ? `<p class="md-lead">${body}</p>`
          : `<p class="md-p">${body}</p>`
      );
    } else if (i === start) {
      // Safety: never stall the tab on an unrecognized line.
      parts.push(`<p class="md-p">${inlineMd(lines[i])}</p>`);
      i++;
    }
  }

  const inner = parts.join("") || `<p class="md-p">${inlineMd(text)}</p>`;
  if (policyTitle || sheetEmitted) {
    return `<div class="answer-card">${inner}</div>`;
  }
  return inner;
}

function normalizeCitations(meta) {
  if (!meta) return [];
  const raw = meta.citations || meta.Citations;
  if (Array.isArray(raw) && raw.length) return raw;
  const sources = meta.sources || meta.Sources;
  if (Array.isArray(sources) && sources.length) {
    return sources.map((s) => ({ file_name: s, fileName: s }));
  }
  return [];
}

function renderCitations(meta) {
  const items = normalizeCitations(meta);
  if (!items.length) return null;

  const box = document.createElement("div");
  box.className = "citations is-collapsed";

  const toggle = document.createElement("button");
  toggle.type = "button";
  toggle.className = "citations-toggle";
  toggle.setAttribute("aria-expanded", "false");
  toggle.innerHTML = `
    <span class="citations-title">Citations (${items.length})</span>
    <span class="citations-hint">Show</span>
    <span class="citations-chevron" aria-hidden="true"></span>`;

  const panel = document.createElement("div");
  panel.className = "citations-panel";
  panel.hidden = true;

  const list = document.createElement("ol");
  list.className = "citations-list";
  for (const c of items) {
    const li = document.createElement("li");
    const file = c.file_name || c.fileName || c.document_id || c.documentId || "Source";
    const chunk = c.chunk_index ?? c.chunkIndex;
    const score = c.score;
    const head = document.createElement("div");
    head.className = "citation-file";
    head.textContent = chunk == null ? file : `${file} · chunk ${chunk}`;
    if (score != null && score !== "") {
      const sc = document.createElement("span");
      sc.className = "citation-score";
      sc.textContent = ` · ${Number(score).toFixed(2)}`;
      head.appendChild(sc);
    }
    li.appendChild(head);
    const snippet = c.snippet;
    if (snippet) {
      const sn = document.createElement("div");
      sn.className = "citation-snippet";
      sn.textContent = snippet;
      li.appendChild(sn);
    }
    list.appendChild(li);
  }
  panel.appendChild(list);

  const setOpen = (open) => {
    box.classList.toggle("is-collapsed", !open);
    box.classList.toggle("is-open", open);
    panel.hidden = !open;
    toggle.setAttribute("aria-expanded", open ? "true" : "false");
    const hint = toggle.querySelector(".citations-hint");
    if (hint) hint.textContent = open ? "Hide" : "Show";
  };

  toggle.addEventListener("click", () => setOpen(box.classList.contains("is-collapsed")));

  box.appendChild(toggle);
  box.appendChild(panel);
  return box;
}

function attachCitations(bubbleEl, meta) {
  const wrap = bubbleEl?.parentElement;
  if (!wrap) return;
  wrap.querySelector(".citations")?.remove();
  const cites = renderCitations(meta);
  if (cites) wrap.appendChild(cites);
}

function sessionResetMessage(reason) {
  return reason === "liked"
    ? "Session closed. Your next message starts a new session."
    : "Session expired after 5 minutes of inactivity. Your next message starts a new session.";
}

async function closeSession(reason) {
  try {
    await api("/v1/session", { method: "DELETE", timeoutMs: 8000 });
  } catch {
    // Ignore reset failures; forgetting the sticky session locally is still useful.
  }
  state.sessionId = null;
  state.lastAnswerAt = 0;
  state.lastAnswerSource = "";
  state.pendingContinuationMessage = null;
  state.pendingContinuationPrompt?.remove();
  state.pendingContinuationPrompt = null;
  if (state.idleTimer) {
    clearTimeout(state.idleTimer);
    state.idleTimer = null;
  }
  if (reason !== "new_request")
    addBubble("status", sessionResetMessage(reason));
}

function markAnswerActivity() {
  state.lastAnswerAt = Date.now();
  if (state.idleTimer) clearTimeout(state.idleTimer);
  state.idleTimer = setTimeout(() => {
    void closeSession("idle");
  }, 5 * 60 * 1000);
}

async function submitFeedback(meta, rating, comment = "") {
  const turnId = meta?.turn_id || meta?.turnId;
  if (!turnId) throw new Error("Missing turn id for feedback.");
  const source = meta?.answer_source || meta?.answerSource || "";
  const agentName = source.startsWith("agent:") ? source.slice(6) : null;
  return api("/v1/feedback", {
    method: "POST",
    timeoutMs: 8000,
    body: JSON.stringify({
      turn_id: turnId,
      rating,
      comment: comment || null,
      corrected_answer: null,
      answer_source: source || null,
      agent_name: agentName,
    }),
  });
}

async function submitCorrection(meta, correctedAnswer, comment = "") {
  const turnId = meta?.turn_id || meta?.turnId;
  if (!turnId) throw new Error("Missing turn id for feedback.");
  const source = meta?.answer_source || meta?.answerSource || "";
  const agentName = source.startsWith("agent:") ? source.slice(6) : null;
  return api("/v1/feedback", {
    method: "POST",
    timeoutMs: 8000,
    body: JSON.stringify({
      turn_id: turnId,
      rating: -1,
      comment: comment || "User correction submitted",
      corrected_answer: correctedAnswer,
      answer_source: source || null,
      agent_name: agentName,
    }),
  });
}

function setFeedbackState(row, selected) {
  row.querySelectorAll(".feedback-btn").forEach((btn) => {
    const on = btn.dataset.rating === selected;
    btn.classList.toggle("is-selected", on);
    btn.disabled = on;
  });
  const note = row.querySelector(".feedback-note");
  if (note) note.textContent = "Feedback saved";
}

function renderFeedbackActions(meta) {
  const turnId = meta?.turn_id || meta?.turnId;
  if (!turnId) return null;

  const row = document.createElement("div");
  row.className = "feedback-row";
  row.innerHTML = `
    <span class="feedback-label">Was this helpful?</span>
    <button type="button" class="feedback-btn" data-rating="up" aria-label="Like response">👍</button>
    <button type="button" class="feedback-btn" data-rating="down" aria-label="Dislike response">👎</button>
    <button type="button" class="feedback-btn" data-rating="correct" aria-label="Correct response">Correct</button>
    <span class="feedback-note" aria-live="polite"></span>`;

  row.querySelector('[data-rating="up"]')?.addEventListener("click", async () => {
    try {
      await submitFeedback(meta, 1);
      setFeedbackState(row, "up");
      toast("Thanks for the feedback");
      if (window.confirm("Start a new session now and close this one?")) {
        await closeSession("liked");
      }
    } catch (err) {
      row.querySelector(".feedback-note").textContent = err.message || String(err);
      toast(err.message || String(err), "error");
    }
  });

  row.querySelector('[data-rating="down"]')?.addEventListener("click", async () => {
    const comment = window.prompt("What was wrong with this answer? This will be saved for future tuning.", "") || "";
    try {
      await submitFeedback(meta, -1, comment);
      setFeedbackState(row, "down");
      toast("Feedback saved");
    } catch (err) {
      row.querySelector(".feedback-note").textContent = err.message || String(err);
      toast(err.message || String(err), "error");
    }
  });

  row.querySelector('[data-rating="correct"]')?.addEventListener("click", async () => {
    const corrected = window.prompt("Provide the corrected answer. This will be saved for future tuning.", meta?.answer || "") || "";
    if (!corrected.trim()) return;
    const comment = window.prompt("Optional note about the correction:", "") || "";
    try {
      await submitCorrection(meta, corrected.trim(), comment);
      setFeedbackState(row, "correct");
      toast("Correction saved");
    } catch (err) {
      row.querySelector(".feedback-note").textContent = err.message || String(err);
      toast(err.message || String(err), "error");
    }
  });

  return row;
}

function formatSourceLabel(source, outcome) {
  if (source?.startsWith("agent:")) return `From agent · ${source.slice(6)}`;
  if (source === "router") return "From router LLM (not an agent)";
  if (source === "orchestrator") return `Orchestrator · ${outcome || "out_of_scope"}`;
  return source || "Unknown source";
}

function renderContinuationPrompt(message, input) {
  state.pendingContinuationPrompt?.remove();

  const wrap = document.createElement("div");
  wrap.className = "bubble-wrap assistant";

  const meta = document.createElement("div");
  meta.className = "bubble-meta source-orchestrator";
  meta.textContent = "Continue this agent session?";

  const bubble = document.createElement("div");
  bubble.className = "bubble assistant";
  bubble.textContent = "Is this related to the last request, or is it a new request?";

  const actions = document.createElement("div");
  actions.className = "choice-row";
  actions.innerHTML = `
    <button type="button" class="choice-btn" data-choice="related">Related</button>
    <button type="button" class="choice-btn" data-choice="new">New request</button>`;

  const cleanup = () => {
    state.pendingContinuationPrompt?.remove();
    state.pendingContinuationPrompt = null;
  };

  actions.querySelector('[data-choice="related"]')?.addEventListener("click", async () => {
    cleanup();
    const pending = state.pendingContinuationMessage;
    state.pendingContinuationMessage = null;
    if (pending) await sendChatMessage(pending, input);
  });

  actions.querySelector('[data-choice="new"]')?.addEventListener("click", async () => {
    cleanup();
    const pending = state.pendingContinuationMessage;
    state.pendingContinuationMessage = null;
    await closeSession("new_request");
    if (pending) await sendChatMessage(pending, input);
  });

  wrap.appendChild(meta);
  wrap.appendChild(bubble);
  wrap.appendChild(actions);
  $("#transcript").appendChild(wrap);
  wrap.scrollIntoView({ behavior: "smooth", block: "end" });
  state.pendingContinuationPrompt = wrap;
}

function recordTurnLog(entry) {
  state.turnLogs.unshift({
    at: new Date().toISOString(),
    ...entry,
  });
  if (state.turnLogs.length > 50) state.turnLogs.length = 50;
  renderTurnLogs();
}

function renderTurnLogs() {
  const root = $("#turnLogs");
  if (!root) return;
  if (!state.turnLogs.length) {
    root.innerHTML = `<p class="hint">No turns yet. Send a chat message to see routing logs.</p>`;
    return;
  }
  root.innerHTML = state.turnLogs.map((t) => {
    const src = t.answer_source || t.answerSource || "";
    const srcClass = src.startsWith("agent:") ? "src-agent" : "src-other";
    const tools = Array.isArray(t.tool_calls || t.toolCalls)
      ? (t.tool_calls || t.toolCalls)
      : [];
    const toolLine = tools.length
      ? tools.map((x) => `${x.agent} (${x.status}, ${x.latency_ms ?? x.latencyMs ?? "?"}ms)`).join(", ")
      : "none";
    return `<article class="turn-log">
      <div class="turn-log-head">
        <span class="${srcClass}">${escapeHtml(formatSourceLabel(src, t.outcome))}</span>
        <span>outcome: ${escapeHtml(t.outcome || "")}</span>
        <span>${t.latency_ms ?? t.latencyMs ?? "?"}ms</span>
        <span>${escapeHtml(t.at || "")}</span>
      </div>
      <div class="hint">tools: ${escapeHtml(toolLine)}</div>
      <pre>${escapeHtml(JSON.stringify(t, null, 2))}</pre>
    </article>`;
  }).join("");
}

$("#clearLogsBtn")?.addEventListener("click", () => {
  state.turnLogs = [];
  renderTurnLogs();
});

// Agents (esp. knowledge) often take 10–40s. Cap hard so the UI never spins forever.
const CHAT_CLIENT_TIMEOUT_MS = 90_000;
let activeChatAbort = null;

$("#stopBtn")?.addEventListener("click", () => {
  activeChatAbort?.abort();
});

async function sendChatMessage(message, input) {
  addBubble("user", message);
  if (input) input.value = "";
  $("#sendBtn").disabled = true;
  const stopBtn = $("#stopBtn");
  if (stopBtn) stopBtn.hidden = false;

  // Stream mode left the browser stuck on "Calling Tickets…" even after the
  // server finished — always use JSON so answers always land.
  const ac = new AbortController();
  activeChatAbort = ac;
  const timer = setTimeout(() => ac.abort(), CHAT_CLIENT_TIMEOUT_MS);
  const started = Date.now();
  const waiting = addBubble(
    "status",
    "Waiting for agent… tickets ~5–15s, knowledge ~15–40s (max 90s)."
  );
  const tick = setInterval(() => {
    const s = Math.round((Date.now() - started) / 1000);
    waiting.textContent = `Waiting for agent… ${s}s (tickets ~5–15s, knowledge ~15–40s).`;
  }, 1000);

  try {
    const data = await api("/v1/chat?stream=false", {
      method: "POST",
      body: JSON.stringify({ message, session_id: state.sessionId, locale: "ar" }),
      signal: ac.signal,
      timeoutMs: CHAT_CLIENT_TIMEOUT_MS,
    });
    clearInterval(tick);
    waiting.remove();
    state.sessionId = data.sessionId || data.session_id || state.sessionId;
    state.lastAnswerSource = data.answer_source || data.answerSource || "";
    markAnswerActivity();
    recordTurnLog({ userMessage: message, ...data });
    addBubble("assistant", data.answer || JSON.stringify(data), data);
  } catch (err) {
    clearInterval(tick);
    waiting.remove();
    const aborted = err?.name === "AbortError" || /timed out/i.test(err?.message || "");
    const msg = aborted
      ? (ac.signal.aborted && (Date.now() - started) < CHAT_CLIENT_TIMEOUT_MS - 500
        ? "Stopped."
        : "Timed out after 90s. Try again — the agent took too long.")
      : (err.message || String(err));
    addBubble("status", msg);
    toast(msg, aborted && msg === "Stopped." ? "ok" : "error");
  } finally {
    clearInterval(tick);
    clearTimeout(timer);
    activeChatAbort = null;
    if (stopBtn) stopBtn.hidden = true;
    $("#sendBtn").disabled = false;
    input?.focus();
  }
}

$("#chatForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const input = $("#chatInput");
  const message = input.value.trim();
  if (!message) return;

  if (state.lastAnswerAt && Date.now() - state.lastAnswerAt >= 5 * 60 * 1000) {
    await closeSession("idle");
  }

  if (state.lastAnswerSource.startsWith("agent:")) {
    state.pendingContinuationMessage = message;
    renderContinuationPrompt(message, input);
    return;
  }

  await sendChatMessage(message, input);
});

function applyDoneMeta(assistantEl, payload) {
  if (!payload) return;
  state.sessionId = payload.session_id || payload.sessionId || state.sessionId;
  const meta = assistantEl.parentElement?.querySelector(".bubble-meta");
  if (meta) {
    const src = payload.answer_source || payload.answerSource || "";
    meta.className = `bubble-meta source-${src.startsWith("agent:") ? "agent" : "orchestrator"}`;
    meta.textContent = formatSourceLabel(src, payload.outcome);
  }
  attachCitations(assistantEl, payload);
}

/** Parse one SSE event block (event/data lines separated by blank lines). */
function consumeSseBlock(block, handlers) {
  const lines = block.split(/\r?\n/).filter((l) => l.length > 0);
  let eventType = "message";
  const dataLines = [];
  for (const line of lines) {
    if (line.startsWith("event:")) eventType = line.slice(6).trim();
    else if (line.startsWith("data:")) dataLines.push(line.slice(5).trimStart());
  }
  if (!dataLines.length) return;
  const raw = dataLines.join("\n");
  let payload;
  try { payload = JSON.parse(raw); } catch { payload = raw; }
  handlers(eventType, payload);
}

async function chatStream(message, signal) {
  const assistant = addBubble("assistant", "Waiting for agent…", { answer_source: "…", outcome: "pending" });
  assistant.classList.add("is-waiting");
  const res = await fetch("/v1/chat?stream=true", {
    method: "POST",
    headers: {
      Authorization: `Bearer ${state.token}`,
      "Content-Type": "application/json",
      Accept: "text/event-stream",
    },
    body: JSON.stringify({ message, session_id: state.sessionId, locale: "en" }),
    signal,
  });

  if (!res.ok) {
    const t = await res.text();
    throw new Error(t || res.statusText);
  }

  const reader = res.body.getReader();
  const decoder = new TextDecoder();
  let buffer = "";
  let donePayload = null;
  let streamed = "";
  let renderScheduled = false;
  let finished = false;

  const showAnswer = (text) => {
    assistant.classList.remove("is-waiting");
    setAssistantContent(assistant, text || "");
  };

  const flushRender = () => {
    renderScheduled = false;
    if (streamed) showAnswer(streamed);
  };

  const onEvent = (eventType, payload) => {
    if (eventType === "token") {
      const piece = (payload && (payload.token || payload.text)) || "";
      if (!piece) return;
      streamed += piece;
      if (!renderScheduled) {
        renderScheduled = true;
        requestAnimationFrame(flushRender);
      }
      return;
    }
    if (eventType === "status") {
      // Status stays in its own bubble — never overwrite the answer bubble.
      const agent = payload?.agent || payload?.Agent || "";
      const text = payload?.text || payload?.message || payload?.Message || "…";
      addBubble("status", agent ? `${text} (${agent})` : text);
      return;
    }
    if (eventType === "confirmation") {
      addBubble("status", `Confirm: ${payload?.draft_summary || payload?.draftSummary || ""}`);
      return;
    }
    if (eventType === "done") {
      donePayload = payload;
      applyDoneMeta(assistant, payload);
      const answer = (payload?.answer || streamed || "").trim();
      if (answer) {
        streamed = answer;
        showAnswer(answer);
      }
      finished = true;
      return;
    }
    if (eventType === "error") {
      throw new Error(payload?.message || payload?.Message || "Chat error");
    }
  };

  try {
    while (!finished) {
      const { done, value } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true }).replace(/\r\n/g, "\n").replace(/\r/g, "\n");
      const blocks = buffer.split("\n\n");
      buffer = blocks.pop() || "";
      for (const block of blocks) {
        if (!block.trim()) continue;
        consumeSseBlock(block, onEvent);
        if (finished) break;
      }
    }

    if (buffer.trim()) consumeSseBlock(buffer, onEvent);
  } finally {
    try { await reader.cancel(); } catch { /* ignore */ }
  }

  const finalAnswer = (donePayload?.answer || streamed || "(no reply text)").trim();
  showAnswer(finalAnswer);
  applyDoneMeta(assistant, donePayload);
  if (donePayload) {
    recordTurnLog({
      userMessage: message,
      answer: finalAnswer,
      ...donePayload,
    });
  }
}

/* Agents */
async function loadAgents() {
  state.agents = await api("/admin/agents");
  renderAgentList();
  if (!state.selected && state.agents.length) {
    selectAgent(state.agents[0].name);
  } else if (state.selected) {
    const again = state.agents.find((a) => a.name === state.selected);
    if (again) fillAgentForm(again);
  }
}

function renderAgentList() {
  const list = $("#agentList");
  list.innerHTML = "";
  for (const a of state.agents) {
    const li = document.createElement("li");
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = a.name === state.selected ? "is-selected" : "";
    btn.innerHTML = `<strong>${escapeHtml(a.displayName || a.name)}</strong>
      <span class="meta">${escapeHtml(a.name)} · ${a.enabled ? "on" : "off"}${a.writes ? " · writes" : ""}</span>`;
    btn.addEventListener("click", () => selectAgent(a.name));
    li.appendChild(btn);
    list.appendChild(li);
  }
}

function selectAgent(name) {
  state.selected = name;
  const agent = state.agents.find((a) => a.name === name);
  renderAgentList();
  if (agent) fillAgentForm(agent);
}

function fillAgentForm(a) {
  $("#agentName").value = a.name || "";
  $("#agentName").readOnly = true;
  $("#agentDisplayName").value = a.displayName || "";
  $("#agentEnabled").checked = !!a.enabled;
  $("#agentDescription").value = a.description || "";
  $("#agentEndpoint").value = a.endpoint || "";
  $("#agentAuth").value = a.auth || "none";
  $("#agentTimeout").value = a.timeoutS ?? 30;
  $("#agentRetries").value = a.retries ?? 0;
  $("#agentWrites").checked = !!a.writes;
  $("#agentMaxCalls").value = a.maxCallsPerRequest ?? 2;
  $("#agentRoles").value = (a.allowedRoles || ["*"]).join(", ");
  $("#agentExamples").value = (a.examples || []).join("\n");
  $("#agentStatusMessage").value = a.statusMessage || "";
  $("#agentApiKey").value = "";
  $("#agentApiKey").placeholder = a.apiKey ? "Saved key hidden — leave blank to keep" : "Optional API key";
  $("#agentForm").dataset.extra = JSON.stringify(a.extraParameters || {});
  $("#agentTestOut").hidden = true;
}

function readAgentForm() {
  const apiKey = $("#agentApiKey").value.trim();
  let extraParameters = {};
  try { extraParameters = JSON.parse($("#agentForm").dataset.extra || "{}"); } catch { /* ignore */ }
  return {
    name: $("#agentName").value.trim(),
    displayName: $("#agentDisplayName").value.trim(),
    enabled: $("#agentEnabled").checked,
    description: $("#agentDescription").value.trim(),
    endpoint: $("#agentEndpoint").value.trim(),
    auth: $("#agentAuth").value,
    apiKey: apiKey || null,
    writes: $("#agentWrites").checked,
    timeoutS: Number($("#agentTimeout").value),
    retries: Number($("#agentRetries").value),
    allowedRoles: $("#agentRoles").value.split(",").map((s) => s.trim()).filter(Boolean),
    maxCallsPerRequest: Number($("#agentMaxCalls").value),
    statusMessage: $("#agentStatusMessage").value.trim() || null,
    examples: $("#agentExamples").value.split("\n").map((s) => s.trim()).filter(Boolean),
    useWhen: [],
    doNotUseWhen: [],
    extraParameters,
  };
}

function applyAgentToForm(a, { unlockName = false } = {}) {
  state.selected = a.name;
  $("#agentName").value = a.name || "";
  $("#agentName").readOnly = !unlockName && !!a.name;
  $("#agentDisplayName").value = a.displayName || "";
  $("#agentEnabled").checked = a.enabled !== false;
  $("#agentDescription").value = a.description || "";
  $("#agentEndpoint").value = a.endpoint || "";
  $("#agentAuth").value = a.auth || "none";
  $("#agentTimeout").value = a.timeoutS ?? 30;
  $("#agentRetries").value = a.retries ?? 0;
  $("#agentWrites").checked = !!a.writes;
  $("#agentMaxCalls").value = a.maxCallsPerRequest ?? 2;
  $("#agentRoles").value = (a.allowedRoles || ["*"]).join(", ");
  $("#agentExamples").value = (a.examples || []).join("\n");
  $("#agentStatusMessage").value = a.statusMessage || "";
  $("#agentApiKey").value = a.apiKey && a.apiKey !== "[REDACTED]" ? a.apiKey : "";
  $("#agentApiKey").placeholder = a.apiKey ? "Key loaded from curl — edit if needed" : "Optional API key";
  // Keep extraParameters on the agent via dataset for save
  $("#agentForm").dataset.extra = JSON.stringify(a.extraParameters || {});
}

async function importFromCurl(save) {
  const curl = $("#curlPaste").value.trim();
  if (!curl) {
    toast("Paste a curl command first", "error");
    return;
  }

  const preferredName = $("#agentName").value.trim() || undefined;
  try {
    const result = await api("/admin/agents/from-curl", {
      method: "POST",
      body: JSON.stringify({ curl, name: preferredName, save }),
    });

    const notes = $("#curlNotes");
    notes.hidden = false;
    notes.textContent = (result.notes || []).join("\n");

    if (result.agent) {
      applyAgentToForm(result.agent, { unlockName: !save });
      if (!save) renderAgentList();
    }

    if (save) {
      toast(`Imported & saved ${result.agent?.name || "agent"}`);
      await loadAgents();
      if (result.agent?.name) selectAgent(result.agent.name);
    } else {
      toast("Form filled from curl — review and Save agent");
    }
  } catch (err) {
    toast(err.message, "error");
  }
}

$("#parseCurlBtn").addEventListener("click", () => importFromCurl(false));
$("#saveCurlBtn").addEventListener("click", () => importFromCurl(true));

$("#newAgentBtn").addEventListener("click", () => {
  state.selected = null;
  $("#agentName").readOnly = false;
  $("#agentName").value = "";
  $("#agentDisplayName").value = "";
  $("#agentEnabled").checked = true;
  $("#agentDescription").value = "";
  $("#agentEndpoint").value = "http://127.0.0.1:5102/newagent/agent";
  $("#agentAuth").value = "none";
  $("#agentTimeout").value = 30;
  $("#agentRetries").value = 0;
  $("#agentWrites").checked = false;
  $("#agentMaxCalls").value = 2;
  $("#agentRoles").value = "*";
  $("#agentExamples").value = "";
  $("#agentStatusMessage").value = "";
  $("#agentApiKey").value = "";
  $("#agentApiKey").placeholder = "Optional API key";
  renderAgentList();
});

$("#agentForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const body = readAgentForm();
  try {
    await api(`/admin/agents/${encodeURIComponent(body.name)}`, {
      method: "PUT",
      body: JSON.stringify(body),
    });
    toast(`Saved ${body.name}`);
    state.selected = body.name;
    await loadAgents();
  } catch (err) {
    toast(err.message, "error");
  }
});

$("#deleteAgentBtn").addEventListener("click", async () => {
  const name = $("#agentName").value.trim();
  if (!name || !confirm(`Delete agent "${name}"?`)) return;
  try {
    await api(`/admin/agents/${encodeURIComponent(name)}`, { method: "DELETE" });
    toast(`Deleted ${name}`);
    state.selected = null;
    await loadAgents();
  } catch (err) {
    toast(err.message, "error");
  }
});

$("#testAgentBtn").addEventListener("click", async () => {
  const name = $("#agentName").value.trim();
  if (!name) return;

  const btn = $("#testAgentBtn");
  const out = $("#agentTestOut");
  btn.disabled = true;
  btn.classList.add("is-loading");
  btn.dataset.label = btn.dataset.label || btn.textContent;
  btn.textContent = "Testing…";
  out.hidden = false;
  out.textContent = "Calling agent…";

  try {
    const result = await api(`/admin/agents/${encodeURIComponent(name)}/test`, { method: "POST" });
    out.textContent = JSON.stringify(result, null, 2);
    const status = result?.response?.status || "";
    if (status === "error" || status === "timeout" || status === "circuit_open")
      toast(result?.response?.answer || "Agent test failed", "error");
    else
      toast(`Test ok · ${status || "done"}`);
  } catch (err) {
    out.textContent = err.message;
    toast(err.message, "error");
  } finally {
    btn.disabled = false;
    btn.classList.remove("is-loading");
    btn.textContent = btn.dataset.label || "Test";
  }
});

$("#reloadConfigBtn").addEventListener("click", async () => {
  try {
    const r = await api("/admin/reload", { method: "POST" });
    toast(`Reloaded · config v${r.configVersion ?? r.config_version}`);
    await loadAgents();
  } catch (err) {
    toast(err.message, "error");
  }
});

/* Model (router LLM) */
async function loadModel() {
  const orch = await api("/admin/orchestrator");
  state.orchestrator = orch;
  const routingKey = orch.routing?.model || "router";
  const models = orch.models || {};
  const model = models[routingKey] || Object.values(models)[0] || {};

  $("#routingModelKey").value = routingKey;
  $("#modelBaseUrl").value = model.baseUrl || "";
  $("#modelTemperature").value = model.temperature ?? 0;
  $("#modelMaxTokens").value = model.maxTokens ?? 800;
  $("#modelTimeout").value = model.timeoutS ?? 60;
  $("#modelApiKey").value = "";

  const hasKey = !!model.apiKey && model.apiKey !== "";
  const redacted = model.apiKey === "[REDACTED]";
  $("#modelApiKeyHint").textContent = redacted || hasKey
    ? "A key is already configured. Enter a new value only if you want to replace it."
    : "No API key set yet. Paste your key here and Save model.";
  $("#modelApiKey").placeholder = redacted || hasKey
    ? "Leave blank to keep the current key"
    : "sk-… or your provider key";

  await refreshInstalledModels(model.model || "");
}

async function refreshInstalledModels(selectedName) {
  const select = $("#modelName");
  const hint = $("#modelListHint");
  const baseUrl = $("#modelBaseUrl").value.trim();
  const apiKey = $("#modelApiKey").value.trim();
  const preferred = selectedName || select.value || "";

  select.innerHTML = `<option value="">Loading models…</option>`;
  select.disabled = true;
  hint.textContent = "Fetching installed models…";

  try {
    const qs = new URLSearchParams();
    if (baseUrl) qs.set("baseUrl", baseUrl);
    if (apiKey) qs.set("apiKey", apiKey);
    const data = await api(`/admin/models/available?${qs.toString()}`);
    const list = Array.isArray(data.models) ? data.models : [];

    select.innerHTML = "";
    if (list.length === 0) {
      select.innerHTML = `<option value="">No models found</option>`;
      hint.textContent = "No models returned. Check Base URL (Ollama/vLLM must be reachable).";
    } else {
      for (const name of list) {
        const opt = document.createElement("option");
        opt.value = name;
        opt.textContent = name;
        select.appendChild(opt);
      }
      if (preferred && ![...select.options].some((o) => o.value === preferred)) {
        const opt = document.createElement("option");
        opt.value = preferred;
        opt.textContent = `${preferred} (configured)`;
        select.prepend(opt);
      }
      select.value = preferred && [...select.options].some((o) => o.value === preferred)
        ? preferred
        : select.options[0].value;
      hint.textContent = `${list.length} model(s) installed at this endpoint.`;
    }
  } catch (err) {
    select.innerHTML = preferred
      ? `<option value="${escapeHtml(preferred)}">${escapeHtml(preferred)}</option>`
      : `<option value="">Failed to load</option>`;
    if (preferred) select.value = preferred;
    hint.textContent = `Could not list models: ${err.message}`;
    toast(err.message, "error");
  } finally {
    select.disabled = false;
  }
}

$("#refreshModelsBtn").addEventListener("click", () => refreshInstalledModels($("#modelName").value));
$("#modelBaseUrl").addEventListener("change", () => refreshInstalledModels($("#modelName").value));

$("#modelForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  try {
    const orch = state.orchestrator || await api("/admin/orchestrator");
    const key = $("#routingModelKey").value.trim() || "router";
    const apiKeyInput = $("#modelApiKey").value.trim();

    const models = { ...(orch.models || {}) };
    const previous = models[key] || {};
    models[key] = {
      ...previous,
      baseUrl: $("#modelBaseUrl").value.trim(),
      model: $("#modelName").value.trim(),
      temperature: Number($("#modelTemperature").value),
      maxTokens: Number($("#modelMaxTokens").value),
      timeoutS: Number($("#modelTimeout").value),
      // blank / [REDACTED] → server keeps existing secret
      apiKey: apiKeyInput || previous.apiKey || null,
    };

    const body = {
      ...orch,
      models,
      routing: {
        ...(orch.routing || {}),
        model: key,
      },
    };

    await api("/admin/orchestrator", { method: "PUT", body: JSON.stringify(body) });
    toast("Model settings saved");
    $("#modelApiKey").value = "";
    await loadModel();
  } catch (err) {
    toast(err.message, "error");
  }
});

/* Quotas */
async function loadQuotas() {
  const q = await api("/admin/quotas");
  $("#quotaTimezone").value = q.timezone || "Asia/Riyadh";
  $("#quotaDefault").value = q.defaultDailyRequests ?? q.default_daily_requests ?? 5;
  $("#quotaCountConfirmations").checked = !!(q.countConfirmations ?? q.count_confirmations);
  $("#quotaByRole").value = JSON.stringify(q.byRole || q.by_role || {}, null, 2);
  $("#quotaMessage").value = q.messageWhenExceeded || q.message_when_exceeded || "";
}

$("#quotasForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  let byRole = {};
  try { byRole = JSON.parse($("#quotaByRole").value || "{}"); }
  catch { toast("by_role must be valid JSON", "error"); return; }

  const body = {
    timezone: $("#quotaTimezone").value.trim(),
    defaultDailyRequests: Number($("#quotaDefault").value),
    byRole,
    exemptEmployeeIds: [],
    countConfirmations: $("#quotaCountConfirmations").checked,
    messageWhenExceeded: $("#quotaMessage").value,
  };

  try {
    await api("/admin/quotas", { method: "PUT", body: JSON.stringify(body) });
    toast("Quotas saved");
  } catch (err) {
    toast(err.message, "error");
  }
});

/* Prompt */
async function loadPrompt() {
  const p = await api("/admin/prompt");
  $("#promptBody").value = p.prompt || "";
}

$("#promptForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  try {
    await api("/admin/prompt", {
      method: "PUT",
      headers: { "Content-Type": "text/plain" },
      body: $("#promptBody").value,
    });
    toast("Prompt saved");
  } catch (err) {
    toast(err.message, "error");
  }
});

function escapeHtml(s) {
  return String(s ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;");
}

/* Third-party API tab */
function fillCurlPlaceholders(curl) {
  const base = window.location.origin;
  const key = state.lastCreatedApiKey || "orch_live_YOUR_TOKEN";
  return String(curl || "")
    .replaceAll("{{BASE_URL}}", base)
    .replaceAll("{{API_KEY}}", key)
    .replaceAll("{{USER_EMAIL}}", "user@company.com");
}

async function loadApiPanel() {
  await Promise.all([loadApiKeys(), loadApiDocs()]);
}

async function loadApiKeys() {
  const host = $("#apiKeyList");
  if (!host) return;
  try {
    const data = await api("/admin/api-keys", { timeoutMs: 10000 });
    const items = data?.items || [];
    if (!items.length) {
      host.innerHTML = `<p class="hint">No API keys yet. Generate one to share with a third party.</p>`;
      return;
    }
    host.innerHTML = items.map((k) => {
      const active = k.is_active !== false;
      return `<div class="api-key-row ${active ? "" : "is-revoked"}">
        <div>
          <strong>${escapeHtml(k.name || "")}</strong>
          <div class="hint">${escapeHtml(k.key_prefix || "")}… · ${escapeHtml(k.roles || "")}${active ? "" : " · revoked"}</div>
        </div>
        ${active ? `<button type="button" class="btn danger" data-revoke-key="${escapeHtml(k.id)}">Revoke</button>` : ""}
      </div>`;
    }).join("");
  } catch (err) {
    host.innerHTML = `<p class="hint">Failed to load keys: ${escapeHtml(err.message)}</p>`;
  }
}

async function loadApiDocs() {
  const host = $("#apiDocsList");
  if (!host) return;
  try {
    const data = await api("/admin/api-docs", { timeoutMs: 10000 });
    state.apiDocs = data?.items || [];
    renderApiDocs($("#apiDocsFilter")?.value || "");
  } catch (err) {
    host.innerHTML = `<p class="hint">Failed to load docs: ${escapeHtml(err.message)}</p>`;
  }
}

function renderApiDocs(filter) {
  const host = $("#apiDocsList");
  if (!host) return;
  const q = String(filter || "").trim().toLowerCase();
  const items = (state.apiDocs || []).filter((it) => {
    if (!q) return true;
    const blob = `${it.group} ${it.name} ${it.description} ${it.method} ${it.path}`.toLowerCase();
    return blob.includes(q);
  });
  if (!items.length) {
    host.innerHTML = `<p class="hint">No matching actions.</p>`;
    return;
  }
  host.innerHTML = items.map((it) => {
    const curl = fillCurlPlaceholders(it.curl);
    return `<article class="api-doc-card">
      <div class="api-doc-head">
        <div>
          <p class="section-label">${escapeHtml(it.group || "")}</p>
          <h4>${escapeHtml(it.name || "")}</h4>
          <p class="hint">${escapeHtml(it.description || "")}</p>
          <code class="api-doc-route">${escapeHtml(it.method)} ${escapeHtml(it.path)}</code>
        </div>
        <button type="button" class="btn secondary" data-copy-curl="${escapeHtml(it.id)}">Copy curl</button>
      </div>
      <pre class="out api-doc-curl" data-curl-id="${escapeHtml(it.id)}">${escapeHtml(curl)}</pre>
    </article>`;
  }).join("");
}

$("#apiKeyForm")?.addEventListener("submit", async (e) => {
  e.preventDefault();
  const name = $("#apiKeyName")?.value?.trim() || "";
  try {
    const created = await api("/admin/api-keys", {
      method: "POST",
      body: JSON.stringify({ name }),
      timeoutMs: 10000,
    });
    state.lastCreatedApiKey = created?.token || "";
    const box = $("#apiKeySecretBox");
    const secret = $("#apiKeySecret");
    if (box && secret) {
      box.hidden = false;
      secret.textContent = created?.token || "";
    }
    if ($("#apiKeyName")) $("#apiKeyName").value = "";
    toast("API key created — copy it now");
    await loadApiKeys();
    renderApiDocs($("#apiDocsFilter")?.value || "");
  } catch (err) {
    toast(err.message, "error");
  }
});

$("#copyApiKeyBtn")?.addEventListener("click", async () => {
  const text = $("#apiKeySecret")?.textContent || state.lastCreatedApiKey || "";
  if (!text) return;
  try {
    await navigator.clipboard.writeText(text);
    toast("Token copied");
  } catch {
    toast("Could not copy token", "error");
  }
});

$("#apiKeyList")?.addEventListener("click", async (e) => {
  const btn = e.target.closest("[data-revoke-key]");
  if (!btn) return;
  const id = btn.getAttribute("data-revoke-key");
  if (!id || !confirm("Revoke this API key?")) return;
  try {
    await api(`/admin/api-keys/${id}`, { method: "DELETE", timeoutMs: 10000 });
    toast("API key revoked");
    await loadApiKeys();
  } catch (err) {
    toast(err.message, "error");
  }
});

$("#apiDocsFilter")?.addEventListener("input", (e) => {
  renderApiDocs(e.target.value);
});

$("#apiDocsList")?.addEventListener("click", async (e) => {
  const btn = e.target.closest("[data-copy-curl]");
  if (!btn) return;
  const id = btn.getAttribute("data-copy-curl");
  const pre = $(`#apiDocsList [data-curl-id="${CSS.escape(id)}"]`);
  const text = pre?.textContent || "";
  if (!text) return;
  try {
    await navigator.clipboard.writeText(text);
    toast("Curl copied");
  } catch {
    toast("Could not copy curl", "error");
  }
});

const ASSIGNABLE_ROLE_PREFIX = "orchestrator.";

function roleBadge(role) {
  return `<span class="role-chip">${escapeHtml(role)}</span>`;
}

function renderRolePickers() {
  const assignable = (state.roleCatalog || []).filter((r) => r.id?.startsWith(ASSIGNABLE_ROLE_PREFIX));
  const html = assignable.map((r) => `
    <label class="check tight" title="${escapeHtml(r.description)}">
      <input type="checkbox" value="${escapeHtml(r.id)}" data-role-id="${escapeHtml(r.id)}" />
      ${escapeHtml(r.title)} <code>${escapeHtml(r.id)}</code>
    </label>`).join("");
  $("#groupRolePick") && ($("#groupRolePick").innerHTML = html);
  $("#userDirectRolePick") && ($("#userDirectRolePick").innerHTML = html);
}

function renderRoleCatalog() {
  const el = $("#roleCatalog");
  if (!el) return;
  const items = state.roleCatalog || [];
  el.innerHTML = items.length
    ? `<div class="role-catalog-grid">${items.map((r) => `
      <article class="role-card">
        <h4>${escapeHtml(r.title)}</h4>
        <code>${escapeHtml(r.id)}</code>
        <p>${escapeHtml(r.description)}</p>
      </article>`).join("")}</div>`
    : '<p class="hint">Loading role catalog…</p>';
}

function getCheckedRoles(containerSel) {
  return [...(document.querySelectorAll(`${containerSel} input[type=checkbox]:checked`) || [])]
    .map((i) => i.value);
}

function setCheckedRoles(containerSel, roles) {
  const set = new Set((roles || []).map((r) => String(r).toLowerCase()));
  document.querySelectorAll(`${containerSel} input[type=checkbox]`).forEach((i) => {
    i.checked = set.has(i.value.toLowerCase());
  });
}

function featureTitle(id) {
  return (state.featureCatalog || []).find((f) => f.id === id)?.title || id;
}

function featureChips(ids, { isAdmin = false } = {}) {
  if (isAdmin) return '<span class="feature-chip is-all">All features (admin)</span>';
  if (!ids?.length) return '<span class="cell-muted">None</span>';
  return ids.map((id) => `<span class="feature-chip">${escapeHtml(featureTitle(id))}</span>`).join("");
}

function renderFeaturePicker() {
  const el = $("#groupFeaturePick");
  if (!el) return;
  el.innerHTML = (state.featureCatalog || []).map((f) => `
    <label class="check tight">
      <input type="checkbox" value="${escapeHtml(f.id)}" />
      <span>${escapeHtml(f.title)}<small>${escapeHtml(f.description)}</small></span>
    </label>`).join("");
}

function renderFeatureCatalog() {
  const el = $("#featureCatalog");
  if (!el) return;
  el.innerHTML = `<div class="role-catalog-grid">${(state.featureCatalog || []).map((f) => `
    <article class="role-card">
      <h4>${escapeHtml(f.title)}</h4>
      <p>${escapeHtml(f.description)}</p>
    </article>`).join("")}</div>`;
}

function fillGroupSelect(selectedIds = []) {
  const el = $("#userGroupPick");
  if (!el) return;
  const picked = new Set(selectedIds.map(String));
  const groups = (state.accessGroups || []).filter((g) => g.is_active !== false);
  el.innerHTML = groups.length
    ? groups.map((g) => `
      <label class="check tight">
        <input type="checkbox" value="${g.id}" ${picked.has(g.id) ? "checked" : ""} />
        <span>${escapeHtml(g.name)}
          <div class="role-chips">${featureChips(g.features)}</div>
        </span>
      </label>`).join("")
    : '<p class="hint">No active groups yet. Create a group with features first.</p>';
  updateUserFeaturePreview();
}

function selectedGroupIds() {
  return [...document.querySelectorAll("#userGroupPick input[type=checkbox]:checked")].map((i) => i.value);
}

function updateUserFeaturePreview() {
  const el = $("#userFeaturePreview");
  if (!el) return;
  const ids = new Set(selectedGroupIds());
  const union = new Set();
  (state.accessGroups || []).filter((g) => ids.has(g.id)).forEach((g) => (g.features || []).forEach((f) => union.add(f)));
  const ordered = (state.featureCatalog || []).map((f) => f.id).filter((id) => union.has(id));
  const adminPicked = getCheckedRoles("#userDirectRolePick").includes("orchestrator.admin");
  el.innerHTML = `Features this user will get: <span class="role-chips">${featureChips(ordered, { isAdmin: adminPicked })}</span>`;
}

$("#userGroupPick")?.addEventListener("change", updateUserFeaturePreview);
$("#userDirectRolePick")?.addEventListener("change", updateUserFeaturePreview);

function groupRolesList(g) {
  const roles = g.direct_roles || g.roles;
  if (Array.isArray(roles)) return roles;
  if (typeof roles === "string" && roles.trim()) return roles.split(/[,;]/).map((r) => r.trim()).filter(Boolean);
  return [];
}

function openAccessModal(id) {
  const el = document.getElementById(id);
  if (!el) return;
  el.hidden = false;
  document.body.classList.add("modal-open");
}

function closeAccessModal(id) {
  const el = document.getElementById(id);
  if (!el) return;
  el.hidden = true;
  if (!document.querySelector(".modal:not([hidden])")) document.body.classList.remove("modal-open");
}

document.querySelectorAll("[data-close-modal]").forEach((btn) => {
  btn.addEventListener("click", () => closeAccessModal(btn.getAttribute("data-close-modal")));
});

function renderGroupList() {
  const el = $("#groupList");
  if (!el) return;
  const items = state.accessGroups || [];
  if (!items.length) {
    el.innerHTML = '<p class="access-table-empty">No groups yet. Click <strong>New group</strong> to create one.</p>';
    return;
  }
  const rows = items.map((g) => {
    const inactive = g.is_active === false;
    const roles = groupRolesList(g);
    const isAdminGroup = roles.includes("orchestrator.admin") || roles.includes("assistant_admin");
    return `<tr class="${inactive ? "is-inactive" : ""}">
      <td><strong>${escapeHtml(g.name)}</strong>${g.description ? `<div class="cell-muted">${escapeHtml(g.description)}</div>` : ""}</td>
      <td><div class="role-chips">${featureChips(g.features, { isAdmin: isAdminGroup })}</div></td>
      <td><div class="role-chips">${roles.map(roleBadge).join("") || "—"}</div></td>
      <td>${g.member_count ?? 0}</td>
      <td>${inactive ? '<span class="cell-muted">Inactive</span>' : '<span class="cell-muted">Active</span>'}</td>
      <td class="cell-actions">
        <button type="button" class="btn secondary" data-edit-group="${g.id}">Edit</button>
        <button type="button" class="btn secondary" data-delete-group="${g.id}">Delete</button>
      </td>
    </tr>`;
  }).join("");
  el.innerHTML = `<table class="access-table">
    <thead><tr>
      <th>Name</th><th>Features</th><th>Roles</th><th>Members</th><th>Status</th><th></th>
    </tr></thead>
    <tbody>${rows}</tbody>
  </table>`;
}

function renderUserList() {
  const el = $("#userList");
  if (!el) return;
  const items = state.accessUsers || [];
  if (!items.length) {
    el.innerHTML = '<p class="access-table-empty">No users yet. Click <strong>New user</strong> to add an account.</p>';
    return;
  }
  const rows = items.map((u) => {
    const inactive = u.is_active === false;
    const groupNames = (u.groups || []).map((g) => escapeHtml(g.name)).join(", ") || "—";
    return `<tr class="${inactive ? "is-inactive" : ""}">
      <td><strong>${escapeHtml(u.display_name)}</strong></td>
      <td>${escapeHtml(u.username)}</td>
      <td>${escapeHtml(u.employee_id)}</td>
      <td class="cell-muted">${groupNames}</td>
      <td><div class="role-chips">${featureChips(u.effective_features, { isAdmin: u.is_admin })}</div></td>
      <td>${inactive ? '<span class="cell-muted">Inactive</span>' : '<span class="cell-muted">Active</span>'}</td>
      <td class="cell-actions">
        <button type="button" class="btn secondary" data-edit-user="${u.id}">Edit</button>
      </td>
    </tr>`;
  }).join("");
  el.innerHTML = `<table class="access-table">
    <thead><tr>
      <th>Display name</th><th>Username</th><th>Email</th><th>Groups</th><th>Features</th><th>Status</th><th></th>
    </tr></thead>
    <tbody>${rows}</tbody>
  </table>`;
}

function showAccessSubtab(name) {
  document.querySelectorAll(".access-subtab").forEach((btn) => {
    const on = btn.dataset.accessTab === name;
    btn.classList.toggle("is-active", on);
    btn.setAttribute("aria-selected", on ? "true" : "false");
  });
  document.querySelectorAll(".access-subpanel").forEach((panel) => {
    const on = panel.id === `access-panel-${name}`;
    panel.classList.toggle("is-active", on);
    panel.hidden = !on;
  });
}

document.querySelectorAll(".access-subtab").forEach((btn) => {
  btn.addEventListener("click", () => showAccessSubtab(btn.dataset.accessTab));
});

function resetGroupForm() {
  $("#groupEditId").value = "";
  $("#groupName").value = "";
  $("#groupSlug").value = "";
  $("#groupDescription").value = "";
  setCheckedRoles("#groupRolePick", ["orchestrator.user"]);
  setCheckedRoles("#groupFeaturePick", []);
  $("#groupFormTitle").textContent = "Create group";
  $("#groupSubmitBtn").textContent = "Save group";
}

function resetUserForm() {
  $("#userEditId").value = "";
  $("#userUsername").value = "";
  $("#userUsername").disabled = false;
  $("#userPassword").value = "";
  $("#userPassword").required = true;
  $("#userPasswordConfirm") && ($("#userPasswordConfirm").value = "");
  $("#userPasswordConfirmWrap") && ($("#userPasswordConfirmWrap").hidden = false);
  $("#userPasswordLabel")?.classList.remove("muted");
  $("#userDisplayName").value = "";
  $("#userEmployeeId").value = "";
  setCheckedRoles("#userDirectRolePick", ["orchestrator.user"]);
  fillGroupSelect([]);
  $("#userIsActive").checked = true;
  $("#userActiveWrap").hidden = true;
  $("#userResetPwdWrap").hidden = true;
  $("#userResetPassword") && ($("#userResetPassword").value = "");
  $("#userResetPasswordConfirm") && ($("#userResetPasswordConfirm").value = "");
  $("#userFormTitle").textContent = "Create user";
  $("#userSubmitBtn").textContent = "Save user";
}

$("#userEmployeeId")?.addEventListener("blur", () => {
  const email = $("#userEmployeeId")?.value?.trim();
  const user = $("#userUsername");
  if (!user || user.disabled || user.value?.trim()) return;
  const local = email?.split("@")[0]?.trim();
  if (local) user.value = local;
});

$("#groupNewBtn")?.addEventListener("click", () => {
  showAccessSubtab("groups");
  resetGroupForm();
  openAccessModal("groupModal");
  $("#groupName")?.focus();
});

$("#userNewBtn")?.addEventListener("click", () => {
  showAccessSubtab("users");
  resetUserForm();
  openAccessModal("userModal");
  $("#userUsername")?.focus();
});

async function loadAccessPanel() {
  if (!hasFeature("access")) {
    toast("Access management is not enabled for your account", "error");
    return;
  }
  try {
    const [roles, features, groups, users] = await Promise.all([
      api("/admin/roles", { timeoutMs: 10000 }),
      api("/admin/features", { timeoutMs: 10000 }),
      api("/admin/groups", { timeoutMs: 10000 }),
      api("/admin/users", { timeoutMs: 10000 }),
    ]);
    state.roleCatalog = roles?.items || [];
    state.featureCatalog = features?.items || [];
    state.accessGroups = groups?.items || [];
    state.accessUsers = users?.items || [];
    renderRoleCatalog();
    renderFeatureCatalog();
    renderRolePickers();
    renderFeaturePicker();
    fillGroupSelect();
    renderGroupList();
    renderUserList();
  } catch (err) {
    toast(err.message || "Failed to load access panel", "error");
  }
}

$("#groupForm")?.addEventListener("submit", async (e) => {
  e.preventDefault();
  const id = $("#groupEditId")?.value?.trim();
  const body = {
    name: $("#groupName")?.value?.trim(),
    slug: $("#groupSlug")?.value?.trim() || null,
    description: $("#groupDescription")?.value?.trim() || null,
    roles: getCheckedRoles("#groupRolePick"),
    features: getCheckedRoles("#groupFeaturePick"),
  };
  try {
    if (id) {
      await api(`/admin/groups/${id}`, { method: "PUT", body: JSON.stringify(body), timeoutMs: 15000 });
      toast("Group updated");
    } else {
      await api("/admin/groups", { method: "POST", body: JSON.stringify(body), timeoutMs: 15000 });
      toast("Group created");
    }
    closeAccessModal("groupModal");
    resetGroupForm();
    await loadAccessPanel();
  } catch (err) {
    toast(err.message, "error");
  }
});

$("#groupCancelBtn")?.addEventListener("click", () => {
  closeAccessModal("groupModal");
  resetGroupForm();
});

$("#groupList")?.addEventListener("click", async (e) => {
  const editId = e.target.closest("[data-edit-group]")?.getAttribute("data-edit-group");
  const delId = e.target.closest("[data-delete-group]")?.getAttribute("data-delete-group");
  if (editId) {
    const g = (state.accessGroups || []).find((x) => x.id === editId);
    if (!g) return;
    showAccessSubtab("groups");
    $("#groupEditId").value = g.id;
    $("#groupName").value = g.name || "";
    $("#groupSlug").value = g.slug || "";
    $("#groupDescription").value = g.description || "";
    setCheckedRoles("#groupRolePick", groupRolesList(g));
    setCheckedRoles("#groupFeaturePick", g.features || []);
    $("#groupFormTitle").textContent = "Edit group";
    $("#groupSubmitBtn").textContent = "Save group";
    openAccessModal("groupModal");
    return;
  }
  if (delId && confirm("Delete this group? Users keep their direct roles.")) {
    try {
      await api(`/admin/groups/${delId}`, { method: "DELETE", timeoutMs: 15000 });
      toast("Group deleted");
      await loadAccessPanel();
    } catch (err) {
      toast(err.message, "error");
    }
  }
});

function validateNewPassword(pwd, confirm, label = "Password") {
  const p = pwd || "";
  const c = confirm || "";
  if (p.length < 8) throw new Error(`${label} must be at least 8 characters.`);
  if (p !== c) throw new Error(`${label} and confirmation do not match.`);
  return p;
}

$("#userForm")?.addEventListener("submit", async (e) => {
  e.preventDefault();
  const id = $("#userEditId")?.value?.trim();
  const groupIds = selectedGroupIds();
  const directRoles = getCheckedRoles("#userDirectRolePick");
  try {
    if (id) {
      const body = {
        displayName: $("#userDisplayName")?.value?.trim(),
        employeeId: $("#userEmployeeId")?.value?.trim(),
        directRoles,
        groupIds,
        isActive: $("#userIsActive")?.checked ?? true,
      };
      await api(`/admin/users/${id}`, { method: "PUT", body: JSON.stringify(body), timeoutMs: 15000 });
      toast("User updated");
    } else {
      const username = $("#userUsername")?.value?.trim();
      const employeeId = $("#userEmployeeId")?.value?.trim();
      const password = validateNewPassword(
        $("#userPassword")?.value,
        $("#userPasswordConfirm")?.value);
      const body = {
        username,
        password,
        displayName: $("#userDisplayName")?.value?.trim(),
        employeeId,
        directRoles,
        groupIds,
      };
      await api("/admin/users", { method: "POST", body: JSON.stringify(body), timeoutMs: 15000 });
      toast(`User created. Sign in with username "${username}" or email "${employeeId}".`);
    }
    closeAccessModal("userModal");
    resetUserForm();
    await loadAccessPanel();
  } catch (err) {
    toast(err.message, "error");
  }
});

$("#userCancelBtn")?.addEventListener("click", () => {
  closeAccessModal("userModal");
  resetUserForm();
});

$("#userApplyResetPwdBtn")?.addEventListener("click", async () => {
  const id = $("#userEditId")?.value?.trim();
  if (!id) return;
  try {
    const password = validateNewPassword(
      $("#userResetPassword")?.value,
      $("#userResetPasswordConfirm")?.value,
      "New password");
    await api(`/admin/users/${id}/reset-password`, {
      method: "POST",
      body: JSON.stringify({ password }),
      timeoutMs: 15000,
    });
    $("#userResetPassword").value = "";
    $("#userResetPasswordConfirm").value = "";
    toast("Password updated — share the new password with the user");
  } catch (err) {
    toast(err.message, "error");
  }
});

$("#userList")?.addEventListener("click", (e) => {
  const id = e.target.closest("[data-edit-user]")?.getAttribute("data-edit-user");
  if (!id) return;
  const u = (state.accessUsers || []).find((x) => x.id === id);
  if (!u) return;
  showAccessSubtab("users");
  $("#userEditId").value = u.id;
  $("#userUsername").value = u.username || "";
  $("#userUsername").disabled = true;
  $("#userPassword").value = "";
  $("#userPassword").required = false;
  $("#userPasswordConfirmWrap").hidden = true;
  $("#userPasswordConfirm").value = "";
  $("#userDisplayName").value = u.display_name || "";
  $("#userEmployeeId").value = u.employee_id || "";
  setCheckedRoles("#userDirectRolePick", u.direct_roles || []);
  fillGroupSelect((u.groups || []).map((g) => g.id));
  $("#userActiveWrap").hidden = false;
  $("#userIsActive").checked = u.is_active !== false;
  $("#userResetPwdWrap").hidden = false;
  $("#userResetPassword").value = "";
  $("#userResetPasswordConfirm").value = "";
  $("#userFormTitle").textContent = "Edit user";
  $("#userSubmitBtn").textContent = "Save user";
  $("#userPassword").required = false;
  $("#userPasswordLabel")?.classList.add("muted");
  openAccessModal("userModal");
});

// Non-blocking boot — never leave the tab spinner waiting on auth/fonts forever.
void ensureSession().catch((err) => {
  const status = $("#sessionStatus");
  if (status) status.textContent = `Boot error: ${err.message || err}`;
});
